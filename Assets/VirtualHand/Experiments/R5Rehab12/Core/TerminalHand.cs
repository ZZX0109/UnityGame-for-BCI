using System;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    public sealed class TerminalHand : Lab
    {
        public sealed class Profile
        {
            public readonly string Name;
            public readonly double Min,Max;
            public readonly double[] Limit;
            public Profile(string name,double low,double high,params double[] joints)
            {Name=name;Min=low;Max=high;Limit=joints;}
        }
        // Generic models. One scalar synergy, palm origin centred between opposed pads.
        public static readonly Profile[] Models={new Profile("human",.012,.098,-60,90,95,90,80),
            new Profile("bionic",.018,.084,-48,76,78,76,68),new Profile("gripper",0,.065,-1,1)};
        public override string Id=>"M11";
        public override string Title=>"虚拟末端迁移";
        public override string Controls=>"human=人体手|bionic=仿生手|gripper=夹爪|wide=宽件|narrow=窄件|open=张开|close=闭合|hold=保持|lift=抬起|place=落台|assist=辅助|emg=合成激活|pinch=捏取|slip=滑落";
        public override string Demo=>"human narrow open close hold lift place open";
        public override string Fault=>"gripper wide open close";
        public int Model;
        public Profile Current=>Models[Model];
        public double Width=.04,Aperture=.098,Offset=.004,Dead=.08,On=.6,Off=.38,Scale=1;
        public bool Contact,Stable,Airborne,OnPad,Active;
        public double[] Joints;
        int closedAt,lastSample=-1,openedAt;
        public TerminalHand()
        {
            Condition=Current.Name;Target="narrow";Assist=0;Map(1);Metrics["ownership"]=null;
        }
        public void Map(double opening)
        {
            if(Locked || Done)return;
            if(!Finite(opening)){Missing=true;Halt("no_signal");return;}
            var t=Clamp(opening);var p=Current;
            var commanded=p.Min+t*(p.Max-p.Min);
            bool fits=Width<=p.Max && Width>=p.Min && Math.Abs(Offset)*(1-Assist.Value)<.008;
            Aperture=fits?Math.Max(commanded,Width):commanded;
            Joints=Array.ConvertAll(p.Limit,limit=>limit*(1-(Aperture-p.Min)/(p.Max-p.Min)));
            Metrics["apertureMm"]=Aperture*1000;
            Metrics["trackingErrorMm"]=1000*Math.Abs(commanded-Aperture);
            if(commanded<=Width)
            {
                if(!fits) {Reject("object_out_of_range");return;}
                if(!Contact) {Metrics["closeMs"]=Time-openedAt;closedAt=Time;State="contact";Event="pad_contact";Contact=true;}
            }
            else
            {
                openedAt=Time;
                bool placed=OnPad && Contact && Stable;
                bool dropped=Airborne;
                Contact=Stable=Airborne=OnPad=false;
                if(dropped) {Metrics["slips"]=1;Halt("drop");}
                else if(placed) Finish("supported_release");
                else State=Event="opened";
            }
        }
        public void Activation(double? value,int sample,int applied,string source)
        {
            if(Locked || Done)return;
            if(applied<Time || sample<=lastSample || !value.HasValue || !Finite(value.Value) || !Finite(Scale) || Scale<=0 || sample>applied || applied-sample>250)
            {Missing=true;Halt("missing_activation");return;}
            lastSample=sample;Source=source;Time=applied;
            double a=Clamp((Math.Abs(value.Value)/Scale-Dead)/(1-Dead));
            Active=Active?a>Off:a>=On;
            Metrics["delayMs"]=applied-sample;Metrics["activation"]=a;Map(Active?1-a:1);
        }
        public override void Halt(string why) {Contact=Stable=Airborne=OnPad=Active=false;base.Halt(why);}
        protected override void Act(string key)
        {
            if(key=="human" || key=="bionic" || key=="gripper")
            {
                if(Contact || State!="ready" && State!="opened") { Halt("model_switch");return; }
                Model=key=="human"?0:key=="bionic"?1:2;Condition=Current.Name;Map(1);return;
            }
            if(key=="assist" || key=="wide" || key=="narrow")
            {
                if(Contact) {Reject("busy");return;}
                if(key=="assist")Assist=Assist>0?0:.5;
                else {Target=key;Width=key=="wide"?.078:.04;}
                return;
            }
            if(key=="pinch" && Model!=0) {Reject("unsupported");return;}
            if(key=="open" || key=="close" || key=="pinch") {Source="synthetic"; Metrics["activation"]=Metrics["delayMs"]=null;Map(key=="open"?1:0);return;}
            if(key=="emg") {Activation(.91,Time-20,Time,"synthetic_emg");return;}
            if(key=="hold" && Contact && Time-closedAt>=90)
            { Stable=true;State="stable";Event="stable";Metrics["holdMs"]=Time-closedAt;return; }
            if(key=="lift" && Stable) {Airborne=true;State=Event="lift";return;}
            if(key=="place" && Airborne) {Airborne=false;OnPad=true;State=Event="support";return;}
            if(key=="slip" && Contact) {Metrics["slips"]=1;Halt("slip");return;}
            Reject("need_stable_contact");
        }
        public override void Draw(Canvas c)
        {
            int y=Airborne?170:284;
            c.Box(180,338,440,12);
            c.Box(400-Width*2000,y-54,Width*4000,108,Gold);
            bool showHuman = c.HandModels && Model==0;
            if(showHuman)
            {
                // Show the constrained opening, not the command that contact blocked.
                c.Hand(107,204,171,1,System.Numerics.Quaternion.Identity,
                    1-(Aperture-Current.Min)/(Current.Max-Current.Min),White);
                c.Label(16,321,"右手示意 · 开度映射",Blue,16);
            }
            for(int i=0;i<Joints.Length;i++)
            {
                int s=i==0?-1:1;
                double x=400+s*Aperture*2000;
                if(!showHuman)
                {
                    c.Line(400,66,x+s*40,y-100,Blue,10);
                    c.Line(x+s*40,y-100,x,y-45+i*17,Mint,12);
                }
                c.Dot(x,y-45+i*17,8,Contact?Red:White);
            }
            c.Label(22,15,Current.Name+"    "+Num(1000*Aperture)+" mm     "+(Contact?"接触":"未接触"));
            c.Label(22,380,"通用模型假设    /    单一开度输入    /    "+State);
        }
    }
}
