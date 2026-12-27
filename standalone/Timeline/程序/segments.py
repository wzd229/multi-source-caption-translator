"""10 Hz stereo envelope and music boundaries. All times in seconds."""
import numpy as np
from scipy import ndimage

RATE = 16000

def ranges(mask):
    edges = np.diff(mask.astype('i1'), prepend=0, append=0)
    return zip(np.flatnonzero(edges == 1), np.flatnonzero(edges == -1))

def envelope(audio):
    result = []
    for pos in range(0, len(audio), RATE*30):
        chunk = audio[pos:pos+RATE*30]
        if len(chunk) < 1600:
            break
        block = chunk[:len(chunk)//1600*1600].reshape(-1,1600,2).astype('f') / 32768
        mid = (block[:,:,0] + block[:,:,1])/2
        side = (block[:,:,0] - block[:,:,1])/2
        result.append([np.sqrt(np.mean(a*a, axis=1)) for a in (mid,side)])
    return np.concatenate(result, axis=1)

def locate(r,d):
    # Stereo karaoke tracks are considerably wider than the microphone or chat BGM.
    level = float(np.percentile(d,85))
    wide = level > .0018
    threshold = np.clip(level*.16, .0018, .0055)
    raw = (d>threshold) if wide else (r>.008)
    active = ndimage.uniform_filter1d(raw.astype(float), 13, mode='nearest') > .45
    active = ndimage.binary_closing(active, structure=np.ones(25), border_value=0)
    songs = []
    for a,b in ranges(active):
        if b-a < 390 or raw[a:b].mean()<.43:
            continue
        # Recover quiet pickups, including a count-in preceding the first loud beat.
        a = int(a)
        left = max(0,a-38)
        energy = np.maximum(r,d)
        near = np.flatnonzero(energy[left:a+6]>.002)
        if len(near):
            onset = left + int(near[0])
            if np.mean(energy[max(0,left-20):left]>.002)>.20 or (
                    a-onset>10 and d[onset:onset+4].max()<.0005
                    and energy[onset:onset+8].max()<.0025):
                # Talking over the backing track: use its first sustained stereo onset.
                hits = np.flatnonzero(d[max(0,a-7):a+8]>.002) if wide else []
                onset = max(0,a-7)+int(hits[0]) if len(hits) else a
            a = onset
        songs.append((round(a/10,1),round(int(b)/10,1)))
    return songs,wide

def consolidate(songs, r, d):
    """Bridge a short stereo dip only when the music continues underneath."""
    merged = []
    joins = []
    for a,b in songs:
        if merged:
            previous,end = merged[-1]
            gap = slice(round(end*10),round(a*10))
            if (0 < a-end <= 15 and b-previous < 490
                    and np.percentile(r[gap],20) > .013
                    and np.median(d[gap]) > .0018):
                merged[-1] = (previous,b)
                joins.append(a)
                continue
        merged.append((a,b))
    return merged,joins

def quiet_edges(songs, r):
    """Only flag unusually short and quiet intro/outro candidates."""
    if len(songs)<3:
        return []
    levels = [float(np.median(r[round(a*10):round(b*10)])) for a,b in songs]
    typical = np.median([v for v,(a,b) in zip(levels,songs) if b-a>=100] or levels)
    result = []
    for order in (range(len(songs)), reversed(range(len(songs)))):
        for i in order:
            a,b = songs[i]
            if b-a > 85 or levels[i] >= typical*.38:
                break
            result.append(i)
    return sorted(set(result),key=lambda i:levels[i])

