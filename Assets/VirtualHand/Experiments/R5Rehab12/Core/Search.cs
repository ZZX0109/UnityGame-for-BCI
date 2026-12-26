using System;
using System.Linq;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    public sealed class Search : Lab
    {
        public sealed class Item
        {
            public string Id, Status="unpresented";
            public double Body, Screen, Contrast=1;
            public bool Occluded;
            public int Start=-1,Fix=-1,Touch=-1,Visible;
            public bool Complete=>Status=="complete";
        }
        public override string Id=>"M04";
        public override string Title=>"左右空间搜索";
        public override string Controls=>"show=呈现|left=看左|right=看右|center=看中|head=转头|touch=触碰|confirm=确认|mode=任务|cue=提示|cover=遮挡|drift=漂移|scene=情境|flip=翻转|skip=下一项";
        public override string Demo=>"show left touch show right touch show right touch show left touch";
        public override string Fault=>"show cover left touch";
        public readonly Item[] Items;
        public int Index=-1,Mode=2,Cue,Scene,Hints;
        public double Head,Eye;
        public bool Drift;
        public Item Current=>Index>=0 && Index<Items.Length?Items[Index]:null;
        public Search(int seed=0, bool maskOuterPair=false)
        {
            int sign=(seed&1)==0?1:-1;
            Items=new[]{-20,20,32,-32}.Select((a,i)=>new Item{Id="T"+i,Body=a*sign,Occluded=maskOuterPair && Math.Abs(a)==32}).ToArray();
            Condition="desk/no_cue/reach";
        }
        public void Sample(double head,double eye,bool valid,int ms)
        {
            if(Locked || Done || Current==null) return;
            var t=Current;
            if(ms<Time){Halt("clock");return;}
            Missing=false;Time=ms;Head=head;Eye=eye; t.Screen=t.Body-head;
            if(!valid || !Finite(head+eye) || Drift)
            {
                Missing=true; Metrics["headDeg"]=Metrics["eyeDeg"]=Metrics["screenDeg"]=null;
                if(t.Visible==0)t.Status=Drift?"calibration":"invalid";
                Event="excluded";Report();return;
            }
            Metrics["headDeg"]=head; Metrics["eyeDeg"]=eye; Metrics["bodyDeg"]=t.Body;
            Metrics["screenDeg"]=t.Screen;
            if(t.Occluded || Math.Abs(t.Screen)>45)
            { if(t.Visible==0) t.Status=t.Occluded?"occluded":"out_of_view"; Report();return; }
            t.Visible++;
            if(t.Fix<0 && Math.Abs(t.Screen-eye)<=4)
            {
                t.Fix=ms; t.Status="fixated"; Event="fixation";
                Metrics["firstFixMs"]=ms-t.Start;
                if(Mode==0) Complete(false);
            }
            else if(t.Fix<0) t.Status="visible";
            Report();
        }
        void Report()
        {
            for(int s=-1;s<=1;s+=2)
            {
                var valid=Items.Where(x=>x.Visible>0 && Math.Sign(x.Body)==s).ToArray();
                string side=s<0?"left":"right";
                Metrics[side+"Opportunities"]=valid.Length;
                Metrics[side+"Miss"]=Ratio(valid.Count(x=>x.Fix<0),valid.Length);
            }
            Metrics["leftMinusRight"]=Metrics["leftMiss"]-Metrics["rightMiss"];
        }
        void Complete(bool touch)
        {
            var t=Current;
            if(touch) {t.Touch=Time; Metrics["fixToTouchMs"]=Time-t.Fix;}
            t.Status="complete"; Event="selected"; State="between";
            if(Index==Items.Length-1) Finish("search_ended");
            Report();
        }
        protected override void Act(string key)
        {
            if(Index<0)
            {
                if(key=="mode") Mode=(Mode+1)%3;
                if(key=="scene") Scene=(Scene+1)%3;
                if(key=="cue") Cue=(Cue+1)%3;
                if(key=="flip") foreach(var i in Items)i.Body*=-1;
                Condition=new[]{"desk","shelf","seated"}[Scene]+"/"+new[]{"none","edge","audio"}[Cue]+"/"+new[]{"look","confirm","reach"}[Mode];
            }
            if(key=="show" || key=="skip")
            {
                if(key=="show" && Current!=null && !Current.Complete) {Reject("finish_or_skip");return;}
                if(++Index==Items.Length) { Finish("search_ended"); Report();return; }
                Missing=false;
                foreach(var k in new[]{"firstFixMs","fixToTouchMs","screenDeg","bodyDeg","headDeg","eyeDeg","hintMs"}) Metrics[k]=null;
                Target=Current.Id; Current.Start=Time;Current.Screen=Current.Body-Head; Current.Status="unsampled";
                State="presented";Event="present";
                if(Cue>0) {Metrics["hintMs"]=Time;Metrics["hints"]=++Hints;Event=Cue==1?"edge":"audio";}
                Report();return;
            }
            if(Current==null || Current.Complete) return;
            if(key=="cover") { Current.Occluded=!Current.Occluded;return; }
            if(key=="drift") { Drift=!Drift;return; }
            if(key=="head") Head=Head==0?65:0;
            if(key=="left" || key=="right" || key=="center" || key=="head")
            {
                double eye=key=="head"?Eye:key=="center"?0:Math.Abs(Current.Body)*(key=="left"?-1:1);
                Sample(Head,eye,true,Time);return;
            }
            if(key!="touch" && key!="confirm") return;
            if(Missing || Current.Fix<0 || Current.Occluded || Drift || (Mode==2)!=(key=="touch"))
            {Reject("fixation_or_mode");return;}
            Complete(key=="touch");
        }
        public override void Draw(Canvas c)
        {
            c.Line(400,24,400,345,Blue,2);
            for(int i=0;i<Scene+1;i++) c.Box(42,300-i*96,716,8,Ink);
            if(Current!=null && !Current.Occluded && !Current.Complete && Math.Abs(Current.Screen)<=45)
            {
                double x=400+Current.Screen*8;
                c.Dot(x,230-Scene*48,28,Gold);
                if(Cue==1) c.Box(Current.Screen<0?6:782,120,10,144,Mint);
            }
            c.Dot(400+Eye*8,230-Scene*48,9,Mint);
            foreach(var t in Items)c.Dot(400+t.Body*8,365,t.Fix<0?7:10,t.Visible==0?Ink:t.Fix<0?Red:Mint);
            c.Label(30,392,"身体坐标    /    "+(Current?.Status??"准备")+"    /    "+Condition);
        }
    }
}
