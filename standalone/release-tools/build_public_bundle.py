"""Whitelist public application packaging. Supply fresh frontend and portable runtime outputs."""
import argparse,shutil,json,hashlib
from pathlib import Path

def main():
    p=argparse.ArgumentParser();p.add_argument('--frontend',required=True);p.add_argument('--runtime',required=True);p.add_argument('--source',required=True);p.add_argument('--output',required=True);p.add_argument('--compat');p.add_argument('--redist');args=p.parse_args()
    frontend=Path(args.frontend).resolve();runtime=Path(args.runtime).resolve();source=Path(args.source).resolve();out=Path(args.output).resolve()
    if out.exists() and any(out.iterdir()):raise SystemExit('Public output must be a new empty directory')
    out.mkdir(parents=True,exist_ok=True)
    copied=[]
    for path in frontend.iterdir():
        if not path.is_file():continue
        if path.suffix.lower() in {'.exe','.dll','.dat'} or path.name in {'WzdCaptions.deps.json','WzdCaptions.runtimeconfig.json','LICENSE.txt','ThirdPartyNotices.txt'}:
            shutil.copy2(path,out/path.name);copied.append(path.name)
    for folder in ['assets','browser-extension','samples']:
        if (source/folder).exists():shutil.copytree(source/folder,out/folder,ignore=shutil.ignore_patterns('__pycache__','*.log','data','ui-state.json'))
    for script in (source/'Timeline'/'程序').glob('*.py'):
        dst=out/'Timeline'/'程序'/script.name
        dst.parent.mkdir(parents=True,exist_ok=True)
        shutil.copy2(script,dst)
    for item in (source/'timeline-extension').glob('*'):
        if item.suffix in ('.js','.html','.json'):
            (out/'timeline-extension').mkdir(exist_ok=True)
            shutil.copy2(item,out/'timeline-extension'/item.name)
    (out/'service').mkdir()
    for path in (source/'service').glob('*.py'):shutil.copy2(path,out/'service'/path.name)
    (out/'release-tools').mkdir()
    for name in ['runtime_probe.py']:
        shutil.copy2(source/'release-tools'/name,out/'release-tools'/name)
    shutil.copytree(runtime,out/'runtime')
    if (source/'public-docs').exists():shutil.copytree(source/'public-docs',out/'docs')
    for name in ['LICENSE','NOTICE','NOTICE.txt']:
        for candidate in [source/name,source.parent/name]:
            if candidate.exists():shutil.copy2(candidate,out/name);break
    if args.compat:
        compat=Path(args.compat);destination=out/'original';destination.mkdir()
        for path in compat.iterdir():
            if path.is_file() and (path.suffix.lower() in {'.exe','.dll'} or path.name.endswith(('.deps.json','.runtimeconfig.json'))):shutil.copy2(path,destination/path.name)
        for name in ['LICENSE','NOTICE.txt']:
            if (compat/name).exists():shutil.copy2(compat/name,destination/name)
        for path in compat.iterdir():
            if path.is_dir():shutil.copytree(path,destination/path.name,ignore=shutil.ignore_patterns('data','__pycache__','*.log'))
        for name in ['LICENSE.txt','ThirdPartyNotices.txt']:
            if (compat/name).exists():shutil.copy2(compat/name,destination/name)
    if args.redist:
        redist=Path(args.redist);(out/'redist').mkdir();shutil.copy2(redist,out/'redist/VC_redist.x64.exe')
    for forbidden in ['local-runtime.json','ui-state.json','project-links.json','token','translation.json','task-configs.json']:
        if (out/forbidden).exists():raise SystemExit('Private/local config found: '+forbidden)
    manifest=[]
    for path in out.rglob('*'):
        if path.is_file():manifest.append({'path':path.relative_to(out).as_posix(),'bytes':path.stat().st_size,'sha256':hashlib.sha256(path.read_bytes()).hexdigest()})
    (out.parent/'public-bundle-manifest.json').write_text(json.dumps(manifest,indent=2),encoding='utf-8')
    print(json.dumps({'files':len(manifest),'bytes':sum(x['bytes'] for x in manifest),'model_included':False,'runtime_included':True,'machine_config_included':False}))

if __name__=='__main__':main()
