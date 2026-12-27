"""Timeline utilities for the desktop release."""
import os, shutil
from vocals import load_model, estimate
FFMPEG=os.environ.get("WZD_FFMPEG") or shutil.which("ffmpeg")
def clock(seconds):
    if seconds is None:return "待确认"
    t=max(0,int(seconds))
    return f"{t//3600:02}:{t//60%60:02}:{t%60:02}"
