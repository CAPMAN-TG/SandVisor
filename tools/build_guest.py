"""Build a BIOS/EFI, offline, RAM-root Linux ISO using Alpine's published kernel and initramfs."""
import sys, os, hashlib, gzip, subprocess, io, tarfile
from pathlib import Path
ROOT = Path(__file__).resolve().parents[1]
GPU_TOOLS='--graphics' in sys.argv
INTEGRATION='--integrated' in sys.argv
if GPU_TOOLS and INTEGRATION:raise ValueError('Choose only one image variant')
CACHE = ROOT/'.work'
sys.path.insert(0,str(CACHE/'py'))
import pycdlib
os.chdir(ROOT)
MEDIA = ROOT/'media'
MEDIA.mkdir(exist_ok=True)
KREL='7.3.9-0-virt'
IMAGE='alpine-virt-3.25.1-x86_64.iso'
SHA='898a1dbca84095f8d154feb34c190d2e7d0c158057bf4013b41b666212d57352'
src=CACHE/IMAGE
if not src.exists():
    subprocess.run(['curl.exe','-fsSL','--retry','3','-o',src,'https://dl-cdn.alpinelinux.org/alpine/v3.25/releases/x86_64/'+IMAGE],check=True)
with src.open('rb') as f:
    if hashlib.file_digest(f,'sha256').hexdigest()!=SHA: raise ValueError('Unexpected Alpine media digest')
iso=pycdlib.PyCdlib()
iso.open(str(src))
def source(file):
    buf=io.BytesIO()
    iso.get_file_from_iso_fp(buf,rr_path='/'+file)
    return buf.getvalue()
squash=CACHE/'guest-modloop'
squash.write_bytes(source('boot/modloop-virt'))
mdir=CACHE/'alpine-modules'
seven=Path(os.environ['ProgramFiles'])/'7-Zip/7z.exe'
if not (mdir/'modules'/KREL/'modules.dep').is_file() or '--refresh-modules' in sys.argv:
    subprocess.run([seven,'x','-y','-bso0',f'-o{mdir}',squash,'modules/*/modules.dep','modules/*/kernel/*'],check=True)
modules=mdir/'modules'/KREL
deps={line.split(':')[0]:line.split(':')[1].split() for line in (modules/'modules.dep').read_text().splitlines()}
by_name={Path(name).stem:name for name in deps}
entries={}
def mod(name):
    path=by_name[name]
    for child in deps[path]: mod(Path(child).stem)
    entries[name]=(modules/path).read_bytes()
cards=['qxl','virtio-gpu'] if INTEGRATION or GPU_TOOLS else ['virtio-gpu','qxl']
for m in ['sd_mod','button','evdev','vmwgfx','vboxvideo','bochs',*cards,'ext4','qemu_fw_cfg']:
    mod(m)
if GPU_TOOLS:
    for m in ('sr_mod','isofs'):mod(m)
if INTEGRATION:
    for m in ('xhci-pci','usbhid','hid-generic'):mod(m)
zig=os.environ.get('ZIG',str(CACHE/'zig-x86_64-windows-0.15.2/zig.exe'))
subprocess.run([zig,'cc','-target','x86_64-linux-musl','-O2','-static','-Wall','-Wextra','-Werror','-s','-o',CACHE/'svlab','guest/svlab.c'],
    env={**os.environ,'ZIG_GLOBAL_CACHE_DIR':str(CACHE/'zig-cache'),'ZIG_LOCAL_CACHE_DIR':str(CACHE/'zig-local')},check=True)

# Concatenate a second 'newc' archive so the stock kernel unpacks our test init last.
overlay=bytearray()
ino=20000
def add(name,content=b'',mode=0o100644):
    global ino
    ino+=1
    path=name.encode()+b'\0'
    overlay.extend(b'070701'+''.join('%08x'%x for x in
        (ino,mode,0,0,1,0,len(content),0,0,0,0,len(path),0)).encode()+path)
    overlay.extend(b'\0'*(-len(overlay)%4))
    overlay.extend(content)
    overlay.extend(b'\0'*(-len(overlay)%4))
add('sv',mode=0o40755)
mini=CACHE/'alpine-minirootfs-3.25.1-x86_64.tar.gz'
if not mini.exists():
    subprocess.run(['curl.exe','-fsSL','--retry','3','-o',mini,'https://dl-cdn.alpinelinux.org/alpine/v3.25/releases/x86_64/'+mini.name],check=True)
if hashlib.sha256(mini.read_bytes()).hexdigest()!='b1382140c8e6c1b83d2aa7a1e2f1ea96d049110e9e75f79ea64af63ec0fa5a53':
    raise ValueError('Unexpected Alpine rootfs')
