"""Local multi-source ASR prototype. Added 2026-12-01; Apache-2.0.
Audio protocol: mono 16kHz signed little-endian PCM16 over WebSocket.
No model downloads and no external translation calls unless configured.
"""
import asyncio, json, os, time, uuid, io, wave, sys, logging
from concurrent.futures import ThreadPoolExecutor
from collections import deque
from pathlib import Path
from dataclasses import dataclass, field
from translation import Translator
from auto_terms import Discovery
from features import BrowserRegistry,export_rows
from history import HistoryStore
from history_read_performance import read_tail
from storage import HistoryStorage
import numpy as np
from aiohttp import web, ClientSession, WSMsgType

ROOT = Path(__file__).resolve().parent
DATA = Path(os.getenv('LCT_DATA_DIR',str(ROOT/'data')))
DATA.mkdir(parents=True,exist_ok=True)
TOKEN_FILE = DATA / 'token'
if not TOKEN_FILE.exists():
    TOKEN_FILE.write_text(uuid.uuid4().hex)
TOKEN = TOKEN_FILE.read_text().strip()
translator = Translator(DATA)
browsers = BrowserRegistry()
history_storage = HistoryStorage(DATA)
history_store = history_storage.store
last_browser_auth_error=0
browser_controls={}
runtime_metrics={'pid':os.getpid(),'loop_lag_ms':0,'loop_lag_max_ms':0}

def write_history_line(path,line):
    with path.open('a',encoding='utf-8') as file:file.write(line)

async def finish_disk_write(function,*args):
    # Cancelling a coroutine cannot stop an in-progress filesystem operation.
    # Keep its caller's lock until the worker finishes, then propagate cancellation.
    writer=asyncio.create_task(asyncio.to_thread(function,*args));cancelled=False
    while True:
        try:
            result=await asyncio.shield(writer);break
        except asyncio.CancelledError:
            cancelled=True
            if writer.done():
                result=writer.result();break
    if cancelled:raise asyncio.CancelledError()
    return result

@dataclass
class Task:
    id: str
    language: str = 'auto'
    name: str = ''
    client_key: str = ''
    source_kind: str = ''
    source_key: str = ''
    translations_queue: asyncio.Queue = field(default_factory=lambda: asyncio.Queue(12))
    pending_texts: set = field(default_factory=set)
    last_asr_ms: int = 0
    queue_wait_ms: int = 0
    stopped: bool = False
    targets: list = field(default_factory=lambda: ['zh'])
    auto_names: dict = field(default_factory=dict)
    auto_seen: dict = field(default_factory=dict)
    glossary: dict = field(default_factory=dict)
    queue: asyncio.Queue = field(default_factory=lambda: asyncio.Queue(4))
    context: deque = field(default_factory=lambda: deque(maxlen=6))
    history: list = field(default_factory=list)
    paused: bool = False
    generation: int = 0
    dropped: int = 0
    error: str = ''
    last: str = ''
    connected: bool = False
    received_bytes: int = 0
    monitor_volume: float = 1.0
    embedded: bool = False
    active: dict = field(default_factory=dict)
    elapsed: float = 0.0
    created: float = field(default_factory=time.monotonic)

