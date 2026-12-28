using System;

namespace Neuralife.R6
{
    // Scripted planar right arm, SI, fixed 10 ms. No device IO or actuation.
    public sealed class CoupledReach
    {
        public enum Policy { None, Fixed, Need, Bounded, Trim, Settle, Fast }
        const double Dt = .01, Rad = Math.PI/180, Home = 20*Rad;
        readonly double strength, scale, offset, tilt, phase, aGoal, bGoal;
        public readonly Policy Mode;
        public int Samples { get; private set; }
        public double Positive { get; private set; }
        public double Negative { get; private set; }
        public double Peak { get; private set; }
        public int ActiveMs { get; private set; }
        public string Reason { get; private set; } = "";
        public bool Stopped => Reason.Length > 0;
        public double Shoulder => shoulder.Angle;
        public double Elbow => elbow.Angle;
        public double ShoulderAid => shoulder.Aid;
        public double ElbowAid => elbow.Aid;
        public double Upper => .295 * scale;
        public double Fore => .265 * scale;
        public double AxisMm => AxisAt(Elbow);
        double AxisAt(double q) => 1000*(Math.Abs(offset)+.12*Math.Abs(Math.Sin(tilt*Rad*.5)*Math.Sin(q)));
        public double ErrorMm {
            get {
                double y = Upper*(Math.Cos(Shoulder)-Math.Cos(aGoal)) + Fore*(Math.Cos(Shoulder+Elbow)-Math.Cos(aGoal+bGoal));
                double z = Upper*(Math.Sin(Shoulder)-Math.Sin(aGoal)) + Fore*(Math.Sin(Shoulder+Elbow)-Math.Sin(aGoal+bGoal));
                return 1000*Math.Sqrt(y*y+z*z);
            }
        }
        public bool Reached => !Stopped && ErrorMm<=35;
        readonly Joint shoulder = new Joint(0);
        readonly Joint elbow = new Joint(Home);
        double lastA, lastB;
        int stable;

