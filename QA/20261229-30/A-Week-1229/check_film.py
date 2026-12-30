"""Check a single uncut recording, including decoder count and original frame order."""
from pathlib import Path
import hashlib,csv,json,re,subprocess,sys
from PIL import Image, ImageStat
build,take,route=sys.argv[1:]
root=Path(__file__).resolve().parent/build
d=root/take
frames=d/'frames'
movie=d/(take+'.mp4')
def read(p):return p.read_text(encoding='utf-8-sig',errors='replace').strip()
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
assert read(d/'exit.txt')=='0'
log=read(d/'player.log')
sha=read(root/'base.txt')
assert len(sha)==40 and sha in log and ('[A-Record] '+sha+' input=') in log
count,=re.findall(r'^\[A-Record\] PASS frames=(\d+) errors=0 reason=done',log,re.M)
with (frames/'frames.tsv').open(encoding='utf-8-sig',newline='') as f: data=list(csv.DictReader(f,delimiter='\t'))
assert int(count)==len(data)==len(list(frames.glob('*.jpg')))
events=[]
for i,row in enumerate(data):
    assert int(row['image'])==i and int(row['unityFrame'])==i+int(data[0]['unityFrame'])
    assert (frames/f'{i:06}.jpg').stat().st_size>1000
    if i and route!='cut':
        delta=float(row['fixedTime'])-float(data[i-1]['fixedTime'])
        assert abs(delta-.02)<.00001,(i,delta)
    if not i or row['phase']!=data[i-1]['phase']:
        events.append(dict(row,seconds=i/50))
        with Image.open(frames/f'{i:06}.jpg') as image:
            assert min(image.size)>=700 and max(ImageStat.Stat(image).stddev)>8,(i,'empty')
phases=[r['phase'] for r in events]
if route=='cut':
    assert 'cut complete=True' in log and phases[-1]=='end'
else:
    assert '[E50Demo] PASS route='+route+' ' in log
    markers=['denied','drive','turn','approach','docked','order','confirmed','regrip','reverse','departed','complete']
    assert sorted(markers,key=phases.index)==markers
    if route in ('L','retry'):
        assert phases.count('half')==phases.count('order')==(2 if route=='retry' else 1)
        assert phases.index('wrong-item')<phases.index('half')<phases.index('toast')<phases.index('confirmed')
    if route=='retry':
        assert phases.index('half')<phases.index('escape')<phases.index('repark')<phases.index('order',phases.index('order')+1)
    if route=='K':assert phases.index('blocked')<phases.index('push')<phases.index('cup')
ff='C:/Program Files/PsychoPy/share/ffpyplayer/ffmpeg/bin/ffprobe.exe'
m=json.loads(subprocess.check_output([ff,'-v','error','-count_frames','-show_entries','stream=width,height,r_frame_rate,nb_read_frames,codec_name,duration','-of','json',str(movie)]))
stream,=m['streams']
assert stream['codec_name']=='h264' and int(stream['nb_read_frames'])==len(data)
assert stream['r_frame_rate']=='50/1' and abs(float(stream['duration'])-len(data)/50)<.021
details=dict(sha=sha,build=build,route=route,source='ADL preset' if route=='cut' else 'SyntheticMouse',stream=stream,mp4_sha256=digest(movie),tsv_sha256=digest(frames/'frames.tsv'),log_sha256=digest(d/'player.log'),events=events)
(d/'film.json').write_text(json.dumps(details,indent=2,ensure_ascii=False),encoding='utf8')
print(take,stream,phases)