class Engine:
    def __init__(self, model=None):
        self.discovery=Discovery()
        self.model = model
        self.speech=None
        self.enabled=True
        self.switch=asyncio.Lock()
        self.tasks = {}
        self.gpu = asyncio.Lock()
        self.workers = {}
        self.connections = {}
        self.translation_workers={}
        self.history_lock=asyncio.Lock()
        self.config_lock=asyncio.Lock()
        self.index_path=DATA/'source-index.json'
        self.source_index=json.loads(self.index_path.read_text(encoding='utf-8')) if self.index_path.exists() else {}
        self.executor = ThreadPoolExecutor(max_workers=1, thread_name_prefix="shared-asr")

    def create(self, config, persist=True):
        config=config.copy()
        source_key=str(config.get('source_key',''))[:100]
        if source_key:
            existing=next((t for t in self.tasks.values() if t.source_key==source_key),None)
            if existing:
                if not existing.connected:existing.stopped=False;existing.paused=False
                return existing
            if source_key in self.source_index:config={**self.source_index[source_key],**config,'id':self.source_index[source_key]['id']}
        client_key = str(config.get('client_key',''))[:100]
        if client_key:
            existing = next((t for t in self.tasks.values() if t.client_key == client_key),None)
            if existing:
                if existing.connected: raise ValueError('这个网页已连接')
                existing.stopped = False
                existing.paused = False
                return existing
        candidate=str(config.get('id',''));ident=candidate if len(candidate)==32 and all(c in '0123456789abcdef' for c in candidate) else uuid.uuid4().hex
        if ident in self.tasks:
            raise ValueError('任务已存在')
        if sum(bool(t.connected or t.queue.qsize() or t.pending_texts or t.active) for t in self.tasks.values()) >= 8:
            raise ValueError('最多同时运行八个音源，请先停止其他音源')
        t = Task(id=ident, language=config.get('language', 'auto'), targets=config.get('targets', ['zh']), glossary=config.get('glossary', {}))
        t.name = str(config.get("name", "音源 "+ident[:8]))[:200]
        t.client_key = client_key
        t.source_kind = str(config.get('source_kind',''))[:40]
        t.source_key=source_key
        t.monitor_volume = max(0,min(1,float(config.get('monitor_volume',1))))
        t.embedded=bool(config.get('embedded',False))
        self.tasks[ident] = t
        self.workers[ident] = asyncio.create_task(self.run(t))
        self.translation_workers[ident]=asyncio.create_task(self.translate_rows(t))
        if source_key:
            old=history_store.path(t.id)
            if old.exists():
                t.history=list(history_store.all(t.id))[-500:];t.context.extend(t.history[-6:])
                if t.history:t.last=t.history[-1]['text'];t.elapsed=float(t.history[-1].get('end',0));t.created=time.monotonic()-t.elapsed
        if persist:self.persist()
        return t

    def persist_payload(self):
        records=[{k:getattr(t,k) for k in ('id','name','language','targets','glossary','client_key','source_kind','source_key','monitor_volume','embedded')} for t in self.tasks.values()]
        for record in records:
            if record.get('source_key'):self.source_index[record['source_key']]=record
        return json.dumps(self.source_index,ensure_ascii=False),json.dumps(records,ensure_ascii=False)

    def write_persist_payload(self,payload):
        index,records=payload
        index_tmp=self.index_path.with_suffix('.tmp');index_tmp.write_text(index,encoding='utf-8');index_tmp.replace(self.index_path)
        path=DATA/'task-configs.json';tmp=path.with_suffix('.tmp');tmp.write_text(records,encoding='utf-8');tmp.replace(path)

    def persist(self):self.write_persist_payload(self.persist_payload())

    async def persist_async(self):
        async with self.config_lock:
            payload=self.persist_payload()
            await finish_disk_write(self.write_persist_payload,payload)

    def submit(self, t, pcm):
        if not self.enabled or t.paused: return
        if t.queue.full():
            t.queue.get_nowait()
            t.dropped += 1
        end=max(0,time.monotonic()-t.created);start=max(t.elapsed,end-len(pcm)/32000);t.elapsed=max(start+.1,end)
        t.queue.put_nowait((t.generation, time.monotonic(), pcm,start,t.elapsed))

    def transcribe(self, pcm, language):
        samples = np.frombuffer(pcm, dtype='<i2').astype(np.float32) / 32768
        segments, info = self.model.transcribe(samples, language=None if language == 'auto' else language,
            beam_size=1, vad_filter=True, condition_on_previous_text=False)
        return ''.join(s.text for s in segments).strip(), info.language

    async def run(self, t):
        while True:
            packet=await t.queue.get();generation,submitted,pcm=packet[:3]
            start,end=packet[3:] if len(packet)>3 else (t.elapsed,t.elapsed+len(pcm)/32000)
            try:
                async with self.gpu:
                    if generation!=t.generation or t.paused:continue
                    t.queue_wait_ms=round((time.monotonic()-submitted)*1000);asr_started=time.monotonic()
                    if self.speech:text,language=await self.speech.request(pcm,t.language)
                    else:text,language=await asyncio.get_running_loop().run_in_executor(self.executor,self.transcribe,pcm,t.language)
                if generation!=t.generation or t.paused:continue
                if not text or text==t.last or text in t.pending_texts:continue
                t.last_asr_ms=round((time.monotonic()-asr_started)*1000)
                row={'name':t.name,'asr_ms':t.last_asr_ms,'queue_wait_ms':t.queue_wait_ms,'audio_seconds':len(pcm)/32000,'task':t.id,'text':text,'translations':{},'language':language,'start':start,'end':end,'time':time.time(),'latency_ms':round((time.monotonic()-submitted)*1000),'translation_error':''}
                self.discovery.observe(t,text,language)
                t.active=row;t.pending_texts.add(text)
                # Translation has its own ordered queue; network latency no longer blocks ASR.
                if t.translations_queue.full():
                    row['translation_error']='翻译排队过长，此句保留原文'
                await t.translations_queue.put((row,generation,submitted))
            except Exception as exc:
                if generation==t.generation:t.error=str(exc)

    async def commit_row(self,t,row,generation):
        if generation!=t.generation or t.paused:return
        async with self.history_lock:
            if generation!=t.generation or t.paused:return
            path=history_store.path(t.id);line=json.dumps(row,ensure_ascii=False)+'\n'
            await finish_disk_write(write_history_line,path,line)
            if generation!=t.generation or t.paused:return
            t.history.append(row)
            if len(t.history)>500:del t.history[:-500]
            t.context.append(row);t.last=row['text'];t.error=row['translation_error']
            if t.active is row:t.active={}

    async def translate_rows(self,t):
        while True:
            row,generation,submitted=await t.translations_queue.get()
            try:
                if generation!=t.generation or t.paused:continue
                begun=time.monotonic()
                try:
                    for target in ([] if row['translation_error'] else t.targets):
                        if generation!=t.generation:break
                        def update(partial):
                            if generation==t.generation:row['translations'][target]=partial
                        row['translations'][target]=await translator.translate(row['text'],target,list(t.context),self.discovery.glossary(t,row,target),update,source=row['language'])
                except Exception as exc:row['translation_error']='翻译失败：'+str(exc)
                row['translation_ms']=round((time.monotonic()-begun)*1000);row['latency_ms']=round((time.monotonic()-submitted)*1000)
                await self.commit_row(t,row,generation)
            except Exception as exc:t.error='保存字幕失败：'+str(exc)
            finally:
                if generation==t.generation:t.pending_texts.discard(row['text'])

    async def close(self):
        workers=[*self.workers.values(),*self.translation_workers.values()]
        for worker in workers:worker.cancel()
        await asyncio.gather(*workers,return_exceptions=True)
        await asyncio.to_thread(self.executor.shutdown,True)
        if self.speech:await self.speech.stop()
        await self.discovery.reset(False,self.tasks.values())
        await translator.close()

