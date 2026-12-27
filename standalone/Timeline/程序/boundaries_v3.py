"""Refine coarse chapter edges using the existing mono envelope and AST scores.

The timebase is 100 ms per RMS sample, 5 s per overlapping 10 s AST window.
This module neither decodes media nor loads a model.
"""
import numpy as np


def _windows(p, lo, hi):
    # A score belongs to the centre of the analysis window.
    return p[max(0, int(np.ceil(lo / 5)) - 1):max(0, int(np.ceil(hi / 5)) - 1)]


def _restart(level, ast, a, b):
    """Locate an early interrupted performance followed by a new downbeat."""
    if b - a < 120:
        return None
    base = int(a)
    floor = np.percentile(level[base*10:(base+95)*10].reshape(95, 10), 20, axis=1)
    intro = _windows(ast, a, a+20)
    if len(intro) < 3 or np.median(intro[:, 1]) > .28 or np.median(intro[:, 0]) < .33:
        return None
    # Speech at an interruption, loss of the backing bed, and a new stretch
    # of music are all required. A change of dynamics alone is insufficient.
    candidates = []
    for offset in range(19, 65):
        t = base + offset
        before = np.median(floor[offset-6:offset])
        after = np.median(floor[offset:offset+6])
        if before - after < 5 or after > -9:
            continue
        during = _windows(ast, t-11, t+14)
        if np.sum((during[:, 1] > .45) & (during[:, 2:5].max(1) < .045)) < 2:
            continue
        if np.median(floor[offset+12:offset+24]) < after+4:
            continue
        candidates.append((before-after, offset))
    if not candidates:
        return None
    _, drop = max(candidates)
    t = base + drop
    quiet = np.flatnonzero(floor[drop:drop+20] < -23)
    if quiet.size:
        # Wait for the last real dropout and distinguish a brief spoken word
        # from the sustained backing that follows it.
        end = drop + int(quiet[-1])
        if np.percentile(floor[end+1:end+11], 20) < -13:
            return None
        music = _windows(ast, base+end+5, base+end+25)
        if not len(music) or np.median(music[:, 1]) > .27 or np.median(music[:, 0]) < .43:
            return None
        j = (base+end)*10
        silent = np.flatnonzero(level[j:j+15] < -23)
        if silent.size:
            return (j + int(silent[-1]) + 1) / 10
    else:
        # A key change can reset the intro without any digital silence.
        # Require a quiet intro with a similar bed repeated after the break.
        intro_floor = np.median(floor[1:10])
        replay_floor = np.median(floor[drop+1:drop+9])
        if not (-17 < intro_floor < -8 and abs(intro_floor - replay_floor) < 2.8):
            return None
        if np.median(floor[drop-12:drop-5]) - intro_floor < 4:
            return None
        if len(_windows(ast, t+22, t+45)) and np.median(_windows(ast, t+22, t+45)[:, 1]) < .27:
            # Snap to the sustained change in accompaniment level.
            indices = np.arange(10*(t-3), 10*(t+3))
            changes = [np.median(level[j-20:j])-np.median(level[j:j+20]) for j in indices]
            return float(indices[np.argmax(changes)]/10)
    return None


def _pickup(level, ast, a, lower):
    # Look behind a loud entrance for a quieter piano/string intro. Use
    # relative level and local silence, avoiding a fixed recording gain.
    for sec in range(max(int(lower)+1, int(a)-34, 3), int(a)-2):
        j = sec*10
        prior = level[j-24:j]
        if np.percentile(prior, 75) > -28:
            continue
        attack = np.flatnonzero(level[j:j+12] > -25)
        if not len(attack):
            continue
        j += int(attack[0])
        first = level[j:j+35]
        if np.percentile(first, 15) < -28 or np.median(first) < np.median(prior)+9:
            continue
        if np.percentile(first, 85) - np.percentile(first, 15) > 15:
            continue
        music = _windows(ast, j/10, a+4)
        if not len(music) or np.percentile(music[:, 0], 20) < .32:
            continue
        if a - j/10 > 9 and np.percentile(music[:, 1], 75) > .22:
            continue
        return j/10
    return a


def _tail(level, ast, b):
    # Look for a sharp cut to room noise. For a gradual fade-out trust the
    # transition to speech only if music remains audible after the estimate.
    j = int(b*10)
    if np.median(level[j-60:j]) < -14:
        seg = _windows(ast, b-10, b+5)
        after = _windows(ast, b+5, b+15)
        if len(seg) >= 2 and len(after) >= 2 and np.median(seg[:, 0]) > .4 and np.max(seg[:,1]) < .32:
            if np.max(after[:,1]) > .48 and np.median(level[j:j+40]) > -25:
                return min(b+6, (int(b//5)+1)*5+3)
    idx = np.arange(j-35, j+31)
    spans = np.lib.stride_tricks.sliding_window_view(level[j-55:j+51], 20)
    drops = np.median(spans[:len(idx)], 1) - np.median(spans[20:20+len(idx)], 1)
    k = int(idx[np.argmax(drops)])
    if drops.max() > 16 and np.median(level[k:k+20]) < -22:
        return (k+1)/10
    return b


def refine(songs, r, d, p):
    """Return one ordered (start, end) per input. Leave stereo/short cuts alone."""
    out = list(songs)
    if not out or p is None:
        return out
    r, d, p = map(np.asarray, (r, d, p))
    if (r.ndim != 1 or d.ndim != 1 or p.ndim != 2 or p.shape[1]<5 or not len(p)
            or not len(d) or len(r)<900 or np.percentile(d, 85) > .0018):
        return out
    log = 20*np.log10(np.maximum(r.astype(float), 1e-8))
    for i, (a, b) in enumerate(out):
        if not (0 <= a < b <= len(log)/10 and b-a >= 75 and b<=(len(p)+2)*5):
            continue
        left = out[i-1][1] if i else 0
        right = out[i+1][0] if i+1<len(out) else len(log)/10
        if left>a or right<b:
            continue
        body = log[int(a*10):int(b*10)]
        if not np.isfinite(body).all() or np.median(body) < -100:
            continue
        level = log-np.median(body)
        onset = _restart(level, p, a, b)
        if onset is None:
            onset = _pickup(level, p, a, left)
        end = _tail(level, p, b) if right-b>6 else b
        if left <= onset < end <= right and end-onset >= 55:
            out[i] = (float(onset), float(end))
    return out

