using System;

namespace Neuralife.R6
{
    // 50 Hz. The tip follows integrated incremental commands in the socket frame.
    // The fixture measures engagement. It cannot move the tool.
    public sealed class ToolPilot
    {
        public enum Aid { Manual, Hint, Bounded }
        const double Rad=Math.PI/180;
        readonly int sign;
        readonly double grip,noise;
        readonly DPoint right,up,normal;
        public readonly bool Driver;
        public readonly Aid Policy;
        public readonly KeyGauge Gauge;
        public DPoint Center,X,Y,Z,Move,Spin,Hint;
        public readonly DPoint Origin=new DPoint(.12,.61,.36);
        public DPoint Tip=>Center+Z*grip;
        public DPoint Axis=>normal;
        public DPoint Up=>up;
        public DPoint WorldHint=>World(Hint);
        public string Stage{get;private set;}="approach";
        public string Reason{get;private set;}="";
        public int Retries,Steps;
        public double Cost,Angular,Roll;
        public bool End=>Stage=="done"||Reason!="";
        public bool Passed=>Stage=="done"&&Reason==""&&Gauge.Passed;

        public ToolPilot(bool driver,Aid policy,int hand,double scale,double offset,double lever,
            double yaw,double tilt,double roll,double bias)
        {
            Driver=driver;Policy=policy;sign=hand;grip=lever;noise=bias;
            Gauge=new KeyGauge(driver,scale,hand);
            if(!(Math.Abs(offset)<=.12&&lever>=.02&&lever<=.2&&Math.Abs(yaw)<=180&&
                Math.Abs(tilt)<=90&&Math.Abs(roll)<=180&&Math.Abs(bias)<=.02)
                ||(int)policy<0||(int)policy>2){Stop("invalid");return;}
            var rx=new DPoint(12*Rad,0,0);var ry=new DPoint(0,yaw*Rad,0);
            right=new DPoint(1,0,0).Rotate(ry).Rotate(rx);
            up=new DPoint(0,1,0).Rotate(ry).Rotate(rx);
            normal=right.Cross(up);
            var turn=normal*(roll*Rad);var pitch=up*(tilt*Rad);
            X=right.Rotate(turn).Rotate(pitch);
            Y=up.Rotate(turn).Rotate(pitch);
            Z=normal.Rotate(turn).Rotate(pitch);
            Center=Origin+right*offset-normal*.008-Z*grip;
        }

        DPoint World(DPoint v)=>right*v.X+up*v.Y+normal*v.Z;
        DPoint Local(DPoint v)=>new DPoint(v.Dot(right),v.Dot(up),v.Dot(normal));
        static double Clamp(double a,double limit)=>Math.Max(-limit,Math.Min(limit,a));
        static DPoint Swing(DPoint x,DPoint y,DPoint z)
        {
            // In the correction state tilt is bounded, but roll may cross +/- pi.
            var v=new DPoint(y.Z-z.Y,z.X-x.Z,x.Y-y.X);
            double cosine=Clamp((x.X+y.Y+z.Z-1)/2,1);
            if(v.Length>1e-9)return v*(Math.Atan2(v.Length*.5,cosine)/v.Length);
            if(cosine>=0)return v*.5;
            var axis=new DPoint(x.Z+z.X,y.Z+z.Y,2*(1+z.Z));
            return axis*(Math.PI/Math.Max(1e-12,axis.Length))*(v.Z<0?-1:1);
        }
        public void Stop(string cause="cancel"){
            Move=Spin=Hint=default;
            if(!End)Reason=cause;
        }
        public void Step(bool valid=true,bool profile=true,bool contact=true,bool reverse=false,bool drag=false)
        {
            if(End)return;
            Steps++;Move=Spin=default;
            var x=Local(X);var y=Local(Y);var z=Local(Z);
            Roll=Math.Atan2(x.Y,x.X)/Rad;
            if(!valid||!Center.Valid||!x.Valid||!y.Valid||!z.Valid){Stop("tracking");return;}
            var sensor=Gauge.Sense(Local(Tip-Origin),z,Roll,profile,contact);
            if(sensor=="tracking"||sensor=="extraction_lock"||sensor=="rotation_jump"){Stop(sensor);return;}
            if(sensor=="blocked"&&!Driver&&(Stage=="turn"||Stage=="return"||Stage=="withdraw")){
                Stop("locked_contact_loss");return;
            }
            if(sensor=="blocked"&&Stage!="retreat"){
                if(Retries>=3){Stop("retry_limit");return;}
                Stage="retreat";Retries++;
            }
            bool bounded=Policy==Aid.Bounded;
            switch(Stage){
                case "retreat":
                    if(Gauge.Depth>-.004-1e-10)Move.Z=-.002;
                    else if(Driver&&Math.Abs(Roll)>5-1e-9&&bounded&&Angular<180){
                        Spin.Z=Clamp(-Roll,5)*Rad;Angular+=Math.Abs(Spin.Z)/Rad;
                    }else Stage="correct";
                    break;
                case "correct":
                    var correction=(Gauge.Error+new DPoint(noise,-noise*.5,0)).Bound(.008)*(-1);
                    if(Policy==Aid.Hint)Hint=correction;
                    if(bounded){
                        Move=correction;
                        var swing=Swing(x,y,z);swing.Z=0;
                        Spin=swing.Bound(4*Rad)*(-1);Spin.Z=Clamp(-Roll,4)*Rad;
                        Cost+=Move.Length;Angular+=Spin.Length/Rad;
                    }
                    Stage="approach";
                    break;
                case "approach":
                case "insert":
                    if(sensor=="engaged")Stage="turn";
                    else{
                        if(sensor=="mouth")Stage="insert";
                        Move.Z=Gauge.Depth<-.00001?Math.Min(.002,Math.Max(.0001,-Gauge.Depth)):.002;
                    }
                    break;
                case "turn":
                    if(sensor!="engaged"){Stop("disengaged");return;}
                    if(Gauge.Angle>=(Driver?361:64))Stage=Driver?"done":"return";
                    else Spin.Z=sign*5*Rad;
                    break;
                case "return":
                    if(sensor!="engaged"){Stop("lost_contact");return;}
                    if(Math.Abs(Gauge.Angle)<=1)Stage="withdraw";
                    else Spin.Z=-sign*Math.Min(5,Gauge.Angle)*Rad;
                    break;
                case "withdraw":
                    if(Gauge.Depth<-.003)Stage="done";
                    else Move.Z=-.002;
                    break;
            }
            if(reverse)Spin.Z=-Math.Abs(Spin.Z)*sign;
            if(drag){Move*=.72;Spin*=.85;}
            if(!End){
                if(Steps>=180){Stop("timeout");return;}
                var delta=World(Spin);var old=Z;
                X=X.Rotate(delta);Y=Y.Rotate(delta);Z=Z.Rotate(delta);
                Center+=World(Move)+(old-Z)*grip;
            }
        }
    }
}