add('sv/alpine.tgz',mini.read_bytes())
add('sv/lab-init',(ROOT/'guest/lab-init').read_bytes().replace(b'\r\n',b'\n'),0o100755)
for package in ('e2fsprogs-1.47.4-r0','e2fsprogs-libs-1.47.4-r0','libblkid-2.42.4-r3',
                'libcom_err-1.47.4-r0','libuuid-2.42.4-r3','libeconf-0.8.8-r0'):
    with tarfile.open(fileobj=io.BytesIO(source('apks/x86_64/'+package+'.apk')),mode='r:gz',ignore_zeros=True) as ar:
        for t in ar:
            if t.name=='sbin/mke2fs': add('sv/mke2fs',ar.extractfile(t).read(),0o100755)
            if t.name=='etc/mke2fs.conf': add(t.name,ar.extractfile(t).read())
            if t.name.startswith('usr/lib/lib') and '.so.' in t.name and not t.name.startswith('usr/lib/libss'):
                if t.issym(): add(t.name,t.linkname.encode(),0o120777)
                elif t.isfile(): add(t.name,ar.extractfile(t).read())
for name,data in entries.items(): add('sv/'+name+'.ko',data)
add('sv/modules',''.join(f'/sv/{s}.ko\n' for s in entries).encode())
add('svlab',(CACHE/'svlab').read_bytes(),0o100755)
start=(ROOT/'guest/init').read_bytes().replace(b'\r\n',b'\n')
if GPU_TOOLS:
    start=start.replace(b'/svlab ready\n',b'/svlab ready\nexec /sv/gpu-init\n')
if INTEGRATION:
    subprocess.run([zig,'cc','-target','x86_64-linux-musl','-O2','-static','-Wall','-Wextra','-Werror','-s',
        '-o',CACHE/'surfaces','guest/surfaces.c'],env={**os.environ,'ZIG_GLOBAL_CACHE_DIR':str(CACHE/'zig-cache'),
        'ZIG_LOCAL_CACHE_DIR':str(CACHE/'zig-local')},check=True)
    add('sv/surfaces',(CACHE/'surfaces').read_bytes(),0o100755)
    start=start.replace(b'/svlab ready\n',b'/svlab ready\nif [ "$mode" = surfaces ]; then $bb mount -t debugfs -o ro debugfs /sys/kernel/debug; /sv/surfaces || status=1; fi\n')
add('init',start,0o100755)
if GPU_TOOLS:
    from build_renderer import payload
    attach=payload(add,zig)
add('TRAILER!!!',mode=0)
archive=source('boot/initramfs-virt')+gzip.compress(overlay,compresslevel=6,mtime=0)
out=pycdlib.PyCdlib()
# The stock Alpine EFI loader locates its GRUB configuration by this label.
out.new(interchange_level=3,rock_ridge='1.09',vol_ident='alpine-virt 3.25.1 x86_64',app_ident_str='SANDVISOR LAB')
if GPU_TOOLS:attach(out)
def put(path,rr,data):
    out.add_fp(io.BytesIO(data),len(data),iso_path='/'+path+';1',rr_name=rr)
common='console=tty0 console=ttyS0,115200n8 quiet loglevel=3 panic=0 printk.time=1'
put('ISOLINUX.BIN','isolinux.bin',source('boot/syslinux/isolinux.bin'))
put('LDLINUX.C32','ldlinux.c32',source('boot/syslinux/ldlinux.c32'))
put('ISOLINUX.CFG','isolinux.cfg',f'SERIAL 0 115200\nPROMPT 0\nTIMEOUT 1\nDEFAULT lab\nLABEL lab\n  KERNEL /vmlinuz\n  INITRD /initrd.gz\n  APPEND {common}\n'.encode())
put('VMLINUZ','vmlinuz',source('boot/vmlinuz-virt'))
put('INITRD.GZ','initrd.gz',archive)
out.add_directory('/BOOT',rr_name='boot')
out.add_directory('/BOOT/GRUB',rr_name='grub')
out.add_directory('/EFI',rr_name='efi')
out.add_directory('/EFI/BOOT',rr_name='boot')
put('BOOT/GRUB/GRUB.CFG','grub.cfg',f'set timeout=0\nmenuentry "SandVisor Linux" {{\n linux /vmlinuz {common}\n initrd /initrd.gz\n}}\n'.encode())
put('EFI/BOOT/BOOTX64.EFI','bootx64.efi',source('efi/boot/bootx64.efi'))
put('EFI.IMG','efi.img',source('boot/grub/efi.img'))
out.add_eltorito('/ISOLINUX.BIN;1',bootcatfile='/BOOT.CAT;1',rr_bootcatname='boot.cat',boot_load_size=4,boot_info_table=True)
out.add_eltorito('/EFI.IMG;1',efi=True)
out.add_isohybrid(mbr_id=0x53564c31,efi=True)
dest=MEDIA/('SandVisor-Graphics.iso' if GPU_TOOLS else 'SandVisor-Integrated.iso' if INTEGRATION else 'SandVisor-Linux.iso')
out.write(str(dest))
out.close()
iso.close()
print(dest, dest.stat().st_size, hashlib.sha256(dest.read_bytes()).hexdigest())
