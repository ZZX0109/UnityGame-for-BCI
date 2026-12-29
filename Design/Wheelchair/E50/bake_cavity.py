"""Blender background utility for the rigid, y-up GLB from E50ModelExport.
blender -b --factory-startup -P bake_cavity.py -- E50.glb E50Cavity.bytes
A JSON manifest is written beside the destination. Use a fresh output folder.
"""
import hashlib
import json
import struct
import sys
from math import sqrt, sin, cos
from pathlib import Path
from mathutils import Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree

SCHEMA = 'E5V3'
SURFACES = ['Textile', 'Rubber', 'Metal', 'Paint', 'Indicator', 'Polymer']
SAMPLES = 36
BIAS = .0006
DISTANCE = .24


def label(name):
    raw = name.encode('utf8')
    # BinaryWriter.Write(string) uses a 7-bit length. The generated part and
    # node names in this exporter are intentionally much shorter than 128 B.
    if len(raw) >= 128:
        raise ValueError('Unexpected long part name')
    return bytes([len(raw)]) + raw


def read_glb(data):
    length = struct.unpack_from('<I',data,12)[0]
    doc = json.loads(data[20:20+length])
    if [m['name'] for m in doc['materials']] != SURFACES:
        raise ValueError('Unexpected material order')
    def raw(index):
        a = doc['accessors'][index]
        view = doc['bufferViews'][a['bufferView']]
        off = 28+length+view['byteOffset']
        block = data[off:off+view['byteLength']]
        if len(block)!=a['count']*(12 if a['type']=='VEC3' else 4):
            raise ValueError('Unsupported accessor or truncated buffer')
        return block

    points, normals, faces, groups = [], [], [], []
    def visit(n, parent, chain):
        node = doc['nodes'][n]
        x,y,z,w = node['rotation']
        tr = parent @ Matrix.LocRotScale(Vector(node['translation']), Quaternion((w,x,y,z)), Vector(node['scale']))
        pose = node['translation']+node['rotation']+node['scale']
        chain += label(node['name']) + struct.pack('<10f',*(v or 0 for v in pose))
        if 'mesh' in node:
            m = doc['meshes'][node['mesh']]
            parts = m['primitives']
            offset = len(points)
            attr = parts[0]['attributes']
            pos, normal = raw(attr['POSITION']), raw(attr['NORMAL'])
            if len(pos)!=len(normal):
                raise ValueError('Bad normals')
            points.extend(tr @ Vector(p) for p in struct.iter_unpack('<3f',pos))
            normals.extend((tr.to_3x3() @ Vector(p)).normalized() for p in struct.iter_unpack('<3f',normal))
            count = len(points)-offset
            digest = hashlib.sha256(label(m['name'])+chain+struct.pack('<i',count))
            digest.update(pos)
            digest.update(normal)
            buckets = [b'']*len(SURFACES)
            for part in parts:
                slot = part['material']
                if buckets[slot] or part['attributes']!=attr:
                    raise ValueError('Expected one shared vertex array per part')
                indices = raw(part['indices'])
                if len(indices)%12:
                    raise ValueError('Incomplete triangle')
                buckets[slot] = indices
                for face in struct.iter_unpack('<3I',indices):
                    if max(face)>=count:
                        raise ValueError('Triangle outside part')
                    faces.append(tuple(i+offset for i in face))
            for indices in buckets:
                digest.update(struct.pack('<i',len(indices)//4))
                digest.update(indices)
            groups.append((m['name'],offset,count,digest.digest()))
        for j in node.get('children',[]): visit(j,tr,chain)
    visit(doc['scenes'][0]['nodes'][0],Matrix.Identity(4),b'')
    return points, normals, faces, groups


def bake(source, dest):
    import bpy
    manifest = dest.with_suffix('.manifest.json')
    if dest.exists() or manifest.exists():
        raise FileExistsError('Use a new destination to keep the previous bake')
    glb = source.read_bytes()
    points, normals, faces, groups = read_glb(glb)
    bvh = BVHTree.FromPolygons(points, faces, all_triangles=True)
    # Cosine-weighted Fibonacci distribution with short falloff. Never bake the
    # room, ground, human or directional lights into movable components.
    dirs = []
    for i in range(SAMPLES):
        z = (i+.5)/SAMPLES
        phi = i*2.39996323
        dirs.append((cos(phi)*sqrt(z),sin(phi)*sqrt(z),sqrt(1-z)))
    def shade(pos,n):
        if n.length_squared < .5: return 0
        u = n.orthogonal().normalized()
        v = n.cross(u)
        start = pos + n*BIAS
        occlusion = 0
        for x,y,z in dirs:
            dist = bvh.ray_cast(start,u*x+v*y+n*z,DISTANCE)[3]
            if dist is not None:
                occlusion += (1-dist/DISTANCE)**2
        return round(255*occlusion/SAMPLES)
    values = {}
    buf = bytearray(SCHEMA.encode('ascii')+struct.pack('<i',len(groups)))
    for name, offset, size, signature in groups:
        buf.extend(signature+struct.pack('<i',size))
        for j in range(offset,offset+size):
            group = (tuple(points[j]),tuple(normals[j]))
            if group not in values: values[group] = shade(points[j],normals[j])
            buf.append(values[group])
    buf.extend(hashlib.sha256(buf).digest())
    info = dict(schema=SCHEMA, blender=bpy.app.version_string,
                source=source.name, source_sha256=hashlib.sha256(glb).hexdigest(),
                script_sha256=hashlib.sha256(Path(__file__).read_bytes().replace(b'\r\n', b'\n')).hexdigest(),
                sampling='cosine-fibonacci', samples=SAMPLES, bias_m=BIAS, distance_m=DISTANCE,
                vertices=len(points), triangles=len(faces), materials=SURFACES,
                geometry_sha256=hashlib.sha256(b''.join(g[3] for g in groups)).hexdigest(),
                parts=[dict(name=n,vertices=s,sha256=h.hex()) for n,_,s,h in groups],
                output=dest.name, output_sha256=hashlib.sha256(buf).hexdigest())
    dest.write_bytes(buf)
    manifest.write_text(json.dumps(info,indent=2)+'\n', encoding='utf8')
    print(len(groups),'parts',len(faces),'triangles',len(points),'vertices',len(buf),'bytes')
    print('Geometry',info['geometry_sha256'])

if __name__=='__main__':
    src, dst = sys.argv[sys.argv.index('--')+1:]
    bake(Path(src),Path(dst))
