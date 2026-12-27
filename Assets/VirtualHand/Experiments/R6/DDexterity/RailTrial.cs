using System;

namespace Neuralife.R6
{
    // SI. The adapter owns the physics world. Each command consumes the last solved
    // sample. A second command without a fresh solve is an unrecoverable stream fault.
    public sealed class RailTrial
    {
        public const double Dt=1.0/240, PadMass=.023, Base=.043, Span=.056;
        public const int Duration=264;
        public struct Pad {
            public double X,H,Vx,Vh;
            public bool Valid=>Math.Abs(X)<1 && Math.Abs(H)<1 &&
                Math.Abs(Vx)<50 && Math.Abs(Vh)<50;
        }
        public struct State {
            public Pad Left,Right;
            public double X,H,Y,Thumb,Opposing,Support;
            public bool Valid=>Left.Valid && Right.Valid &&
                Math.Abs(X)<1 && Math.Abs(H)<1 && Math.Abs(Y)<1 &&
                Thumb>=0 && Opposing>=0 && Support>=0 &&
                Thumb+Opposing+Support<1e5;
        }
        public struct Output { public double Lx,Lh,Rx,Rh; }
        public readonly TransferPilot Pilot = new TransferPilot(TransferPilot.Policy.Early);
        readonly double[] enc=new double[5];
        TransferPilot.Sample last;
        State state;
        bool pending,anchored,high;
        double ax,ay,az,originX,originY,center,start,weight,previousLift,previousSpeed;
        public double TargetHeight{get;private set;}
        public int Tick{get;private set;}
        public bool Dropped{get;private set;}
        public double Slip{get;private set;}
        public double PadSlip{get;private set;}
        double padX;
        public double Lag{get;private set;}
        public double Moved{get;private set;}
        public double Landing{get;private set;}
        public int Stable{get;private set;}
        public int Supported{get;private set;}
        public int Open{get;private set;}
        public bool Done=>Tick==Duration || Pilot.Halted;
        public bool Passed=>Tick==Duration && !Pilot.Halted && Pilot.AbortTick<0 &&
            Pilot.Transferring && high && anchored && !Dropped && Stable>=30 &&
            Moved>=.025 && Landing<=.008 && Supported>0 && Open>=8 &&
            Pilot.Release>=0 && Math.Max(PadSlip,Math.Max(Lag,Slip))<=.008;
        readonly bool compensated;
        public RailTrial(bool compensated=true){
            this.compensated=compensated;
            state.Left.X=-Span;state.Right.X=Span;
            state.Left.H=state.Right.H=Base;
        }
        static double Smooth(double x){x=Math.Max(0,Math.Min(1,x));return x*x*(3-2*x);}
        static double Drive(double error,double speed,double limit,double gravity=0){
            double force=PadMass*(gravity+(.4*error/Dt-speed)/Dt);
            return Math.Max(-limit,Math.Min(limit,force));
        }
        public void Stop(string reason="cancel"){pending=false;Pilot.Stop(reason);}
        public bool Begin(out Output force){
            force=default;
            if(Done)return false;
            if(pending){Stop("missing_solve");return false;}
            var l=state.Left;var r=state.Right;
            enc[0]=l.X-center+Span;enc[1]=center+Span-r.X;
            if(!Pilot.Step(Tick,last,enc))return false;
            if(Tick==1)start=state.X;
            if(!Pilot.Transferring || Pilot.AbortTick<0){
                center=start*Smooth((Tick-1)/13.0);
                if(Pilot.Transferring)center+=.032*Smooth((Tick-96)/53.0);
            }
            force.Lx=Drive(center-Span+Pilot.Pads[0]-l.X,l.Vx,Pilot.Limit+Math.Min(0,Pilot.Trim));
            force.Rx=Drive(center+Span-Pilot.Pads[1]-r.X,r.Vx,Pilot.Limit-Math.Max(0,Pilot.Trim));
            // A position target close to a narrow box can leave both pads
            // force-starved. Use bounded compression only while opposed and closing.
            if(compensated && last.Both && Pilot.Release<0 && Pilot.AbortTick<0 &&
                Pilot.Pads[0]>enc[0] && Pilot.Pads[1]>enc[1]){
                force.Lx=Pilot.Limit+Math.Min(0,Pilot.Trim);
                force.Rx=-Pilot.Limit+Math.Max(0,Pilot.Trim);
            }
            if(Tick>=4 && Tick<=7)weight+=last.Support/4;
            TargetHeight=Pilot.Lift;
            // Spread the reversal. Keep the original transfer and support windows.
            // A measured touchdown or abort always returns control to the pilot.
            if(compensated && weight>=1.55 && Tick>=145 && Tick<214 && Pilot.AbortTick<0 &&
                Pilot.Release<0 && last.Support<=.002 && Pilot.Lift>0){
                double t=(214-Tick)/69.0;
                TargetHeight=.064*(t<.8?t*t/.8:1-(1-t)*(1-t)/.2);
            }
            double speed=(TargetHeight-previousLift)/Dt;
            double accel=Math.Max(-9.81,Math.Min(1.35,(speed-previousSpeed)/Dt));
            previousLift=TargetHeight;previousSpeed=speed;
            double gravity=9.81;
            if(compensated && last.Both && Pilot.Release<0 && Pilot.AbortTick<0 && Pilot.Lift>0)
                gravity+=Math.Min(2.6,weight)*(1+accel/9.81)/(2*PadMass);
            force.Lh=Drive(Base+TargetHeight-l.H,l.Vh,40,gravity);
            force.Rh=Drive(Base+TargetHeight-r.H,r.Vh,40,gravity);
            pending=true;
            return true;
        }
        public bool End(State s){
            if(Done)return false;
            if(!pending||!s.Valid){Stop("bad_solve");return false;}
            pending=false;state=s;
            last=new TransferPilot.Sample{
                X=s.X-center,Y=s.Y,Z=s.H-.04,Stage=(s.Left.H+s.Right.H)/2-Base,
                Support=s.Support,Thumb=s.Thumb,Opposing=s.Opposing
            };
            int k=Tick++;
            bool on=s.Support>.002;
            if(k==95){originX=s.X;originY=s.Y;}
            if(k==149)Moved=s.X-originX;
            double z=last.Z-last.Stage;
            double dx=s.X-(s.Left.X+s.Right.X)/2;
            if(TargetHeight>0 && last.Both && !anchored){
                padX=dx;
                anchored=true;ax=last.X;ay=last.Y;az=z;
            }
            if(anchored && Pilot.Release<0){
                PadSlip=Math.Max(PadSlip,Math.Sqrt(Sq(dx-padX)+Sq(last.Y-ay)+Sq(z-az)));
                Slip=Math.Max(Slip,Math.Sqrt(Sq(last.X-ax)+Sq(last.Y-ay)+Sq(z-az)));
            }
            if(last.Z>.05 && !on)high=true;
            if(high && on && k<150)Dropped=true;
            if(k>=118 && k<150){
                if(last.Z>.05 && last.Both && !on)Stable++;
                Lag=Math.Max(Lag,.064-last.Z);
            }
            if(k>=211 && k<218 && on && last.Both)Supported++;
            if(k>=254 && on && s.Thumb<=.002 && s.Opposing<=.002 && Math.Abs(last.Z)<.002)Open++;
            Landing=Math.Sqrt(Sq(s.X-originX-.032)+Sq(s.Y-originY));
            return true;
        }
        static double Sq(double v)=>v*v;
    }
}
