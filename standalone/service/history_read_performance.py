"""Read the newest complete history records without scanning the whole archive."""
import json

def read_tail(store,ident,count):
    if count<=0:raise ValueError('tail must be positive')
    path=store.path(ident);size=path.stat().st_size
    # Read backwards until enough whole JSONL records are available. A trailing
    # partial record is excluded and its bytes remain for the incremental reader.
    start=size;buffer=b'';rows=[];cursor=0
    with path.open('rb') as file:
        while True:
            amount=min(start,8192);start-=amount;file.seek(start);buffer=file.read(amount)+buffer
            final=buffer.rfind(b'\n')
            cursor=start+final+1 if final>=0 else 0
            complete=buffer[:final+1] if final>=0 else b''
            if start>0:
                first=complete.find(b'\n')
                complete=complete[first+1:] if first>=0 else b''
            rows=[]
            for line in complete.splitlines():
                try:row=json.loads(line.decode('utf-8-sig'))
                except (ValueError,UnicodeError):continue
                if isinstance(row,dict) and isinstance(row.get('text'),str):rows.append(row)
            if len(rows)>=count or start==0:break
    return {'rows':rows[-count:],'cursor':cursor,'size':size,'more':False}
