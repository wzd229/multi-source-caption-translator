"""Local runtime check / explicit public base-model download. No download without --download-base."""
import argparse,json,os,sys
from pathlib import Path

def main():
    p=argparse.ArgumentParser();p.add_argument('--cuda-dlls',default='');p.add_argument('--device',choices=['cpu','cuda'],default='cpu');p.add_argument('--download-base');args=p.parse_args()
    handles=[]
    if args.cuda_dlls:
        folder=Path(args.cuda_dlls).resolve()
        if not folder.is_dir():raise ValueError('CUDA DLL directory does not exist')
        os.environ['PATH']=str(folder)+os.pathsep+os.environ.get('PATH','')
        if hasattr(os,'add_dll_directory'):handles.append(os.add_dll_directory(str(folder)))
    if args.download_base:
        destination=Path(args.download_base).resolve();destination.mkdir(parents=True,exist_ok=True)
        if (destination/'model.bin').exists() and (destination/'config.json').exists() and (destination/'tokenizer.json').exists():
            print(json.dumps({'model':str(destination),'already_present':True}));return
        # Download is requested by an explicit setup-dialog button. Respect an existing proxy,
        # or use the current Windows proxy setting without saving its value in app config.
        if not os.environ.get('HTTPS_PROXY'):
            try:
                import winreg
                with winreg.OpenKey(winreg.HKEY_CURRENT_USER,r'Software\Microsoft\Windows\CurrentVersion\Internet Settings') as key:
                    if winreg.QueryValueEx(key,'ProxyEnable')[0]:
                        value=winreg.QueryValueEx(key,'ProxyServer')[0]
                        if '=' in value:value=dict(part.split('=',1) for part in value.split(';')).get('https','')
                        if value:os.environ['HTTPS_PROXY']=value if '://' in value else 'http://'+value
            except OSError:pass
        from huggingface_hub import snapshot_download
        snapshot_download('Systran/faster-whisper-base',local_dir=str(destination),allow_patterns=['model.bin','config.json','tokenizer.json','vocabulary.*','preprocessor_config.json','README.md'])
        if not all((destination/name).is_file() for name in ['model.bin','config.json','tokenizer.json']):raise ValueError('Downloaded model is incomplete')
        print(json.dumps({'model':str(destination),'downloaded':True}));return
    import ctranslate2,faster_whisper,aiohttp,numpy,av,onnxruntime
    types=sorted(ctranslate2.get_supported_compute_types(args.device))
    print(json.dumps({'ok':True,'python':sys.version.split()[0],'device':args.device,'compute_types':types,'ctranslate2':ctranslate2.__version__,'faster_whisper':faster_whisper.__version__,'aiohttp':aiohttp.__version__,'numpy':numpy.__version__,'av':av.__version__,'onnxruntime':onnxruntime.__version__},ensure_ascii=True))

if __name__=='__main__':
    try:main()
    except Exception as exc:
        print(json.dumps({'ok':False,'error':str(exc)},ensure_ascii=True));raise SystemExit(1)
