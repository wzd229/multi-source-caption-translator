"""Local Whisper worker. Exiting the worker releases its CUDA context."""
import asyncio, json, os, sys, subprocess, logging, time

def worker():
    pipe = sys.stdout.buffer
    sys.stdout = sys.stderr
    def reply(data):
        pipe.write(json.dumps(data).encode('ascii') + b'\n')
        pipe.flush()
    try:
        folder = os.getenv('LCT_CUDA_DLLS')
        handle = os.add_dll_directory(folder) if folder and os.name == 'nt' else None
        sys.path[:] = json.loads(sys.argv.pop())
        import numpy as np
        from faster_whisper import WhisperModel
        path, device = sys.argv[1:]
        model = WhisperModel(path, device=device, compute_type='float16' if device=='cuda' else 'int8', local_files_only=True)
        reply(True)
        for line in sys.stdin.buffer:
            size, lang = json.loads(line)
            raw = sys.stdin.buffer.read(size)
            if len(raw)!=size: break
            samples = np.frombuffer(raw, dtype='<i2').astype(np.float32)/32768
            segments, info = model.transcribe(samples, language=None if lang=='auto' else lang,
                beam_size=1, vad_filter=True, condition_on_previous_text=False)
            reply([''.join(s.text for s in segments).strip(), info.language])
    except Exception as exc:
        s=str(exc).lower()
        reason='显存不足' if 'out of memory' in s else 'CUDA 或驱动异常' if 'cuda' in s or 'cublas' in s else '模型或依赖加载失败' if isinstance(exc,(ImportError,OSError)) else '识别异常'
        reply({'error':reason+' ('+type(exc).__name__+')'})

class Speech:
    def __init__(self,path,device):
        self.args=(path,device)
        self.proc=None
        self.retry=0

    async def stop(self):
        p,self.proc=self.proc,None
        if p and p.returncode is None:
            try:p.kill()
            except ProcessLookupError:pass
            await p.communicate()

    async def read(self):
        line=await asyncio.wait_for(self.proc.stdout.readline(),90)
        if not line:raise RuntimeError('识别进程意外退出')
        data=json.loads(line)
        if isinstance(data,dict):raise RuntimeError(data['error'])
        return data

    async def request(self,pcm=None,lang=None):
        if time.monotonic()<self.retry:raise RuntimeError('识别暂不可用，请稍后重试或点击重启模型')
        try:
            if not self.proc or self.proc.returncode is not None:
                # Run the interpreter directly so terminate targets the actual CUDA owner,
                # not the Windows venv launcher that proxies its standard handles.
                exe=getattr(sys,'_base_executable',None) or sys.executable
                self.proc=await asyncio.create_subprocess_exec(exe,'-B','-u','-S',__file__,*self.args,json.dumps(sys.path),
                    stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=sys.stderr,limit=1048576,
                    creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
                await self.read()
            if pcm is None:return
            self.proc.stdin.write(json.dumps([len(pcm),lang]).encode()+b'\n'+pcm)
            await self.proc.stdin.drain()
            return await self.read()
        except Exception as exc:
            await self.stop()
            self.retry=time.monotonic()+10
            reason=str(exc) if type(exc)==RuntimeError else type(exc).__name__
            logging.error('Whisper %s device=%s',reason,self.args[1])
            raise RuntimeError('本地识别失败：'+reason+'，可点击重启模型') from None

if __name__=='__main__':worker()
