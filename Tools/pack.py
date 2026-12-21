"""Build a deterministic UPM tarball with relative paths only."""
from pathlib import Path
import gzip,hashlib,tarfile,json
root=Path(__file__).resolve().parents[1]
package=root/'Package'
info=json.loads((package/'package.json').read_text())
sample=package/'Samples~/LocalReplay'
(sample/'intent.txt').write_bytes((root/'Examples/intent.csv').read_bytes())
ids={'LocalReplayDemo.cs':'c1f28a83c13a47fb89c40b91a70e742a','intent.txt':'c8c6c690aa09479f8893177bfe772351'}
seen=set()
for folder in [package,package/'Runtime',sample]:
    for file in ([sample] if folder==sample else [])+list(folder.iterdir()):
        if file.suffix=='.meta' or file.name.endswith('~'): continue
        rel=file.relative_to(package).as_posix()
        guid=ids.get(file.name,hashlib.sha256(('neuralife-sdk04/'+rel).encode()).hexdigest()[:32])
        assert guid not in seen
        seen.add(guid)
        meta=Path(str(file)+'.meta')
        text=f'fileFormatVersion: 2\nguid: {guid}\n'
        if file.is_dir(): text+='folderAsset: yes\n'
        if meta.exists():
            assert guid in meta.read_text(),meta
        else: meta.write_text(text,encoding='utf8',newline='\n')
out=root/'Dist'/(info['name']+'-'+info['version']+'.tgz')
out.parent.mkdir(exist_ok=True)
with out.open('wb') as fp,gzip.GzipFile(fileobj=fp,filename='',mode='wb',mtime=0) as gz,tarfile.open(fileobj=gz,mode='w') as tar:
    for f in sorted(package.rglob('*')):
        if not f.is_file(): continue
        assert not f.is_symlink() and f.suffix in {'.meta','.cs','.json','.unity','.txt','.asmdef','.md'},f
        if f.name=='LocalReplay.meta': continue
        item=tarfile.TarInfo('package/'+f.relative_to(package).as_posix())
        item.size=f.stat().st_size
        with f.open('rb') as source: tar.addfile(item,source)
print(out.name,hashlib.sha256(out.read_bytes()).hexdigest())
