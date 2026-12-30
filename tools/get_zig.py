"""Fetch only the optional cross compiler needed to rebuild the lab helper."""
import os,subprocess,hashlib
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
STORE=ROOT/'.work'
STORE.mkdir(exist_ok=True)
version='0.15.2'
name='zig-x86_64-windows-'+version
binary=STORE/'zig.zip'
if not binary.exists():
    subprocess.run(['curl.exe','-fsSL','--retry','3','--output',binary,
        f'https://ziglang.org/download/{version}/{name}.zip'],check=True)
with binary.open('rb') as f:
    if hashlib.file_digest(f,'sha256').hexdigest()!='3a0ed1e8799a2f8ce2a6e6290a9ff22e6906f8227865911fb7ddedc3cc14cb0c':
        raise ValueError('Unexpected compiler digest')
if not (STORE/name).exists():
    seven=Path(os.environ['ProgramFiles'])/'7-Zip/7z.exe'
    subprocess.run([seven,'x',binary,'-o'+str(STORE),'-y','-bso0'],check=True)
print(STORE/name/'zig.exe')
