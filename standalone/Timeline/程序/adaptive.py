"""Find aligned text runs by local contrast, independent of absolute screen coordinates."""
from pathlib import Path
from PIL import Image,ImageOps
from scipy import ndimage as nd
import numpy as np,io,re,subprocess
import setlist
from difflib import SequenceMatcher

def frame(src,t,ff):
 if not ff:
  import media_io
  im=media_io.image(src,t)
  return None if im is None else np.asarray(im)
 data=subprocess.run([ff,'-v','error','-ss',str(max(0,t)),'-i',str(src),'-frames:v','1','-vf','scale=1920:1080','-f','image2pipe','-vcodec','png','-'],capture_output=True).stdout
 return np.asarray(Image.open(io.BytesIO(data)).convert('RGB')) if data else None

def masks(im):
 a=im.astype('i2')
 light=a.mean(2).astype('i2')
 avg=nd.uniform_filter(light,size=23)
 yield (light<avg-26)
 yield (light>avg+34)
 # chroma relative to the neighbourhood handles coloured type on grey panels
 c=(a.max(2)-a.min(2))
 yield (c-nd.uniform_filter(c,25)>23)

def groups(mask):
 # Connect glyphs at several scales and vote for a shared baseline progression.
 H,W=mask.shape
 for dx in (16,32):
  connected=nd.maximum_filter(mask,size=(4,dx))
  boxes=[]
  for y,x in nd.find_objects(nd.label(connected)[0]):
   h=y.stop-y.start;w=x.stop-x.start
   if 10<=h<=70 and w>h*1.3 and w<.65*W and .045<mask[y,x].mean()<.65:
    boxes.append((y.start,y.stop,x.start,x.stop))
  if len(boxes)<4:continue
  for align in (2,3):
   taken=set()
   for b in boxes:
    x=b[align]
    if any(abs(x-t)<10 for t in taken):continue
    taken.add(x)
    group=[k for k in boxes if abs(k[align]-x)<13]
    if len(group)<4:continue
    group.sort()
    h=np.median([e-s for s,e,_,_ in group])
    group=[k for k in group if h*.48<=k[1]-k[0]<=h*1.72]
    if len(group)<4:continue
    dy=np.diff([(k[0]+k[1])/2 for k in group])
    step=float(np.median(dy))
    if not 12<step<115:continue
    for part in np.split(np.arange(len(group)),np.flatnonzero(dy>step*1.75)+1):
     if len(part)<4:continue
     items=[group[i] for i in part];ys=np.array([(k[0]+k[1])/2 for k in items])
     regular=(abs(np.diff(ys)-step)<step*.25).mean()
     if regular<.6:continue
     yield len(items)*regular,items

def detect(im):
 if im is None:return []
 best=0;out=[]
 for mask in masks(im):
  for score,boxes in groups(mask):
   if score<=best:continue
   best=score;out=[]
   for a,b,c,d in boxes:
    # Keep words separated by an ideographic space in the same line.
    for _ in range(4):
     right=min(mask.shape[1],d+round((b-a)*1.6))
     xx=np.flatnonzero(mask[a:b,d:right].sum(0)>=3)
     if len(xx)<3:break
     d+=int(xx[-1])+1
    z=mask[a:b,c:d]
    xs=np.flatnonzero(z.any(0))
    out.append((a,b,c+xs[0],c+xs[-1]+1,z[:,xs[0]:xs[-1]+1]))
 return out