        public CoupledReach(Policy mode, int height=1, double strength=.88, double scale=1,
                            double offset=.003, double tilt=3, double phase=.4)
        {
            Mode=mode; this.strength=strength; this.scale=scale; this.offset=offset; this.tilt=tilt; this.phase=phase;
            aGoal = Rad*(height==0 ? 26 : height==1 ? 45 : 62);
            bGoal = Rad*(height==0 ? 65 : height==1 ? 85 : 97);
            if (!(height>=0 && height<=2 && strength>=0 && strength<=1 && scale>=.8 && scale<=1.2 &&
                  Math.Abs(offset)<=.015 && Math.Abs(tilt)<=8 && Math.Abs(phase)<=2*Math.PI &&
                  Enum.IsDefined(typeof(Policy),mode))) Stop("profile");
        }
        static double Limit(double value,double cap) => Math.Max(-cap,Math.Min(cap,value));
        sealed class Joint
        {
            public double Angle, Speed, Aid;
            double previous, rate, stall, bias;
            public Joint(double start) { Angle=previous=start; }
            public void Control(double goal,double user,double observed,Policy mode,int still)
            {
                double estimate=.6*observed+.4*previous;
                rate=.35*(estimate-previous)/Dt+.65*rate;
                previous=estimate;
                double error=goal-estimate, speed=Math.Sign(error)*rate, cmd=0;
                bool active=Math.Abs(user)>.03, aligned=active && error*user>0;
                bool bounded=mode==Policy.Bounded || mode==Policy.Trim || mode==Policy.Settle || mode==Policy.Fast;
                if(mode==Policy.Fixed && active) cmd=.42*Math.Sign(user);
                if(mode==Policy.Need && aligned && Math.Abs(error)>.035)
                    cmd=6*error*Math.Max(0,Math.Min(1,1-speed/1.8));
                if(bounded) {
                    stall=active && speed<.52 ? stall+Dt : 0;
                    bool allow=aligned && Math.Abs(error)>.025 && stall>=.06;
                    if(allow) cmd=11*error-.55*rate;
                    if(mode!=Policy.Bounded) {
                        if(!aligned || bias*user<0) bias=0;
                        if(allow && Math.Abs(cmd+bias)<2 && speed<.22 &&
                           (mode==Policy.Trim || (still>=6 && Math.Abs(error)>.045)))
                            bias=Limit(bias+(mode==Policy.Fast?18:12)*Dt*error,.85);
                        cmd+=bias;
                    }
                    if(cmd*user<=0) cmd=0;
                }
                Aid+=Limit(Limit(cmd,2)-Aid,.06);
                if(bounded && (!active || Aid*user<=0)) Aid=0;
            }
        }
        public void Stop(string reason="cancel")
        {
            if(!Stopped) Reason=string.IsNullOrEmpty(reason) ? "cancel" : reason;
            shoulder.Aid=elbow.Aid=shoulder.Speed=elbow.Speed=0;
        }
        public void Step(bool valid=true, double ageMs=0, bool jam=false, double sensorError=0)
        {
            if(Stopped) return;
            if(!valid || !(ageMs>=0 && ageMs<=50)) { Stop("invalid sample");return; }
            if(jam) { Stop("jam");return; }
            int k=Samples;
            double t=Math.Min(1,k/100.0);
            t=t*t*(3-2*t);
            double ga=t*aGoal, gb=Home+t*(bGoal-Home);
            double oa=Shoulder+.0015*Math.Sin(phase+k*.21)+sensorError;
            double ob=Elbow+.0015*Math.Sin(k*.15);
            if(!(Math.Abs(oa-Shoulder)<=.08 && Math.Abs(ob-Elbow)<=.08)) {Stop("sensor");return;}
            stable=k>0 && Math.Abs(ga-lastA)<.0001 && Math.Abs(gb-lastB)<.0001 ? stable+1 : 0;
            lastA=ga; lastB=gb;
            double preset=.29*Math.Sin(ga+gb);
            double ua=strength*5*ga+strength*(.9*Math.Sin(ga)+preset);
            double ub=strength*3*(gb-Home)+strength*preset;
            shoulder.Control(ga,ua,oa,Mode,stable);
            elbow.Control(gb,ub,ob,Mode,stable);
            double c=.035*Math.Cos(Elbow), s=.035*Math.Sin(Elbow);
            double m=.26+2*c, cross=.06+c, det=.06*m-cross*cross;
            double u=shoulder.Speed,w=elbow.Speed,g=.29*Math.Sin(Shoulder+Elbow);
            double fa=ua+ShoulderAid+s*(2*u*w+w*w)-(.9*Math.Sin(Shoulder)+g)-2.3*u-5*Shoulder;
            double fb=ub+ElbowAid-s*u*u-g-1.1*w-3*(Elbow-Home);
            shoulder.Speed+=Dt*(.06*fa-cross*fb)/det;
            elbow.Speed+=Dt*(m*fb-cross*fa)/det;
            double da=shoulder.Speed*Dt, db=elbow.Speed*Dt;
            double wa=da*ShoulderAid, wb=db*ElbowAid;
            double cost=Math.Max(0,wa)+Math.Max(0,wb);
            if(!(Positive+cost<=10)) { Stop("work");return; }
            if(!(Shoulder+da>=-.08 && Shoulder+da<=100*Rad && Elbow+db>=-.08 && Elbow+db<=145*Rad))
                { Stop("limit");return; }
            // Validate the proposed pose before counting the step or its work.
            if(AxisAt(Elbow+db)>15) { Stop("axis at cuff");return; }
            Positive+=cost; Negative+=Math.Min(0,wa)+Math.Min(0,wb);
            shoulder.Angle+=da; elbow.Angle+=db; Samples++;
            double peak=Math.Max(Math.Abs(ShoulderAid),Math.Abs(ElbowAid));
            Peak=Math.Max(peak,Peak);
            if(peak>1e-6)ActiveMs+=10;
        }
    }
}
