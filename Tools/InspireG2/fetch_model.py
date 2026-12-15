"""Run from project root to restore optional TianGong geometry from pinned, verified bytes."""
from pathlib import Path
from urllib.request import urlopen
from concurrent.futures import ThreadPoolExecutor
import json,hashlib,sys
from model import build
base='https://raw.githubusercontent.com/'
repo=base+'luckylhf/Tienkung_Dex_Model_All/01adf773a116709357e265b987664b4a0349bedd/'
right=repo+'Inspire_RH5DG2/RH5DG2_R/'
out=Path('Assets/VirtualHand/Experiments/InspireG2/Resources')
cache=Path('Library/RH5DG2-source')
def fetch(item):
    name,sha=item
    url={'LICENSE':repo+'LICENSE','package.xml':right+'package.xml','right.urdf':right+'urdf/RH5DG2_R.urdf',
        'config.yml':base+'MFIWO/xr_tele/2d8c6420b8520728c27dd75d5bc9f4ba913ab9ae/assets/RH5DG2/RH5DG2.yml'}.get(name,right+'meshes/'+name)
    if Path(name).name!=name:raise ValueError(name)
    f=cache/name
    if f.exists():raw=f.read_bytes()
    else:
        with urlopen(url,timeout=90) as res:raw=res.read()
    if hashlib.sha256(raw).hexdigest()!=sha:raise ValueError(name+' hash mismatch')
    if not f.exists():f.write_bytes(raw)
if __name__=='__main__':
    cache.mkdir(parents=True,exist_ok=True)
    with ThreadPoolExecutor(5) as pool:list(pool.map(fetch,json.loads((out/'G2Sources.json').read_text()).items()))
    sys.argv.append('--mesh')
    build(cache,out)
