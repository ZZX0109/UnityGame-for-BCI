using System;
using System.Threading;
using static Neuralife.Rehab.Canvas;

namespace Neuralife.Rehab
{
    // Entire device boundary is an in-memory table. Acknowledgement is a separate event.
    public sealed class Home : Lab
    {
        public sealed class Device
        {
            public readonly string Name;
            public bool? Value=false;
            public bool Available=true;
            public int Latency;
            public Device(string name,int latency) { Name=name;Latency=latency; }
        }
        public readonly Device[] Devices={new Device("lamp",100),new Device("curtain",300),new Device("tv",200)};
        public readonly Dwell Gate=new Dwell();
        public override string Id=>"M09";
        public override string Title=>"模拟卧室控制";
        public override string Controls=>"lamp=灯|curtain=窗帘|tv=电视|scan=扫描|dwell=驻留|on=开|off=关|confirm=确认|intent=意图|cancel=取消|tick=等待|fault=故障|offline=离线|recover=重连|finish=结束";
        public override string Demo=>"lamp on confirm tick curtain on confirm tick tick tick tv on confirm tick tick finish";
        public override string Fault=>"lamp on confirm offline tick finish";
        static int nextSession;
        public int Session=Interlocked.Increment(ref nextSession),Serial,Executed,Selected=-1,Issued=-1;
        public bool Pending,Desired,Armed,Readback;
        public Home() {Condition="in_process";}
        void Cancel(bool unknown)
        {
            if(Pending && unknown) Devices[Selected].Value=null;
            Gate.Clear();Pending=Armed=Readback=false;
            State=unknown?"unknown":"idle";Event="cancel";Target=null;Selected=-1;
        }
        public override void Halt(string reason) {Cancel(Pending);base.Halt(reason);}
        void Select(int i)
        {
            if(Selected==i && (Pending || State=="selected"))return;
            Cancel(Pending);Selected=i;Target=Devices[i].Name;
            Gate.Select(i);State="selected"; Event="preview";Metrics["selectionMs"]=Time;
        }
        public void Look(int cell,int ms,bool valid,string source)
        {
            if(Locked || Done)return;
            if(ms<Time){Halt("clock");return;}
            Time=ms;
            if(Source!=source || !valid || cell<0 || cell>=Devices.Length || Selected>=0 && Selected!=cell)
            {
                Cancel(Pending);Source=source;
                if(!valid || cell<0 || cell>=Devices.Length) {Event="gaze_lost";return;}
            }
            if(Pending || Readback || Selected==cell)return;
            Gate.Feed(cell,ms,true);
            if(Gate.Candidate==cell)Select(cell);
        }
        public void Acknowledge(int session,int serial,int device,bool value,int ms)
        {
            if(Locked || Done || !Pending || ms<Time || session!=Session || serial!=Serial || device!=Selected || Desired!=value) return;
            var d=Devices[device];
            if(ms-Issued>800 || !d.Available) {Cancel(true);Reject("timeout");return;}
            if(ms-Issued<d.Latency) return;
            Time=ms;d.Value=value;Pending=false;Readback=true;State="readback";Event="simulated_ack";
            Metrics["ackMs"]=ms-Issued; Metrics["executions"]=++Executed;
        }
        public void Confirm(Intent p)
        {
            if(Locked || Done)return;
            if(p.Command=="STOP") {Halt("STOP");return;}
            if(p.Session!=Session.ToString() || !p.Accepted || p.Ms>Time || Time-p.Ms>250 ||
                p.Ms<=armedMs || p.Seq<=lastIntent ||
                (p.Command=="CLOSE")!=Desired) {Reject("intent");return;}
            lastIntent=p.Seq; Issue();
        }
        int lastIntent=-1,armedMs;
        void Issue()
        {
            if(Pending || Selected<0 || !Armed || !Devices[Selected].Available || Gate.Consume()!=Selected)
            {Reject("confirmation_required");return;}
            Pending=true;Armed=false;Issued=Time;Serial++;State="request";Event="request";
            Metrics["commandId"]=Serial;Metrics["desired"]=Desired?1:0;
        }
        protected override bool InternalKey(string key)=>key=="away";
        protected override void Act(string key)
        {
            if(Pending && Time-Issued>800) {Cancel(true);Reject("timeout");return;}
            if(key=="recover") {Cancel(Pending);Session=Interlocked.Increment(ref nextSession);lastIntent=-1;foreach(var d in Devices)d.Available=true;return;}
            if(key=="cancel" || key=="away") {Cancel(Pending);return;}
            if(key=="lamp" || key=="curtain" || key=="tv" || key=="scan")
            {Select(key=="scan"?(Selected+1)%3:key=="lamp"?0:key=="tv"?2:1);return;}
            if(key=="dwell")
            {
                if(Pending)return;
                Gate.Feed(0,Time,true);if(Gate.Candidate==0)Select(0);return;
            }
            if(key=="finish") {if(Readback && !Pending) Finish("readback_complete");else Reject("no_ack");return;}
            if(Selected<0) {Reject("select_first");return;}
            var dev=Devices[Selected];
            if(key=="fault" || key=="offline")
            {dev.Available=false;Cancel(true);Reject(key);return;}
            if(key=="tick")
            {if(Pending) Acknowledge(Session,Serial,Selected,Desired,Time);return;}
            if(key=="confirm") {Issue();return;}
            if(key=="intent") {Confirm(new Intent(Session.ToString(),lastIntent+1,Time,Desired?"CLOSE":"OPEN"));return;}
            if(!Pending && (key=="on" || key=="off"))
            {
                Desired=key=="on"; Armed=true;armedMs=Time;Readback=false;Gate.Select(Selected);
                State="armed";Event="explicit_value";
            }
        }
        public override void Draw(Canvas c)
        {
            for(int i=0;i<3;i++)
            {
                int x=i*252+30;
                var d=Devices[i];c.Box(x,65,235,280,i==Selected?Blue:Ink);
                string color=!d.Available?Red:d.Value==true?Gold:White;
                bool on=d.Available && d.Value==true;
                // Draw the acknowledged state. A pending command never changes
                // the visual feedback before the simulated device replies.
                c.Box(x+4,69,227,209,"112639");
                if(i==0)
                {
                    if(on){c.Dot(x+117,167,83,"61442A");c.Dot(x+117,167,68,"916331");}
                    c.Box(x+114,169,7,83,"8BA9BE");
                    c.Box(x+73,250,88,8,color);
                    c.Box(x+90,244,54,6,"8BA9BE");
                    c.Dot(x+117,183,17,on?"FFF4C4":"7090A4");
                    for(int j=0;j<16;j++)c.Box(x+78-j*1.4,113+j*4,78+j*2.8,4.5,color);
                    c.Box(x+55,177,124,7,on?"FFF4C4":"A6BECD");
                    c.Line(x+151,184,x+151,211,"B2C7D5",2);
                    c.Dot(x+151,213,4,Gold);
                }
                if(i==1)
                {
                    c.Box(x+40,112,155,132,"336384");
                    c.Dot(x+151,145,15,"FFDA98");
                    c.Box(x+40,190,155,54,"20445F");
                    c.Box(x+114,112,6,132,"B6CCDC");
                    c.Box(x+40,172,155,5,"B6CCDC");
                    c.Box(x+17,100,201,6,"92ABBE");
                    c.Box(x+27,246,181,6,"B6CCDC");
                    int width=on?36:92;
                    for(int j=0;j<2;j++){
                        int u=x+(j==0?24:211-width);
                        c.Box(u,108,width,145,color);
                        for(int z=8;z<width;z+=18)c.Box(u+z,108,5,145,on?"D89848":"B6CFDF");
                    }
                }
                if(i==2)
                {
                    c.Box(x+109,224,17,28,"89A4B9");
                    c.Box(x+72,251,91,6,"B2CAD9");
                    c.Box(x+20,110,195,124,"698395");
                    c.Box(x+25,115,185,114,on?"336384":"0C1824");
                    if(on){
                        c.Dot(x+163,143,15,Gold);
                        c.Box(x+25,182,185,47,"22566A");
                        c.Line(x+59,203,x+141,203,Mint,4);
                    }
                    c.Dot(x+117,231,3,!d.Available?Red:d.Value==null?White:on?Mint:"A5B6CB");
                }
                string title=i==0?"台灯":i==1?"窗帘":"电视";
                c.Label(x+18,285,title+"   "+(!d.Available?"离线":d.Value==null?"未知":d.Value.Value?"开":"关"),i==Selected?Ink:White);
            }
            c.Label(32,374,"虚拟设备     #"+Serial+"    "+State+"    回读 "+Executed);
        }
    }
}
