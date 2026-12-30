"""Generate a reproducible, offline comparison from a complete balanced series."""
from __future__ import annotations
import argparse, csv, hashlib, html, json, re, statistics as st, sys
from pathlib import Path
R=Path(__file__).resolve().parents[1]
E=R/'evidence'
D=R/'docs'
sys.path.insert(0,str(R/'.work/py'))
from PIL import Image
from statistics import median
M=1024**2
METRICS=[
    ('boot','Process launch to Linux ready','s',2),
    ('kernel','Guest monotonic time at ready','s',2),
    ('guest','Guest non-available at ready','MiB',1),
    ('guestload','Guest non-available under load','MiB',1),
    ('virtual','Video BAR span','MiB',0),
    ('working','Engine working set under load','MiB',1),
    ('private','Engine private bytes under load','MiB',1),
    ('peak','Peak sampled engine working set','MiB',1),
    ('cpu','Engine CPU share under load','%',2),
    ('cpuwork','Approx. host CPU time / 100 rounds','ms',1),
    ('stress','16 MiB fill + verify','rounds/s',1),
    ('draw','Framebuffer fill + submit','MPix/s',1),
    ('write','64 MiB write + sync','MiB/s',1),
    ('read','64 MiB read + verify','MiB/s',1),
    ('seconds','Guest stress duration','s',2),
]
def need(test,reason):
    if not test:raise ValueError(reason)
def sha(b):return hashlib.sha256(b).hexdigest()
def tokens(s):
    return dict(re.findall(r'(\w+)=([^\s]+)',s))
def metric(log,name):
    return tokens(next(x for x in log.splitlines() if x.startswith('SV '+name+' ')))
def get_attempt(info,seconds,iso,logical):
    need(info['code']==0 and 'error' not in info,repr(info))
    p=E/info['path']
    need(p.resolve().parent==E.resolve(),p)
    engine=info['engine']
    is_vb=engine=='V'
    run=json.loads((p/'run.json').read_bytes())
    log=(p/'serial.log').read_text(errors='replace')
    cfg=run['Settings']
    need((cfg['Memory'],cfg['Cpu'],cfg['Video'],cfg['DiskGiB'],cfg['Firmware'],cfg['Network'])==
         (384,1,128,1,'Bios','Offline'),p)
    need('SV COMPLETE rc=0' in log and 'module_error' not in log and 'Power down' in log,p)
    need(run.get('MediaSHA256',iso)==iso and run['ReadySeconds']>0,p)
    need(run['Platform']==('VirtualBox' if is_vb else 'SandVisor'),p)
    if is_vb:
        need('NEMR3Init:' in (p/'engine-path.txt').read_text(),p)
        need(max(len(k['Processes']) for k in run['Samples'])>=2,p)
    else:
        need('-accel\nwhpx\n' in next(p.glob('*.args')).read_text(),p)
    boot=metric(log,'READY')
    draw=metric(log,'DRAW')
    io=metric(log,'STORAGE')
    stress=metric(log,'STRESS')
    pci=metric(log,'PCI')
    need(boot['cpus']=='1' and metric(log,'DRIVER')['name']==('vmwgfx' if is_vb else 'qxl'),p)
    need(int(draw['dirty_ok'])==int(draw['frames'])==160 and io['mib']=='64',p)
    need(stress['errors']==io['errors']=='0' and float(stress['seconds'])>=seconds,p)
    need(info['different_channels']==0,p)
    with Image.open(p/'frame.png') as im:
        need(im.size==(800,600) and sha(im.convert('RGB').tobytes())==info['rgb_sha256']==
             '5c912fcba67d80f074be0b4733c9f441808d8daabeaf6dff6536ed8642caa709',p)
    ticks=[tokens(line) for line in log.splitlines() if line.startswith('SV TICK ')]
    ready=run['ReadySeconds']
    # The guest first draws, waits for capture and runs a 64 MiB storage test.
    # Inspect the middle of the subsequent load, excluding boot and shutdown.
    data=run['Samples']
    low,high=ready+15,ready+seconds-15
    span=[s for s in data if low<=s['Seconds']<=high]
    need(len(span)>10 and span[-1]['Seconds']-span[0]['Seconds']>seconds-34,p)
    cpu=sum((b['Seconds']-a['Seconds'])*b['CpuPercent'] for a,b in zip(span,span[1:]))/(span[-1]['Seconds']-span[0]['Seconds'])
    speed=int(stress['rounds'])/float(stress['seconds'])
    bar=int(pci['bar1' if is_vb else 'bar4'])/M
    need(bar==128,p)
    return dict(path=p.name,engine=engine,platform=run['Platform'],version=run['Engine'],kernel_version=boot['kernel'],
        boot=ready,kernel=float(boot['uptime_ms'])/1000,virtual=bar,
        guest=(int(boot['total_kib'])-int(boot['available_kib']))/1024,
        guestload=(int(boot['total_kib'])-median(int(t['available_kib']) for t in ticks))/1024,
        working=median(s['Resident'] for s in span)/M,private=median(s['Private'] for s in span)/M,
        peak=max(s['Resident'] for s in data)/M,cpu=cpu,cpuwork=cpu*logical*1000/speed,
        stress=speed,rounds=int(stress['rounds']),draw=float(draw['mpix_s']),write=float(io['write_mibs']),
        read=float(io['read_verify_mibs']),seconds=float(stress['seconds']),free=run['StartFreeMiB'],
        commit=run['StartCommitMiB'],host_min=min(s['HostAvailable'] for s in data))
