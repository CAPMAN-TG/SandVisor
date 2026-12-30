"""Fetch the stock offline installer, without running anything on the host."""
from pathlib import Path
import hashlib, subprocess
root=Path(__file__).resolve().parents[1]
name='alpine-extended-3.25.1-x86_64.iso'
digest='13aafcc944ad8d6a57c1ebc1b1c732f898cf7a32a093109e06c58b665d110a08'
folder=root/'media'
folder.mkdir(exist_ok=True)
iso=folder/name
check=iso if iso.exists() else iso.with_suffix('.iso.partial')
if check!=iso:
    url='https://dl-cdn.alpinelinux.org/alpine/v3.25/releases/x86_64/'+name
    subprocess.run(['curl.exe','--fail','--silent','--show-error','--location','--retry','3',
                    '--proto','=https','--continue-at','-','--output',check,url],check=True)
with check.open('rb') as f:
    if hashlib.file_digest(f,'sha256').hexdigest()!=digest:
        raise SystemExit('Alpine Extended image digest mismatch. Check the original source and your cache.')
if check!=iso:check.rename(iso)
print(iso,digest)
