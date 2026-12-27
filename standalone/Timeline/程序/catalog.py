"""Only short, explicit title queries. Audio, transcripts and file names stay local."""
import json,time,urllib.parse,urllib.request,unicodedata,re
from pathlib import Path
from functools import lru_cache

def key(text):
 return ''.join(c for c in unicodedata.normalize('NFKC',text).casefold() if c.isalnum())
def clean(text):
 return re.sub(r'（待确认）$','',text).strip()
def title_hint(model,audio,t,library):
 # Detect a previously indexed title in the introduction. Never send speech online.
 import numpy as np
 end=min(len(audio),int((t+4)*16000))
 clip=audio[max(0,end-28*16000):end].mean(1).astype('f')/32768
 if len(clip)<16000:return ''
 parts,_=model.transcribe(clip,language='ja',beam_size=2,temperature=0,condition_on_previous_text=False)
 text=key(''.join(p.text for p in parts if p.avg_logprob>-.9 and p.no_speech_prob<.55))
 common={'ありがとう','ありがとうございます','おやすみ','こんにちは','こんばんは','おはよう','ごめんなさい','おめでとう','よろしくお願いします','だいすき','大好き','さよなら','ただいま','お願い','おかえり'}
 hits=[n for n in library if len(n)>=4 and n not in common and n in text and len(library[n])==1]
 hits=[n for n in hits if not any(n!=m and n in m for m in hits)]
 return library[hits[0]][0][0] if len(hits)==1 else ''

def fetch(term,country):
 params=urllib.parse.urlencode(dict(term=term,country=country,media='music',entity='song',limit=20))
 req=urllib.request.Request('https://itunes.apple.com/search?'+params,headers={'User-Agent':'WzdTimeline/2.0','Accept':'application/json'})
 with urllib.request.urlopen(req,timeout=7) as f:
  return json.load(f)['results']

def search(rows,report):
 notes=[];count=0;errors=0;last=0;seen={}
 for row in rows:
  name=clean(row['Original'])
  if not 2<=len(key(name))<=50 or '待确认' in name or 'http' in name.lower() or any(s in name for s in ('\\','@','://')):continue
  if row['Singer'] and row['Translated'] and name==row['Original']:continue
  if name not in seen:
   if count>=16 or errors>=2:continue
   count+=1;report('联网查曲目',count,name)
   time.sleep(max(0,3.2-(time.monotonic()-last)));last=time.monotonic()
   try:
    result=fetch(name,'JP')
    exact=[x for x in result if key(x.get('trackName',''))==key(name) and x.get('artistName')]
    artists=list(dict.fromkeys(x['artistName'] for x in exact))
    seen[name]=artists[:3]
   except Exception as error:
    errors+=1;seen[name]=[];notes.append('联网搜索失败：'+str(error)[:100])
  singers=seen[name]
  if singers:
   row['Note']+=' · 同名发行歌手（非原唱认证）：'+' / '.join(singers)
   if len(singers)==1 and not row['Singer']:
    row['Singer']=singers[0]+'（待确认）'
    row['Use']=False
 if count:notes.append(f'联网查询 {count} 个曲名，结果仅作候选，未覆盖原唱。')
 if errors>=2:notes.append('网络多次失败，剩余歌曲仅查本地库。')
 return notes
