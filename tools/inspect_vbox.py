"""Read-only REA / VirtualBox inventory. No VM is opened or selected."""
from pathlib import Path
import subprocess, os, json, hashlib, argparse
root = Path(__file__).resolve().parents[1]
vbox = Path(os.environ["ProgramFiles"]) / 'Oracle/VirtualBox'
tool = Path(os.environ["LOCALAPPDATA"]) / 'Programs/REA/node_modules/rea-agents/scripts/rea.mjs'
def run(*args):
    return subprocess.check_output(args, text=True, encoding='utf-8', errors='replace').strip()
p=argparse.ArgumentParser()
p.add_argument('--reuse', action='store_true')
args=p.parse_args()
r = dict(version=run(vbox/'VBoxManage.exe','--version'), rea=run('node',tool,'--version'),
         command="inspect-pe-imports <file> --detail complete --no-retain --json",
         manual_sha256=hashlib.file_digest((vbox/'doc/UserManual.pdf').open('rb'),'sha256').hexdigest(),
         limits=[s.strip() for s in run(vbox/'VBoxManage.exe','list','systemproperties').splitlines() if 'video ram size' in s.lower()],
         files={})
for file in ['VBoxManage.exe','VBoxVMM.dll','VBoxDD.dll','VBoxC.dll','VBoxHeadless.dll']:
    dest = root/'.work'/('imports-'+file+'.json')
    dest.parent.mkdir(exist_ok=True)
    if not args.reuse:
        with dest.open('wb') as f:
            subprocess.run(['node',tool,'inspect-pe-imports',vbox/file,'--detail','complete','--no-retain','--json'],stdout=f,check=True)
    ev = json.loads(dest.read_bytes())
    n = ev['normalized_result']
    with (vbox/file).open('rb') as fp:
        if hashlib.file_digest(fp,'sha256').hexdigest()!=n['artifact']['sha256']:
            raise RuntimeError('Installation changed since REA ran')
    r['files'][file]=dict(evidence_id=ev['evidence_id'],artifact=n['artifact'],architecture=n['architecture'],
        coverage=n['coverage'],imports={dll['name']:[i.get('name') or i.get('ordinal') for i in dll['functions']] for dll in n['imports']})
(root/'research').mkdir(exist_ok=True)
(root/'research/rea-imports.json').write_text(json.dumps(r, indent=2)+'\n',encoding='utf-8')
print(r['version'],r['rea'],r['limits'],len(r['files']))
