"""Translation providers. Existing Google/OpenAI adapters remain in translation.py.
Protocol references: DeepL /v2/translate, Azure Translator v3, Baidu VIP, Youdao v3,
MyMemory /get and LibreTranslate /translate. No credentials bundled or paid calls on startup.
"""
import hashlib,time,uuid,html,urllib.parse

CATALOG=[
 {'id':'hymt_local','name':'本地翻译 · Hy-MT3 / Qwen','note':'在「歌回时间轴 → 设置 → 实时字幕翻译」中选择本地模型，默认 Hy-MT3。切换后下一句生效。','endpoint':'http://127.0.0.1:18767/v1/chat/completions','llm':True,'key':True},
 {'id':'google','name':'Google（免 Key）','note':'免费网页接口，可能限流；只发送识别文本。','endpoint':''},
 {'id':'mymemory','name':'MyMemory（免 Key，限额）','note':'有使用限额，需要已识别的源语言；适合作为备用。','endpoint':'https://api.mymemory.translated.net/get'},
 {'id':'deepl_free','name':'DeepL API Free','note':'需要 DeepL API Free 的 Key；额度由服务商决定。','endpoint':'https://api-free.deepl.com/v2/translate','key':True},
 {'id':'deepl_pro','name':'DeepL API Pro','note':'需要付费 API 的 Key，使用费用由服务商收取。','endpoint':'https://api.deepl.com/v2/translate','key':True},
 {'id':'azure','name':'Microsoft Azure 翻译','note':'填写订阅 Key 和资源区域；免费额度及计费以账户为准。','endpoint':'https://api.cognitive.microsofttranslator.com/translate','key':True,'region':True},
 {'id':'baidu','name':'百度翻译开放平台','note':'填写 APP ID 和密钥；额度、并发和费用以账户为准。','endpoint':'https://fanyi-api.baidu.com/api/trans/vip/translate','key':True,'app_id':True},
 {'id':'youdao','name':'有道智云翻译','note':'填写应用 ID 和应用密钥；使用服务商正式 API。','endpoint':'https://openapi.youdao.com/api','key':True,'app_id':True},
 {'id':'libre','name':'LibreTranslate（自建 / 托管）','note':'填写已有实例的完整 /translate 地址；自建实例可免 Key，不会自动下载模型。','endpoint':'http://127.0.0.1:5000/translate','key':True},
 {'id':'deepseek','name':'DeepSeek API','note':'兼容 LLM，支持独立上下文和流式译文；填写 Key 及账户可用的模型名。','endpoint':'https://api.deepseek.com/chat/completions','key':True,'llm':True},
 {'id':'qwen','name':'通义千问 / 百炼 API','note':'兼容 LLM；按账户区域调整地址，填写 Key 和模型名。','endpoint':'https://dashscope.aliyuncs.com/compatible-mode/v1/chat/completions','key':True,'llm':True},
 {'id':'openai','name':'自定义 API / 本地 LLM','note':'填写完整 chat/completions 地址及模型名，可接 Sakura、Ollama 等已有兼容服务。','endpoint':'http://127.0.0.1:11434/v1/chat/completions','key':True,'llm':True},
 {'id':'none','name':'仅识别，不翻译','note':'保留原文，不请求翻译服务。','endpoint':''},
]
SPECS={x['id']:x for x in CATALOG}

def language(code,provider):
    if provider=='baidu':return {'ja':'jp','ko':'kor','fr':'fra','es':'spa'}.get(code,code)
    if provider.startswith('deepl'):return {'zh':'ZH','en':'EN-US'}.get(code,code.upper())
    if provider=='azure':return {'zh':'zh-Hans'}.get(code,code)
    if provider=='youdao':return {'zh':'zh-CHS'}.get(code,code)
    return {'zh':'zh-CN'}.get(code,code) if provider=='mymemory' else code

async def translate_provider(call,cfg,text,target,source):
    provider=cfg['provider'];url=cfg['endpoint'];key=cfg.get('api_key','')
    if SPECS[provider].get('key') and provider!='libre' and not key:raise ValueError('这个渠道需要先填写并保存 API Key / 密钥')
    if provider.startswith('deepl'):
        data=await call('POST',url,headers={'Authorization':'DeepL-Auth-Key '+key},json={'text':[text],'target_lang':language(target,provider)})
        return data['translations'][0]['text']
    if provider=='azure':
        headers={'Ocp-Apim-Subscription-Key':key}
        if cfg.get('region'):headers['Ocp-Apim-Subscription-Region']=cfg['region']
        data=await call('POST',url,params={'api-version':'3.0','to':language(target,provider)},headers=headers,json=[{'Text':text}])
        return data[0]['translations'][0]['text']
    if provider in ('baidu','youdao'):
        app=cfg.get('app_id','')
        if not app:raise ValueError('请先填写并保存应用 ID')
        salt=uuid.uuid4().hex
        params={'q':text,'from':language(source,provider),'to':language(target,provider),'salt':salt}
        if provider=='baidu':params.update(appid=app,sign=hashlib.md5((app+text+salt+key).encode()).hexdigest())
        else:
            now=str(int(time.time()));piece=text if len(text)<=20 else text[:10]+str(len(text))+text[-10:]
            params.update(appKey=app,curtime=now,signType='v3',sign=hashlib.sha256((app+piece+salt+now+key).encode()).hexdigest())
        data=await call('POST',url,data=params)
        if provider=='baidu':
            if 'error_code' in data:raise ValueError('百度接口错误：'+str(data['error_code']))
            return '\n'.join(x['dst'] for x in data['trans_result'])
        if str(data.get('errorCode','0'))!='0':raise ValueError('有道接口错误：'+str(data['errorCode']))
        return '\n'.join(data['translation'])
    if provider=='libre':
        payload={'q':text,'source':source,'target':target,'format':'text'}
        if key:payload['api_key']=key
        data=await call('POST',url,json=payload)
        if data.get('error'):raise ValueError(str(data['error']))
        return data['translatedText']
    if provider=='mymemory':
        if source=='auto':raise ValueError('MyMemory 需要已检测出的源语言，请选择识别语言或等待自动检测完成')
        chunks=[];part=''
        for char in text:
            if len((part+char).encode())>480:chunks.append(part);part=''
            part+=char
        if part:chunks.append(part)
        translated=[]
        for chunk in chunks:
            data=await call('GET',url,params={'q':chunk,'langpair':language(source,provider)+'|'+language(target,provider)})
            if int(data.get('responseStatus',200))!=200:raise ValueError('MyMemory：'+str(data.get('responseDetails','请求失败')))
            translated.append(html.unescape(data['responseData']['translatedText']))
        return ''.join(translated)
    raise ValueError('未实现的翻译渠道')
