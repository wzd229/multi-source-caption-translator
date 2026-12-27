"""Private, job-scoped local ninfer runner. Never connect via a proxy or to an existing listener."""
import base64,contextlib,http.client,io,json,os,secrets,socket,subprocess,time
from pathlib import Path

ROOT=Path(os.environ.get('WZD_ENGINE_DIR',Path(__file__).resolve().parents[2]/'models'))
APP=ROOT
EXE=ROOT/'ninfer-serve.exe'
MODEL=ROOT/'qwen3.8-27b-iq3-s-vision.ninfer'
TEMPLATE=ROOT/'chat_template_qwen3.8-enhanced.jinja'
LLAMA=ROOT/'llama-server.exe'
GGUF=ROOT/'Qwen3.8-27B-GSQ-RCO-IQ3_S-mtp.gguf'
SMALL=ROOT/'Qwen3.8-27B-GSQ-RCO-IQ3_XXS-mtp.gguf'
HYMT=ROOT/'Hy-MT3-1.8B-Q4_K_M.gguf'
PROJECTOR=ROOT/'mmproj-Qwen3.8-27B-BF16.gguf'
FLAGS=getattr(subprocess,'CREATE_NO_WINDOW',0)

def free_ram():
 import ctypes
 buf=(ctypes.c_ulonglong*8)()
 buf[0]=64
 return buf[2]//1048576 if ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(buf)) else 0

def gpu():
 try:
  return tuple(map(int,subprocess.check_output(['nvidia-smi','--query-gpu=memory.total,memory.free','--format=csv,noheader,nounits','-i','0'],timeout=5,creationflags=FLAGS,stderr=subprocess.DEVNULL).decode().strip().split(',')))
 except Exception:return 0,0

