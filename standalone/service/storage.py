"""Selectable history storage; migrations copy and verify, deletion uses a recycle folder."""
import json,shutil,hashlib,uuid,datetime
from pathlib import Path
from history import HistoryStore

class HistoryStorage:
    def __init__(self,base):
        self.base=Path(base);self.config=self.base/'history-storage.json'
        path=json.loads(self.config.read_text(encoding='utf-8')).get('directory') if self.config.exists() else None
        self.store=HistoryStore(Path(path) if path else self.base);self.store.data.mkdir(parents=True,exist_ok=True)
    def public(self):return {'directory':str(self.store.data.resolve()),'recycle':str((self.store.data/'.recycle').resolve())}
    def change(self,directory):
        target=Path(directory).expanduser()
        if not target.is_absolute():raise ValueError('请选择完整的文件夹路径')
        target=target.resolve();old=self.store.data.resolve()
        if target==old:return self.public()
        target.mkdir(parents=True,exist_ok=True)
        files=list(old.glob('*.jsonl'))
        def digest(p):return hashlib.sha256(p.read_bytes()).digest()
        # Check every conflict before copying. No existing differing file is overwritten.
        for source in files:
            dest=target/source.name
            if dest.exists() and digest(source)!=digest(dest):raise ValueError('目标文件夹已有不同内容的同名记录，请选择空文件夹')
        for source in files:
            dest=target/source.name
            if not dest.exists():
                temp=target/(source.name+'.'+uuid.uuid4().hex+'.tmp');shutil.copy2(source,temp)
                if digest(source)!=digest(temp):temp.unlink();raise ValueError('复制校验失败，存储位置未更改')
                temp.replace(dest)
        temp=self.config.with_suffix('.tmp');temp.write_text(json.dumps({'directory':str(target)},ensure_ascii=False),encoding='utf-8');temp.replace(self.config)
        self.store=HistoryStore(target)
        return {**self.public(),'copied':len(files),'previous_directory':str(old),'previous_files_retained':True}
    def recycle(self,ident):
        source=self.store.path(ident)
        if not source.exists():raise FileNotFoundError(ident)
        folder=self.store.data/'.recycle';folder.mkdir(exist_ok=True)
        name=datetime.datetime.now().strftime('%Y%m%d-%H%M%S')+'-'+ident+'-'+uuid.uuid4().hex[:8]+'.jsonl'
        target=folder/name;source.replace(target);self.store.cache.pop(ident,None)
        return {'recycled':True,'path':str(target)}
