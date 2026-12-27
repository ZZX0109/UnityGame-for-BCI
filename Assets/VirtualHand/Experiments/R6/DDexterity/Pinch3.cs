using System;
namespace Neuralife.R6
{
    // Reduced opposed pair. World Y is up. Kinematic pads exercise limited tangential traction.
    public sealed class Pinch3
    {
        public double X,Y,Z,Vx,Vy,Vz,Rad,Spin,Slip,Normal,Residual,Aid;
        public bool Held,Stopped;
        public readonly double Mass,Radius;
        public readonly bool Cup;
        public double Mu=.52;
        public int Count;
        double dwell;
        public Pinch3(bool cup=false) {
            Cup=cup;Mass=cup?.21:.074;Radius=cup?.033:.024;
        }
        public void Stop(){Stopped=true;Normal=Aid=0;Held=false;}
        static double Limit(double x,double l){return Math.Max(-l,Math.Min(l,x));}
        public void Tick(double dt,bool grip,bool opposed,double padX,double padY,double padZ,
                         double vx,double vy,double vz,double roll,bool adaptive)
        {
            if(Stopped)return;
            double sum=dt+padX+padY+padZ+vx+vy+vz+roll+Mu;
            if(double.IsNaN(sum)||double.IsInfinity(sum)||dt<=0||dt>.021||Mu<0){Stop();return;}
            bool loaded=grip&&opposed&&Math.Abs(X-padX)<.003&&Math.Abs(Y-padY)<Radius&&Math.Abs(Z-padZ)<.014;
            Aid=loaded&&adaptive?Math.Min(4.8,Aid+40*dt):0;
            Normal=loaded?4.8+Aid:0;
            double fx=Mass*(vx-Vx)/dt,fy=Mass*(9.81+(vy-Vy)/dt),fz=Mass*(vz-Vz)/dt;
            double inertia=.5*Mass*Radius*Radius,torque=inertia*(roll-Spin)/dt;
            double nx=Limit(fx,Normal),py=0,pz=0,t=0;
            for(int s=-1;s<=1;s+=2){
                double y=(fy+s*torque/Radius)*.5,z=fz*.5;
                double fn=Normal-.5*Math.Abs(nx)+s*nx*.5;
                double factor=Math.Min(1,Mu*fn/Math.Max(1e-12,Math.Sqrt(y*y+z*z)));
                py+=factor*y;pz+=factor*z;t+=s*Radius*factor*y;
            }
            Residual=Math.Sqrt((fx-nx)*(fx-nx)+(fy-py)*(fy-py)+(fz-pz)*(fz-pz));
            Vx+=dt*nx/Mass; Vy+=dt*(py/Mass-9.81); Vz+=dt*pz/Mass;
            Spin+=dt*t/inertia;Rad+=dt*Spin;
            X+=dt*Vx;Y+=dt*Vy;Z+=dt*Vz;
            if(Y<=0){Y=0;Vy=Math.Max(0,Vy);Vx*=.55;Vz*=.55;Spin*=.55;}
            if(loaded)Slip+=dt*Math.Sqrt((vy-Vy)*(vy-Vy)+(vz-Vz)*(vz-Vz));
            dwell=loaded&&Residual<.03?dwell+dt:0;
            Held=dwell>=.06-1e-9;Count++;
        }
    }
}
