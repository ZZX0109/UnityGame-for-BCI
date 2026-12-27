using System;
namespace Neuralife.R6
{
    // Desktop task. With a ContactBody, Pinch3 is a readout only. The socket uses geometric checks.
    public sealed class KeySequence
    {
        public readonly Pinch3 Body=new Pinch3();
        public readonly VirtualElbow Arm=new VirtualElbow();
        public string Stage="reach",Reason="";
        public double X,Y,Z,Offset=.012;
        public int Count,Retries;
        public bool End,Turned;
        public readonly CoupledReach Reach;
        public double Work => Reach==null ? Arm.Positive : Reach.Positive;
        public readonly ContactBody Contact;
        public readonly KeyGauge Gauge=new KeyGauge();
        readonly DPoint[] pads=new DPoint[26];
        public DPoint Pad(int i)=>pads[i];
        double commanded=-Math.PI/5;
        int halfTick;
        public KeySequence(CoupledReach reach=null,bool full=false){
            Body.Rad=commanded;Reach=reach;
            if(full)Contact=new ContactBody(angle:-36,reserve:true);
        }
        public void Stop(string why){End=true;Reason=why;Reach?.Stop(why);Contact?.Stop(why);Body.Stop();Arm.Step(0,0,VirtualElbow.Mode.None,false);}
        public void Tick(bool grip,bool thumb,bool plan,bool center,bool aid,bool pickOnly,bool cancel=false)
        {
            if(End)return;
            if(cancel){Stop("cancel");return;}
            Count++;
            if(Count>1400){Stop("timeout");return;}
            double vx=0,vy=0,vz=0,w=0;
            double degrees=Body.Rad*180/Math.PI;
            if(Stage=="reach"){
                if(grip){Stop("early closure");return;}
                if(Reach!=null){
                    if((Reach.Mode!=CoupledReach.Policy.None)!=aid){Stop("reset after policy change");return;}
                    Reach.Step();
                    if(Reach.Stopped)Stop(Reach.Reason);
                    else if(Reach.Reached){Stage="contact";Reach.Stop("handoff");}
                    else if(Reach.Samples>=301)Stop("endpoint");
                    return;
                }
                Arm.Step(1.2,2.28,aid?VirtualElbow.Mode.Need:VirtualElbow.Mode.None,true);
                if(Math.Abs(Arm.Angle-1.2)<.13) Stage="contact";
                return;
            }
            if(Contact!=null&&++halfTick%2!=0)return;
            if(Stage!="contact"&&!grip&&Stage!="open")Stage="drop";
            bool gauge=Contact!=null&&!pickOnly;
            if(gauge){
                string sensor=Gauge.Read(Contact,Offset);
                if(sensor=="extraction_lock"||sensor=="rotation_jump"||sensor=="tracking"||
                    sensor=="blocked"&&(Stage=="turn"||Stage=="return"||Stage=="withdraw"||Stage=="insert")){
                    Stop(sensor);return;
                }
            }
            switch(Stage){
                case "contact": if(Body.Held) Stage="lift";break;
                case "lift": if(Body.Y>=.08)Stage="move";else vy=.10;break;
                case "move": if(Body.X>=.07)Stage=pickOnly?"lower":"roll";else vx=.10;break;
                case "roll":
                    if(Math.Abs(degrees)<=2)Stage="approach";
                    else if(plan)w=-Math.Sign(degrees)*1.2;
                    else if(degrees< -8) w=.8;
                    else Stop("orientation");
                    break;
                case "approach":
                    if(gauge?Gauge.Sensor=="clear":Body.Z<.0199)vz=.10;
                    else if(gauge?Gauge.Sensor=="blocked":Math.Abs(Body.X-.07+Offset)>.005||Math.Abs(degrees)>5){
                        if(++Retries>3)Stop("retry limit");else Stage="retreat";
                    }else Stage="insert";
                    break;
                case "retreat":
                    if(Body.Z>.015)vz=-.10;
                    else if(center)Stage="correct";else Stage="approach";
                    break;
                case "correct":
                    double err=Body.X-.07+Offset;
                    if(Math.Abs(err)<.001)Stage="approach";else vx=-Math.Sign(err)*.08;
                    break;
                case "insert": if(gauge?Gauge.Sensor=="engaged":Body.Z>=.04)Stage="turn";else vz=.10;break;
                case "turn": if(gauge?Gauge.Angle>=62:degrees>=62){Turned=true;Stage="return";}else w=1.2;break;
                case "return": if(gauge?Gauge.Returned&&Math.Abs(Gauge.Angle)<=1:Math.Abs(degrees)<=1)Stage="withdraw";else w=-1.2;break;
                case "withdraw": if(gauge?Gauge.Passed:Body.Z<.014)Stage="lower";else vz=-.10;break;
                case "lower": if(Body.Y<=1e-6)Stage="open";else vy=-.10;break;
                case "open": if(!grip&&Body.Y<=1e-6&&(Contact==null||Contact.Phase=="release")){Stage="done";End=true;}break;
                case "drop": if(Body.Y<=0)Stop("dropped");break;
            }
            if(End&&(Reason.Length!=0||Contact!=null))return;
            if(Contact==null){
                Body.Tick(.01,grip&&Stage!="drop",thumb,X,Y,Z,vx,vy,vz,w,plan);
                X+=vx*.01;Y+=vy*.01;Z+=vz*.01;
            }else{
                bool holding=grip&&Stage!="drop";
                X+=vx*ContactBody.Dt;Y+=vy*ContactBody.Dt;Z+=vz*ContactBody.Dt;
                commanded+=w*ContactBody.Dt;
                Contact.Pads(pads,new DPoint(X,Contact.Rest+Y,Z),commanded,thumb,holding);
                Contact.Tick(pads,intent:holding,adapt:plan);
                Body.X=Contact.Position.X;Body.Y=Contact.Position.Y-Contact.Rest;Body.Z=Contact.Position.Z;
                Body.Slip=Contact.Slip;Body.Rad=Contact.Angle*Math.PI/180;
                Body.Held=Contact.Owner!="";Body.Residual=Contact.Residual;
                if(Contact.Stopped){Stop(Contact.Reason);return;}
                if(Stage!="contact"&&Stage!="open"&&Stage!="drop"&&!Body.Held){Stop("unconfirmed hold");return;}
            }
            if(Body.Stopped||Body.Slip>.008||(!thumb&&Stage!="contact"))Stop("contact lost");
        }
    }
}
