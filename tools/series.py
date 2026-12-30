"""Sequential, counterbalanced trials. Keep a manifest of every attempt."""
import sys,subprocess,json,time,hashlib,os,argparse
from pathlib import Path
R=Path(__file__).resolve().parents[1]
E=R/'evidence'
E.mkdir(exist_ok=True)
parser=argparse.ArgumentParser()
parser.add_argument('--seconds',type=int,default=60)
parser.add_argument('--order',default='VSSVVS',help='S = SandVisor, V = VirtualBox')
parser.add_argument('--name',default=time.strftime('%Y%m%d-%H%M%S',time.gmtime()))
args=parser.parse_args()
if not set(args.order)<=set('SV') or not 1<=args.seconds<=3600 or not args.name.replace('-','').isalnum():
    parser.error('Invalid series settings')
cli=R/'src/Cli/bin/Release/net10.0-windows/sv.exe'
if not cli.is_file():cli=R/'app/sv.exe'
sys.path.insert(0,str(R/'.work/py'))
from PIL import Image
def check_frame(path):
    im=Image.open(path).convert('RGB')
    if im.size!=(800,600):raise RuntimeError('Unexpected dimensions')
    target=bytes(v for y in range(600) for x in range(800) for v in (((x+159*5)^y)&255,(y+159)&255,188))
    got=im.tobytes()
    return sum(a!=b for a,b in zip(got,target)),hashlib.sha256(got).hexdigest()
manifest=E/('series-'+args.name+'.json')
if manifest.exists():raise SystemExit('Choose another series name')
runs=[]
summary=dict(order=args.order,seconds=args.seconds,iso=hashlib.sha256((R/'media/SandVisor-Linux.iso').read_bytes()).hexdigest(),runs=runs)
for i,t in enumerate(args.order):
    pre=set(p.name for p in E.iterdir())
    cmd=([sys.executable,'-u',R/'tools/vbox_trial.py','--seconds',str(args.seconds)] if t=='V' else [cli,'trial','bench','128',str(args.seconds),'BIOS'])
    print(i+1,t,time.strftime('%H:%M:%S',time.gmtime()),flush=True)
    result=subprocess.run(cmd,cwd=R,text=True,errors='replace',capture_output=True)
    candidates=[p for p in E.iterdir() if p.is_dir() and p.name not in pre and '-bench-128-' in p.name]
    record=dict(engine=t,code=result.returncode,path=candidates[0].name if len(candidates)==1 else None)
    runs.append(record)
    try:
        if result.returncode or len(candidates)!=1:raise RuntimeError((result.stdout+result.stderr)[-1400:])
        path=candidates[0]
        run=json.loads((path/'run.json').read_bytes())
        serial=(path/'serial.log').read_text(errors='replace')
        if 'SV COMPLETE rc=0' not in serial or not run['ReadySeconds']:raise RuntimeError('Incomplete run')
        if t=='V' and max(len(k['Processes']) for k in run['Samples'])<2:raise RuntimeError('Incomplete VirtualBox process tree')
        if summary['iso']!=hashlib.sha256((R/'media/SandVisor-Linux.iso').read_bytes()).hexdigest():raise RuntimeError('Media changed')
        record['different_channels'],record['rgb_sha256']=check_frame(path/'frame.png')
        if record['different_channels']:raise RuntimeError('Frame differs')
        print(path.name,'ready',round(run['ReadySeconds'],2),'verified',flush=True)
    except Exception as e:
        record['error']=str(e);print('Failed',str(e),flush=True)
    manifest.write_text(json.dumps(summary,indent=2)+'\n',encoding='utf-8')
sys.exit(int(any('error' in r for r in runs)))
