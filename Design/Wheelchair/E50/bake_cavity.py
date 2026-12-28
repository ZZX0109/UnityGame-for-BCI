"""Blender background utility: E50ModelExport GLB to per-vertex local occlusion.
Usage: blender -b --factory-startup -P bake_cavity.py -- E50.glb E50Cavity.bytes
Only for the rigid, uncompressed, y-up metre-scale GLB emitted by this project.
"""
import json
import struct
import sys
from math import sqrt, sin, cos
from pathlib import Path
from mathutils import Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree

def read_glb(path):
    data = path.read_bytes()
    length = struct.unpack_from('<I',data,12)[0]
    doc = json.loads(data[20:20+length])
    def read(index):
        a = doc['accessors'][index]
        view = doc['bufferViews'][a['bufferView']]
        off = 28+length+view['byteOffset']
        fmt = '<3f' if a['type']=='VEC3' else '<I'
        return list(struct.iter_unpack(fmt,data[off:off+view['byteLength']]))
    points, normals, faces, groups = [], [], [], []
    def visit(n, parent):
        node = doc['nodes'][n]
        x,y,z,w = node['rotation']
        tr = parent @ Matrix.LocRotScale(Vector(node['translation']), Quaternion((w,x,y,z)), Vector(node['scale']))
        if 'mesh' in node:
            m = doc['meshes'][node['mesh']]
            parts = m['primitives']
            offset = len(points)
            attr = parts[0]['attributes']
            points.extend(tr @ Vector(p) for p in read(attr['POSITION']))
            normals.extend((tr.to_3x3() @ Vector(p)).normalized() for p in read(attr['NORMAL']))
            groups.append((m['name'], offset, len(points)-offset))
            for part in parts:
                assert part['attributes']==attr
                it = iter(i+offset for i, in read(part['indices']))
                faces.extend(zip(it,it,it))
        for j in node.get('children',[]): visit(j,tr)
    visit(doc['scenes'][0]['nodes'][0],Matrix.Identity(4))
    return points, normals, faces, groups

def bake(source, dest):
    points, normals, faces, groups = read_glb(source)
    bvh = BVHTree.FromPolygons(points, faces, all_triangles=True)
    # Cosine-weighted Fibonacci distribution with short falloff. Never bake the
    # room, ground, human or directional lights into movable components.
    count = 36
    dirs = []
    for i in range(count):
        z = (i+.5)/count
        phi = i*2.39996323
        dirs.append((cos(phi)*sqrt(z),sin(phi)*sqrt(z),sqrt(1-z)))
    def shade(pos,n):
        if n.length_squared < .5: return 0
        u = n.orthogonal().normalized()
        v = n.cross(u)
        start = pos + n*.0006
        occlusion = 0
        for x,y,z in dirs:
            dist = bvh.ray_cast(start,u*x+v*y+n*z,.24)[3]
            if dist is not None:
                occlusion += (1-dist/.24)**2
        return round(255*occlusion/count)
    values = {}
    buf = bytearray(b'E5V2')
    for name, offset, size in groups:
        key = name.encode('utf8')
        buf.extend(struct.pack('<B',len(key))+key+struct.pack('<i',size))
        for j in range(offset,offset+size):
            group = (tuple(points[j]),tuple(normals[j]))
            if group not in values: values[group] = shade(points[j],normals[j])
            buf.append(values[group])
    dest.write_bytes(buf)
    print(len(groups),'parts',len(faces),'triangles',len(points),'vertices',len(buf),'bytes')

if __name__=='__main__':
    src, dst = sys.argv[sys.argv.index('--')+1:]
    bake(Path(src),Path(dst))
