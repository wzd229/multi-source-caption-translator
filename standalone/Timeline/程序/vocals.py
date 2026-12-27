"""Offline Whisper and stereo centre-channel analysis."""
import os
import sys
from pathlib import Path
import re
import numpy as np
from segments import RATE

ROOT = Path(__file__).resolve().parent
CACHE = Path.home()/'.cache/huggingface/hub'
DLLS = []
os.environ.update(HF_HUB_OFFLINE='1', TRANSFORMERS_OFFLINE='1', HF_HUB_DISABLE_TELEMETRY='1')

def load_model(device='auto'):
    sys.path.insert(0,str(ROOT/'lib'))
    if os.name=='nt' and not DLLS:
        for p in [Path(sys.prefix)/'Lib/site-packages/torch/lib',
                  Path(os.environ.get('CUDA_PATH',r'C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v12.8'))/'bin',
                  *Path(r'C:\Program Files\NVIDIA\CUDNN').glob('*/bin/*')]:
            if p.is_dir():
                DLLS.append(os.add_dll_directory(str(p)))
    import ctranslate2
    from faster_whisper import WhisperModel
    path = os.environ.get('WZD_WHISPER_MODEL') or next((CACHE/'models--Systran--faster-whisper-large-v3/snapshots').glob('*/model.bin')).parent
    device=os.environ.get('WZD_WHISPER_DEVICE',device)
    if device=='auto':
        device='cuda' if ctranslate2.get_cuda_device_count() else 'cpu'
    return WhisperModel(str(path),device=device,compute_type='float16' if device=='cuda' else 'int8',
                        cpu_threads=6,local_files_only=True)

def centre(a):
    win=np.hanning(1536)
    frames=np.lib.stride_tricks.sliding_window_view(a,1536,axis=0)[::384]
    left,right=np.fft.rfft(frames*win,axis=2).transpose(1,0,2)
    mid=(left+right)/2
    power=abs(mid)**2
    mask=(power/(power+9*abs((left-right)/2)**2+1e-9))**2
    mask[:,:20]=0
    isolated=np.zeros(len(a),dtype='f')
    for j,y in enumerate(np.fft.irfft(mid*mask)*win):
        isolated[j*384:j*384+1536]+=y
    return isolated

def harmonic_onsets(signal):
    # Require several strong harmonics over consecutive frames to suppress percussion.
    frames=np.lib.stride_tricks.sliding_window_view(signal,1200)[::400]
    spectrum=abs(np.fft.rfft(frames*np.hanning(1200),4096))[:,:1200]
    bins=np.arange(47,180)[:,None]*np.arange(1,7)
    peaks=np.maximum.reduce([spectrum[:,bins+j] for j in (-2,0,2)])
    score=np.sort(peaks,axis=2)[:,:,1:5].mean(axis=2).max(axis=1)
    threshold=max(2.0,np.percentile(score,92)*.42)
    mask=np.convolve((score>threshold).astype(int),np.ones(12),mode='same')>=8
    return np.flatnonzero(mask)/40

def words(model,signal):
    parts,_=model.transcribe(signal,language='ja',beam_size=3,temperature=0,word_timestamps=True,
                             condition_on_previous_text=False,no_repeat_ngram_size=8)
    return [(float(p.start),p.text.strip()[:45]) for p in parts
            if p.avg_logprob> -1.25 and len(p.text.strip())>=2 and
            not re.search('ご視聴|登録よろしく|作詞|作曲|編曲|初音ミク|エンディング|字幕|^音楽$|提供で|Hodori|Instagram|Twitter|ホドリ|사운드|サウンドゥ',p.text,re.I)]

def estimate(model,a):
    mid=a.mean(axis=1)
    voice=centre(a)
    peaks=harmonic_onsets(voice)
    if len(peaks)>1 and peaks[0]<.5 and np.count_nonzero(peaks<3)<20:
        peaks=peaks[peaks>=.5]
    first=float(peaks[0]) if len(peaks) else None
    lines=words(model,mid)
    if not lines or (first is not None and lines[0][0]-first>4):
        extra=words(model,(.5*mid+1.25*voice)[:29*RATE])
        if extra and (not lines or extra[0][0]<lines[0][0]):
            lines=extra
    if not lines:
        return first,'人声估计，待确认' if first is not None else '待确认'
    start,phrase=lines[0]
    note=''
    if first is not None and first+4<start:
        note=f'前面可能有喊唱或乐器声，首句识别约 +{start:.0f} 秒，待确认'
        start=first
    elif first is not None and abs(first-start)<1.5:
        start=min(first,start)
    if re.search('せーの|はい[!！]?$|サン.?ハイ|さあ.?はい',phrase,re.I):
        note=f'起拍约 +{start:.0f} 秒'
        if len(lines)>1:
            start=lines[1][0]
        else:
            note+='，开唱待确认'
    elif start<2 and (len(phrase)>21 or re.search('なんだろう|あのー|えっと',phrase)):
        note='可能含开场台词，待确认'
        for offset,line in lines[1:]:
            if offset>4 and re.search('[a-zA-Z]{2,}',line):
                start=offset
                break
    return start,note