engine = Engine()

@web.middleware
async def auth(request, handler):
    if request.headers.get('Authorization') != 'Bearer '+TOKEN and request.query.get('token') != TOKEN:
        global last_browser_auth_error
        if request.path.startswith('/browser/'):last_browser_auth_error=time.monotonic()
        raise web.HTTPUnauthorized()
    return await handler(request)

async def tasks(request):
    if request.method == 'POST':
        try:
            t = engine.create(await request.json(),persist=False)
            await engine.persist_async()
            return web.json_response({'id':t.id,'connected':t.connected,'reused':bool(t.history),'source_key':t.source_key})
        except ValueError as e: raise web.HTTPBadRequest(text=str(e))
    return web.json_response([{'id':t.id,'name':t.name,'client_key':t.client_key,'source_kind':t.source_kind,'source_key':t.source_key,'translation_queue':t.translations_queue.qsize(),'asr_ms':t.last_asr_ms,'queue_wait_ms':t.queue_wait_ms,'embedded':t.embedded,'monitor_volume':t.monitor_volume,'targets':t.targets,'glossary':t.glossary,'auto_names':t.auto_names,'active':t.active,'stopped':t.stopped,'language':t.language,'paused':t.paused,'connected':t.connected,
        'received_bytes':t.received_bytes,'queue':t.queue.qsize(),'dropped':t.dropped,'error':t.error,'history':t.history[-(1 if request.query.get('compact') else 20):]} for t in engine.tasks.values()])

