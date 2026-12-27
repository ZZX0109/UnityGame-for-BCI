using System;
namespace Neuralife.R6
{
    // 5x5 compressible columns on a table. Scalar XPBD with neighbour shear springs.
    public sealed class Compression
    {
        public const int N=5;
        public readonly double[] Y=new double[N*N];
        readonly double[] speed=new double[N*N], lambda=new double[3*N*N];
        public bool Stopped {get;private set;}
        public Compression() { for(int i=0;i<Y.Length;i++) Y[i]=.06; }
        void Project(int i,int j,int slot,double alpha)
        {
            double c=Y[i]-(j<0?.06:Y[j]);
            double dl=(-c-alpha*lambda[slot])/((j<0?1:2)+alpha);
            lambda[slot]+=dl; Y[i]+=dl;
            if(j>=0) Y[j]-=dl;
        }
        public void Step(double press,double compliance,bool valid)
        {
            if (!valid || !(press>=0 && press<=.032 && compliance>=0 && compliance<=.1))
                Stopped=true;
            Array.Clear(lambda,0,lambda.Length);
            if(Stopped) { Array.Clear(speed,0,speed.Length); return; }
            const double dt=.01;
            var old=(double[])Y.Clone();
            for(int i=0;i<Y.Length;i++) Y[i]+=speed[i]*dt;
            double a=compliance/(dt*dt);
            for(int k=0;k<8;k++)
                for(int i=0;i<Y.Length;i++)
                {
                    Project(i,-1,i,a);
                    if(i%N>0) Project(i,i-1,25+i,a*3);
                    if(i>=N) Project(i,i-N,50+i,a*3);
                    if(Math.Abs(i%N-2)<=1 && Math.Abs(i/N-2)<=1) Y[i]=Math.Min(Y[i],.06-press);
                    Y[i]=Math.Max(.002,Y[i]);
                }
            for(int i=0;i<Y.Length;i++) speed[i]=.68*(Y[i]-old[i])/dt;
        }
    }
}
