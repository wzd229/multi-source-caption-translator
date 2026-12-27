"""Decode locally with the bundled PyAV when no command-line FFmpeg is installed."""
from fractions import Fraction

def audio(src, dest, rate):
    import av
    with av.open(str(src)) as media, open(dest,"wb") as out:
        converter=av.AudioResampler(format="s16", layout="stereo", rate=rate)
        for pcm in media.decode(audio=0):
            for frame in converter.resample(pcm):
                out.write(frame.to_ndarray().tobytes())
        for frame in converter.resample(None):
            out.write(frame.to_ndarray().tobytes())

def image(src,t):
    import av
    try:
        with av.open(str(src)) as media:
            if not media.streams.video:return None
            stream=media.streams.video[0]
            offset=(stream.start_time or 0)+int(Fraction(max(t,0))/stream.time_base)
            media.seek(offset,stream=stream,backward=True)
            for frame in media.decode(stream):
                if frame.pts is None or frame.pts>=offset:
                    return frame.reformat(width=1920,height=1080,format="rgb24").to_image()
    except (OSError,ValueError):
        return None
    return None