async def control(request):
    t = engine.tasks.get(request.match_info['id'])
    if t is None: raise web.HTTPNotFound()
    config = await request.json();connection=None
    # Generation/context transitions share the append lock. A slow HDD write must
    # complete before pause/language changes take effect, as with the prior atomic write.
    async with engine.history_lock:
        t.paused = bool(config.get('paused', t.paused))
        if config.get('stop'):
            t.stopped = True;t.paused = True
            connection = engine.connections.get(t.id)
        language_changed='language' in config and config['language']!=t.language
        if language_changed:
            t.language=str(config['language']);t.context.clear()
        if 'targets' in config:t.targets=[str(x) for x in config['targets'][:4]]
        if 'glossary' in config:t.glossary={str(k):str(v) for k,v in config['glossary'].items()}
        if 'embedded' in config:t.embedded=bool(config['embedded'])
        if 'monitor_volume' in config:t.monitor_volume=max(0,min(1,float(config['monitor_volume'])))
        if any(k in config for k in ['paused','stop']) or language_changed:
            t.active={};t.generation += 1
            while not t.queue.empty(): t.queue.get_nowait()
            while not t.translations_queue.empty():t.translations_queue.get_nowait()
            t.pending_texts.clear()
    if connection is not None:await connection.close(code=4001,message=b'desktop stopped this source')
    await engine.persist_async()
    return web.json_response({'paused':t.paused})

async def audio(request):
    t = engine.tasks.get(request.match_info['id'])
    if t is None: raise web.HTTPNotFound()
    if t.stopped: raise web.HTTPGone(text='音源已停止')
    if t.connected: raise web.HTTPConflict(text='音源已连接')
    ws = web.WebSocketResponse(max_msg_size=320000, heartbeat=15)
    await ws.prepare(request)
    t.connected = True
    engine.connections[t.id] = ws
    buffer = bytearray();epoch=t.generation
    try:
        async for msg in ws:
            if msg.type == WSMsgType.BINARY:
                t.received_bytes += len(msg.data)
                if len(msg.data) % 2: await ws.close(code=1003); break
                if epoch!=t.generation:buffer.clear();epoch=t.generation
                if not engine.enabled or t.paused: buffer.clear(); continue
                buffer.extend(msg.data)
                while len(buffer) >= 192000 or (len(buffer)>=76800 and np.sqrt(np.mean((np.frombuffer(buffer[-11200:],dtype='<i2').astype(np.float32)/32768)**2))<.007):
                    engine.submit(t, bytes(buffer[:192000]))
                    del buffer[:192000]
    finally:
        if buffer and epoch==t.generation and not t.paused: engine.submit(t, bytes(buffer))
        t.connected = False
        engine.connections.pop(t.id,None)
    return ws

async def export(request):
    t = engine.tasks.get(request.match_info['id'])
    if t is None: raise web.HTTPNotFound()
    path = history_store.path(t.id)
    rows=[json.loads(line) for line in path.read_text(encoding='utf-8').splitlines()] if path.exists() else []
    format=request.query.get('format','txt')
    if format not in ('txt','srt','ass'):raise web.HTTPBadRequest()
    return web.Response(text=export_rows(rows,format),content_type='text/plain')


async def delete(request):
    ident = request.match_info['id']
    t = engine.tasks[ident]
    if t.source_key=='builtin:system-audio':raise web.HTTPConflict(text='全部音频是固定入口，可以停止或隐藏，不能删除')
    if t.connected: raise web.HTTPConflict(text='请先停止捕获音源')
    t.generation += 1
    translation_worker=engine.translation_workers.pop(ident);translation_worker.cancel();await asyncio.gather(translation_worker,return_exceptions=True)
    worker = engine.workers.pop(ident)
    worker.cancel()
    await asyncio.gather(worker, return_exceptions=True)
    del engine.tasks[ident]
    await engine.persist_async()
    return web.json_response({'deleted':ident})

