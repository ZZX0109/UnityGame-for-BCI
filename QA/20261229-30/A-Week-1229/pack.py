"""Create a portable offline demo from the verified Windows folder and seven completed films."""
from pathlib import Path
from zipfile import ZipFile,ZIP_DEFLATED,ZIP_STORED
from urllib.parse import unquote
import hashlib,json,csv,re
r=Path(__file__).resolve().parent
b=r/'WinA3'
def read(p):return p.read_text(encoding='utf-8-sig').strip()
def digest(data):return hashlib.sha256(data).hexdigest()
sha=read(b/'base.txt')
assert sha=='106fce62647f4da84f4ae0628b7141caa86b888f'
assert digest((b/'Windows文件.csv').read_bytes())=='f09b4cdac3a33d2053ff65f75a6cbe773dd785480d7d23f69b74e195d4422b95'
base='Neuralife-WinA3-'+sha[:8]
out=r/(base+'.zip')
files={}
def add(f,expected=None):
 data=f.read_bytes()
 key=f.relative_to(r).as_posix()
 assert key not in files and (not expected or digest(data)==expected),key
 files[key]=f
with (b/'Windows文件.csv').open(encoding='utf-8-sig',newline='') as h:
 for rel,size,key in list(csv.reader(h))[1:]:add(b/rel,key)
with (b/'录像核对.csv').open(encoding='utf-8-sig',newline='') as h:
 movies=list(csv.reader(h))[1:]
assert len(movies)==7
for row in movies:
 name=row[0];p=b/name
 assert row[1]==sha and row[2]=='通过'
 add(p/(name+'.mp4'),row[-1])
 add(p/'poster.jpg')
 add(p/'film.json')
 if name!='Cut':add(p/'e50-events.csv')
for f in ('entry.json','Windows文件.csv','录像核对.csv','base.txt'):add(b/f)
entry=json.loads(read(b/'entry.json'))
assert len(entry['entries'])==7 and entry['build']==sha
for item in entry['entries'].values():
 if 'export' in item:add(b/item['export'])
for key,hashv in entry['captures'].items():add(b/'smoke'/key,hashv)
card=read(r/'演示卡.html')
card=re.sub(r'双击同目录的 <a href="[^"]+\.lnk">启动 Neuralife\.lnk</a>',r'解压后双击 <a href="WinA3/Windows/Neuralife.exe">WinA3/Windows/Neuralife.exe</a>',card)
assert 'lnk' not in card
watch=read(r/'演示回放.html')
watch=watch.replace('<a href="批次核对.csv">自动回归</a>','').replace('演示与验收.md','先读我.txt')
manual="""Neuralife · A 统一桌面演示   /   2026-12-29
可用回放说明。先完整解压到 Windows 本机。不要从压缩包内单独运行 EXE。

1  打开「演示卡.html」。双击 WinA3\\Windows\\Neuralife.exe，主页选 E50。F1 回主页，F5 重开。
2  打开「演示回放.html」可按事件观看。浏览器限制本地媒体时，直接双击 WinA3\\L01\\L01.mp4 和 WinA3\\Restart\\Restart.mp4。
3  WinA3\\Single、Box 和 Cut 分别是单杯、推盒和切土豆。L01、L02、L03 是同一版本连续三局。
4  整包以 Unity 2022.3.62f3c1 构建。清单和入口复核在 WinA3 目录内。全量开发日志与失败复现留在开发工作站。

自动结果仅覆盖本次软件仿真。E50 未标定，早餐为合成鼠标，切片为双手预设，七项 EX 为仿真入口检查。
人工操作、硬件与临床表现均未经验证。不要接入真实运动设备。
本地备份，仅供已获授权的演示环境使用。请保留 Windows 目录中的资源归属说明。

构建提交  """+sha+'\n'
files.update({'演示卡.html':card.encode('utf8'),'演示回放.html':watch.encode('utf8'),'先读我.txt':manual.replace('\n','\r\n').encode('utf-8-sig')})
for page in (card,watch):
 for ref in re.findall(r'href="([^"]+)"',page):
  assert unquote(ref) in files,ref
hashes={}
with ZipFile(out,'x',compression=ZIP_DEFLATED,compresslevel=4) as z:
 for key,src in sorted(files.items()):
  data=src if isinstance(src,bytes) else src.read_bytes()
  hashes[key]=digest(data)
  z.writestr(base+'/'+key,data,compress_type=ZIP_STORED if key.endswith(('.mp4','.png','.jpg','.gz')) else ZIP_DEFLATED)
 z.writestr(base+'/SHA256.txt',''.join(v+'  '+k+'\n' for k,v in hashes.items()))
with ZipFile(out) as z:
 assert z.testzip() is None and len(z.infolist())==len(hashes)+1
 for k,v in hashes.items():assert digest(z.read(base+'/'+k))==v,k
checksum=digest(out.read_bytes())
out.with_suffix('.zip.sha256').write_text(checksum+'  '+out.name+'\n',encoding='ascii')
print(out.name,len(hashes)+1,out.stat().st_size,checksum)
