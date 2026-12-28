"""Restore the seven TianGong DEX visuals locally. No hardware transport."""
import hashlib
import json
import struct
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
from urllib.request import urlopen

URL = 'https://raw.githubusercontent.com/luckylhf/Tienkung_Dex_Model_All/01adf773a116709357e265b987664b4a0349bedd/'
ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'Assets/VirtualHand/Experiments/InspireG2/Resources'
DIGEST = '42689a4899a5c79bac1840b841f630d3e955dcfc2cc0102068910915cd7e4112'
NAMES = 'shoulder_pitch shoulder_roll shoulder_yaw elbow_pitch elbow_yaw wrist_pitch wrist_roll'.split()


def restore(cache):
    manifest = OUT / 'ArmModel.json'
    locked = json.loads(manifest.read_text()) if manifest.exists() else None
    def load(path, sha):
        file = cache / Path(path).name
        data = file.read_bytes() if file.exists() else urlopen(URL + path, timeout=90).read()
        if path.endswith('.urdf'):
            data = data.replace(b'\r\n', b'\n')
        if sha and hashlib.sha256(data).hexdigest() != sha:
            raise ValueError(path)
        if not file.exists():
            file.write_bytes(data)
        return data

    robot = ET.fromstring(load('urdf/tiangong3_inspire.urdf', DIGEST))
    hand = ET.fromstring(load('Inspire_RH5DG2/RH5DG2_R/urdf/RH5DG2_R.urdf',
                              '26b8f5f1584bd626fee00d7420880f00a8348532b0c3278559d8ce61a2096805'))
    def vec(o, field='xyz'):
        return list(map(float, o.get(field).split()))
    def origin(j):
        o = j.find('origin')
        return dict(p=vec(o), rpy=vec(o,'rpy'))

    arm, meshes = [], []
    parent = 'waist_pitch_link'
    for i, name in enumerate(NAMES):
        j = robot.find(f"joint[@name='{name}_r_joint']")
        link = j.find('child').get('link')
        if parent != j.find('parent').get('link') or j.get('type') != 'revolute':
            raise ValueError(name)
        visual = robot.find(f"link[@name='{link}']/visual")
        if any(origin(visual)['p'] + origin(visual)['rpy']):
            raise ValueError('unexpected mesh offset')
        path = visual.find('geometry/mesh').get('filename').split('/')[-1]
        mesh = load('meshes/'+path, locked['joints'][i]['sha'] if locked else None)
        if len(mesh) != 84 + 50 * struct.unpack_from('<I', mesh, 80)[0]:
            raise ValueError(path)
        meshes.append(mesh)
        limit = j.find('limit')
        arm.append(dict(name=j.get('name'), parent=parent, link=link, axis=vec(j.find('axis')),
                        **origin(j), lo=float(limit.get('lower')), hi=float(limit.get('upper')),
                        speed=float(limit.get('velocity')), sha=hashlib.sha256(mesh).hexdigest()))
        parent = link
    fh,hp,sp = [
        origin(next(j for j in x.findall('joint') if j.find('child').get('link') == child))
        for x,child in [(robot,'right_hand_base'), (robot,'right_hand_palm'), (hand,'right_hand_palm')]]
    config = dict(digest=DIGEST, joints=arm, fh=fh, hp=hp, sp=sp, bench=[-.48,.35,.28])
    if locked and config != locked:
        raise ValueError('configuration changed')
    if not locked:
        manifest.write_text(json.dumps(config,indent=2)+'\n',newline='\n')
    (OUT/'ArmGeometry.bytes').write_bytes(b''.join(meshes))
    print(len(arm), sum(map(len,meshes)),fh,hp,sp)


if __name__ == '__main__':
    folder = Path(sys.argv[1]) if len(sys.argv)>1 else ROOT/'Library/Tienkung'
    folder.mkdir(exist_ok=True, parents=True)
    restore(folder)
