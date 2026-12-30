"""Remove exporter workstation paths in FBX 7.4 metadata, preserving arrays verbatim."""
import re
import struct
from pathlib import Path

HEADER = struct.Struct('<IIIB')
EMPTY = bytes(HEADER.size)
ABS = re.compile(rb'S(.{4})((?:[a-zA-Z]:[\\/]|/)[^\0\r\n]*?\.(?:blend|png))',re.S)

def portable(path):
    path=Path(path)
    src=path.read_bytes()
    if not src.startswith(b'Kaydara FBX Binary') or struct.unpack_from('<I',src,23)[0]!=7400:
        raise ValueError('Expected Blender FBX 7400')
    out=bytearray(src[:27])
    replacements=[]
    def rel(match):
        size=struct.unpack('<I',match[1])[0]
        if size!=len(match[2]):return match[0]
        name=match[2].replace(b'\\',b'/').split(b'/')[-1]
        prefix=b'../Textures/' if name.endswith(b'.png') else b'../../../ArtSource/H02/'
        new=prefix+name
        replacements.append(name)
        return b'S'+struct.pack('<I',len(new))+new

    def node(offset):
        end,count,span,n=HEADER.unpack_from(src,offset)
        if not end:
            if src[offset:offset+HEADER.size]!=EMPTY:raise ValueError('Invalid null record')
            out.extend(EMPTY)
            return offset+HEADER.size
        offset+=HEADER.size
        tag=src[offset:offset+n]
        offset+=n
        props=src[offset:offset+span]
        if tag in (b'P',b'FileName',b'Filename',b'RelativeFilename',b'DocumentUrl',b'SrcDocumentUrl'):
            props=ABS.sub(rel,props)
        pos=len(out)
        out.extend(EMPTY+tag+props)
        offset+=span
        while offset<end:
            offset=node(offset)
        if offset!=end:raise ValueError('Invalid element boundary')
        HEADER.pack_into(out,pos,len(out),count,len(props),n)
        return offset
    offset=27
    while src[offset:offset+HEADER.size]!=EMPTY:
        offset=node(offset)
    offset=node(offset)
    # Blender writes a 16-byte marker followed by 1..16 zero bytes before the footer.
    out.extend(src[offset:offset+16])
    offset+=16
    pad=16-offset%16
    if src[offset:offset+pad]!=bytes(pad):raise ValueError('Unexpected FBX footer')
    out.extend(bytes(16-len(out)%16))
    out.extend(src[offset+pad:])
    if b'\\Users\\' in out or b'/home/' in out or b'/Users/' in out:
        raise ValueError('Check remaining absolute exporter paths')
    if replacements:
        path.write_bytes(out)
    return len(replacements)

if __name__=='__main__':
    import sys
    for name in sys.argv[1:]:
        print(Path(name).name,portable(name),'metadata paths changed')