class LocalQwen:
 def __init__(self,report,debug=None,mixed=False,variant='auto',text_only=False):
  if variant not in ('auto','ninfer','s','xxs','hymt'):raise ValueError('未知本地模型')
  self.variant=variant
  self.text_only=text_only or variant=='hymt'
  self.label='Hy-MT3 1.8B' if variant=='hymt' else 'Qwen 27B'
  self.report=report
  self.debug=debug
  self.id='timeline-'+variant+'-'+secrets.token_hex(8)
  self.token=secrets.token_hex(24)
  self.proc=None
  self.calls=0
  self.started=0
  self.peak=0
  self.mixed=mixed
 def request(self,path,data=None,timeout=4):
  if self.proc is None or self.proc.poll() is not None:raise RuntimeError('视觉服务已退出')
  c=http.client.HTTPConnection('127.0.0.1',self.port,timeout=timeout)
  try:
   c.request('POST' if data else 'GET',path,json.dumps(data,ensure_ascii=False).encode('utf8') if data else None,{'Content-Type':'application/json','Authorization':'Bearer '+self.token})
   r=c.getresponse();raw=r.read(2_000_000)
   if not 200<=r.status<300:
    if self.debug and r.status!=503:print('HTTP',r.status,raw[:220],flush=True)
    raise RuntimeError('模型请求失败 HTTP '+str(r.status))
   return json.loads(raw)
  finally:c.close()
 def __enter__(self):
  total,free=gpu()
  small=self.variant=='xxs'
  hy=self.variant=='hymt'
  model=HYMT if hy else SMALL if small else GGUF
  self.mixed=self.mixed or self.variant in ('s','xxs','hymt') or (self.variant=='auto' and (free<12200 or not EXE.exists() or not MODEL.exists()))
  if not self.mixed and free<12200:raise RuntimeError(f'ninfer 需要更多显存，当前 {free} MiB。请改选自动或混合模式')
  for f in (((LLAMA,model) if self.text_only else (LLAMA,model,PROJECTOR)) if self.mixed else (EXE,MODEL,TEMPLATE)):
   if not f.is_file():raise FileNotFoundError('本机缺少 '+f.name)
  self.backend='Q4_K_M' if hy else 'IQ3_XXS 混合' if small else 'IQ3_S 混合' if self.mixed else 'ninfer'
  self.started=time.monotonic()
  with socket.socket() as s:
   s.bind(('127.0.0.1',0));self.port=s.getsockname()[1]
  cmd=[str(EXE),str(MODEL),'--model-id',self.id,'--chat-template',str(TEMPLATE),
      '--max-context','4096','--kv-capacity','4096','--max-concurrency','1','--max-shared-prefixes','0',
      '--kv-dtype','nvfp4','--host-kv-mib','0','--cuda-graph-allowance-mib','64','--prefill-chunk','128',
      '--gdn-state-fp16','--device-state-slots','0','--vision-cpu','--vision-max-merged','384',
      '--device-profile','off','--media-cache-mib','0','--api-key',self.token,
      '--no-webui','--host','127.0.0.1','--port',str(self.port)]
  if self.mixed:
   available=free_ram()
   layers=(99 if free>3500 else 0) if hy else max(0,min(46 if free>11200 else 27,(free-2300)//220))
   required=2400 if hy else (12800 if small else 14500)-layers*145
   if available and available<required:raise RuntimeError(f'可用内存 {available} MiB，显存 {free} MiB，不足以加载 '+self.label)
   cmd=[str(LLAMA),'-m',str(model),'--offline',
        '--alias',self.id,'--host','127.0.0.1','--port',str(self.port),'--api-key',self.token,
        '-ngl',str(layers),'--fit','off','-c','4096','-b','512',
        '--parallel','1','--threads','6','--no-warmup','--no-webui']
   if not hy:cmd+=['--jinja','--reasoning','off']
   if not self.text_only:cmd+=['--mmproj',str(PROJECTOR),'--no-mmproj-offload','--image-max-tokens','384']
  self.report(f'正在加载本地 {self.label} · {self.backend}，可用显存 {free} MiB')
  try:
   with open(self.debug or os.devnull,'wb') as log:
    self.proc=subprocess.Popen(cmd,cwd=Path(cmd[0]).parent,stdin=subprocess.DEVNULL,stdout=log,stderr=subprocess.STDOUT,creationflags=FLAGS)
   while time.monotonic()-self.started<210:
    if self.proc.poll()!=None:raise RuntimeError(self.label+' 启动失败，退出码 '+str(self.proc.returncode))
    try:
     if self.id in [i.get('id') for i in self.request('/v1/models')['data']]:
      self.report('本地 '+self.label+' 已就绪，用时 %d 秒'%(time.monotonic()-self.started))
      return self
    except (OSError,http.client.HTTPException,ValueError,RuntimeError,KeyError):pass
    time.sleep(1)
   raise TimeoutError(self.label+' 加载超时')
  except BaseException:
   self.close();raise
 def close(self):
  if self.proc is not None and self.proc.poll() is None:
   self.proc.terminate()
   try:self.proc.wait(12)
   except subprocess.TimeoutExpired:self.proc.kill();self.proc.wait(5)
 def __exit__(self,*_):self.close()
 def ask(self,prompt,im=None,tokens=580):
  content=[]
  if im is not None:
   buf=io.BytesIO()
   im.convert('RGB').save(buf,'PNG')
   uri='data:image/png;base64,'+base64.b64encode(buf.getvalue()).decode()
   content.append(dict(type='image_url',image_url={'url':uri}))
  content.append(dict(type='text',text=prompt))
  req=dict(model=self.id,temperature=0,stream=False,max_tokens=tokens,chat_template_kwargs={'enable_thinking':False},messages=[dict(role='user',content=content)])
  self.calls+=1
  result=self.request('/v1/chat/completions',req,timeout=240 if self.mixed else 140)
  total,free=gpu()
  self.peak=max(self.peak,total-free)
  return (result['choices'][0]['message'].get('content') or '').strip()

