"""Authenticated browser registry and subtitle export helpers."""
import json,time,re
from pathlib import Path

class BrowserRegistry:
    def __init__(self):self.clients={};self.pending={}
    def publish(self,payload):
        client=str(payload.get('client',''))[:100]
        if not client:raise ValueError('缺少浏览器标识')
        tabs=[]
        for tab in payload.get('tabs',[])[:200]:
            tabs.append({k:tab.get(k) for k in ('key','tabId','sourceKey','title','host','audible','active','capturing','taskId','note')})
        self.clients[client]={'seen':time.monotonic(),'tabs':tabs}
        commands=self.pending.pop(client,[])
        return {'commands':commands}
    def list(self):return [tab for c in self.clients.values() if time.monotonic()-c['seen']<90 for tab in c['tabs']]
    def command(self,key,action,options):
        for client,value in self.clients.items():
            if any(t['key']==key for t in value['tabs']):
                queue=self.pending.setdefault(client,[])
                if len(queue)>=30:raise ValueError('浏览器命令正在排队，请稍候')
                queue.append({'key':key,'action':action,'options':options});return
        raise ValueError('浏览器未连接或网页已关闭')

def stamp(seconds,ass=False):
    value=max(0,int(round(seconds*(100 if ass else 1000))))
    unit=100 if ass else 1000
    h,value=divmod(value,3600*unit);m,value=divmod(value,60*unit);s,f=divmod(value,unit)
    return f'{h}:{m:02}:{s:02}.{f:02}' if ass else f'{h:02}:{m:02}:{s:02},{f:03}'

def export_rows(rows,format):
    result=[]
    if format=='ass':result=['[Script Info]','ScriptType: v4.00+','PlayResX: 1920','PlayResY: 1080','[V4+ Styles]','Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding','Style: Default,Microsoft YaHei,42,&H00FFFFFF,&H00FFFFFF,&H00000000,&H80000000,0,0,0,0,100,100,0,0,1,2,0,2,24,24,40,1','[Events]','Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text']
    for i,row in enumerate(rows,1):
        text=row['text']+'\n'+'\n'.join(v for v in row.get('translations',{}).values() if v)
        start=float(row.get('start',0));end=max(start+.1,float(row.get('end',start+4)))
        if format=='srt':result.extend([str(i),stamp(start)+' --> '+stamp(end),text.strip(),''])
        elif format=='ass':
            safe=text.replace('\\','／').replace('{','（').replace('}','）').replace('\r','').replace('\n',r'\N')
            result.append(f'Dialogue: 0,{stamp(start,True)},{stamp(end,True)},Default,,0,0,0,,{safe}')
        else:result.append(text.strip()+'\n')
    return '\n'.join(result)
