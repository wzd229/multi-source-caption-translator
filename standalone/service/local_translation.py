"""Owned, lazy local translation runtime. No global process killing or remote downloads."""
import asyncio,json,os,subprocess,time,socket
from pathlib import Path
from aiohttp import ClientSession,ClientTimeout

def own_child(process):
    """Windows x64 Job Object: OS closes its last handle even on backend crash."""
    if os.name!='nt':return None
    import ctypes as ct
    k=ct.WinDLL('kernel32',use_last_error=True)
    k.CreateJobObjectW.restype=ct.c_void_p
    job=ct.c_void_p(k.CreateJobObjectW(None,None))
    if not job:raise ct.WinError(ct.get_last_error())
    # JOBOBJECT_EXTENDED_LIMIT_INFORMATION on Windows x64.
    info=ct.create_string_buffer(144)
    ct.c_uint32.from_buffer(info,16).value=0x2000  # KILL_ON_JOB_CLOSE
    if not k.SetInformationJobObject(job,9,info,ct.sizeof(info)) or not k.AssignProcessToJobObject(job,ct.c_void_p(int(process._handle))):
        err=ct.get_last_error()
        k.CloseHandle(job)
        raise ct.WinError(err)
    return lambda:k.CloseHandle(job)

def owns_port(pid,port):
    if os.name!='nt':return True
    import ctypes as ct
    table=ct.WinDLL('iphlpapi').GetExtendedTcpTable
    size=ct.c_ulong()
    table(None,ct.byref(size),False,socket.AF_INET,3,0)
    buf=ct.create_string_buffer(size.value+4096)
    size.value=len(buf)
    if table(buf,ct.byref(size),False,socket.AF_INET,3,0):return False
    import struct
    for i in range(struct.unpack_from('<I',buf)[0]):
        _,ip,raw,_,_,owner=struct.unpack_from('<6I',buf,4+24*i)
        if owner==pid and ip==0x0100007f and socket.ntohs(raw&65535)==port:return True
    return False

def caption_variant():
    # Only this desktop copy uses the per-installation selector. The shared
    # service profile and its credentials stay compatible with older versions.
    try:
        choice=json.loads((Path(__file__).resolve().parents[1]/'timeline-preferences.json').read_text(encoding='utf-8-sig')).get('Subtitle')
        if choice in ('s','xxs','off','hymt'):return choice
    except (OSError,ValueError,AttributeError):pass
    return 'hymt'

