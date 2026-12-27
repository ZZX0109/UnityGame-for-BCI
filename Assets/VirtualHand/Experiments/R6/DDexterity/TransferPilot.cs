using System;

namespace Neuralife.R6
{
    // Simulation only. Consumes one PREVIOUS sample per 240 Hz tick.
    // No scene labels, object transforms, success flags or device commands.
    public sealed class TransferPilot
    {
        public enum Policy { Braked, Early, Rim }
        public struct Sample {
            public double Stage,Z,Thumb,Opposing,Support,X,Y;
            public bool Both=>Thumb>.002&&Opposing>.002;
        }
        readonly Policy policy;
        readonly double[] open=new double[5];
        public readonly double[] Pads=new double[5];
        public double Lift,Limit,Trim;
        public int Steps{get;private set;}
        public int AbortTick{get;private set;}=-1;
        public int Release{get;private set;}=-1;
        public string Reason{get;private set;}="";
        public bool Halted{get;private set;}
        public bool Transferring{get;private set;}
        int both,supported,lost,build,stall,start=-1;
        double weight,initial,load=4.8,previousY,previousSlip,previousX,neutral,returnFrom;
        double? hold;
        bool fast;
        bool Abort=>AbortTick>=0;

        public TransferPilot(Policy policy){
            if((int)policy<0||(int)policy>2)throw new ArgumentException("policy");
            this.policy=policy;
        }

        static double Unit(double x)=>Math.Max(0,Math.Min(1,x));
        static double Smooth(double x){x=Unit(x);return x*x*(3-2*x);}
        static double Raise(double t,double a)=>.064*(t<a?t*t/a:1-(1-t)*(1-t)/(1-a));
        static double Clamp(double v)=>Math.Max(0,Math.Min(.064,v));
        void All(double value){for(int i=0;i<5;i++)Pads[i]=value;}
        void Retreat(string why,double z){
            if(Abort)return;
            Reason=why;AbortTick=Steps;returnFrom=Clamp(z);
        }
        public void Stop(string why="cancel"){
            if(!Abort){Reason=why;AbortTick=Steps;}
            Halted=true;Trim=Limit=Lift=0;All(0);
        }

        void BaseStep(int k,Sample s,double[] enc){
            if(k>=96&&!Abort&&!Transferring){
                if(s.Both&&s.Support<=.002&&s.Z>.025)Transferring=true;
                else Retreat("transfer_interlock",s.Stage);
            }
            if(k>=4&&k<=7)initial+=s.Support/4;
            if(k>=10&&k<18)weight+=s.Support/8;
            if(k==18)fast=weight>0&&weight<=.64;
            if(k==19&&weight>=1.55)fast=true;
            if(!Abort&&both>=2&&s.Both&&k>=20&&k<55)load=Math.Min(9.6,load+.6);
            if(!Abort&&both>=3&&s.Both&&k>=30&&k<64)load=Math.Min(9.6,load+.35);
            both=s.Both?both+1:0;
            supported=s.Support>.002?supported+1:0;
            if(k>8&&Release<0&&(Math.Abs(s.Y)>.008||Math.Abs(s.X)>.017||
                (Math.Abs(s.Y)>.0045&&Math.Abs(s.Y-previousY)>.00024)))
                Retreat("drift",k<=64?0:s.Stage);
            previousY=s.Y;
            Lift=0;
            if(k<64&&!Abort){
                build=both>=2?build+1:Math.Max(0,build-1);
                Limit=.55+(load-.55)*Smooth(build/10.0);
                double pos=.038*Smooth((k-2)/51.0);
                if(fast&&k>=18&&k<=41)pos+=(.038*Smooth((k-2)/39.0)-pos)*Smooth((k-18)/8.0);
                if(fast&&k>41&&k<53)pos=.038;
                All(pos);
                return;
            }
            if(k==64&&both<3)Retreat("no_opposition",0);
            double slip=s.Stage-s.Z;
            if(k>64&&k<185&&!Abort&&Release<0){
                lost=s.Both?0:lost+1;
                if(lost>=3)Retreat("lost_contact",s.Stage);
                else if(slip>.009)Retreat("slip",s.Stage);
                else if(s.Both&&slip>Math.Max(.0001,previousSlip)&&load<9.6)
                    load=Math.Min(9.6,load+Math.Min(2.4,(slip-previousSlip)*11500));
            }
            previousSlip=slip;
            double t=Unit(Math.Min(k-64,204-k)/54.0);
            Lift=.064*(t<2.0/3?1.5*t*t:1-3*(1-t)*(1-t));
            if(Abort)Lift=returnFrom*(1-Smooth((k-AbortTick)/44.0));
            All(.038);
            if((k>=187||Abort)&&!hold.HasValue&&s.Support>.002)
                hold=!Abort||AbortTick>64?Clamp(s.Stage):0;
            if(hold.HasValue){
                if(Release<0&&s.Support<=.002)hold=Math.Max(-.0004,hold.Value-.00012);
                Lift=hold.Value;
            }else if(k>=204)Lift=Math.Max(-.0004,-(k-204)*.00006);
            if((k>=218||Abort)&&Release<0&&supported>=3){
                Release=k;
                for(int i=0;i<5;i++)open[i]=Math.Max(0,Math.Min(.038,enc[i]));
            }
            if(k>=232&&Release<0)Retreat("missing_support",s.Stage);
            Limit=!Abort||AbortTick>64?load:.55;
            if(Release>=0){
                Limit=Math.Min(Limit,Math.Max(1,Limit*(1-Smooth((k-Release)/7.0))));
                for(int i=0;i<5;i++)Pads[i]=open[i]*(1-Smooth((k-Release)/30.0));
            }
        }