async def import_file(request):
    if not engine.enabled:raise web.HTTPConflict(text='请先启动模型')
    from faster_whisper.audio import decode_audio
    t = engine.tasks.get(request.match_info['id'])
    if t is None: raise web.HTTPNotFound()
    if t.connected: raise web.HTTPConflict(text='音源已连接')
    t.connected = True
    generation = t.generation
    try:
        raw = await request.read()
        samples = await asyncio.to_thread(decode_audio, io.BytesIO(raw))
        if len(samples) > 16000*60*30: raise web.HTTPBadRequest(text='文件时长上限为30分钟')
        for offset in range(0,len(samples),16000*20):
            if generation != t.generation or t.paused: break
            pcm = (np.clip(samples[offset:offset+16000*20],-1,1)*32767).astype('<i2').tobytes()
            start=offset/16000;end=min(len(samples),offset+16000*20)/16000
            await t.queue.put((generation,time.monotonic(),pcm,start,end))
        return web.json_response({'queued':True})
    except (ValueError,RuntimeError) as exc:
        raise web.HTTPBadRequest(text=str(exc))
    finally: t.connected = False

async def history_sessions(request):
    names={t.id:t.name for t in engine.tasks.values()}
    store=history_store
    def read_sessions():
        index=DATA/'task-configs.json'
        if index.exists():
            try:names.update({t['id']:t.get('name','') for t in json.loads(index.read_text(encoding='utf-8'))})
            except (ValueError,KeyError):pass
        return store.sessions(names)
    return web.json_response(await asyncio.to_thread(read_sessions))

async def history_rows(request):
    try:
        ident=request.match_info['id']
        if 'tail' in request.query:result=await asyncio.to_thread(read_tail,history_store,ident,int(request.query['tail']))
        else:result=await asyncio.to_thread(history_store.read,ident,int(request.query.get('after','0')))
        return web.json_response(result)
    except FileNotFoundError:raise web.HTTPNotFound()
    except ValueError as e:raise web.HTTPBadRequest(text=str(e))

async def history_export(request):
    format=request.query.get('format','txt')
    if format not in ('txt','srt','ass'):raise web.HTTPBadRequest()
    try:
        def read_export():return export_rows(list(history_store.all(request.match_info['id'])),format)
        text=await asyncio.to_thread(read_export)
        return web.Response(text=text,content_type='text/plain')
    except FileNotFoundError:raise web.HTTPNotFound()
    except ValueError as e:raise web.HTTPBadRequest(text=str(e))

async def browser_status(request):
    seen=max((x['seen'] for x in browsers.clients.values()),default=0)
    age=time.monotonic()-seen if seen else None
    if age is not None and age<90:state='connected'
    elif last_browser_auth_error and time.monotonic()-last_browser_auth_error<60:state='unpaired'
    elif seen:state='stale'
    else:state='not_connected'
    return web.json_response({'state':state,'last_seen_seconds':round(age,1) if age is not None else None,'tab_count':len(browsers.list()),'version':'0.6.0'})

async def settings(request):
    if request.method=='POST':
        try:translator.save(await request.json())
        except ValueError as exc:raise web.HTTPBadRequest(text=str(exc))
    return web.json_response(translator.public(request.query.get('provider')))

async def translation_test(request):
    value=await request.json()
    try:
        text=await translator.translate(str(value.get('text','こんにちは。'))[:2000],value.get('target','zh'),[],{},source=value.get('source','ja'))
        return web.json_response({'translation':text})
    except Exception as exc:raise web.HTTPBadGateway(text=str(exc))

async def browser_sync(request):
    try:result=browsers.publish(await request.json())
    except ValueError as exc:raise web.HTTPBadRequest(text=str(exc))
    result['tasks']=[{'id':t.id,'client_key':t.client_key,'source_key':t.source_key,'connected':t.connected,'embedded':t.embedded,'monitor_volume':t.monitor_volume,'active':t.active,'latest':t.history[-1] if t.history else None} for t in engine.tasks.values()]
    return web.json_response(result)

async def notify_browsers():
    await asyncio.gather(*(ws.send_json({'type':'sync'}) for ws in list(browser_controls.values()) if not ws.closed),return_exceptions=True)

