"""Regenerate the UV contact anchors printed into ElenaGripContacts.cs.

Run from the wheelchair root. Pass Game04's ElenaHand_R.glb as the argument.
Only handles drive_fit.py's pinned Elena GLB and Blender binary FBX 7400.
Model attribution and CC BY-SA 4.0 terms: Elena.md.
"""
import collections
import hashlib
import json
import math
import struct
import sys
import zlib
from pathlib import Path


def weighted_uv(path):
    data = path.read_bytes()
    assert hashlib.sha256(data).hexdigest() == '3eb51d0b612fb4b5f3b63c9e32ac145be191abcfd38ca7d3c5cf4fe0a7ee2d58'
    size, = struct.unpack_from('<I',data,12)
    glb = json.loads(data[20:20+size])

    def values(i):
        a = glb['accessors'][i]
        view = glb['bufferViews'][a['bufferView']]
        fmt = '<'+dict(VEC2='2',VEC4='4')[a['type']]+{5121:'B',5123:'H',5126:'f'}[a['componentType']]
        start = 28+size+view.get('byteOffset',0)+a.get('byteOffset',0)
        stride = view.get('byteStride',struct.calcsize(fmt))
        return (struct.unpack_from(fmt,data,start+j*stride) for j in range(a['count']))

    attr = glb['meshes'][0]['primitives'][0]['attributes']
    joints = [glb['nodes'][j]['name'].partition('.')[0] for j in glb['skins'][0]['joints']]
    by_uv = collections.defaultdict(set)
    for (u,v), indices, weights in zip(*(values(attr[k]) for k in ('TEXCOORD_0','JOINTS_0','WEIGHTS_0'))):
        bone = joints[indices[weights.index(max(weights))]]
        by_uv[round(u,5),round(1-v,5)].add(bone)
    return by_uv


def right_mesh(path):
    # Follow just the required nodes. Imported Unity indices are *not* FBX indices.
    f = path.read_bytes()
    assert f[:20] == b'Kaydara FBX Binary  ' and struct.unpack_from('<I',f,23)[0] == 7400

    def nodes(offset):
        while True:
            end, count, length, n = struct.unpack_from('<IIIB',f,offset)
            if end == 0:
                return
            offset += 13
            props = offset+n
            yield f[offset:props], props, props+length
            offset = end

    def array(offset):
        fmt = {ord('d'):'d',ord('i'):'i'}[f[offset]]
        n, packed, length = struct.unpack_from('<III',f,offset+1)
        buf = f[offset+13:offset+13+length]
        return struct.unpack('<'+str(n)+fmt,zlib.decompress(buf) if packed else buf)

    objects = next(c for key,_,c in nodes(27) if key==b'Objects')
    mesh = next(c for key,p,c in nodes(objects)
                if key==b'Geometry' and b'Elena_R\x00' in f[p:c] and b'Mesh' in f[p:c])
    uv = next(c for key,_,c in nodes(mesh) if key==b'LayerElementUV')
    return {k:array(p) for root in (mesh,uv) for k,p,_ in nodes(root)
            if k in (b'UV',b'UVIndex',b'Vertices',b'PolygonVertexIndex')}


def anchors(path):
    weights = weighted_uv(path)
    mesh = right_mesh(Path('Assets/Neuralife/Wheelchair/Resources/ElenaDriveHands.fbx'))
    offsets = collections.defaultdict(list)
    for vi, ui in zip(mesh[b'PolygonVertexIndex'],mesh[b'UVIndex']):
        vi = ~vi if vi<0 else vi
        u,v = mesh[b'UV'][2*ui:2*ui+2]
        match = weights.get((round(u,5),round(v,5)))
        if not match or len(match)!=1:
            continue
        bone, = match
        # Drive grip centre in Blender coordinates. The cup spans -90 to +26 mm.
        x,y,z = mesh[b'Vertices'][3*vi:3*vi+3]
        if .709 < z < .825 and bone.endswith(('_01','_02','_03')):
            offsets[bone[:-3]].append((math.hypot(x-.270,y-.261), (x,y,z),u,v,bone))
    for finger in ('thumb','index','middle','ring','pinky'):
        candidates = sorted(offsets[finger])
        # Always include the distal pad, then cover the closest phalange surfaces.
        chosen = [next(v for v in candidates if v[-1].endswith('_03'))]
        for v in candidates:
            if all(math.dist(v[1],p[1])>.004 for p in chosen):
                chosen.append(v)
            if len(chosen)==8:
                break
        assert len(chosen)==8
        print(f'            // {finger} · closed gap {1000*candidates[0][0]-11:.2f} mm')
        for a,b in zip(chosen[::2],chosen[1::2]):
            print('            '+', '.join(f'new Vector2({u:.7f}f,{v:.7f}f)' for _,_,u,v,_ in (a,b))+',')


if __name__ == '__main__':
    anchors(Path(sys.argv[1]))
