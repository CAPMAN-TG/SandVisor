"""Resolve the Alpine test stack. Check repository signatures and each package before consuming it."""
import base64,hashlib,io,json,os,re,subprocess,sys,tarfile,zlib
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path,PurePosixPath
ROOT=Path(__file__).resolve().parents[1]
CACHE=ROOT/'.work'
sys.path.insert(0,str(CACHE/'py'))
from cryptography.hazmat.primitives import serialization,hashes
from cryptography.hazmat.primitives.asymmetric import padding
REPO='https://dl-cdn.alpinelinux.org/alpine/v3.25/main/x86_64/'
DIR=CACHE/'mesa'
DIR.mkdir(exist_ok=True)
def get(name,path):
    if not path.exists():
        subprocess.run(['curl.exe','-fsSL','--retry','3','--connect-timeout','25','--max-time','360','-o',path,REPO+name],check=True)
    return path.read_bytes()
rootfs=CACHE/'alpine-minirootfs-3.25.1-x86_64.tar.gz'
if hashlib.sha256(rootfs.read_bytes()).hexdigest()!='b1382140c8e6c1b83d2aa7a1e2f1ea96d049110e9e75f79ea64af63ec0fa5a53':
    raise ValueError('Unexpected Alpine keys source')
with tarfile.open(rootfs) as f:
    keys={Path(t.name).name:serialization.load_pem_public_key(f.extractfile(t).read()) for t in f if
        t.isfile() and t.name.startswith('./etc/apk/keys/') and t.name.endswith('.rsa.pub')}
def first(data):
    z=zlib.decompressobj(31)
    decoded=z.decompress(data)
    if not z.eof:raise ValueError('Truncated APK member')
    return decoded,z.unused_data
def trust(data,index=False):
    signature,signed=first(data)
    with tarfile.open(fileobj=io.BytesIO(signature),mode='r:') as f:
        entry=f.next()
        if not entry.name.startswith('.SIGN.RSA.'):raise ValueError('Unknown repository signature format')
        pub=keys[entry.name.removeprefix('.SIGN.RSA.')]
        signature=f.extractfile(entry).read()
    body,rest=first(signed)
    # Alpine v2 packages sign the compressed control member. Its signed
    # .PKGINFO authenticates the data member through the SHA-256 datahash.
    authenticated=signed if index else signed[:len(signed)-len(rest)]
    pub.verify(signature,authenticated,padding.PKCS1v15(),hashes.SHA1())
    with tarfile.open(fileobj=io.BytesIO(body),mode='r:') as f:
        if index:return f.extractfile('APKINDEX').read().decode()
        info=f.extractfile('.PKGINFO').read().decode()
    if 'datahash = '+hashlib.sha256(rest).hexdigest() not in info.splitlines():
        raise ValueError('Invalid Alpine package data hash')
    return rest
def fetch(item):
    name=item['P']+'-'+item['V']+'.apk'
    if not re.fullmatch(r'[a-zA-Z0-9+_~.-]+\.apk',name):raise ValueError('Invalid package name')
    blob=get(name,DIR/name)
    if len(blob)!=int(item['S']):raise ValueError('Unexpected package length '+name)
    trust(blob)
    return dict(name=name,sha256=hashlib.sha256(blob).hexdigest(),size=len(blob))
def run():
    idx=trust(get('APKINDEX.tar.gz',CACHE/'APKINDEX-main.tar.gz'),True)
    packages={}
    provides={}
    for row in idx.split('\n\n'):
        fields={line[0]:line[2:] for line in row.splitlines() if len(line)>2}
        if 'P' not in fields:continue
        name=fields['P'];packages[name]=fields
        for provide in fields.get('p','').split():
            provides.setdefault(provide.split('=')[0],name)
    closure=set()
    def add(name):
        dep=re.split(r'[<>=~]',name)[0]
        if dep.startswith('!') or dep in ['musl','musl-utils','so:libc.musl-x86_64.so.1','/bin/sh']:return
        key=dep if dep in packages else provides[dep]
        if key in closure or key=='musl':return
        closure.add(key)
        for v in packages[key].get('D','').split():add(v)
    for item in ('mesa-dri-gallium','mesa-egl','mesa-gl','mesa-gles','mesa-gbm','mesa-vulkan-virtio','vulkan-loader',
                 'vulkan-tools','vulkan-headers'):add(item)
    items=[packages[x] for x in sorted(closure)]
    print('Alpine packages',len(items),'download MiB',round(sum(int(i['S']) for i in items)/1048576,1),'disk MiB',round(sum(int(i['I']) for i in items)/1048576,1),flush=True)
    print(' '.join(sorted(closure)),flush=True)
    with ThreadPoolExecutor(3) as pool:
        result=list(pool.map(fetch,items))
    (DIR/'packages.json').write_text(json.dumps(result,indent=2),encoding='utf-8')
    print('Signatures and data hashes verified for',len(result),'packages.')
if __name__=='__main__':run()
