"""Encode silent, frame-indexed Unity captures. Only captions and layout are added."""
import csv,sys,subprocess,os
from pathlib import Path
import imageio_ffmpeg
ff=imageio_ffmpeg.get_ffmpeg_exe()
os.chdir(Path(sys.argv[1]))
def stamp(t):
    n=round(t*100)
    return f'0:{n//6000:02}:{(n//100)%60:02}.{n%100:02}'
def title(w,h):
    return [f"""[Script Info]
ScriptType: v4.00+
PlayResX: {w}
PlayResY: {h}
ScaledBorderAndShadow: yes
[V4+ Styles]
Format: Name,Fontname,Fontsize,PrimaryColour,SecondaryColour,OutlineColour,BackColour,Bold,Italic,Underline,StrikeOut,ScaleX,ScaleY,Spacing,Angle,BorderStyle,Outline,Shadow,Alignment,MarginL,MarginR,MarginV,Encoding
Style: Text,Microsoft YaHei,30,&H00EEEDEB,&H000000FF,&H0025190F,&H00000000,0,0,0,0,100,100,0,0,1,1,0,5,0,0,0,1
[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text"""]
def note(rows,start,end,x,y,size,words,color='EBF1FA'):
    rows.append('Dialogue: 0,'+stamp(start)+','+stamp(end)+r',Text,,0,0,0,,{\pos('+str(x)+','+str(y)+r')\fs'+str(size)+r'\c&H'+color[4:]+color[2:4]+color[:2]+'&}'+words)
def make(file,lines,args,graph):
    Path(file+'.ass').write_text('\n'.join(lines)+'\n',encoding='utf-8-sig')
    with open(file+'-encode.log','w',encoding='utf8') as fp:
        subprocess.run([ff,'-y',*args,'-filter_complex',graph+'ass='+file+'.ass','-an','-c:v','libx264','-threads','6','-crf','16','-pix_fmt','yuv420p','-movflags','+faststart',file+'.mp4'],check=True,stdout=fp,stderr=fp)
    print(file,Path(file+'.mp4').stat().st_size)
for folder in ('Hand','Arm','Pair'):
    captions=title(1280,800)
    n=len(list(Path(folder).glob('*.png')))
    fps=16
    label={'Hand':'01    手部机构    /    同镜头穿戴对照','Arm':'02    整臂    /    肩、肘、前臂与手腕','Pair':'04    双臂    /    独立左右骨架'}[folder]
    note(captions,0,n/fps,285,37,30,label,'66DDCD')
    note(captions,0,n/fps,1046,37,22,'UNITY   /   合成姿态   ·   桌面仿真','A8B8CE')
    if folder=='Hand':
        segments=[(0,'裸手'),(18,'旧版简化支具'),(36,'Hand39 五指装配')]
        for j,text in enumerate(['食指','中指','无名指','小指','拇指','拇食捏合','拇中捏合','拇小对掌','握笔示意','半握','柱握示意','握拳','逐指放开']):
            segments.append((54+j*16,text))
    elif folder=='Arm':
        segments=[(0,'中立位与抬臂'),(35,'屈肘'),(58,'前臂旋转'),(82,'转腕'),(100,'合成抓杯   ·   仅显示参考物'),(136,'坐姿机位   ·   单目预览'),(162,'松开')]
    else:segments=[(0,'双手接近与交叉    /    未启用物权转移')]
    for i,(frame,text) in enumerate(segments):
        stop=segments[i+1][0] if i+1<len(segments) else n
        note(captions,frame/fps,stop/fps,640,758,31,text,'FFC878')
    make(folder,captions,['-framerate',str(fps),'-i',folder+'/%04d.png'],'scale=1248:676:flags=lanczos,pad=1280:800:16:62:color=0x0f1926,')
captions=title(1620,700)
rows=list(csv.DictReader(open('policy.csv')))
metrics=[r for r in csv.DictReader(open('metrics.csv')) if r['case']=='1']
assert len(set(r['input'] for r in rows))==1
note(captions,0,5.56,410,49,34,'03    EX06    /    同一条停滞输入，三路回放','66DDCD')
note(captions,0,5.56,1300,49,23,'UNITY    ·    10 ms 求解    /    每 5 步取帧','A8B8CE')
args=[];parts=[]
for i,label in enumerate(('无助力','原计时','进展按需')):
    args+=['-framerate','20','-i',f'Policy{i}/%04d.png']
    parts.append(f'[{i}:v]crop=660:520:146:0,scale=540:426,setsar=1[s{i}]')
    x=i*540+270
    note(captions,0,5.56,x,113,35,label)
    trace=[r for r in rows if int(r['policy'])==i]
    for j in range(111):
        k=j*5;end=k>=len(trace);r=trace[min(k,len(trace)-1)]
        assist=r['intervention']=='True'
        state='失去支撑 · 已停止' if end or r['reason']=='lost_support' else '已完成' if r['complete']=='True' else '助力中' if assist else '恢复限速' if r['reason']=='recovery_limit' else '未介入'
        note(captions,j/20,(j+1)/20,x,553,27,f"{int(r['ms']):04} ms    {state}",'FFC878' if assist or end else 'B8CADC')
    m=metrics[i]
    note(captions,0,5.56,x,608,24,f"干预 {m['interventionMs']} ms     腕位峰差 {float(m['peakWristMm']):.2f} mm")
note(captions,0,5.56,810,663,22,'停滞区间 2170–2480 ms    ·    按需首入 2250 ms，首退 2480 ms    ·    左路终止后保留末帧','9DC8CF')
make('Policy',captions,args,';'.join(parts)+';[s0][s1][s2]hstack=inputs=3,pad=1620:700:0:128:color=0x0f1926,')
