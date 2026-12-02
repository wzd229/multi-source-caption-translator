"""Translation adapters; recognition stays local. Apache-2.0, added 2026-12-02."""
import json,os,asyncio,urllib.parse
from pathlib import Path
from aiohttp import ClientSession,ClientTimeout
from collections import OrderedDict
from providers import CATALOG,SPECS,translate_provider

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
        self.path=Path(data)/'translation.json';self.profiles={};self.session=None;self.slots=asyncio.Semaphore(4);self.cache=OrderedDict()
        value=json.loads(self.path.read_text(encoding='utf-8')) if self.path.exists() else {}
        self.profiles=value.get('profiles',{})
        provider=value.get('provider','google')
        self.config=self.defaults(provider);self.config.update({k:v for k,v in value.items() if k!='profiles'})
        if provider not in self.profiles:self.profiles[provider]=self.config.copy()
    def defaults(self,provider):return {'provider':provider,'endpoint':SPECS[provider]['endpoint'],'model':'','api_key':'','app_id':'','region':'','stream':True}
    def profile(self,provider):return {**self.defaults(provider),**self.profiles.get(provider,{})}
    def public(self,provider=None):
        cfg=self.profile(provider) if provider else self.config.copy()
        return {**cfg,'api_key':'','api_key_set':bool(cfg.get('api_key')),'catalog':CATALOG}
    def save(self,value):
        provider=value.get('provider',self.config['provider'])
        if provider not in SPECS:raise ValueError('不支持的翻译接口')
        cfg=self.profile(provider)
        for key in ('endpoint','model','api_key','app_id','region','stream'):
            if key in value and not(key=='api_key' and not value[key]):cfg[key]=value[key]
        if cfg['endpoint']:
            url=urllib.parse.urlparse(cfg['endpoint'])
            if url.scheme not in ('http','https') or not url.hostname:raise ValueError('接口地址必须为 http 或 https')
        self.profiles[provider]=cfg;self.config=cfg;self.cache.clear()
        temp=self.path.with_suffix('.tmp');temp.write_text(json.dumps({**cfg,'profiles':self.profiles},ensure_ascii=False,indent=2),encoding='utf-8');temp.replace(self.path)
    async def call(self,method,url,**kwargs):
        if self.session is None or self.session.closed:self.session=ClientSession(timeout=ClientTimeout(total=20))
        async with self.session.request(method,url,proxy=system_proxy(url),**kwargs) as response:
            if response.status>=400:raise ValueError(f'接口返回 HTTP {response.status}，请检查密钥、额度和服务状态')
            return await response.json(content_type=None)
    async def close(self):
        if self.session is not None:await self.session.close()
    async def translate(self,text,target,context,glossary,on_delta=None,source='auto'):
        cfg=self.config.copy();provider=cfg['provider']
        if provider=='none':return ''
        if SPECS[provider].get('llm'):return await self._translate(text,target,context,glossary,on_delta,source,cfg)
        cache_key=(provider,cfg.get('endpoint'),source,target,text,tuple(sorted(glossary.items())))
        if cache_key in self.cache:return self.cache[cache_key]
        async with self.slots:
            result=await self._translate(text,target,context,glossary,on_delta,source,cfg)
        self.cache[cache_key]=result
        if len(self.cache)>256:self.cache.popitem(last=False)
        return result
    async def _translate(self,text,target,context,glossary,on_delta,source,cfg):
        provider=cfg['provider']
        if provider!='google' and not SPECS[provider].get('llm'):
            for a,b in glossary.items():text=text.replace(a,b)
            return await translate_provider(self.call,cfg,text,target,source)
        if provider=='google':
            source=text
            for a,b in glossary.items():source=source.replace(a,b)
            url='https://translate.googleapis.com/translate_a/single'
            params={'client':'gtx','sl':'auto','tl':'zh-CN' if target=='zh' else target,'dt':'t','q':source}
            def request_google():
                import urllib.request
                full=url+'?'+urllib.parse.urlencode(params)
                proxy=system_proxy(full)
                handler=urllib.request.ProxyHandler({'http':proxy,'https':proxy}) if proxy else urllib.request.ProxyHandler({})
                opener=urllib.request.build_opener(handler)
                with opener.open(full,timeout=15) as response:return json.load(response)
            data=await asyncio.to_thread(request_google)
            return ''.join(x[0] for x in data[0] if x and x[0])
        messages=[{'role':'system','content':f'Translate into {target}. Return only the translation. Preserve names according to this glossary: {json.dumps(glossary,ensure_ascii=False)}'}]
        for old in context:
            translated=old.get('translations',{}).get(target)
            if translated:messages.extend([{'role':'user','content':old['text']},{'role':'assistant','content':translated}])
        messages.append({'role':'user','content':text})
        headers={'Authorization':'Bearer '+cfg.get('api_key','')}
        async with ClientSession(timeout=ClientTimeout(total=60)) as session:
            async with session.post(cfg['endpoint'],json={'model':cfg['model'],'messages':messages,'stream':cfg.get('stream',True)},headers=headers,proxy=system_proxy(cfg['endpoint'])) as response:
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
