"""Exercise GL / Venus on a diskless, network-disabled Linux guest. No host installation."""
from pathlib import Path
import argparse, ctypes as c, hashlib, json, os, subprocess as sp, sys, time
R=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(R/'.work/py'))
import psutil
parser=argparse.ArgumentParser()
parser.add_argument('mode',choices=['2d','gl','venus'])
parser.add_argument('--memory',type=int,default=512,choices=[384,512,768,1024])
parser.add_argument('--window',type=int,default=256,choices=[128,256,512,1024])
a=parser.parse_args()
engine=R/'runtime/qemu'
iso=R/'media/SandVisor-Graphics.iso'
with iso.open('rb') as f:digest=hashlib.file_digest(f,'sha256').hexdigest()
folder=R/'evidence'/('renderer-'+a.mode+'-'+time.strftime('%Y%m%d-%H%M%S',time.gmtime()))
folder.mkdir()
print(folder,flush=True)
serial=folder/'serial.log'
card='virtio-vga'+('' if a.mode=='2d' else '-gl')+',max_hostmem=128M'
if a.mode=='venus':card+=f',blob=on,hostmem={a.window}M,venus=on'
display='none' if a.mode=='2d' else 'egl-headless'
args=['-no-user-config','-nodefaults','-L',str(engine/'share'),'-accel','whpx','-machine','q35','-cpu','qemu64,svm=off',
      '-m',str(a.memory),'-smp','1','-nic','none','-display',display,'-device',card,
      '-drive','if=none,id=installer,media=cdrom,readonly=on,format=raw,file='+str(iso).replace(',',',,'),
      '-device','ide-cd,drive=installer,bus=ide.1','-boot','order=d','-no-reboot','-serial','file:'+str(serial).replace(',',',,')]
class Mem(c.Structure):
    _fields_=[('length',c.c_uint),('load',c.c_uint)]+[(n,c.c_uint64) for n in ('total','ram','page','available','virtual','free','extra')]
def headroom():
    m=Mem();m.length=c.sizeof(m)
    if not c.windll.kernel32.GlobalMemoryStatusEx(c.byref(m)):raise OSError('memory accounting unavailable')
    return m.ram>>20,m.available>>20
ram,commit=headroom()
if ram<a.memory+256 or commit<a.memory+a.window+1600:sys.exit('Insufficient host memory for graphics test')
log={'args':args,'iso':digest,'ram':ram,'commit':commit,'modules':[]}
seen=set()
t0=time.monotonic()
rc=None
with (folder/'engine.log').open('wb') as trace:
    child=sp.Popen([engine/'qemu-system-x86_64.exe',*args],stdin=sp.DEVNULL,stdout=trace,stderr=sp.STDOUT,
                   cwd=folder,creationflags=sp.CREATE_NO_WINDOW)
    proc=psutil.Process(child.pid)
    nextcheck=4
    low=0
    try:
        while child.poll() is None:
            elapsed=time.monotonic()-t0
            ram,commit=headroom()
            low=low+1 if ram<250 else 0
            if low>5 or commit<680:raise RuntimeError('Host memory pressure')
            if elapsed>150:raise TimeoutError('Graphics test timeout')
            if elapsed>=nextcheck:
                nextcheck=elapsed+7
                try:
                    for m in proc.memory_maps():
                        name=Path(m.path).name.lower()
                        if any(s in name for s in ('virgl','opengl','libegl','gles','d3d','dxgi','vulkan','ig9','igvk','icd','igd','nvoglv','swiftshader','angle')):
                            seen.add(name)
                except (psutil.Error,OSError):pass
            time.sleep(.4)
        rc=child.wait(timeout=5)
    finally:
        if child.poll() is None:
            child.kill()
            child.wait(timeout=15)
        log.update(rc=rc,modules=sorted(seen),seconds=time.monotonic()-t0)
        (folder/'run.json').write_text(json.dumps(log,indent=2),encoding='utf-8')
content=serial.read_text(errors='replace') if serial.exists() else ''
print(content[-3000:])
print('modules',sorted(seen),'exit',rc)
print((folder/'engine.log').read_text(errors='replace')[-800:])
if rc!=0 or 'SV GPU shutdown' not in content:sys.exit(1)
if a.mode=='gl' and 'SV GL status=0' not in content:sys.exit(2)
if a.mode=='venus' and 'SV VK status=0' not in content:sys.exit(3)
