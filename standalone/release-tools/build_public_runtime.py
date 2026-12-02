"""Build a relocatable CPython runtime from a controlled Python 3.11 + ASR installation.

No models, caches, user profiles, tokens or application data are copied.
The generated runtime still requires the supported Microsoft Visual C++ runtime.
"""
import argparse,hashlib,json,os,shutil,subprocess
from pathlib import Path

def ignore(directory,names):
    return [name for name in names if name in {'__pycache__','.git','.cache','direct_url.json'} or name.endswith(('.pyc','.pyo','.log'))]

def main():
    p=argparse.ArgumentParser();p.add_argument('--python-base',required=True);p.add_argument('--site-packages',required=True);p.add_argument('--output',required=True);args=p.parse_args()
    base=Path(args.python_base).resolve();packages=Path(args.site_packages).resolve();target=Path(args.output).resolve()
    if not (base/'python311.dll').is_file():raise SystemExit('A complete CPython 3.11 x64 installation is required')
    if not (packages/'faster_whisper').is_dir():raise SystemExit('faster-whisper packages are missing')
    if target==base or target==packages or base in target.parents or packages in target.parents:raise SystemExit('Output must be separate from source runtime')
    if target.exists() and any(target.iterdir()):raise SystemExit('Use a new empty runtime output directory')
    target.mkdir(parents=True,exist_ok=True)
    for name in ['python.exe','pythonw.exe','python3.dll','python311.dll','vcruntime140.dll','vcruntime140_1.dll','LICENSE.txt']:
        source=base/name
        if source.exists():shutil.copy2(source,target/name)
    def stdlib_ignore(directory,names):
        result=ignore(directory,names)
        if Path(directory)==base/'Lib':result.extend(name for name in names if name in {'site-packages','test','ensurepip','idlelib','tkinter','turtledemo','venv'})
        return result
    shutil.copytree(base/'Lib',target/'Lib',ignore=stdlib_ignore)
    shutil.copytree(base/'DLLs',target/'DLLs',ignore=lambda d,n:ignore(d,n)+[name for name in n if name=='_tkinter.pyd'])
    shutil.copytree(packages,target/'Lib/site-packages',ignore=ignore)
    (target/'python311._pth').write_text('.\nLib\nDLLs\nLib/site-packages\n../service\nimport site\n',encoding='utf-8')
    versions=[]
    for metadata in (target/'Lib/site-packages').glob('*.dist-info/METADATA'):
        values={}
        for line in metadata.read_text(encoding='utf-8',errors='replace').splitlines():
            if line.startswith(('Name: ','Version: ','License: ')):
                key,value=line.split(': ',1);values[key]=value
        versions.append(values)
    (target/'runtime-packages.json').write_text(json.dumps(sorted(versions,key=lambda x:x.get('Name','').lower()),indent=2),encoding='utf-8')
    env=os.environ.copy()
    for key in ['PYTHONHOME','PYTHONPATH','VIRTUAL_ENV']:env.pop(key,None)
    env['PATH']=str(target)+os.pathsep+str(Path(os.environ.get('SystemRoot','C:/Windows'))/'System32')
    env['PYTHONDONTWRITEBYTECODE']='1'
    probe=Path(__file__).with_name('runtime_probe.py')
    result=subprocess.run([str(target/'python.exe'),str(probe),'--device','cpu'],env=env,cwd=target,text=True,encoding='utf-8',capture_output=True,creationflags=0x08000000,timeout=60)
    if result.returncode:raise SystemExit('Relocated CPU import probe failed: '+result.stdout+'\n'+result.stderr)
    data=json.loads(result.stdout);data.update(bytes=sum(path.stat().st_size for path in target.rglob('*') if path.is_file()),model_included=False,cuda_libraries_included=False,requires_visual_cpp_runtime=True)
    (target.parent/'runtime-build-validation.json').write_text(json.dumps(data,indent=2),encoding='utf-8')
    print(json.dumps(data))

if __name__=='__main__':main()
