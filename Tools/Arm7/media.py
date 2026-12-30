"""Encode actual Unity render frames, with no audio, retouching or generated in-between images."""
import subprocess
import sys
from pathlib import Path
import imageio_ffmpeg
base=Path(sys.argv[1]).resolve()
source=base/sys.argv[2]
out=base/'Video'
out.mkdir(exist_ok=True)
ff=imageio_ffmpeg.get_ffmpeg_exe()
def group(prefix):
    return sorted(source.glob(prefix+'-???.png'))
def hold(name,n):
    return [source/(name+'.png')]*n
def movie(name,frames,rate):
    assert len(set(frames))>1
    with (out/(name+'.log')).open('w') as log:
        process=subprocess.Popen([ff,'-hide_banner','-y','-f','image2pipe','-framerate',str(rate),'-vcodec','png','-i','-',
            '-an','-vcodec','libx264','-threads','4','-preset','veryfast','-crf','17','-pix_fmt','yuv420p',
            '-movflags','+faststart',str(out/(name+'.mp4'))],stdin=subprocess.PIPE,stdout=log,stderr=log)
        for frame in frames:
            process.stdin.write(frame.read_bytes())
        process.stdin.close()
        assert process.wait()==0
    subprocess.run([ff,'-v','error','-xerror','-i',str(out/(name+'.mp4')),'-f','null','-'],check=True)
    print(name,len(frames))
models=sum([hold('model-'+str(i),15) for i in range(4)],[])
fingers=group('fingers')
thumb=group('thumb')
arm=group('arm')
both=group('both')
groups=group('groups')
layers=group('layers')
flow=group('flow')
assert [len(x) for x in (fingers,arm,both,groups,layers,flow)]==[96,50,42,63,40,56]
assert len(thumb) in (72,96)  # Original release and four-motion contact revision.
movie('assembly',models+hold('parts',18)+fingers+thumb+arm+both+flow,10)
movie('assistance',sum([hold('policy-'+str(i),22) for i in range(4)],[])+flow+hold('v2',25)+
      hold('without',26)+hold('support',26)+groups+hold('quality',25)+hold('missing',25)+hold('lost',25)+hold('restored',25),8)
for name,frames in [('index',fingers[:24]),('four-fingers',fingers),('thumb',thumb),('full-arm',arm),
                    ('bilateral',both),('groups',groups),('layers',layers),('flow',flow)]:
    movie(name,frames,8)
# Contact sheet from six stationary Unity cameras. Columns are bare / legacy / Hand39.
frames=[(base/sys.argv[3]/f'view-{station}-{mode}.png') for station in (0,1,2,3,8,9) for mode in (0,1,5)]
subprocess.run([ff,'-v','error','-y','-f','image2pipe','-vcodec','png','-i','-','-vf',
    'scale=620:-2,tile=3x6:padding=4:margin=4:color=0x29415e','-frames:v','1','-update','1',str(out/'contact-sheet.png')],
    input=b''.join(p.read_bytes() for p in frames),check=True)