def chart(a,b):
    markup=['''<!doctype html>
<html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>SandVisor · Measurements</title>
<style>
*{box-sizing:border-box} body{margin:0;color:var(--foreground,#1b2a3f);font:14px/1.5 var(--font-sans,system-ui)}
main{max-width:900px;margin:auto}.key{display:flex;flex-wrap:wrap;gap:8px 20px;margin-bottom:10px;font-weight:600}
.s{--c:var(--chart-2,#008579)}.v{--c:var(--chart-1,#556fd4)}
.key span:before{content:"";display:inline-block;width:10px;height:10px;border-radius:3px;background:var(--c);margin-right:7px}
section{padding:12px 0;border-top:1px solid var(--border,#dce2ea)}
h3{font-size:14px;font-weight:600;margin:0 0 6px}
.row{display:grid;grid-template-columns:minmax(0,1fr) 110px;gap:12px;align-items:center;font-size:13px;font-variant-numeric:tabular-nums;text-align:right}
.rail{height:10px;background:var(--secondary,#edf1f5);border-radius:3px}
.bar{height:10px;background:var(--c);border-radius:3px}
small{font-size:12px;color:var(--muted-foreground,#657287)}
</style><main>
<div class="key"><span class="s">SandVisor / QEMU</span><span class="v">VirtualBox</span></div>''']
    for key,label,unit,n in METRICS:
        if key not in ('boot','working','draw','write','read','stress'):continue
        vals=[[s[key] for s in group] for group in (a,b)]
        mx=max(map(median,vals))
        markup.append('<section><h3>'+html.escape(label)+'</h3>')
        for cls,series in zip(('s','v'),vals):
            val=median(series)
            title=f'{min(series):.{n}f} – {max(series):.{n}f} {unit}'
            markup.append(f'<div class="row {cls}" title="{title}"><div class="rail"><div class="bar" style="width:{val*100/mx:.1f}%"></div></div><div>{val:.{n}f} {unit}</div></div>')
        markup.append('</section>')
    markup.append(f'<small>Median of {len(a)} runs each on Core Ultra 5 125U · 1 vCPU · 384 MiB · 128 MiB graphics. Each pair has its own zero-based scale. Hover for ranges. Graphics measure CPU drawing and submission.</small></main></html>')
    return '\n'.join(markup)
