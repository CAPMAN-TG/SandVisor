"""Stage an already verified local QEMU distribution. Never executes an installer."""
from pathlib import Path
import bz2,hashlib,shutil,subprocess
from get_qemu import ROOT,STORE,SHA512,CACHE
src=STORE/'qemu'
dst=ROOT/'runtime/qemu'
with CACHE.open('rb') as f:
    if hashlib.file_digest(f,'sha512').hexdigest()!=SHA512:raise ValueError('Unexpected engine download')
dst.mkdir(exist_ok=True,parents=True)
for mask in ('*.dll','qemu-system-x86_64.exe','qemu-img.exe','qemu-io.exe','COPYING*','README.rst','VERSION'):
    for file in src.glob(mask):shutil.copy2(file,dst/file.name)
for name in ('lib','share'):
    shutil.copytree(src/name,dst/name,dirs_exist_ok=True)
# The 11.2.0 package's x86 firmware descriptor requests this 528 KiB
# EDK2 template, absent from that build. Take a pinned, blank OVMF store.
varfile=STORE/'edk2-102-vars.bz2'
if not varfile.exists():
    subprocess.run(['curl.exe','-fsSL','-o',varfile,'https://raw.githubusercontent.com/qemu/qemu/v10.2.0/pc-bios/edk2-i386-vars.fd.bz2'],check=True)
data=bz2.decompress(varfile.read_bytes())
if hashlib.sha256(data).hexdigest()!='5d2ac383371b408398accee7ec27c8c09ea5b74a0de0ceea6513388b15be5d1e':raise ValueError('Unexpected UEFI template')
(dst/'share/edk2-i386-vars.fd').write_bytes(data)
subprocess.run([dst/'qemu-system-x86_64.exe','--version'],check=True)
