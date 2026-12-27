"""Opt-in browser-only terminology. Never send the transcript or the page title."""
import asyncio, re, unicodedata, time
from collections import Counter, OrderedDict
from urllib.parse import quote
from aiohttp import ClientSession, ClientTimeout, DummyCookieJar
from translation import system_proxy

SLANG={'草生える':'笑死了','てぇてぇ':'太甜了','切り抜き':'直播切片','初見です':'第一次来看',
       '推し活':'应援自己喜欢的偶像','スパチャ':'付费留言','ガチ恋':'认真地爱上偶像','神回':'神回，精彩的一期',
       '飯テロ':'深夜放毒','コラボ配信':'联动直播','耐久配信':'耐久直播','箱推し':'全团推'}
IGNORE=set('ゲーム チャンネル コメント リスナー メンバー チャット スタッフ タイミング キャラクター パソコン マイク コントローラー アーカイブ ストーリー タイトル スタート インターネット スマホ ライブ イベント アニメ テンション マジック モード パーティー アイテム スキル ステージ スペース レベル ポイント システム サーバー ボイス ありがとう みなさん 皆さん 本当に'.split())
PRIVATE=re.compile(r'[@＠:/\\=％%]|[0-9０-９]{3}|(?:住所|本名|電話|パスワード|メール|密码|验证码|password|address|\.com\b)',re.I)
NAME=re.compile(r'[一-鿿]{1,4}[ァ-ヺー]{2,9}|[一-鿿]{1,4}[ぁ-ゖ]{2,5}?(?=さん|ちゃん|くん|様|先生)|[ァ-ヺ][ァ-ヺー]{2,10}|[一-鿿]{2,5}(?=さん|ちゃん|くん|様|先生)|(?<![A-Za-z])(?:[A-Z][a-z]{2,10} [A-Z][a-z]{2,10}|[A-Z][a-z]+[A-Z][A-Za-z]{2,10})(?![A-Za-z])')
SAFE=re.compile(r'[一-鿿ぁ-ゖァ-ヺー·・a-zA-Z ]{2,24}')
def candidates(text):
    s=unicodedata.normalize('NFKC',text)
    if PRIVATE.search(s):return
    for m in NAME.finditer(s):
        word=m.group()
        if word in IGNORE or word in SLANG or any(i in word for i in ('チャンネル','コメント','ゲーム','ライブ')):continue
        if not SAFE.fullmatch(word) or word not in text:continue
        strong=bool(re.match('[一-鿿]+[ァ-ヺ]',word) or re.match('さん|ちゃん|くん|様|先生',s[m.end():]))
        yield word,strong

async def lookup(word,language):
    if not SAFE.fullmatch(word):return ''
    lang='en' if word.isascii() else 'ja'
    term=quote(word,safe='')
    urls=[
        f'https://www.wikidata.org/w/api.php?action=wbsearchentities&format=json&limit=3&language={lang}&uselang=zh-hans&search={term}',
        f'https://{lang}.wikipedia.org/w/api.php?action=query&format=json&redirects=1&prop=langlinks&lllang=zh&titles={term}',
        f'https://zh.moegirl.org.cn/api.php?action=query&format=json&redirects=1&titles={term}']
    async with ClientSession(timeout=ClientTimeout(total=8),cookie_jar=DummyCookieJar(),headers={'User-Agent':'WzdCaptions/0.6.5 (https://github.com/wzd229/multi-source-caption-translator)'}) as client:
        async def fetch(i,url):
            try:
                async with client.get(url,proxy=system_proxy(url),allow_redirects=False) as r:
                    if r.status!=200:return ''
                    import json
                    body=bytearray()
                    async for chunk in r.content.iter_chunked(8192):
                        body.extend(chunk)
                        if len(body)>262144:return ''
                    root=json.loads(body)
                    if i==0:
                        hits=root['search']
                        labels={x['label'] for x in hits if x.get('match',{}).get('text')==word and 'label' in x}
                        return labels.pop() if len(labels)==1 else ''
                    page=next(iter(root['query']['pages'].values()))
                    if 'pageid' not in page or page['ns']!=0:return ''
                    return page['langlinks'][0]['*'] if i==1 else page['title']
            except Exception:return ''
        names=await asyncio.gather(*(fetch(i,u) for i,u in enumerate(urls)))
        for name,n in Counter(names).items():
            if n>=2 and name!=word and SAFE.fullmatch(name) and re.search('[一-鿿]',name):return name
    return ''

class Discovery:
    def __init__(self):
        self.enabled=False
        self.jobs={}
        self.cache=OrderedDict()
        self.serial=asyncio.Lock()
        self.next_query=0

    async def reset(self,enabled,tasks):
        self.enabled=False
        jobs=list(self.jobs.values())
        for job in jobs:job.cancel()
        await asyncio.gather(*jobs,return_exceptions=True)
        self.jobs.clear()
        self.cache.clear()
        for t in tasks:
            t.auto_names.clear()
            t.auto_seen.clear()
        self.enabled=enabled

    def observe(self,t,text,language):
        if not self.enabled or t.source_kind!='browser' or 'zh' not in t.targets or language not in ('ja','en'):return
        for word,strong in dict(candidates(text)).items():
            if word in t.glossary or word in t.auto_names:continue
            if len(t.auto_seen)>=256:t.auto_seen.pop(next(iter(t.auto_seen)))
            t.auto_seen[word]=t.auto_seen.get(word,0)+1
            if not strong and t.auto_seen[word]<2:continue
            key=(language,word)
            if key in self.cache and self.cache[key][0]>time.monotonic():
                if self.cache[key][1] and len(t.auto_names)<100:t.auto_names[word]=self.cache[key][1]
                continue
            if t.id in self.jobs or len(self.jobs)>=6:break
            job=asyncio.create_task(self.resolve(t,key))
            self.jobs[t.id]=job
            job.add_done_callback(lambda done:self.jobs.pop(t.id,None) if self.jobs.get(t.id) is done else None)
            break

    async def resolve(self,t,key):
        lang,word=key
        epoch=t.generation
        async with self.serial:
            cached=self.cache.get(key)
            if not cached or cached[0]<=time.monotonic():
                await asyncio.sleep(max(0,self.next_query-time.monotonic()))
                if t.generation!=epoch or t.stopped or t.paused:return
                self.next_query=time.monotonic()+10
                name=await lookup(word,lang)
                self.cache[key]=(time.monotonic()+(3600 if name else 600),name)
                if len(self.cache)>300:self.cache.popitem(last=False)
            else:name=cached[1]
            if name and t.generation==epoch and self.enabled:
                if len(t.auto_names)>=100:t.auto_names.pop(next(iter(t.auto_names)))
                t.auto_names[word]=name

    def glossary(self,t,row,target):
        if not self.enabled or t.source_kind!='browser' or target!='zh':return t.glossary
        text=row['text']
        auto={k:v for k,v in t.auto_names.items() if k in text}
        if row['language']=='ja':
            auto.update({k:v for k,v in SLANG.items() if k in text})
            if re.fullmatch(r'\s*草[！!。]*\s*',text):auto['草']='哈哈哈'
        return {**{k:v for k,v in auto.items() if not any(k in a or a in k for a in t.glossary)},**t.glossary}
