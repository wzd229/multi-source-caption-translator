"""Translation adapters; recognition stays local. Apache-2.0, added 2026-12-02."""
import json,os,asyncio,urllib.parse,time,math
from pathlib import Path
from aiohttp import ClientSession,ClientTimeout
from collections import OrderedDict
from providers import CATALOG,SPECS,translate_provider
from local_translation import LocalTranslationRuntime

class TranslationRateLimited(ValueError):
    def __init__(self,provider,seconds):
        self.retry_after=max(1,math.ceil(seconds))
        label=SPECS.get(provider,{}).get('name',provider)
        super().__init__(f'{label} 请求被限流（HTTP 429），约 {self.retry_after} 秒后自动重试；可在翻译设置切换渠道')

def retry_after_seconds(value):
    try:
        seconds=float(value)
        return max(0,seconds) if math.isfinite(seconds) else 0
    except (TypeError,ValueError):
        try:
            from email.utils import parsedate_to_datetime
            return max(0,parsedate_to_datetime(value).timestamp()-time.time())
        except (TypeError,ValueError,OverflowError,OSError):return 0

def system_proxy(url):
    if urllib.parse.urlparse(url).hostname in ('localhost','127.0.0.1','::1'):return None
    try:
        import winreg
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER,r'Software\Microsoft\Windows\CurrentVersion\Internet Settings') as k:
            if not winreg.QueryValueEx(k,'ProxyEnable')[0]:return None
            value=winreg.QueryValueEx(k,'ProxyServer')[0]
        if '=' in value:value=dict(x.split('=',1) for x in value.split(';')).get('https','')
        return value if '://' in value else 'http://'+value
    except (OSError,ImportError):return None