def build(name,logical):
    manifest=E/('series-'+name+'.json')
    m=json.loads(manifest.read_bytes())
    need(len(m['runs'])==len(m['order']) and m['seconds']>=60,'Incomplete series or too short')
    attempts=[get_attempt(info,m['seconds'],m['iso'],logical) for info in m['runs']]
    need(''.join(d['engine'] for d in attempts)==m['order'],name)
    need(len({d['kernel_version'] for d in attempts})==1,'Kernel changed')
    a=[d for d in attempts if d['engine']=='S']
    b=[d for d in attempts if d['engine']=='V']
    need(len(a)==len(b)>0,'Use an equal number of trials for each platform')
    D.mkdir(exist_ok=True)
    with (E/(name+'.csv')).open('w',newline='',encoding='utf-8') as f:
        writer=csv.DictWriter(f,fieldnames=list(attempts[0]))
        writer.writeheader();writer.writerows(attempts)
    (D/(name+'.html')).write_text(chart(a,b),encoding='utf-8')
    output=['# Linux workload on the Core Ultra 5 125U','',
        f"Series [{name}](../evidence/series-{name}.json) · [values by run](../evidence/{name}.csv) · [comparison chart]({name}.html)",'',
        f"{len(a)} runs per engine. Values show the **median** and the observed minimum to maximum. "
        f"Order `{m['order']}`, with S for SandVisor / QEMU and V for VirtualBox. "
        "The ranges describe this run set. They are not confidence intervals.",'',
        '| Measurement | SandVisor / QEMU | VirtualBox |','|---|---:|---:|']
    for key,label,unit,n in METRICS:
        def cell(series):
            vals=[d[key] for d in series]
            fmt=lambda v:f'{v:,.{n}f}'
            bounds=f'{fmt(min(vals))}–{fmt(max(vals))}'
            return f'**{fmt(median(vals))}**'+(f' ({bounds})' if fmt(min(vals))!=fmt(max(vals)) else '')
        output.append(f'| {label} ({unit}) | {cell(a)} | {cell(b)} |')
    output+=['','## What ran','',
        f"On Windows 11 with {logical} logical processors, the same Alpine x86-64 ISO (SHA-256 `{m['iso']}`, kernel `{a[0]['kernel_version']}`) ran one VM at a time. Each used one vCPU, 384 MiB of guest RAM, a 128 MiB graphics setting, BIOS, a 1 GiB dynamic SATA disk, optical boot and no network. Available physical RAM at launch ranged from {min(d['free'] for d in attempts)} to {max(d['free'] for d in attempts)} MiB. Cache, power, background work and Windows scheduling were uncontrolled.",'',
        f"* SandVisor used QEMU {a[0]['version']}, WHPX only, Q35, qcow2, QXL and the Linux qxl driver. QXL has a separate 64 MiB primary region. Testing ran with the GUI and remote display disconnected.",
        f"* VirtualBox {b[0]['version']} used VBoxHeadless, NEM on the Microsoft hypervisor, PIIX3 with Intel AHCI, VDI, VMSVGA and vmwgfx, with 3D disabled. Engine logs contain the NEM selection. The different chipset, disk format, device model, driver and host cache policy are part of each stack.",'',
        '## Measurement definitions','',
        '* Launch time starts immediately before creating the engine process. It includes the engine, firmware, optical loader and Linux up to the first serial SV READY marker after driver initialization. It excludes library setup, disk creation and desktop login. Serial polling is nominally 50 ms. The guest clock starts later.',
        '* Linux memory uses MemTotal minus MemAvailable. The steady value uses the median five-second tick. Each BAR span is a resource length from guest PCI sysfs. See the separate [graphics tests](graphics.md) for coverage.',
        f"* Windows samples were taken approximately twice per second. For the steady values the window is ready + 15 s to ready + {m['seconds']-15} s. Resident and private numbers are medians in that window. Peak is over the whole run. QEMU is one process. VirtualBox sums the VBoxHeadless parent and descendants. Shared pages can count more than once. Services, kernel, hypervisor, the control programs and caches outside those processes are excluded. These are process counters, not total system cost.",
        f"* CPU is the time-weighted process CPU delta divided by elapsed time and {logical} logical processors. One saturated logical processor is roughly {100/logical:.2f}%. Estimated CPU cost per 100 rounds divides that steady CPU rate by the full stress phase's guest rounds per second. Clock differences, process accounting and virtualization work outside the measured processes limit interpretation. No bare-metal comparison was made.",
        '* Each graphics run wrote 160 full 800 × 600 32-bit frames in Linux, with a memory barrier and successful DRM dirty submission per frame. Timing ends after submission. All 1,440,000 final RGB channel values matched a separately generated pattern in every captured host frame. Only the final image was verified. MPix/s does not measure scanout, vsync or accelerated 3D.',
        '* Storage wrote 64 one-MiB blocks with direct guest I/O and a final fdatasync on a new, marker-checked disk. Reads verify every 32-bit word. Filesystem cache is bypassed in the guest. Host cache, image metadata and controller behavior can still affect the result. This small sequential test does not estimate SSD capability or random IOPS.',
        f"* Each stress round fills and verifies a 16 MiB buffer. Across {sum(d['seconds'] for d in attempts):.1f} guest seconds, {sum(d['rounds'] for d in attempts):,} rounds completed with zero reported mismatches. Each VM powered down. This is short-duration validation. Long-term stability, Windows guests and the Ryzen desktop remain unmeasured here.",'',
        '## Traceability','',
        'Each row links to the serial output and raw host samples. Sibling files contain the actual capture and engine settings.','',
        '| Trial | Engine | Ready (s) | Load rounds | Read + verify (MiB/s) |','|---|---|---:|---:|---:|']
    for i,d in enumerate(attempts):
        base='../evidence/'+d['path']
        output.append(f"| [{i+1}]({base}/serial.log) | [{d['platform']}]({base}/run.json) | {d['boot']:.3f} | {d['rounds']} | {d['read']:.2f} |")
    output+=['','The earlier [paired run](../evidence/series-paired-60.json) had a pre-boot VirtualBox registration failure during back-to-back launches. It was excluded in full. The harness now waits for the previous VBoxSVC instance to exit and verifies the private profile before boot. Pilot and graphics-only runs do not enter these medians.','']
    (D/(name+'.md')).write_text('\n'.join(output),encoding='utf-8')
    print('\n'.join(output[:22]))
if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('--series',default='balanced-60')
    ap.add_argument('--logical',type=int,default=14,help='Logical processor count of the benchmark host')
    args=ap.parse_args()
    if not args.series.replace('-','').isalnum() or args.logical<=0:ap.error('Invalid argument')
    build(args.series,args.logical)
