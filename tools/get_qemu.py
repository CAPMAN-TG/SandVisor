"""Download the pinned Windows build linked from qemu.org, verify, extract locally. No installer."""
import hashlib,os,subprocess,shutil
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
URL="https://qemu.weilnetz.de/w64/qemu-w64-setup-20261218.exe"
SHA512="ce9e978ccf715a9cb987c7097ce7e99eb60567af771672eb215895943e89e3e0fa86dafa21394cd4dcfcb9b3f796515c43daa3dd1bef8983917bcc0466a6d2c8"
SIZE=199224856
STORE=ROOT/'.work'
CACHE=STORE/'qemu-win.exe'
SEVEN=Path(os.environ.get('ProgramFiles',r'C:\Program Files'))/'7-Zip/7z.exe'
def part(pair):
    offset,end=pair
    file=STORE/f'qemu-{offset}.part'
    if not file.exists() or file.stat().st_size!=end-offset:
        subprocess.run(['curl.exe','-fsSL','--retry','4','--connect-timeout','30','--max-time','500','--range',f'{offset}-{end-1}','--output',file,URL],check=True)
    if file.stat().st_size!=end-offset: raise ValueError('HTTP range was not honored')
    print('Downloaded',offset,end,flush=True)
    return file
def main():
    STORE.mkdir(exist_ok=True)
    size=CACHE.stat().st_size if CACHE.exists() else 0
    stride=8*1024*1024
    spans=[(p,min(SIZE,p+stride)) for p in range(size,SIZE,stride)]
    with ThreadPoolExecutor(5) as pool:
        for f in pool.map(part,spans):
            with CACHE.open('ab') as dst,f.open('rb') as src: shutil.copyfileobj(src,dst)
            f.unlink()
    with CACHE.open('rb') as fp:
        if hashlib.file_digest(fp,'sha512').hexdigest()!=SHA512:
            raise ValueError('QEMU digest mismatch, discard .work/qemu-win.exe and retry')
    print('Verified',SHA512,flush=True)
    dest=STORE/'qemu'
    if dest.exists(): raise FileExistsError('Already extracted. Use a fresh build directory.')
    subprocess.run([SEVEN,'x',CACHE,'-o'+str(dest),'-y','-bso0'],check=True)
    subprocess.run([dest/'qemu-system-x86_64.exe','--version'],check=True)
if __name__=='__main__': main()
