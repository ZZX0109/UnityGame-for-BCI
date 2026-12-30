from pathlib import Path
from zipfile import ZipFile
import re,sys,json,subprocess,hashlib,datetime
out=Path(__file__).resolve().parent
root=out.parents[1]
def cmd(*args):
 return subprocess.run(args,cwd=root,capture_output=True,check=True).stdout.decode('utf8','replace')
aapt=Path("D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Data/PlaybackEngines/AndroidPlayer/SDK/build-tools/34.0.0/aapt.exe")
files=sorted(Path(s).resolve() for s in cmd('rg','--files','-uu','-g','*.apk','-g','!Library','-g','!Temp','-g','!.git','-g','!PackageCache','-g','!app-debug.apk','.','D:/NeuralifeQA').splitlines())
with (out/'manifest.ndjson').open('x',encoding='utf8')as f:
 for apk in files:
  row=dict(path=apk.as_posix(),size=apk.stat().st_size,mtime=str(datetime.datetime.fromtimestamp(apk.stat().st_mtime)))
  try:
   with apk.open('rb')as stream:
    h=hashlib.sha256()
    for block in iter(lambda:stream.read(1<<20),b''):h.update(block)
    row['sha256']=h.hexdigest()
   badging=cmd(str(aapt),'dump','badging',str(apk))
   row.update(dict(re.findall(r"(\w+)='([^']*)'",badging.splitlines()[0])))
   row['label']=next(iter(re.findall(r"application-label:'([^']*)'",badging)),None)
   with ZipFile(apk) as z:
    row['arm64']='lib/arm64-v8a/libunity.so' in z.namelist()
    if 'assets/bin/Data/globalgamemanagers' in z.namelist():
     m=z.read('assets/bin/Data/globalgamemanagers')
     row['scenes']=[s.decode('utf8','replace') for s in sorted(set(re.findall(rb'Assets/[\w./ \\-]{1,180}\.unity',m)))]
     row['engine']=m[48:90].split(b'\0')[0].decode('ascii','replace')
  except Exception as e:
   row['error']=str(e)
  f.write(json.dumps(row,ensure_ascii=False)+'\n');f.flush()
print(len(files))
