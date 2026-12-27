import os,sys,csv,json,re,tempfile,time,subprocess
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
from collections import defaultdict
from difflib import SequenceMatcher
import numpy as np
import main,setlist,catalog,media_io
from segments import *
from PIL import Image
import io
root=Path(__file__).resolve().parents[1]
def report(*args):print(*args,flush=True)
def norm(s):return setlist.norm(s.replace('（待确认）',''))
bank=defaultdict(list)
for row in (csv.reader((root/'songs.tsv').open(encoding='utf-8-sig'),delimiter='\t') if (root/'songs.tsv').exists() else []):
 if len(row)>=4 and norm(row[1]):bank[norm(row[1])].append((row[1],row[3],row[2],row[4] if len(row)>4 else ''))
def identify(s):
 key=norm(s)
 if key and key not in bank and len(key)>=5:
  top=sorted(((SequenceMatcher(None,key,n).ratio(),n) for n in bank if abs(len(n)-len(key))<=max(2,len(key)*.28)),reverse=True)
  if top and top[0][0]>=.85 and (len(top)<2 or top[0][0]-top[1][0]>.065):key=top[0][1]
 matches=bank.get(key,[])
 if len(matches)==1:return matches[0]
 return (s,'','','')
def right(src,t):
 if main.FFMPEG:
  cmd=[main.FFMPEG,'-v','error','-ss',str(max(0,t)),'-i',str(src),'-frames:v','1','-vf','scale=1920:1080,crop=760:920:1160:0','-f','image2pipe','-vcodec','png','-']
  data=subprocess.run(cmd,capture_output=True).stdout
  if not data:return []
  im=Image.open(io.BytesIO(data))
 else:
  im=media_io.image(src,t)
  if im is None:return []
  im=im.crop((1160,0,1920,920))
 a=np.asarray(im.convert('RGB'))
 mask=a.min(2)>190
 rows=[]
 for i in range(18):
  y=round(190+i*40.8)
  m=mask[y-19:y+19,:752].copy()
  if m[:,675:].sum()<80:break
  xs=np.flatnonzero(m.sum(0)>=3)
  if not len(xs):break
  gaps=np.flatnonzero(np.diff(xs)>40)
  start=xs[gaps[-1]+1] if len(gaps) else xs[0]
  if xs[-1]-start<18:break
  rows.append(m[:,start:xs[-1]+1])
 return rows
def scores(audio):
 import torch
 from transformers import ASTFeatureExtractor,ASTForAudioClassification
 cache=Path.home()/'.cache/huggingface/hub/models--MIT--ast-finetuned-audioset-10-10-0.4593/snapshots'
 path=next(cache.glob('*/model.safetensors')).parent
 torch.set_num_threads(4)
 device='cuda' if torch.cuda.is_available() else 'cpu'
 f=ASTFeatureExtractor.from_pretrained(str(path),local_files_only=True)
 model=ASTForAudioClassification.from_pretrained(str(path),local_files_only=True).to(device).eval()
 ids=[model.config.label2id[k] for k in ('Music','Speech','Singing','Female singing','Humming')]
 output=[]
 length=len(audio)//RATE
 with torch.inference_mode():
  for i in range(0,length-9,60):
   if i%300==0:report('分类进度',main.clock(i),'/',main.clock(length))
   clips=[audio[t*RATE:(t+10)*RATE].mean(1).astype('f')/32768 for t in range(i,min(length-9,i+60),5)]
   inputs=f(clips,sampling_rate=RATE,return_tensors='pt')
   output.extend(model(**{k:v.to(device) for k,v in inputs.items()}).logits.sigmoid()[:,ids].cpu().tolist())
 del model
 if device=='cuda':torch.cuda.empty_cache()
 return np.asarray(output).reshape(-1,5)
