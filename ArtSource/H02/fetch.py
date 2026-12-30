"""Fetch ONLY the explicitly allowlisted Vitruvian inputs used by this project."""
import argparse, concurrent.futures, hashlib, json, re, time
from pathlib import Path
from urllib.request import urlopen
from urllib.parse import quote

ROOT = Path(__file__).resolve().parents[2]
MANIFEST = json.loads((ROOT / 'Tools/H02/Sources.json').read_text(encoding='utf8'))
COMMIT = MANIFEST['vitruvian']['commit']
assert re.fullmatch(r'[0-9a-f]{40}',COMMIT)
def verify(data,digest):
    if hashlib.sha256(data).hexdigest() != digest:
        raise ValueError('SHA-256 mismatch')
    return data

def fetch(item):
    path, digest = item['file'], item['sha256']
    target = (dest/path).resolve()
    if not target.is_relative_to(dest):
        raise ValueError(path)
    if target.is_file():
        verify(target.read_bytes(),digest)
        return
    if args.verify:
        raise FileNotFoundError(path)
    suffix = '/Upliner/CharMorph-Vitruvian/'+COMMIT+'/'+quote(path)
    for trial in range(3):
        try:
            with urlopen('https://raw.githubusercontent.com'+suffix,timeout=80) as stream:
                data = stream.read()
            if data.startswith(b'version https://git-lfs.'):
                if 'oid sha256:'+digest not in data.decode().splitlines():
                    raise ValueError('Unrecognized LFS object '+path)
                with urlopen('https://media.githubusercontent.com/media'+suffix,timeout=180) as stream:
                    data = stream.read()
            verify(data,digest)
            break
        except OSError:
            if trial==2:raise
            time.sleep(2**trial)
    target.parent.mkdir(exist_ok=True,parents=True)
    with target.open('xb') as f:
        f.write(data)
    print(path,flush=True)

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder',type=Path)
    parser.add_argument('--verify',action='store_true',help='Check existing inputs offline')
    args=parser.parse_args()
    dest=args.folder.resolve()
    if dest.is_relative_to(ROOT):raise ValueError('Keep upstream files outside this repository')
    entries=MANIFEST['vitruvian']['files']
    with concurrent.futures.ThreadPoolExecutor(4) as pool:
        list(pool.map(fetch,entries))
    print('Verified',len(entries),'inputs at',COMMIT)
