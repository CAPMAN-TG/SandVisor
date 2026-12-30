"""Compare with a newly generated VirtualBox machine in an empty process-local profile.
No existing user VM is selected, repaired, moved, or changed. Run one trial at a time.
"""
import argparse, hashlib, json, os, re, subprocess, sys, time, uuid
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'.work/py'))
import psutil
parser=argparse.ArgumentParser()
parser.add_argument('--seconds',type=int,default=30)
parser.add_argument('--probe',action='store_true')
parser.add_argument('--video',type=int,choices=[128,256],default=128)
args=parser.parse_args()
if not 1<=args.seconds<=3600: parser.error('Select between one second and an hour')
uid=str(uuid.uuid4())
label='SV-reference-'+uid[:8]
job=ROOT/'.work'/label
job.mkdir()
machine=job/label
profile=job/'vbox-profile'
profile.mkdir()
oracle=Path(os.environ['ProgramFiles'])/'Oracle'/'VirtualBox'
env={**os.environ,'VBOX_USER_HOME':str(profile)}
mode='probe' if args.probe else 'bench'
out=ROOT/'evidence'/(time.strftime('%Y%m%d-%H%M%S',time.gmtime())+'-vbox-'+mode+'-'+str(args.video)+'-'+uid[:6])
out.mkdir()
print('Trial',out,flush=True)
iso=ROOT/'media/SandVisor-Linux.iso'
def v(*args,required=True):
    p=subprocess.run([oracle/'VBoxManage.exe',*map(str,args)],env=env,cwd=job,text=True,encoding='utf-8',
        errors='replace',capture_output=True,timeout=90,creationflags=subprocess.CREATE_NO_WINDOW)
    if required and p.returncode: raise RuntimeError(p.stderr[-1200:]+' '+p.stdout[-400:])
    return p.stdout.strip()
def info():return v('showvminfo',uid,'--machinereadable')
def ours():
    data=info()
    if (f'UUID="{uid}"' not in data or f'name="{label}"' not in data or
        not (machine/(label+'.vbox')).is_file() or not machine.resolve().is_relative_to(job.resolve())):
        raise RuntimeError('Could not verify the newly created VirtualBox registration')
    return data
def free():
    import ctypes as c
    class State(c.Structure):
        _fields_=[('length',c.c_uint),('load',c.c_uint)]+[(n,c.c_ulonglong) for n in ('total','ram','page','available','vm','avm','extra')]
    s=State();s.length=c.sizeof(s)
    if not c.windll.kernel32.GlobalMemoryStatusEx(c.byref(s)):raise OSError('Memory status failed')
    return s.ram>>20,s.available>>20
def child_telemetry(p,elapsed,prev):
    # On Windows the hardened parent launches a child and grandchild.
    # Keep exited child CPU totals to avoid a negative final delta.
    per_pid=prev[1].copy()
    resident=private=threads=0
    pids=[]
    for q in [p]+p.children(recursive=True):
        try:
            with q.oneshot():
                if q.name().lower()!='vboxheadless.exe':continue
                t=q.cpu_times()
                mem=q.memory_info()
                threads+=q.num_threads()
                per_pid[q.pid]=t.user+t.system
                resident+=mem.rss
                private+=mem.private
                pids.append(q.pid)
        except psutil.NoSuchProcess:pass
    pc=100*(sum(per_pid.values())-sum(prev[1].values()))/max(elapsed-prev[0],.001)/psutil.cpu_count()
    ram,commit=free()
    return dict(Seconds=elapsed,CpuPercent=pc,Resident=resident,Private=private,Processes=pids,
        HostAvailable=ram,CommitFree=commit,Threads=threads,State='running'),(elapsed,per_pid)
def serial_text():
    try:return serial.read_text(encoding='utf-8',errors='replace')
    except OSError:return ''