def select(songs,p):
 good=[];other=[]
 for a,b in songs:
  x=p[int(a/5):int(b/5)-1]
  if not len(x):continue
  rate=(x[:,2:5].max(1)>.08).mean()
  if rate>=.10 and x[:,1].mean()<.42:good.append((a,b))
  elif rate>.1:other.append((a,b,'疑似短唱'))
 if not good:return [],other+[(a,b,'音频候选') for a,b in songs if not any(x==a for x,y,k in other)]
 for i,j in ranges(p[:,2:5].max(1)>.22):
  a,b=i*5,j*5+5
  if not any(l<b and r>a for l,r in good+[(u,v) for u,v,_ in other]):other.append((a,b,'疑似清唱'))
 return good,other
def assign(src,songs,mode,duration,r):
 if not songs:return [],[],[]
 if mode in (0,3):
  options=[]
  for side in (1,2):
   try:
    labels,omit,notes=assign(src,songs,side,duration,r)
    exact=sum(1 for n in labels if norm(n) in bank and '待确认' not in n)
    count=sum(1 for n in labels if n and n!='待确认')
    options.append((exact,count,-len(omit),side,labels,omit,notes))
    if exact>=len(songs)*.85:break
   except Exception as e:report('识别候选失败',str(e))
  if not options:return ['待确认']*len(songs),[],['未获取画面歌单，已启用报幕识别。']
  exact,count,_,side,labels,omit,notes=max(options)
  if not count:return ['待确认']*len(songs),[],['画面歌名未对齐，已启用报幕识别。']
  return labels,omit,[f'自动选择{"右侧" if side==1 else "左上"}歌单 · 曲库命中 {exact} 行']+notes
 if mode==1:
  # Latest version of the right-aligned cumulative list, then anchor ambiguous restarts.
  end=songs[-1][1]
  samples=[right(src,t) for t in [end-15,end+4,end+45] if t<duration]
  rows=max(samples,key=len,default=[])
  if not rows:return ['待确认']*len(songs),[],['右侧歌单未检出']
  names=[]
  refs={}
  for i,m in enumerate(rows):
   hits=[setlist.match(x[i],refs) for x in samples if len(x)==len(rows)]
   ok={h for h in hits if h}
   if len(ok)==1:
    names.append(ok.pop())
    continue
   raw=setlist.recognize(m,[])
   raw=re.split(r'[（(]',raw.replace('（待确认）',''))[0].strip()
   names.append((raw+'（待确认）') if raw else '待确认')
  if len(songs)==len(names)+1:
   repeats=[i for i,((a,b),(c,d)) in enumerate(zip(songs,songs[1:])) if c-b<25 and b-a<130 and d-c>1.5*(b-a)]
   if len(repeats)==1:
    i=repeats[0]
    names.insert(i,names[i])
    return names,[],['疑似重唱，首次已放入试唱行，请复核。']
  old=setlist.sample
  try:
   setlist.sample=lambda src,t,ff:right(src,t)
   labels=setlist.align(src,songs,names,main.FFMPEG)
  finally:setlist.sample=old
  return labels,[],['右侧识别候选：'+' / '.join(names)]
 return setlist.titles(src,songs,main.FFMPEG,quiet_edges(songs,r),duration)
def entry(a,b,name,kind,note='',voice=''):
 j,c,s,origin=identify(name)
 exact=norm(name)==norm(j) and '待确认' not in name
 if not exact and name!=j:note+=' OCR：'+name
 return dict(Use=False,Start=main.clock(a),End=main.clock(b),Original=j,Translated=c,Singer=s,Anime=origin,AnimeCN='',Kind=kind,Note=note.strip(),Vocal=voice,Raw=name)