async def browser_control(request):
    client=request.query.get('client','')[:100]
    if not client:raise web.HTTPBadRequest()
    ws=web.WebSocketResponse(heartbeat=25,max_msg_size=4096)
    await ws.prepare(request)
    old=browser_controls.get(client);browser_controls[client]=ws
    async def pulse():
        while not ws.closed:
            await ws.send_json({'type':'sync'})
            await asyncio.sleep(20)
    ping=None
    try:
        if old is not None and old is not ws:await old.close()
        ping=asyncio.create_task(pulse())
        async for message in ws:
            if message.type==WSMsgType.TEXT and message.data=='sync':await ws.send_json({'type':'sync'})
    finally:
        if browser_controls.get(client) is ws:browser_controls.pop(client,None)
        if ping is not None:
            ping.cancel();await asyncio.gather(ping,return_exceptions=True)
    return ws

async def close_browser_controls(app):
    await asyncio.gather(*(ws.close() for ws in list(browser_controls.values())),return_exceptions=True)

async def browser_refresh(request):
    await notify_browsers();return web.json_response({'notified':len(browser_controls)})

async def browser_list(request):return web.json_response(browsers.list())
async def browser_command(request):
    value=await request.json()
    if value.get('action') not in ('start','stop','authorize'):raise web.HTTPBadRequest()
    try:browsers.command(value['key'],value['action'],value.get('options',{}))
    except ValueError as exc:raise web.HTTPBadRequest(text=str(exc))
    await notify_browsers()
    return web.json_response({'queued':True})

async def restore(app):
    path=DATA/'task-configs.json'
    if path.exists():
        saved=json.loads(path.read_text(encoding='utf-8'))
        for config in saved[:8]:
            old_id=config.get('id');t=engine.create(config,persist=False)
            old=history_store.path(str(old_id))
            if old.exists():
                t.history=list(deque(history_store.all(t.id),maxlen=500))
                t.context.clear()
                t.context.extend(t.history[-6:])
                if t.history:
                    t.last=t.history[-1]['text'];t.elapsed=float(t.history[-1].get('end',0));t.created=time.monotonic()-t.elapsed


async def history_storage_settings(request):
    global history_store
    if request.method=='POST':
        value=await request.json()
        try:
            async with engine.history_lock:
                result=await asyncio.to_thread(history_storage.change,str(value.get('directory','')))
                history_store=history_storage.store
            return web.json_response(result)
        except (ValueError,OSError) as exc:raise web.HTTPBadRequest(text=str(exc))
    return web.json_response(history_storage.public())

async def delete_history(request):
    ident=request.match_info['id']
    try:
        async with engine.history_lock:
            result=await asyncio.to_thread(history_storage.recycle,ident)
            t=engine.tasks.get(ident)
            if t:
                t.generation+=1;t.history.clear();t.context.clear();t.last='';t.active={};t.pending_texts.clear()
                while not t.queue.empty():t.queue.get_nowait()
                while not t.translations_queue.empty():t.translations_queue.get_nowait()
        return web.json_response(result)
    except FileNotFoundError:raise web.HTTPNotFound()
    except ValueError as exc:raise web.HTTPBadRequest(text=str(exc))


async def auto_settings(request):
    enabled=(await request.json()).get('enabled') is True
    await engine.discovery.reset(enabled,engine.tasks.values())
    return web.json_response({'enabled':enabled})

async def models(request):
    action=(await request.json()).get('action')
    if action not in ('stop','restart'):raise web.HTTPBadRequest()
    if engine.switch.locked():raise web.HTTPConflict(text='模型正在切换')
    async with engine.switch:
        local=translator.local_model
        engine.enabled=False
        local.blocked=True
        async with engine.history_lock:
            for t in engine.tasks.values():
                t.generation+=1
                t.pending_texts.clear()
                t.active={}
                t.error=''
                t.last=''
                for q in (t.queue,t.translations_queue):
                    while not q.empty():q.get_nowait()
        async with local.lock:
            await asyncio.to_thread(local.stop)
        if engine.speech:
            async with engine.gpu:
                await engine.speech.stop()
                if action=='restart':
                    engine.speech.retry=0
                    try:await engine.speech.request()
                    except RuntimeError as exc:raise web.HTTPServiceUnavailable(text=str(exc))
        if action=='restart':
            engine.enabled=True
            local.blocked=False
        logging.warning('Model control %s',action)
        return web.json_response({'enabled':engine.enabled})

