"""Render only captions and the logged pointer. Each original camera frame is encoded once."""
from pathlib import Path
from PIL import Image
import csv,sys,math
take=Path(sys.argv[1])
route=sys.argv[2]
rev=(take.parent/'base.txt').read_text(encoding='utf-8-sig').strip()[:8]
folder=take/'frames'
with (folder/'frames.tsv').open(encoding='utf-8-sig',newline='') as f:frames=list(csv.DictReader(f,delimiter='\t'))
assert len(frames)>50 and all(int(r['image'])==i for i,r in enumerate(frames))
with Image.open(folder/'000000.jpg') as im:w,h=im.size
styles="""[Script Info]
ScriptType: v4.00+
PlayResX: %d
PlayResY: %d
ScaledBorderAndShadow: yes
WrapStyle: 2
[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Tag,Microsoft YaHei,22,&H00E1F886,&H00FFFFFF,&H00000000,&H00000000,-1,0,0,0,100,100,0,0,1,0,0,7,0,0,0,1
Style: Label,Microsoft YaHei,22,&H00F2F4F4,&H00FFFFFF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,0,0,7,0,0,0,1
Style: Text,Microsoft YaHei,32,&H00FFFFFF,&H00FFFFFF,&H00000000,&H00000000,-1,0,0,0,100,100,0,0,1,0,0,5,0,0,0,1
[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
"""%(w,h)
def stamp(i):
 cs=i*2
 return f'{cs//360000}:{cs//6000%60:02}:{cs//100%60:02}.{cs%100:02}'
events=[]
def event(i,j,style,text,layer=2):
 events.append(f'Dialogue: {layer},{stamp(i)},{stamp(j)},{style},,0,0,0,,{text}')
def pos(x,y):return r'{\pos(' + str(x)+','+str(y)+')}'
def rect(x,y,width,height):
 event(0,n,'Tag',pos(x,y)+r'{\p1\c&H221509&\alpha&H25&}'+f'm 0 0 l {width} 0 {width} {height} 0 {height}',0)
n=len(frames)
rect(0,0,w,58)
rect(0,h-76,w,76)
title={'L':'双件订单','B':'单杯订单','K':'推盒取杯','retry':'双件订单   /   取消与重开','cut':'切土豆   /   松手与落稳'}[route]
event(0,n,'Tag',pos(25,13)+'NEURALIFE    /    '+('ADL' if route=='cut' else 'E50')+'    ·    '+title)
source='双手预设回放' if route=='cut' else '虚拟车型未标定   ·   合成鼠标输入'
event(0,n,'Label',pos(w-24,13)+r'{\an9}'+source+'   /   '+rev)
start=0
def caption(r):
 return r['caption'].replace('{','').replace('}','').replace('\\','')
for i,row in enumerate(frames):
 if caption(row)!=caption(frames[start]):
  event(start,i,'Text',pos(w//2,h-39)+caption(frames[start]))
  start=i
 x,y=int(row['cursorX']),int(row['cursorY'])
 if min(x,y)>=0:
  color='2EB5FF' if row['held']=='1' else 'FFFFFF'
  outline=' '.join(('m' if k==0 else 'l')+f' {12+round(10*math.cos(k*math.pi/10))} {12+round(10*math.sin(k*math.pi/10))}' for k in range(21))
  event(i,i+1,'Tag',pos(x-12,y-12)+r'{\p1\bord3\3c&H241600&\c&H'+color+'&}'+outline,3)
event(start,n,'Text',pos(w//2,h-39)+caption(frames[start]))
(take/'overlay.ass').write_text(styles+'\n'.join(events)+'\n',encoding='utf-8-sig')
print('Captured',w,h,n,'frames',n/50,'seconds')