        void Traction(int k,Sample s){
            if(Abort||hold.HasValue)return;
            if(start<0&&k>=(fast?39:50)&&both>=4&&Limit>=9.599)start=k;
            if(start<0)return;
            if(start<64&&k<150){
                if(k<=64)lost=s.Both?0:lost+1;
                if(k<118&&(lost>=3||s.Stage-s.Z>.009||
                    (s.Support>.002&&s.Stage-s.Z>.0025&&s.Z<.0005))){
                    Retreat(lost>=3?"lost_contact":"slip",s.Stage);Lift=s.Stage;return;
                }
                Lift=Raise(Math.Min(1.0,(k-start)/(118.0-start)),fast?.76:.72);
            }
            if(k>start&&k<118&&(weight>=1.8||weight<=.64))
                Lift=Raise((k-start)/(118.0-start),.85);
            if(k>=150&&k<210)Lift=Raise((210-k)/60.0,.83);
            if(k>start&&k<96){
                stall=s.Both&&s.Stage-s.Z>.001&&s.Z<.0005&&weight>0&&s.Support>.2*weight?stall+1:0;
                if(stall>=2){Retreat("traction_shortfall",s.Stage);Lift=s.Stage;return;}
            }
            if(!fast||start>=64)return;
            if(k>start&&k<118)Lift=Raise((k-start)/(118.0-start),.89);
            if(k>=150&&k<214)Lift=Raise((214-k)/64.0,.89);
        }

        void Approach(int k,double[] enc){
            if(Abort)return;
            bool rim=policy==Policy.Rim;
            if(!rim&&!hold.HasValue&&k>=18&&(weight<=.64||weight>=2.25)){
                if(k<53)All(Pads[0]+(.038*Smooth((k-2)/34.0)-Pads[0])*Smooth((k-18)/8.0));
                if(start<0&&k>=34&&both>=4&&Limit>=9.599)start=k;
                if(k>start&&start>=0&&k<118)Lift=Raise((k-start)/(118.0-start),.935);
            }
            if(k<54&&both==0)
                for(int i=0;i<5;i++)Pads[i]=Math.Min(enc[i]+(rim?.0026:.0045),Pads[i]);
            if(policy!=Policy.Early||k<8||initial<2.25||hold.HasValue)return;
            if(k<54){
                double aim=Math.Min(.038,(k-2)*.00142);
                for(int i=0;i<5;i++)Pads[i]=both==0?Math.Min(enc[i]+.0045,aim):aim;
                if(both>=2){
                    load=Math.Max(load,Math.Min(9.6,4.8+(both-2)*1.6));
                    Limit=Math.Max(Limit,.55+(load-.55)*Smooth((both-1)/6.0));
                }
            }
            if(start<0&&k>=14&&both>=4&&Limit>=9.599)start=k;
            if(k>start&&start>=0&&k<118)Lift=Raise((k-start)/(118.0-start),.91);
        }

        public bool Step(int k,Sample s,double[] enc,bool valid=true){
            if(Halted||Steps>=264)return false;
            if(k!=Steps||!valid||enc==null||enc.Length!=5||
               !(Math.Abs(s.X)<=5&&Math.Abs(s.Y)<=5&&Math.Abs(s.Z)<=5&&Math.Abs(s.Stage)<=1&&
                 s.Thumb>=0&&s.Opposing>=0&&s.Support>=0&&s.Support+s.Thumb+s.Opposing<double.MaxValue)){
                Stop("tracking");return false;
            }
            for(int i=0;i<5;i++)if(!(Math.Abs(enc[i])<=.2)){Stop("encoder");return false;}
            BaseStep(k,s,enc);Traction(k,s);Approach(k,enc);
            Trim=0;
            if(!Abort&&Release<0){
                if(start<0||k<=start)neutral=previousX=s.X;
                else{
                    Trim=Math.Max(-1.4,Math.Min(1.4,-600*(s.X-neutral)-18*(240*(s.X-previousX))));
                    previousX=s.X;
                }
            }
            if(!(Limit>=Math.Abs(Trim)&&Limit<=9.6&&Lift<=.064)||(Release==k&&s.Support<=.002)){
                Stop("budget");return false;
            }
            Steps++;return true;
        }
    }
}
