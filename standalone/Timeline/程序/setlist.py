"""Read the cumulative setlist from a few small crops. No video leaves the machine."""
import io
from pathlib import Path
import subprocess
import unicodedata
from difflib import SequenceMatcher
import numpy as np
from PIL import Image, ImageOps
from scipy import ndimage

ROOT=Path(__file__).resolve().parent
TESS=Path(r'C:\Program Files\Tesseract-OCR\tesseract.exe')

def lines(image):
    a=np.array(image.convert('RGB'))[102:846,80:411]
    mask=(a[:,:,0]>142)&(a[:,:,1]>153)&(a[:,:,2]>155)
    active=ndimage.binary_closing(mask.sum(1)>=4,np.ones(5))
    rows=[]
    for sl, in ndimage.find_objects(ndimage.label(active)[0]):
        if not 7<=sl.stop-sl.start<=36:
            continue
        row=mask[max(0,sl.start-1):sl.stop+1]
        xs=np.flatnonzero(row.sum(0)>1)
        if len(xs)<12 or xs[0]>34:
            continue
        rows.append(row[:,xs[0]:xs[-1]+1])
    return rows

def sample(src,t,ffmpeg):
    if not ffmpeg:
        import media_io
        im=media_io.image(src,t)
        return [] if im is None else lines(im.crop((0,0,440,900)))
    result=subprocess.run([ffmpeg,'-loglevel','error','-ss',str(max(0,t)),'-i',str(src),
        '-frames:v','1','-vf','scale=1920:1080,crop=440:900:0:0','-f','image2pipe','-vcodec','png','-'],
        capture_output=True)
    if result.stdout:
        return lines(Image.open(io.BytesIO(result.stdout)))
    return []

def normalized(mask):
    img=Image.fromarray(mask.astype('uint8')*255)
    return np.asarray(img.resize((256,28),Image.Resampling.BILINEAR),dtype='f')/255

def match(mask,templates):
    key=normalized(mask)
    scores=[]
    for name,ref in templates.items():
        ratio=(mask.shape[1]/mask.shape[0])/(ref.shape[1]/ref.shape[0])
        if not .75<ratio<1.33:continue
        z=normalized(ref)
        score=2*(z*key).sum()/((key*key).sum()+(z*z).sum()+.0001)
        scores.append((score,name))
    scores.sort(reverse=True)
    if scores and scores[0][0]>.81 and (len(scores)<2 or scores[0][0]-scores[1][0]>.055):
        return scores[0][1]
    return None

def norm(s):
    return ''.join(c for c in unicodedata.normalize('NFKC',s).casefold() if c.isalnum())

def recognize(mask,library):
    if not TESS.exists():
        return '待确认'
    im=Image.fromarray(255-mask.astype('uint8')*255)
    im=ImageOps.expand(im.resize((im.width*4,im.height*4),Image.Resampling.LANCZOS),24,255)
    buf=io.BytesIO()
    im.save(buf,'PNG')
    result=subprocess.run([str(TESS),'stdin','stdout','-l','jpn+eng','--psm','7'],
                          input=buf.getvalue(),capture_output=True)
    raw=' '.join(result.stdout.decode('utf8','replace').split())
    if any(ord(c)>255 for c in raw):
        raw=raw.replace(' ','')
    if not norm(raw):return '待确认'
    ranking=sorted(((SequenceMatcher(None,norm(raw),norm(n)).ratio(),n) for n in library),reverse=True)
    if ranking and ranking[0][0]>=.86 and (len(ranking)<2 or ranking[0][0]-ranking[1][0]>.075):
        return ranking[0][1]
    return raw+'（待确认）'

def read_names(rows):
    path=ROOT.parent/'歌名词库.txt'
    library={s.strip() for s in path.read_text(encoding='utf-8-sig').splitlines() if s.strip()} if path.is_file() else set()
    templates={}
    names=[]
    for row in rows:
        try:
            names.append(match(row,templates) or recognize(row,library))
        except (OSError, ValueError, subprocess.SubprocessError):
            names.append('待确认')
    return names

def align(src,songs,names,ffmpeg):
    """Use cumulative row counts as anchors. Keep ambiguous blocks unassigned."""
    n=len(songs)
    if len(names)==n:
        return names
    result=['待确认']*n
    if not names:
        return result
    pending=[(0,n,0,len(names))]
    budget=5
    while pending:
        left,right,lo,hi=pending.pop(0)
        if right-left==hi-lo:
            result[left:right]=names[lo:hi]
            continue
        if budget==0 or right-left<2 or lo==hi:
            continue
        mid=(left+right)//2
        # Between songs the previous entry may just have been added.
        t=min(songs[mid][0]-.5,songs[mid-1][1]+16)
        count=len(sample(src,t,ffmpeg))
        budget-=1
        if not lo<=count<=hi or (count==0 and mid>1):
            continue
        pending.extend([(left,mid,lo,count),(mid,right,count,hi)])
    return result

def titles(src,songs,ffmpeg,edges,duration):
    if not songs:
        return [],[],[]
    notes=[]
    a,b=songs[-1]
    rows=sample(src,b-min(12,(b-a)*.15),ffmpeg)
    target=len(songs)
    if len(rows)!=target:
        for t in (b+26,b+95,b+4,a+(b-a)*.72):
            if t>duration-1:
                continue
            extra=sample(src,t,ffmpeg)
            if len(extra)>len(rows):
                rows=extra
            if len(rows)==target or (rows and len(rows)==target-len(edges)):
                break
    names=read_names(rows)
    # A missing or unreadable overlay alone must never discard a performance.
    omit=set(edges[:max(0,target-len(names))]) if names else set()
    kept=[s for i,s in enumerate(songs) if i not in omit]
    aligned=align(src,kept,names,ffmpeg)
    if len(names)!=len(kept):
        notes.append(f'歌单 {len(names)} 行，音频 {len(kept)} 段，已按中途歌单局部对齐。请复核未匹配段。')
        notes.extend(f'歌单候选 {i}  {name}' for i,name in enumerate(names,1))
    return aligned,sorted(omit),notes