def read(rows,lang='jpn+eng'):
 if not rows:return []
 # One page of isolated normalized lines, with proportional letter widths.
 panels=[]
 for *_,m in rows:
  im=Image.fromarray((~m).astype('uint8')*255)
  panels.append(im.resize((round(im.width*64/im.height),64),Image.Resampling.LANCZOS))
 page=Image.new('L',(max(im.width for im in panels)+48,len(panels)*100),255)
 for i,im in enumerate(panels):page.paste(im,(20,i*100+18))
 buf=io.BytesIO();page.save(buf,'PNG')
 r=subprocess.run([str(setlist.TESS),'stdin','stdout','-l',lang,'--psm','6','tsv'],input=buf.getvalue(),capture_output=True)
 names=['']*len(rows)
 for line in r.stdout.decode('utf8','replace').splitlines()[1:]:
  fields=line.split('\t')
  if len(fields)!=12 or fields[0]!='5':continue
  i=min(len(names)-1,(int(fields[7])+int(fields[9])//2)//100)
  names[i]+=fields[-1]
 return names

def bestmatch(words,bank):
 hits={}
 for w in set(words):
  w=re.split(r'[(（]',w)[0].strip()
  q=setlist.norm(w)
  if not q:continue
  if q in bank and len(bank[q])==1:return bank[q][0][0]
  for k,v in bank.items():
   if len(v)!=1 or abs(len(k)-len(q))>max(4,len(q)*.48):continue
   if len(q)<3:continue
   score=SequenceMatcher(None,q,k).ratio()
   if len(q)>=5 and k.startswith(q):score=max(score,.86)
   hits[k]=max(hits.get(k,0),score)
 rank=sorted(hits,key=hits.get,reverse=True)
 if rank and hits[rank[0]]>=.71 and (len(rank)==1 or hits[rank[0]]-hits[rank[1]]>.12):
  return bank[rank[0]][0][0]
 return (words[0]+'（待确认）') if words and words[0] else '待确认'

def scan(src,ff,songs,duration,bank,profile,report):
 end=songs[-1][1]
 times=[end-12,end+40,end+155,min(end+370,duration*.9),end+520,duration*.92,songs[len(songs)//2][1]]
 samples=[]
 for t in times:
  if not 0<t<duration or any(abs(t-a)<16 for a,b in samples):continue
  k=detect(frame(src,t,ff))
  if k:samples.append((t,k))
 if not samples:return [],[]
 # Reward a column that persists and grows over time. An explicit profile only breaks ties.
 def rank(pair):
  t,k=pair;cx=np.median([(a[2]+a[3])/2 for a in k])
  prior=1 if (profile=='mea' and cx<600) or (profile=='sakuna' and (cx<600 or cx>1320)) else 0
  stable=sum(1 for tt,kk in samples if tt<t and len(kk)<=len(k) and abs(np.median([(a[2]+a[3])/2 for a in kk])-cx)<215)
  return len(k)+.2*stable+prior
 samples.sort(key=rank,reverse=True)
 for t,k in samples[:2]:
  if len(k)>max(40,len(songs)*2):continue
  a=read(k);b=read(k,'jpn')
  header=any(('リスト' in w or 'setlist' in setlist.norm(w) or '歌单' in w or 'セトリ' in w) for w in (a[0],b[0]))
  start=1 if header else 0
  if not header and len(k)==len(songs)+1 and setlist.norm(a[0]) not in bank:start=1
  names=[bestmatch([u,v],bank) for u,v in zip(a[start:],b[start:])]
  templates=Path(__file__).with_name('lightglyphs.npz')
  if templates.exists():
   with np.load(templates) as f:refs={key:f[key] for key in f.files}
   for i,line in enumerate(k[start:]):
    hit=setlist.match(line[4],refs)
    if hit:names[i]=hit
  count=sum('待确认' not in n for n in names)
  if count<max(2,len(names)*.33):continue
  side='左' if np.median([i[2] for i in k])<640 else '右' if np.median([i[3] for i in k])>1280 else '中'
  report('检测到'+side+'侧歌单',len(names),'行，曲库命中',count)
  return names,[f'全画面定位 · {side}侧 {len(names)} 行 · 曲库识别 {count} 首']
 return [],[]

def recover(p,r,normal,target):
 # Classify time windows separately from amplitude. Loud chat can connect a whole song to speech.
 music=nd.uniform_filter1d(((p[:,0]>.32)&(p[:,1]<.42)).astype(float),9)>.30
 def runs(x):
  edges=np.flatnonzero(np.diff(x.astype(int),prepend=0,append=0))
  return list(zip(edges[::2],edges[1::2]))
 peaks=[]
 for i,j in runs(music):
  if j-i<6:continue
  a,b=int(i)*5,int(j)*5
  strength=float(p[i:j,2:5].max())
  if peaks and a-peaks[-1][1]<=40 and b-peaks[-1][0]<450 and peaks[-1][1]-peaks[-1][0]<180:
   peaks[-1]=(peaks[-1][0],b,max(peaks[-1][2],strength))
  else:peaks.append((a,b,strength))
 def weight(item):
  a,b,s=item
  overlap=any(min(b,y)-max(a,x)>.55*(b-a) for x,y in normal)
  return min(1,(b-a)/165)*min(1,s/.085)+.32*overlap
 peaks=sorted(sorted([x for x in peaks if x[2]>.043],key=weight,reverse=True)[:target])
 if len(peaks)!=target:return normal
 active=nd.uniform_filter1d((r>.011).astype(float),45)>.65
 edges=[(float(a)/10,float(b)/10) for a,b in runs(active) if b-a>=180]
 result=[]
 for i,(a,b,s) in enumerate(peaks):
  nearby=[(x,y) for x,y in edges if min(b,y)-max(a,x)>min(15,(b-a)*.3)]
  l,h=a,b
  if nearby:
   if abs(nearby[0][0]-a)<=62:l=nearby[0][0]
   if abs(nearby[-1][1]-b)<80:h=nearby[-1][1]
   elif len(nearby)>1 and abs(nearby[-2][1]-b)<95 and nearby[-1][0]>b-60:h=nearby[-2][1]
  if result and l<result[-1][1]:l=max(a,result[-1][1])
  if h-l<12:return normal
  result.append((l,h))
 return result

def evidence(a,profile):
 from scipy.signal import fftconvolve
 with np.load(Path(__file__).with_name('cheers.npz')) as data:template=data[profile]
 if profile=='mea':a=a[int(a.shape[0]*.76):]
 gray=a.mean(2).astype('f')
 for width in ((31,36,41,48,56,63) if profile=='mea' else (38,42,46,51)):
  h=round(template.shape[0]*width/template.shape[1])
  ref=np.asarray(Image.fromarray(template).resize((width,h)),dtype='f')
  ref-=ref.mean()
  n=h*width
  std=np.sqrt(np.maximum(1,nd.uniform_filter(gray**2,(h,width))-nd.uniform_filter(gray,(h,width))**2))
  score=fftconvolve(gray,ref[::-1,::-1],mode='same')/(n*std*max(ref.std(),1))
  score[:h]=0;score[-h:]=0;score[:,:width]=0;score[:,-width:]=0
  peaks=(nd.maximum_filter(score,(h,width))==score)&(score>.62)
  if peaks.sum()>=2:return True
 return False

def cheers(src,ff,rows,profile,report):
 if not Path(__file__).with_name('cheers.npz').exists():return
 for i,row in enumerate(rows):
  if row['Kind'] not in ('歌单','未对齐'):continue
  report('抽查应援弹幕',i+1,'/',len(rows))
  t=sum(int(v)*k for v,k in zip(row['Start'].split(':'),(3600,60,1)))
  data=subprocess.run([ff,'-v','error','-ss',str(t+(8 if profile=='mea' else 28)),'-i',str(src),'-frames:v','1','-vf','scale=720:406','-f','image2pipe','-vcodec','png','-'],capture_output=True).stdout
  if data and evidence(np.asarray(Image.open(io.BytesIO(data)).convert('RGB')),profile):
   row['Note']=' · '.join(x for x in [row['Note'].strip(),('底部连续应援表情' if profile=='mea' else '滚动弹幕中有成组应援图案')] if x)