def analyze(src,mode,profile='auto',features=None):
 import adaptive,boundaries_v3
 report('1/4 提取本地音轨')
 with tempfile.TemporaryDirectory(dir=Path(sys.argv[3]).parent) as tmp:
  path=Path(tmp)/'audio.pcm'
  if not main.FFMPEG:media_io.audio(src,path,RATE)
  else:subprocess.run([main.FFMPEG,'-nostdin','-v','error','-i',str(src),'-map','0:a:0','-vn','-ac','2','-ar',str(RATE),'-f','s16le',str(path)],check=True)
  if path.stat().st_size<4*RATE:raise ValueError('音轨太短')
  audio=np.memmap(path,dtype='<i2',mode='r').reshape(-1,2)
  try:
   report('2/4 分析音乐和人声')
   r,d=envelope(audio);candidates,wide=locate(r,d);songs=consolidate(candidates,r,d)[0];raw=list(songs)
   extra=[];details=[{'auto':'通用识别','mea':'神楽めあ · 左上歌单优先','sakuna':'結城さくな · 左右歌单检测'}[profile]]
   p=None
   try:
    if 'basic-audio' not in sys.argv[4:]:
     p=scores(audio)
     songs,extra=select(songs,p)
    else:details.append('基础音频模式，未加载 AST 和 Whisper，片段与开唱点待核。')
   except Exception as e:details.append('可选 AST 未加载，已保留伴奏分段。'+str(e))
   report('3/4 读取歌单并查询本地曲库',len(songs),'段')
   names=[];omit=[];notes=[]
   try:
    if songs and profile=='mea' and mode in (0,3):
     labels,omit,notes=assign(src,songs,2,len(audio)/RATE,r)
     if sum(n in ('待确认','') or '待确认' in n for n in labels)<=len(songs)*.15:names=labels
    if songs and not names and mode!=1:
     report('全画面搜索累积歌单…')
     labels,clues=adaptive.scan(src,main.FFMPEG,songs,len(audio)/RATE,bank,profile,report)
     if labels and p is not None and len(songs)<len(labels)<=len(songs)*1.55 and sum('待确认' not in n for n in labels)>=len(labels)*.6:
      refined=adaptive.recover(p,r,songs,len(labels))
      if len(refined)==len(labels) and sum(any(min(b,y)-max(a,x)>15 for x,y in refined) for a,b in songs)>=len(songs)*.85:
       songs=refined
       extra=[(u,v,k) for u,v,k in extra if not any(u<b and a<v for a,b in songs)]
       details.append('按画面行数复查音乐段落，时间为估计值。')
     if labels and len(labels)==len(songs):
      names,notes,omit=labels,clues,[]
     elif labels:details.append('其他画面候选：'+' / '.join(labels))
   except Exception as e:details.append('全画面识别未完成 '+str(e))
   try:
    if not names:names,omit,notes=assign(src,songs,mode,len(audio)/RATE,r)
    details+=notes
   except Exception as e:names,omit=['待确认']*len(songs),[];details.append('歌单未完成 '+str(e))
   rows=[entry(a,b,'待确认',kind) for a,b,kind in extra]
   rows.extend(entry(*songs[i],'待确认','疑似背景音乐') for i in omit)
   songs=[s for i,s in enumerate(songs) if i not in omit]
   if features:
    np.savez(features,r=r,d=d,p=p if p is not None else np.empty((0,5)),raw=raw,wide=wide,songs=songs)
   before=songs
   try:songs=boundaries_v3.refine(songs,r,d,p)
   except Exception as exc:details.append('边界复核未完成 '+type(exc).__name__)
   model=None
   if (songs or extra) and 'basic-audio' not in sys.argv[4:]:
    try:model=main.load_model()
    except Exception as e:details.append('开唱检测不可用 '+str(e))
   for i,(a,b) in enumerate(songs):
    report('4/4 复核开唱',i+1,'/',len(songs))
    voice=note=''
    if model:
     try:
      delta,note=main.estimate(model,audio[int(a*RATE):int(min(b,a+46)*RATE)].astype('f')/32768)
      if delta is not None:voice=main.clock(a+delta)
     except Exception:note='开唱待复核'
    name=names[i] if i<len(names) else '待确认'
    repeat=i+1<len(names) and names[i+1]==name and any('疑似重唱' in s for s in details)
    if a-before[i][0]>15:note+=f' 疑似重开，原起点 {main.clock(before[i][0])}。'
    if before[i][0]-a>6:note+=f' 补入弱前奏约 {round(before[i][0]-a)} 秒。'
    rows.append(entry(a,b,name,'试唱' if repeat else '歌单',note,voice))
   if model:
    pending=[row for row in rows if row['Original']=='待确认' and row['Kind'] not in ('音频候选','疑似背景音乐')]
    for i,row in enumerate(pending[:32]):
     report('本地识别报幕',i+1,'/',min(32,len(pending)))
     t=sum(int(v)*k for v,k in zip(row['Start'].split(':'),(3600,60,1)))
     try:hint=catalog.title_hint(model,audio,t,bank)
     except Exception as e:details.append('报幕识别未完成 '+str(e));break
     if hint:
      j,c,s,a=identify(hint)
      row.update(Original=j,Raw=hint,Translated=c,Singer=s,Anime=a,Use=False,Note='报幕候选，待复核。'+row['Note'])
   for row in rows:
    if row['Kind']=='歌单' and ('待确认' in row['Original'] or '报幕候选' in row['Note']):
     row.update(Kind='未对齐',Use=False)
   for row in rows:
    if row['Kind']=='未对齐' and not row['Note'].startswith('报幕候选'):
     row['Note']='音频检出演唱，曲名未确认。'+row['Note']
   if profile!='auto':
    try:adaptive.cheers(src,main.FFMPEG,rows,profile,report)
    except Exception as e:details.append('应援辅助未完成 '+str(e))
   return sorted(rows,key=lambda x:x['Start']),details
  finally:audio._mmap.close()