serial=out/'serial.log'
disk=machine/'scratch.vdi'
registered=False
runner=None
def trial():
    global registered,runner
    # VBoxSVC is shared across callers in the same Windows login. A previous
    # instance may briefly survive its final client and reuse the old profile.
    services=[p for p in psutil.process_iter(['name']) if (p.info['name'] or '').lower()=='vboxsvc.exe']
    if services and psutil.wait_procs(services, timeout=18)[1]:
        raise RuntimeError('A separate VirtualBox session is active. No VM was created.')
    if v('list','vms').strip(): raise RuntimeError("Private VirtualBox profile is not empty. Close other VirtualBox sessions and retry.")
    if not (profile/'VBoxSVC.log').is_file():
        raise RuntimeError('A dedicated VirtualBox service did not start in the isolated profile.')
    engine=v('--version')
    v('createvm','--name',label,'--uuid',uid,'--ostype','Linux26_64','--basefolder',job,'--register')
    registered=True
    if uid not in (profile/'VirtualBox.xml').read_text(encoding='utf-8'):
        raise RuntimeError('The new registration is not in the private settings directory.')
    ours()
    v('modifyvm',uid,'--memory','384','--cpus','1','--ioapic','on','--acpi','on',
      '--graphicscontroller','vmsvga','--vram',args.video,'--accelerate-3d','off',
      '--firmware','bios','--boot1','dvd','--boot2','disk','--boot3','none','--boot4','none',
      '--nic1','none','--audio-enabled','off','--usb-ohci','off','--usb-ehci','off','--usb-xhci','off',
      '--uart1','0x3F8','4','--uart-mode1','file',serial,'--clipboard-mode','disabled','--drag-and-drop','disabled',
      '--hwvirtex','on','--nested-paging','on','--vrde','off')
    seed=job/'seed.raw'
    with seed.open('xb') as fd:
        fd.seek(64<<20)
        fd.write(f'SandVisor offline scratch v1 62af8f17 {mode} {args.seconds} {args.video}'.encode().ljust(512,b'\0'))
        fd.truncate(65<<20)
    v('convertfromraw',seed,disk,'--format','VDI','--variant','Standard')
    seed.unlink()
    v('modifymedium','disk',disk,'--resize','1024')
    v('storagectl',uid,'--name','AHCI','--add','sata','--controller','IntelAhci','--portcount','2','--hostiocache','off')
    v('storageattach',uid,'--storagectl','AHCI','--port','0','--device','0','--type','hdd','--medium',disk)
    v('storageattach',uid,'--storagectl','AHCI','--port','1','--device','0','--type','dvddrive','--medium',iso)
    data=ours()
    (out/'configuration.txt').write_text('\n'.join(line for line in data.splitlines() if line.split('=')[0] in
        ['name','UUID','cpus','memory','vram','firmware','graphicscontroller','boot1','nic1','ioapic','storagecontrollername0',
         'storagecontrollertype0','accelerate3d','hwvirtex','nestedpaging','chipset','uart1','boot2']),encoding='utf-8')
    ram,commit=free()
    if ram<640 or commit<1408:raise RuntimeError('Not enough host memory for the trial')
    samples=[];prev=(0,{});nextsample=0;ready=None;captured=False
    print('Booting',uid,flush=True)
    with (out/'engine.txt').open('wb') as trace:
        t0=time.perf_counter()
        runner=subprocess.Popen([oracle/'VBoxHeadless.exe','--startvm',uid],cwd=job,env=env,stdout=trace,
            stderr=subprocess.STDOUT,creationflags=subprocess.CREATE_NO_WINDOW)
        process=psutil.Process(runner.pid)
        while runner.poll() is None:
            elapsed=time.perf_counter()-t0
            log=serial_text()
            if ready is None and 'SV READY' in log:
                ready=elapsed;print('Ready',ready,flush=True)
            if 'SV DRAW' in log and not captured:
                time.sleep(.26)
                v('controlvm',uid,'screenshotpng',out/'frame.png',required=False)
                captured=True
            if elapsed>=nextsample:
                try: row,prev=child_telemetry(process,time.perf_counter()-t0,prev)
                except psutil.NoSuchProcess:break
                samples.append(row);nextsample=row['Seconds']+.5
            if elapsed>120+args.seconds or 'SV interactive' in log:
                raise RuntimeError('Workload failed to complete: '+log[-600:])
            time.sleep(.05)
        rc=runner.wait(timeout=15)
    elapsed=time.perf_counter()-t0
    log=serial_text()
    print('VM exit',rc,'\n',log[-1100:],flush=True)
    evidence=dict(Platform='VirtualBox',Engine=engine,Id=uid,Accounting='VBoxHeadless tree',Settings=dict(Cpu=1,Memory=384,Video=args.video,
        Graphics='VMSVGA',Firmware='Bios',Network='Offline',DiskGiB=1),ReadySeconds=ready,TotalSeconds=elapsed,
        StartFreeMiB=ram,StartCommitMiB=commit,Samples=samples,MediaSHA256=hashlib.sha256(iso.read_bytes()).hexdigest())
    (out/'run.json').write_text(json.dumps(evidence,indent=2))
    if rc!=0 or ready is None or 'SV COMPLETE rc=0' not in log:raise RuntimeError('Guest failed. Check '+str(out))
try:
    trial()
finally:
    if registered:
        status=ours()
        if 'VMState="running"' in status or 'VMState="paused"' in status:
            v('controlvm',uid,'poweroff')
            if runner:runner.wait(timeout=30)
        vm_log=machine/'Logs/VBox.log'
        if vm_log.exists():
            lines=vm_log.read_text(errors='replace').splitlines()
            (out/'engine-path.txt').write_text('\n'.join(s for s in lines if re.search(r'NEMR3Init|WHvCapabilityCodeHypervisorPresent|HMR3Init|VMSVGA:|VRamSize|GIM:|[Ee]xecution engine',s))[:16000],encoding='utf-8')
        v('unregistervm',uid)
        print('Unregistered only the trial VM',uid,flush=True)