class LocalTranslationRuntime:
    def __init__(self,data):
        self.config_file=Path(data)/'local-model.json';self.process=None;self.log=None;self.lock=asyncio.Lock();self.blocked=False;self.release_job=None;self.port=None
    def config(self):
        if not self.config_file.exists():raise ValueError('尚未安装本地翻译运行环境')
        cfg=json.loads(self.config_file.read_text(encoding='utf-8'))
        for key in ['server','model','key_file']:
            if not Path(cfg[key]).is_file():raise ValueError('本地翻译缺少文件：'+key)
        return cfg
    def command(self,cfg):
        return [cfg['server'],'-m',cfg['model'],'--alias',cfg['alias'],'--host','127.0.0.1','--port',str(cfg['port']),'-ngl',str(cfg.get('layers',99)),'-c','8192','-np','4','-b','512','-ub','128','-fa','on','-ctk','q8_0','-ctv','q8_0','--api-key-file',cfg['key_file'],'--sleep-idle-seconds',str(cfg.get('sleep_seconds',120)),'--no-webui','--no-agent','--no-slots','--offline']+(['--jinja','--reasoning','off'] if cfg.get('large') else [])
    async def ensure(self,translation_config):
        async with self.lock:
            if self.blocked:raise ValueError('本地模型已关闭')
            try:return await self._ensure(translation_config)
            except (Exception,asyncio.CancelledError):
                await asyncio.to_thread(self.stop)
                raise
    async def _ensure(self,translation_config):
        choice=caption_variant()
        if choice=='off':raise ValueError('已关闭本地字幕翻译')
        if choice!=getattr(self,'variant',None):self.stop()
        self.variant=choice
        cfg=self.config();expected=f"http://127.0.0.1:{cfg['port']}/v1/chat/completions"
        if choice in ('s','xxs'):
            flavor='IQ3_S' if choice=='s' else 'IQ3_XXS'
            path=Path(cfg['model']).parent/f'Qwen3.8-27B-GSQ-RCO-{flavor}-mtp.gguf'
            if not path.is_file():raise ValueError('本机缺少 '+path.name)
            cfg.update(model=str(path),alias=path.stem,large=True)
        self.alias=cfg['alias']
        if translation_config.get('endpoint')!=expected:raise ValueError('本地翻译地址与安装配置不一致')
        key=Path(cfg['key_file']).read_text(encoding='utf-8').strip()
        if translation_config.get('api_key')!=key:raise ValueError('本地翻译连接密钥不匹配，请重新配置本地渠道')
        if self.process is None or self.process.poll() is not None:
            self.stop()
            with socket.socket() as probe:
                try:probe.bind(('127.0.0.1',int(cfg['port'])))
                except OSError:probe.bind(('127.0.0.1',0))
                self.port=probe.getsockname()[1]
                cfg['port']=self.port
            # Refuse an automatic load when the large Agent is serving tasks.
            for port in [1234,1236]:
                with socket.socket() as probe:
                    probe.settimeout(.2)
                    if probe.connect_ex(('127.0.0.1',port))==0:raise ValueError('大 Agent 正在运行，请先结束其任务并停止大模型，再使用本地字幕翻译')
            try:
                memory=await asyncio.to_thread(subprocess.check_output,['nvidia-smi','--query-gpu=memory.free','--format=csv,noheader,nounits'],timeout=5,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
                free=int(memory.decode().splitlines()[0].strip())
                if free<3000:raise ValueError('空闲显存不足 3GB，请先释放大模型或高显存任务')
                if cfg.get('large'):
                    import ctypes
                    buf=(ctypes.c_ulonglong*8)();buf[0]=64
                    available=buf[2]//1048576 if ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(buf)) else 0
                    cfg['layers']=max(0,min(46,(free-2300)//220))
                    if available<(14300 if choice=='s' else 12600)-145*cfg['layers']:
                        raise ValueError('内存不足，请选择轻量字幕翻译或释放资源')
            except (FileNotFoundError,subprocess.SubprocessError):
                if cfg.get('large'):raise ValueError('无法确认大模型可用显存')
            logs=Path(cfg['log_dir']);logs.mkdir(parents=True,exist_ok=True)
            if self.log:self.log.close()
            self.log=(logs/'llama-server.log').open('ab',buffering=0)
            self.process=subprocess.Popen(self.command(cfg),cwd=str(Path(cfg['server']).parent),stdout=self.log,stderr=subprocess.STDOUT,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
            self.release_job=own_child(self.process)
        deadline=time.monotonic()+60
        async with ClientSession(timeout=ClientTimeout(total=2),trust_env=False) as client:
            while time.monotonic()<deadline:
                if self.process.poll() is not None:raise ValueError('本地翻译模型启动失败，请查看翻译服务日志')
                try:
                    async with client.get(f"http://127.0.0.1:{self.port}/health") as response:
                        if response.status==200:
                            if not owns_port(self.process.pid,self.port):
                                raise ValueError('本地翻译监听进程不匹配')
                            return f'http://127.0.0.1:{self.port}/v1/chat/completions'
                except (OSError,asyncio.TimeoutError):pass
                await asyncio.sleep(.2)
        raise ValueError('本地翻译模型启动超时')
    def stop(self):
        if self.process is not None and self.process.poll() is None:
            self.process.terminate()
            try:self.process.wait(timeout=5)
            except subprocess.TimeoutExpired:self.process.kill();self.process.wait(timeout=5)
        if self.release_job:self.release_job();self.release_job=None
        self.process=None
        if self.log:self.log.close();self.log=None
