"""Build optional, offline Mesa test ISO contents. Packages stay on CD until Linux needs a page."""
from pathlib import Path,PurePosixPath
from get_mesa import CACHE,DIR,ROOT
import hashlib,json,os,re,shutil,subprocess,tarfile
def payload(add,zig):
    links={}
    inc=DIR/'headers'
    blobs=DIR/'blobs'
    blobs.mkdir(exist_ok=True)
    repository=json.loads((DIR/'packages.json').read_bytes())
    for row in repository:
        package=DIR/row['name']
        with package.open('rb') as f:
            if hashlib.file_digest(f,'sha256').hexdigest()!=row['sha256']:raise ValueError(package)
        with tarfile.open(package,mode='r:gz',ignore_zeros=True,bufsize=131072) as tf:
            for member in tf:
                name=member.name
                if not name.startswith(('usr/lib/','usr/include/','usr/share/vulkan/icd.d/','usr/bin/vulkaninfo')):continue
                path=PurePosixPath(name)
                if '..' in path.parts or not re.fullmatch(r'[a-zA-Z0-9+/._-]+',name):continue
                if member.isfile():
                    if name.startswith('usr/include/'):
                        if not name.endswith('.h'):continue
                        dest=inc/path.relative_to('usr/include')
                        dest.parent.mkdir(exist_ok=True,parents=True)
                    else:
                        dest=blobs/hashlib.sha256(name.encode()).hexdigest()
                        links['/'+name]=dest
                    if not dest.exists() or dest.stat().st_size!=member.size:
                        with dest.open('wb') as f:shutil.copyfileobj(tf.extractfile(member),f)
                elif member.issym() and not name.startswith('usr/include/') and re.fullmatch(r'[a-zA-Z0-9+/._-]+',member.linkname):
                    links['/'+name]=member.linkname
    files=[]
    commands=[]
    for name,value in sorted(links.items()):
        if isinstance(value,Path):
            files.append(value)
            target=f'/cd/d{len(files):05d}'
        else:target=value
        commands.append(f'{target} {name}\n')
    add('sv/links',''.join(commands).encode())
    add('sv/gpu-init',(ROOT/'guest/gpu-init').read_bytes().replace(b'\r\n',b'\n'),0o100755)
    for test in ('glcheck','vkcheck'):
        args=[zig,'cc','-target','x86_64-linux-musl','-dynamic','-lc','-I',inc,'-O2','-s','-Wall','-Wextra','-Werror',
            '-o',CACHE/test,ROOT/'guest'/(test+'.c')]
        subprocess.run(args,env={**os.environ,'ZIG_GLOBAL_CACHE_DIR':str(CACHE/'zig-cache'),'ZIG_LOCAL_CACHE_DIR':str(CACHE/'zig-local')},check=True)
        add('sv/'+test,(CACHE/test).read_bytes(),0o100755)
    def attach(out):
        for i,value in enumerate(files,1):
            out.add_file(str(value),iso_path=f'/D{i:05d}.;1',rr_name=f'd{i:05d}')
    return attach
