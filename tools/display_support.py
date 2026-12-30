"""Read capabilities and attempt paused, diskless, local headless display initialization."""
from pathlib import Path
import subprocess as sp,json,sys,time,threading
R=Path(__file__).resolve().parents[1]
Q=R/'runtime/qemu/qemu-system-x86_64.exe'
folder=R/'evidence'/('display-'+time.strftime('%Y%m%d-%H%M%S',time.gmtime()))
folder.mkdir(parents=True)
probes=[]
def run(label,args,instantiate=False):
    allargs=[str(Q),'-L',str(Q.parent/'share'),*args]
    cmd='{"execute":"qmp_capabilities"}\n{"execute":"query-status"}\n{"execute":"quit"}\n' if instantiate else ''
    try:
        if not instantiate:
            p=sp.run(allargs,input=cmd,encoding='utf-8',errors='replace',capture_output=True,
                timeout=25,creationflags=sp.CREATE_NO_WINDOW,cwd=folder)
        else:
            q=sp.Popen(allargs,stdin=sp.PIPE,stdout=sp.PIPE,stderr=sp.PIPE,text=True,encoding='utf-8',errors='replace',
                creationflags=sp.CREATE_NO_WINDOW,cwd=folder)
            lines=[]
            def converse():
                commands=iter(cmd.splitlines())
                for line in q.stdout:
                    lines.append(line)
                    if '"QMP"' in line or '"return"' in line:
                        instruction=next(commands,None)
                        if instruction:
                            try:
                                q.stdin.write(instruction+'\n')
                                q.stdin.flush()
                            except (OSError,ValueError):return
            t=threading.Thread(target=converse,daemon=True)
            t.start()
            try:status=q.wait(timeout=25)
            except sp.TimeoutExpired:
                q.kill()
                q.wait()
                raise
            finally:t.join(timeout=2)
            p=sp.CompletedProcess(allargs,status,''.join(lines),q.stderr.read())
        desc=dict(probe=label,args=args,exit=p.returncode,
                  initialized=instantiate and p.returncode==0 and '"QMP"' in p.stdout and '"status"' in p.stdout,
                  stdout=p.stdout,stderr=p.stderr)
    except sp.TimeoutExpired:
        desc=dict(probe=label,args=args,initialized=False,error='QMP timeout')
    print(label,desc.get('exit'),desc['initialized'],(desc.get('stderr') or desc.get('error') or '')[-480:])
    probes.append(desc)
    (folder/'devices.json').write_text(json.dumps(probes,indent=2),encoding='utf-8')
    return desc
print(folder)
run('accelerators',['-accel','help'])
run('display backends',['-display','help'])
for kind in ['qxl-vga','VGA','virtio-vga','virtio-vga-gl','virtio-vga-rutabaga']:
    run(kind,['-device',kind+',help'])
base=['-nodefaults','-no-user-config','-accel','whpx','-machine','q35','-nic','none','-cpu','qemu64,svm=off','-m','256','-S','-qmp','stdio']
for name,display,card in [
    ('2D control','none','virtio-vga,max_hostmem=128M'),
    ('virgl no GL display','none','virtio-vga-gl'),
    ('virgl EGL','egl-headless','virtio-vga-gl'),
    ('Venus EGL','egl-headless','virtio-vga-gl,blob=on,hostmem=256M,venus=on'),
    ('rutabaga Vulkan','none','virtio-vga-rutabaga,hostmem=256M,gfxstream-vulkan=on')]:
    run(name,base+['-display',display,'-device',card],True)
