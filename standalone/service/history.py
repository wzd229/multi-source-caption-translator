"""Disk-backed history, independent of currently active tasks. Never deletes recordings."""
import json,re,datetime
from pathlib import Path

class HistoryStore:
    def __init__(self,data):self.data=Path(data);self.cache={}
    def path(self,ident):
        if not re.fullmatch(r'[0-9a-f]{32}',ident):raise ValueError('无效的历史编号')
        return self.data/(ident+'.jsonl')
    def read(self,ident,after=0,limit=1000):
        path=self.path(ident)
        if not path.exists():raise FileNotFoundError(ident)
        size=path.stat().st_size
        if after<0 or after>size:after=0
        rows=[];cursor=after
        with path.open('rb') as file:
            file.seek(after)
            while len(rows)<limit:
                start=file.tell();line=file.readline()
                if not line:break
                if not line.endswith(b'\n'):break # Writer has not finished this record yet.
                try:row=json.loads(line.decode('utf-8-sig'))
                except (ValueError,UnicodeError):cursor=file.tell();continue
                if isinstance(row,dict) and isinstance(row.get('text'),str):rows.append(row)
                cursor=file.tell()
        return {'rows':rows,'cursor':cursor,'size':size,'more':cursor<size and cursor>after}
    def all(self,ident):
        cursor=0
        while True:
            page=self.read(ident,cursor)
            yield from page['rows']
            if not page['more'] or page['cursor']==cursor:break
            cursor=page['cursor']
    def sessions(self,names):
        result=[]
        for path in self.data.glob('*.jsonl'):
            if not re.fullmatch(r'[0-9a-f]{32}',path.stem):continue
            stat=path.stat();fingerprint=(stat.st_mtime_ns,stat.st_size)
            entry=self.cache.get(path.stem)
            if entry is None or entry[0]!=fingerprint:
                count=0;first=None;last=None;cursor=0
                if entry is not None and len(entry)>2 and entry[2]<=stat.st_size:
                    count=entry[1]['count'];first=entry[3];last=entry[4];cursor=entry[2]
                while True:
                    page=self.read(path.stem,cursor)
                    for row in page['rows']:
                        if first is None:first=row
                        last=row;count+=1
                    next_cursor=page['cursor']
                    more=page['more'] and next_cursor!=cursor;cursor=next_cursor
                    if not more:break
                if not count:continue
                value={'id':path.stem,'name':names.get(path.stem) or first.get('name') or '旧会话 '+path.stem[:8],'count':count,'started':first.get('time',stat.st_mtime),'updated':last.get('time',stat.st_mtime),'revision':str(stat.st_mtime_ns)+':'+str(stat.st_size)}
                self.cache[path.stem]=(fingerprint,value,cursor,first,last)
            else:value=entry[1].copy()
            if path.stem in names:value['name']=names[path.stem]
            result.append(value)
        present={x['id'] for x in result}
        self.cache={k:v for k,v in self.cache.items() if k in present}
        return sorted(result,key=lambda x:x['updated'],reverse=True)