if __name__=='__main__':
 src=Path(sys.argv[1])
 profile=next((a for a in sys.argv[4:] if a in ('mea','sakuna')),'auto')
 if 'audio-worker' in sys.argv[4:]:
  rows,details=analyze(src,int(sys.argv[2]),profile,Path(sys.argv[3]).with_suffix('.npz'))
  Path(sys.argv[3]).write_text(json.dumps([rows,details],ensure_ascii=False),encoding='utf8')
  sys.exit(0)
 if 'lookup' in sys.argv[4:]:
  rows=json.loads(src.read_text(encoding='utf-8-sig'))
  details=['只读核对，不覆盖当前表格中的手工内容。']
 elif src.suffix.lower()=='.csv':
  rows=[]
  with src.open(encoding='utf-8-sig',newline='') as f:
   reader=csv.DictReader(f)
   if not {'开始时间','结束时间','日文歌名'}<=set(reader.fieldnames or []):raise ValueError('CSV 需要开始时间、结束时间、日文歌名')
   own_format={'人工已审','识别依据','纠错建议','资料链接'}<=set(reader.fieldnames)
   for d in reader:
    if own_format:
     # Undo our spreadsheet formula escape only in this application's own draft format.
     d={k:(v[1:] if isinstance(v,str) and re.match(r"^'\s*[=+@-]",v) else v) for k,v in d.items()}
    # A draft may contain deliberate corrections (including blank fields). Never
    # re-normalize its titles, fill credits, or trust an imported approval flag.
    row=dict(Use=False,Start=d['开始时间'] or '',End=d['结束时间'] or '',Original=d['日文歌名'] or '',
             Kind=d.get('类型') or '歌单',Note=d.get('备注') or '',Translated=d.get('中文歌名') or '',
             Singer=d.get('原唱') or '',Vocal=d.get('开唱约') or '',Anime=d.get('出处') or '',AnimeCN=d.get('中文出处') or '',
             Raw=d.get('原识别') or '',Vision=d.get('视觉识别') or '',Basis=d.get('识别依据') or '')
    rows.append(row)
  details=[]
 else:rows,details=None,[]
 from review import pipeline
 rows,details=pipeline(src,rows,details,sys.argv[4:],int(sys.argv[2]),profile,bank,report,main.FFMPEG,entry)
 for row in rows:
  row['Use']=False
  if row['Kind']=='歌单' and (not row['Original'] or row['Original']=='待确认'):
   row.update(Kind='未对齐',Use=False)
 Path(sys.argv[3]).write_text(json.dumps(dict(Rows=rows,Notes='\n'.join(details)),ensure_ascii=False),encoding='utf8')