class Translator:
    def __init__(self,data):
        self.path=Path(data)/'translation.json';self.profiles={};self.session=None;self.slots=asyncio.Semaphore(4);self.cache=OrderedDict();self.rate_limits={};self.rate_failures={}
        self.local_model=LocalTranslationRuntime(data)
        value=json.loads(self.path.read_text(encoding='utf-8')) if self.path.exists() else {}
        self.profiles=value.get('profiles',{})
        provider=value.get('provider','google')
        self.config=self.defaults(provider);self.config.update({k:v for k,v in value.items() if k!='profiles'})
        if provider not in self.profiles:self.profiles[provider]=self.config.copy()
    def defaults(self,provider):return {'provider':provider,'endpoint':SPECS[provider]['endpoint'],'model':'','api_key':'','app_id':'','region':'','stream':True,'proxy_mode':'system'}
    def profile(self,provider):return {**self.defaults(provider),**self.profiles.get(provider,{})}
    def public(self,provider=None):
        cfg=self.profile(provider) if provider else self.config.copy()
        return {**cfg,'api_key':'','api_key_set':bool(cfg.get('api_key')),'catalog':CATALOG}
    def save(self,value):
        provider=value.get('provider',self.config['provider'])
        if provider not in SPECS:raise ValueError('不支持的翻译接口')
        cfg=self.profile(provider)
        for key in ('endpoint','model','api_key','app_id','region','stream','proxy_mode'):
            if key in value and not(key=='api_key' and not value[key]):cfg[key]=value[key]
        if cfg.get('proxy_mode','system') not in ('system','direct'):raise ValueError('请选择跟随系统代理或直连')
        if cfg['endpoint']:
            url=urllib.parse.urlparse(cfg['endpoint'])
            if url.scheme not in ('http','https') or not url.hostname:raise ValueError('接口地址必须为 http 或 https')
        self.profiles[provider]=cfg;self.config=cfg;self.cache.clear()
        if provider!='hymt_local':self.local_model.stop()
        temp=self.path.with_suffix('.tmp');temp.write_text(json.dumps({**cfg,'profiles':self.profiles},ensure_ascii=False,indent=2),encoding='utf-8');temp.replace(self.path)
    async def call(self,method,url,proxy_mode='system',**kwargs):
        if self.session is None or self.session.closed:self.session=ClientSession(timeout=ClientTimeout(total=20))
        async with self.session.request(method,url,proxy=None if proxy_mode=='direct' else system_proxy(url),**kwargs) as response:
            if response.status>=400:
                from aiohttp import ClientResponseError
                raise ClientResponseError(response.request_info,response.history,status=response.status,message=f'接口返回 HTTP {response.status}，请检查密钥、额度和服务状态',headers=response.headers)
            return await response.json(content_type=None)
    async def close(self):
        if self.session is not None:await self.session.close()
        self.local_model.stop()
    async def translate(self,text,target,context,glossary,on_delta=None,source='auto'):
        cfg=self.config.copy();provider=cfg['provider']
        if provider=='none':return ''
        llm=SPECS[provider].get('llm')
        cache_key=(provider,cfg.get('endpoint'),source,target,text,tuple(sorted(glossary.items())))
        if not llm and cache_key in self.cache:return self.cache[cache_key]
        rate_key=(provider,cfg.get('endpoint'),cfg.get('proxy_mode','system'))
        async with self.slots:
            remaining=self.rate_limits.get(rate_key,0)-time.monotonic()
            if remaining>0:raise TranslationRateLimited(provider,remaining)
            try:result=await self._translate(text,target,context,glossary,on_delta,source,cfg)
            except Exception as exc:
                if getattr(exc,'code',None)==429 or getattr(exc,'status',None)==429:
                    failures=self.rate_failures.get(rate_key,0)+1;self.rate_failures[rate_key]=failures
                    headers=getattr(exc,'headers',None) or {}
                    delay=max(min(300,60*2**min(failures-1,3)),retry_after_seconds(headers.get('Retry-After')))
                    self.rate_limits[rate_key]=time.monotonic()+delay
                    raise TranslationRateLimited(provider,delay) from None
                if isinstance(exc,(asyncio.TimeoutError,TimeoutError)):raise ValueError('翻译连接超时，请检查翻译渠道与连接方式') from None
                raise
            self.rate_limits.pop(rate_key,None);self.rate_failures.pop(rate_key,None)
        if llm:return result
        self.cache[cache_key]=result
        if len(self.cache)>256:self.cache.popitem(last=False)
        return result
    async def _translate(self,text,target,context,glossary,on_delta,source,cfg):
        provider=cfg['provider']
        if provider!='google' and not SPECS[provider].get('llm'):
            for a,b in glossary.items():text=text.replace(a,b)
            async def call(method,url,**kwargs):return await self.call(method,url,proxy_mode=cfg.get('proxy_mode','system'),**kwargs)
            return await translate_provider(call,cfg,text,target,source)
        if provider=='google':
            source=text
            for a,b in glossary.items():source=source.replace(a,b)
            url='https://translate.googleapis.com/translate_a/single'
            params={'client':'gtx','sl':'auto','tl':'zh-CN' if target=='zh' else target,'dt':'t','q':source}
            def request_google():
                import urllib.request
                full=url+'?'+urllib.parse.urlencode(params)
                proxy=None if cfg.get('proxy_mode')=='direct' else system_proxy(full)
                handler=urllib.request.ProxyHandler({'http':proxy,'https':proxy}) if proxy else urllib.request.ProxyHandler({})
                opener=urllib.request.build_opener(handler)
                with opener.open(full,timeout=15) as response:return json.load(response)
            data=await asyncio.to_thread(request_google)
            return ''.join(x[0] for x in data[0] if x and x[0])
        if provider=='hymt_local':
            from local_translation import caption_variant
            if caption_variant()=='off':
                self.local_model.stop()
                return ''
            cfg={**cfg,'endpoint':await self.local_model.ensure(cfg)}
            cfg['model']=self.local_model.alias
            cfg['proxy_mode']='direct'
            names={'zh':'简体中文','en':'英语','ja':'日语','ko':'韩语','fr':'法语','de':'德语','es':'西班牙语'}
            prompt=''
            if glossary:prompt+='参考下面的人名与术语翻译：\n'+'\n'.join(f'{a} 翻译成 {b}' for a,b in glossary.items())+'\n\n'
            recent=[{'原文':x['text'],'译文':x.get('translations',{}).get(target,'')} for x in context[-4:] if x.get('translations',{}).get(target)]
            if recent:prompt+='背景信息（只用于理解当前句，不要重复翻译）：\n'+json.dumps(recent,ensure_ascii=False)+'\n\n'
            prompt+=f'将以下文本翻译为{names.get(target,target)}，注意只需要输出当前文本的翻译结果，不要额外解释：\n\n'+text
            messages=[{'role':'user','content':prompt}]
        else:messages=[{'role':'system','content':f'Translate into {target}. Return only the translation. Preserve names according to this glossary: {json.dumps(glossary,ensure_ascii=False)}'}]
        for old in ([] if provider=='hymt_local' else context):
            translated=old.get('translations',{}).get(target)
            if translated:messages.extend([{'role':'user','content':old['text']},{'role':'assistant','content':translated}])
        if provider!='hymt_local':messages.append({'role':'user','content':text})
        payload={'model':cfg['model'],'messages':messages,'stream':cfg.get('stream',True)}
        if provider=='hymt_local':payload.update(temperature=.7,top_p=.6,top_k=20,repeat_penalty=1.05,max_tokens=512,cache_prompt=False)
        headers={'Authorization':'Bearer '+cfg.get('api_key','')}
        async with ClientSession(timeout=ClientTimeout(total=60)) as session:
            async with session.post(cfg['endpoint'],json=payload,headers=headers,proxy=None if cfg.get('proxy_mode')=='direct' else system_proxy(cfg['endpoint'])) as response:
                response.raise_for_status()
                if not cfg.get('stream',True):return (await response.json())['choices'][0]['message']['content']
                result=''
                async for raw in response.content:
                    line=raw.decode('utf-8').strip()
                    if not line.startswith('data:'):continue
                    payload=line[5:].strip()
                    if payload=='[DONE]':break
                    item=json.loads(payload)
                    delta=(item.get('choices') or [{}])[0].get('delta',{}).get('content') or ''
                    result+=delta
                    if on_delta:on_delta(result)
                return result
