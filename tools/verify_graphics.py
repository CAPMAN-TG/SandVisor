"""Verify completed display and graphics-memory experiments from raw logs, numbers and host RGB pixels."""
import sys,json,hashlib,csv,re
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'.work/py'))
from PIL import Image
E=ROOT/'evidence'
MIB=1<<20
SIZES=[128,256,512,1024,2048,4096]
def get(s,tag):
    line=next((l for l in s.splitlines() if l.startswith('SV '+tag+' ')),None)
    if not line:raise ValueError('missing '+tag)
    return {k:(int(v) if v.isdecimal() else v) for k,v in re.findall(r'(\w+)=([^\s]+)',line)}
def require(ok,what):
    if not ok:raise ValueError(what)
EXPECTED=bytes(v for y in range(600) for x in range(800) for v in (((x+159*5)^y)&255,(y+159)&255,188))
def goodframe(p):
    with Image.open(p/'frame.png') as im:
        actual=im.convert('RGB')
        return actual.size==(800,600) and actual.tobytes()==EXPECTED
def scan(p):
    s=(p/'serial.log').read_text(errors='replace')
    d=json.loads((p/'run.json').read_bytes())
    cfg=d['Settings']
    size=cfg['Video']
    require(cfg['Cpu']==1 and cfg['Memory']==384 and cfg['Accelerator']=='Whpx' and cfg['Network']=='Offline',p)
    require('SV COMPLETE rc=0' in s and 'Power down' in s and 'module_error' not in s and goodframe(p),p)
    require(get(s,'DRAW')['dirty_ok']==160 and get(s,'DRAW')['frames']==160,p)
    require(get(s,'DRIVER')['name']=='qxl' and get(s,'QXL')['surface_bytes']==4194304 and get(s,'QXL')['errors']==0,p)
    require(get(s,'PCI')['bar4']==size*MIB,p)
    rec=dict(path=p.name,video_mib=size,firmware=cfg['Firmware'],peak_process_mib=round(max(t['Resident'] for t in d['Samples'])/MIB,1),
        peak_private_mib=round(max(t['Private'] for t in d['Samples'])/MIB,1),min_free_mib=min(t['HostAvailable'] for t in d['Samples']))
    if 'SV BAR ' in s:
        bar=get(s,'BAR')
        require(bar['index']==4 and bar['bytes']==size*MIB and bar['errors']==0 and bar['stride_bytes'] in (4,65536),p)
        full=bar['stride_bytes']==4
        expected=size*MIB if full else 4*(size*MIB//65536+1)
        require(bar['covered']==expected,p)
        return rec|dict(test='full' if full else 'sampled',covered_bytes=bar['covered'],last=bar['last'])
    gem=get(s,'GEM objects='+str(get(s,'GEM')['planned']))
    before=get(s,'TTM stage=before')['surface_bytes']
    verified=get(s,'TTM stage=verified')['surface_bytes']
    mapped=get(s,'TTM stage=mapped')['surface_bytes']
    released=get(s,'TTM stage=released')['surface_bytes']
    require(gem['errors']==0 and verified==mapped==size*MIB,p)
    require(gem['allocation_bytes']+before==verified and released==before,p)
    return rec|dict(test='GEM',objects=get(s,'GEM')['planned'],occupied_bytes=before,pool_bytes=verified,
        allocated_bytes=gem['allocation_bytes'],pixel_bytes=gem['pixel_bytes'],covered_bytes=gem['checked_bytes'])
def presentation():
    for path in sorted(E.glob('screen-Virgl-*/present.png'),reverse=True):
        p=path.parent
        checks=(p/'check.txt').read_text(errors='replace')
        if not checks.rstrip().endswith('PASS') or 'SV PRESENT ' not in checks:continue
        s=(p/'serial.log').read_text(errors='replace')
        require('SV GL triangle_pixels=4032 errors=0 gl_error=0' in s and 'SV GL status=0' in s,p)
        require('SV FB name=qxldrmfb' in s and 'SV GPU shutdown' in s and 'Power down' in s,p)
        place=get(s,'PRESENT')
        left,top,edge=place['left'],place['top'],place['size']
        require(edge==320 and place['copy']=='fbdev',p)
        with Image.open(path) as im:
            rgb=im.convert('RGB')
            require((left,top)==((im.width-edge)//2,(im.height-edge)//2),p)
            pixels=rgb.load()
            # The 64 x 64 render target was vertically flipped and expanded 5x.
            # Ignore the diagonal, where the rasterizer's fill rule applies.
            errors=checked=0
            for y in range(edge):
                for x in range(edge):
                    if x//5==y//5:continue
                    checked+=1
                    expected=(0,255,0) if x//5<y//5 else (255,0,0)
                    if pixels[left+x,top+y]!=expected:errors+=1
            require(errors==0 and checked==100800,p)
        return dict(path=p.name,pixels=checked,mismatches=errors,png_sha256=hashlib.sha256(path.read_bytes()).hexdigest())
    raise ValueError('Missing completed VirGL presentation')
def collect():
    tiers=json.loads((E/'tiers-20261229-212854.json').read_bytes())
    cases=[E/case['path'] for case in tiers['runs'] if case['gpu']=='Qxl']
    cases.extend(sorted(E.glob('*-full-*')))
    cases.extend(sorted(E.glob('*-surfaces-*')))
    results=[];others=[]
    for p in cases:
        if not p.is_dir():continue
        try:results.append(scan(p))
        except (OSError,ValueError,StopIteration,KeyError) as e:others.append(p.name)
    checked={}
    for n in SIZES:
        bars=[x for x in results if x['video_mib']==n and x['test']!='GEM']
        drivers=[x for x in results if x['video_mib']==n and x['test']=='GEM']
        require(bars,n)
        checked[n]=dict(bar=max(bars,key=lambda t:t['covered_bytes']),driver=drivers[-1] if drivers else None)
    for n,case in checked.items():
        require(case['driver'] is not None and case['bar']['test']=='full',f'Missing full evidence for {n} MiB')
    shown=presentation()
    print('VirGL -> QXL',shown)
    (E/'graphics-verified.json').write_text(json.dumps(dict(selected=checked,presentation=shown,valid=results,other_attempts=others),indent=2),encoding='utf-8')
    for n,case in checked.items():
        bar=case['bar'];driver=case['driver']
        print(n,bar['test'],bar['covered_bytes'],driver['objects'] if driver else '-',driver['allocated_bytes'] if driver else '-',driver['peak_process_mib'] if driver else '-')
if __name__=='__main__':collect()