async def diagnostics(request):
    return web.json_response({**runtime_metrics,'tasks':len(engine.tasks),'connected':sum(t.connected for t in engine.tasks.values()),'asr_queue':sum(t.queue.qsize() for t in engine.tasks.values()),'translation_queue':sum(t.translations_queue.qsize() for t in engine.tasks.values())})

async def start_diagnostics(app):
    async def monitor():
        while True:
            before=time.monotonic();await asyncio.sleep(.1)
            lag=max(0,round((time.monotonic()-before-.1)*1000))
            runtime_metrics['loop_lag_ms']=lag;runtime_metrics['loop_lag_max_ms']=max(runtime_metrics['loop_lag_max_ms'],lag)
    app['loop_monitor']=asyncio.create_task(monitor())

async def cleanup(app):
    monitor=app.get('loop_monitor')
    if monitor is not None:monitor.cancel();await asyncio.gather(monitor,return_exceptions=True)
    await engine.close()

def app():
    a = web.Application(middlewares=[auth], client_max_size=64*1024*1024)
    a.router.add_post('/auto-terms',auto_settings)
    a.router.add_post('/models',models)
    a.router.add_get('/diagnostics',diagnostics)
    a.router.add_get('/tasks', tasks)
    a.router.add_post('/tasks', tasks)
    a.router.add_post('/tasks/{id}/control', control)
    a.router.add_post('/tasks/{id}/file', import_file)
    a.router.add_get('/tasks/{id}/audio', audio)
    a.router.add_get('/tasks/{id}/export', export)
    a.router.add_delete('/tasks/{id}', delete)
    a.router.add_get('/history/sessions',history_sessions)
    a.router.add_get('/history/storage',history_storage_settings)
    a.router.add_post('/history/storage',history_storage_settings)
    a.router.add_delete('/history/{id}',delete_history)
    a.router.add_get('/history/{id}/rows',history_rows)
    a.router.add_get('/history/{id}/export',history_export)
    a.router.add_get('/browser/status',browser_status)
    a.router.add_get('/browser/control',browser_control)
    a.router.add_post('/browser/refresh',browser_refresh)
    a.router.add_get('/settings',settings)
    a.router.add_post('/settings',settings)
    a.router.add_post('/translation/test',translation_test)
    a.router.add_post('/browser/sync',browser_sync)
    a.router.add_get('/browser/tabs',browser_list)
    a.router.add_post('/browser/command',browser_command)
    a.on_startup.append(restore)
    a.on_startup.append(start_diagnostics)
    a.on_shutdown.append(close_browser_controls)
    a.on_cleanup.append(cleanup)
    return a

if __name__ == '__main__':
    logs=Path(os.getenv('LCT_LOG_DIR',str(DATA/'logs')));logs.mkdir(parents=True,exist_ok=True)
    sys.stdout = open(logs / 'service-error.log', 'a', encoding='utf-8', buffering=1)
    sys.stderr = sys.stdout
    logging.basicConfig(stream=sys.stdout, level=logging.WARNING,format='%(asctime)s %(levelname)s %(message)s')
    cuda_directory=os.getenv('LCT_CUDA_DLLS','')
    cuda_handle=os.add_dll_directory(cuda_directory) if os.name=='nt' and cuda_directory else None
    from speech_worker import Speech
    import argparse
    p = argparse.ArgumentParser()
    p.add_argument('--model', required=True, help='Existing local model directory')
    p.add_argument('--device', default='cuda', choices=['cuda','cpu'])
    args = p.parse_args()
    engine.speech=Speech(args.model,args.device)
    print('Local service: 127.0.0.1:'+os.getenv('LCT_PORT','18766')+'; pairing token in', TOKEN_FILE)
    web.run_app(app(), host='127.0.0.1', port=int(os.getenv('LCT_PORT','18766')))
