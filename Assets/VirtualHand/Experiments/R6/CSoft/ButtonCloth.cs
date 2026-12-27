using System;
using System.Collections.Generic;
namespace Neuralife.R6
{
    // 5 ms solver. A kinematic sphere against a deformable annulus. The outer rim is fixed.
    public sealed class ButtonCloth
    {
        const int N=24,Count=N*5;
        const double H=.005;
        public readonly DPoint[] Points=new DPoint[Count];
        readonly DPoint[] old=new DPoint[Count],velocity=new DPoint[Count],shift=new DPoint[Count];
        readonly List<Link> links=new List<Link>();
        readonly int[] degree=new int[Count];
        readonly double[] lambda;
        struct Link { public int A,B; public double Length,Alpha; }
        public DPoint Center=new DPoint(0,0,-.03);
        public double Travel,Shift,Peak,Strain;
        public int Steps,Direction;
        public string Reason="";
        public bool Done=>Steps==49||Reason!="";
        public bool Passed=>Steps==49&&Reason=="";
        double lastInc,previousGap,offset;
        bool missed;
        static double W(int i)=>i<Count-N?5000:0;
        void Add(int i,int j,double compliance){
            links.Add(new Link{A=i,B=j,Length=(Points[i]-Points[j]).Length,Alpha=compliance/(H*H)});
            degree[i]++;degree[j]++;
        }
        public ButtonCloth(){
            for(int i=0;i<Count;i++){
                double angle=(i%N)*2*Math.PI/N;
                Points[i]=new DPoint(Math.Cos(angle),Math.Sin(angle),0)*(.013+.006*(i/N));
            }
            for(int i=0;i<Count-N;i++){
                int a=i-i%N;
                Add(i,a+(i+1)%N,.00018);
                for(int j=-1;j<=1;j++)Add(i,a+N+(i+N+j)%N,.00024);
                if(i<3*N)Add(i,i+2*N,.0006);
            }
            lambda=new double[links.Count];
        }
        void Advance(){
            Array.Copy(Points,old,Count);
            Array.Clear(lambda,0,lambda.Length);
            for(int i=0;i<Count;i++)Points[i]+=velocity[i]*H;
            for(int iter=0;iter<8;iter++){
                Array.Clear(shift,0,Count);
                for(int k=0;k<links.Count;k++){
                    var e=links[k];int i=e.A,j=e.B;
                    var d=Points[i]-Points[j];
                    double l=d.Length;
                    double dl=(e.Length-l-e.Alpha*lambda[k])/(W(i)+W(j)+e.Alpha)*1.6/Math.Max(degree[i],degree[j]);
                    lambda[k]+=dl;
                    var change=d*(dl/Math.Max(l,1e-10));
                    shift[i]+=change*W(i);shift[j]-=change*W(j);
                }
                for(int i=0;i<Count-N;i++){
                    Points[i]+=shift[i];var d=Points[i]-Center;
                    double len=d.Length;
                    if(len<.010)Points[i]+=d*((.010-len)/Math.Max(len,1e-10));
                }
            }
            for(int i=0;i<Count;i++)velocity[i]=(Points[i]-old[i])*(.84/H);
            foreach(var link in links){
                var a=Points[link.A]-Center;var e=Points[link.B]-Points[link.A];
                double t=Math.Max(0,Math.Min(1,-a.Dot(e)/Math.Max(1e-12,e.Dot(e))));
                Peak=Math.Max(Peak,.010-(a+e*t).Length);
                Strain=Math.Max(Strain,Math.Abs(e.Length/link.Length-1));
            }
        }
        bool Inside(){
            bool odd=false;
            for(int i=0;i<N;i++){
                var a=Points[i]-Center;var b=Points[(i+1)%N]-Center;
                if((a.Y>0)!=(b.Y>0)&&((a.X*b.Y-a.Y*b.X>0)==(b.Y>a.Y)))odd=!odd;
            }
            return odd;
        }
        public void Stop(string why="cancel"){if(!Done)Reason=why;}
        public void Step(bool cut,bool support,bool advance,double initialOffset,bool respond=true,bool coast=true){
            if(Done||!cut)return;
            if(!support){Stop("support_lost");return;}
            if(!(Math.Abs(initialOffset)<=.06)){Stop("invalid");return;}
            if(!advance)return;
            if(Steps==0)offset=initialOffset;
            double z=-.03+Steps*.00125;
            if(respond&&Steps>0&&z>=-.01&&z<=0){
                double sum=0;int count=0;
                for(int i=0;i<N;i++)if((Points[i]-Center).Length<=.010001){
                    sum+=(Center.X-Points[i].X)/.01;count++;
                }
                double inc=count>0?Math.Max(-.001,Math.Min(.001,.0016*sum/count)):coast?.5*lastInc:0;
                lastInc=count>0?inc:0;
                double next=Math.Max(-.006,Math.Min(.006,Shift+inc));
                Travel+=Math.Abs(next-Shift);Shift=next;
            }
            Center=new DPoint(offset+Shift,0,z);
            Advance();
            double mean=0,max=double.NegativeInfinity;
            for(int i=0;i<N;i++){mean+=Points[i].Z;max=Math.Max(max,Points[i].Z);}
            double gap=z-mean/N;
            if(Steps>0&&((previousGap<0&&gap>=0)||(previousGap>0&&gap<=0))){
                Direction=previousGap<0?1:-1;
                if(!Inside())missed=true;
            }
            previousGap=gap;
            if(++Steps==49)
                Reason=missed?"outside_aperture":Direction<0?"reverse":Direction==0||z-max<.010?"incomplete":
                    Peak>.003?"rim_collision":Strain>.10?"strain":"";
        }
    }
}
