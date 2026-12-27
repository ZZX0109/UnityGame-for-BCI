using System;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    // Window hysteresis is spatial. Dwell duration is accumulated only on fresh samples.
    public sealed class Dwell
    {
        int since,last=-1,used=-1,away=-1;
        public int Cell=-1, Candidate=-1;
        public int EnterMs=500, RearmMs=220, MaxGap=150;
        public double Progress=>Cell<0?0:Math.Min(1,(last-since)/(double)EnterMs);
        public void Clear() { Cell=Candidate=used=away=last=-1; }
        public void Select(int id) { Clear(); Cell=Candidate=id; }
        public void Feed(int id,int ms,bool valid)
        {
            if(!valid || ms<last || ms-last>MaxGap) { Candidate=Cell=-1;since=ms; }
            if(!valid || id<0)
            {
                Cell=Candidate=-1;
                if(away<0) away=ms;
                if(ms-away>=RearmMs) used=-1;
                last=ms; return;
            }
            if(ms==last) return;
            last=ms;
            if(id!=Cell) { Cell=id; Candidate=-1; since=ms; }
            if(id!=used && used>=0)
            {
                if(away<0) away=ms;
                if(ms-away>=RearmMs) used=-1;
            }
            else away=-1;
            if(id!=used && ms-since>=EnterMs) Candidate=id;
        }
        public bool Fresh(int ms)=>last>=0 && ms>=last && ms-last<=MaxGap;
        public int Consume()
        {
            if(Candidate<0) return -1;
            used=Candidate; Candidate=-1;return used;
        }
    }
    public sealed class SpeechBoard : Lab
    {
        public override string Id=>"M07";
        public override string Title=>"辅助交流板";
        public override string Controls=>"grid=换布局|scan=逐格|choose=选定|hold=驻留|away=离开|confirm=确认|undo=撤销|speak=朗读|mute=静音|font=字号|clear=清空|pause=暂停|mouse=鼠标|center=校准|icons=图标";
        public override string Demo=>"hold hold hold hold hold hold confirm speak";
        public override string Fault=>"hold hold hold away confirm speak";
        public readonly string[] Phrases={"需要休息","请重复","是","否","喝水","请慢一点","不舒服","谢谢","请帮助我"};
        public readonly Dwell Gate=new Dwell();
        public int Size=2, Font=30, Scan=-1, Selected=-1, Spoken, Undos;
        public bool Muted, Icons=true;
        public double Dx,Dy;
        public Func<string,bool> LocalVoice;
        int samples,invalid;
        public SpeechBoard() { Source="synthetic";Condition="2x2"; }
        // In-memory, explicitly configured. Never export phrases to trial logs.
        public bool Configure(string[] phrases,int? calibratedMs)
        {
            if(Locked || Done || State!="ready" || phrases==null || phrases.Length!=Phrases.Length ||
                calibratedMs.HasValue && !(calibratedMs>=350 && calibratedMs<=1000))return false;
            for(int i=0;i<phrases.Length;i++)
            {
                string p=phrases[i];
                if(string.IsNullOrWhiteSpace(p) || p.Length>16 || p.Trim()!=p ||
                    Array.Exists(p.ToCharArray(),char.IsControl) || Array.IndexOf(phrases,p)!=i)return false;
            }
            Clear();Array.Copy(phrases,Phrases,phrases.Length);Gate.EnterMs=calibratedMs??500;
            Icons=false; // default icons carry the original meanings
            return true;
        }
        public int Hit(double x,double y)
        {
            x=(x-16-Dx)*Size/768; y=(y-12-Dy)*Size/324;
            if(!(x>=0 && y>=0 && x<Size && y<Size)) return -1;
            int cell=(int)x+(int)y*Size;
            double margin=Gate.Cell==cell?.01:.075;
            return Math.Abs(x%1-.5)>.5-margin || Math.Abs(y%1-.5)>.5-margin?-1:cell;
        }
        public void Gaze(int cell,int ms,bool valid,string source)
        {
            if(Done || Locked) return;
            if(source!=Source) { Clear();Source=source; }
            if(ms<Time){Clear();Reject("clock");return;}
            Time=ms; samples++; Missing=!valid; if(!valid) invalid++;
            Metrics["invalidFraction"]=Ratio(invalid,samples);
            Gate.Feed(cell,ms,valid && cell>=0 && cell<Size*Size);
            if(!valid) {Clear();Event="invalid";return;}
            if(Selected>=0) return;
            State=Gate.Candidate>=0?"candidate":"dwell";
            Target=Gate.Candidate<0?null:"P"+Gate.Candidate; Event=State;
        }
        void Clear() { Gate.Clear();Selected=Scan=-1;Target=null;State="ready"; }
        public override void Halt(string why) {Clear();base.Halt(why);}
        protected override void Act(string key)
        {
            switch(key)
            {
                case "pause":Halt("pause");return;
                case "grid":Clear(); Size=5-Size;Condition=Size+"x"+Size;break;
                case "font":Font=Font==30?36:30;break;
                case "mute":Muted=!Muted;break;
                case "icons":Icons=!Icons;break;
                case "center":Clear();Dx=Dx==0?8:0;Dy=Dx/2;break;
                case "clear":case "undo":
                    if(key=="undo") Metrics["undos"]=++Undos;
                    Clear();break;
                case "scan":
                    int next=(Scan+1)%(Size*Size);Clear();Source="switch";Scan=next;State="scan";break;
                case "choose":if(Scan>=0) {Gate.Select(Scan);State="candidate";Target="P"+Scan;}break;
                case "hold":case "away":Gaze(key=="hold"?0:-1,Time,true,"synthetic");return;
                case "mouse":Clear();Source="mouse";break;
                case "confirm":
                    if(Selected>=0 || Gate.Candidate<0 || Source!="switch" && !Gate.Fresh(Time)) {Reject("no_candidate");return;}
                    Selected=Gate.Consume();State="confirmed";Metrics["confirmMs"]=Time;break;
                case "speak":
                    if(Selected<0 || State!="confirmed") {Reject("no_confirmation");return;}
                    if(!Muted && LocalVoice!=null && LocalVoice(Phrases[Selected]))
                    { Spoken++;Finish("voice_requested"); }
                    else Finish("display_only");
                    Metrics["spoken"]=Spoken;return;
            }
            Event="configured";
        }
        static void Symbol(Canvas c,int id,double x,double y,string tint)
        {
            switch(id)
            {
                case 0: c.Box(x-7,y-7,5,15,tint);c.Box(x+2,y-7,5,15,tint);break;
                case 1: c.Line(x+8,y+5,x+8,y-5,tint);c.Line(x+8,y-5,x-7,y-5,tint);
                    c.Line(x-7,y-5,x-2,y+1,tint);c.Line(x-7,y-5,x-2,y-10,tint);break;
                case 2: c.Line(x-8,y,x-2,y+6,tint);c.Line(x-2,y+6,x+8,y-7,tint);break;
                case 3: c.Line(x-7,y-7,x+7,y+7,tint);c.Line(x+7,y-7,x-7,y+7,tint);break;
                case 4: c.Dot(x,y+3,6,tint);c.Line(x,y-6,x,y+2,tint);break;
                case 5: c.Line(x+8,y,x-7,y,tint);c.Line(x-7,y,x,y-6,tint);c.Line(x-7,y,x,y+6,tint);break;
                case 6: c.Line(x,y-7,x,y+1,tint);c.Dot(x,y+8,2,tint);break;
                case 7: c.Dot(x-6,y-5,2,tint);c.Dot(x+6,y-5,2,tint);
                    c.Line(x-6,y+2,x,y+6,tint);c.Line(x,y+6,x+6,y+2,tint);break;
                default: c.Line(x-8,y,x+8,y,tint);c.Line(x,y-8,x,y+8,tint);break;
            }
        }
        public override void Draw(Canvas c)
        {
            int w=768/Size,h=324/Size;
            for(int i=0;i<Size*Size;i++)
            {
                double x=16+Dx+i%Size*w,y=12+Dy+i/Size*h;
                var color=i==Selected || i==Gate.Candidate?Mint:i==Scan || i==Gate.Cell?Blue:Ink;
                c.Box(x,y,w-6,h-6,color);
                c.Label(x+14,y+h/2-Font/2-4,Phrases[i],color==Ink?White:Ink,Font);
                if(Icons) Symbol(c,i,x+w-26,y+17,color==Ink?Gold:Ink);
                if(i==Gate.Cell) c.Box(x,y+h-12,(w-6)*Gate.Progress,6,Gold);
            }
            if(Selected>=0) c.Label(22,346,Phrases[Selected],Mint,52);
            else c.Label(22,365,"预选   ›   确认   ›   朗读       "+(Muted?"已静音":"无本机声音时仅显示"),White,23);
        }
    }
}
