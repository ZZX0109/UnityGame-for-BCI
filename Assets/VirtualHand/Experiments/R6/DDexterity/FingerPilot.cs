using System;

namespace Neuralife.R6
{
    // 50 Hz contact feedback. Noise and the manual stroke are inputs, never a target trajectory.
    public sealed class FingerPilot
    {
        public enum Aid { Manual, Hint, Plan, Guard }
        static readonly string[] names={"thumb","index","support","wrist"};
        static readonly double[,] weights={{1,.7,.7,0},{.85,1,.83,0},{.6,.64,.64,.64},{1,1,1,1}};
        static readonly double[] costs={.30,.24,.11,.6};
        readonly DPoint rest;
        readonly double[] queue=new double[3],command=new double[4];
        public readonly double[] Angles=new double[4];
        public readonly DPoint[] Pads=new DPoint[26];
        public readonly ContactBody Body;
        public readonly Aid Policy;
        public bool Support{get;private set;}
        public string Hint{get;private set;}="";
        public double Wrist,Cost,Peak;
        bool previousHold;
        bool Apply=>Policy==Aid.Plan||Policy==Aid.Guard;
        bool NeedSupport(){
            if(Support||Body.Slip>=.004||(!previousHold&&Body.Owner!="R")||
                !(Body.Phase=="hold"||Body.Phase=="slip"||Body.Phase=="regrasp"))return false;
            bool thumb=false,middle=false;
            for(int i=0;i<Body.Count;i++){
                var node=Body.Graph[i];
                if(node.Left||!(node.Confidence>=.7&&node.Gap>=-.00265&&node.Gap<=0))continue;
                if(node.Index==9||node.Index==10)return false;
                thumb|=node.Index==4||node.Index==5;
                middle|=node.Index==14||node.Index==15;
            }
            return thumb&&middle;
        }
        public bool End=>Body.Stopped||Body.Steps>=94;
        public bool Passed=>!Body.Stopped&&Body.Steps==94&&Body.Owner=="R"&&Math.Abs(Body.Angle)<=5&&
            Body.Slip<=.008&&Body.Position.Y-rest.Y>.025;

        public FingerPilot(Aid policy,double angle){
            if((int)policy<0||(int)policy>3)throw new ArgumentException("policy");
            Policy=policy;Body=new ContactBody(angle:angle);rest=Body.Position;
        }

        // Only the current grasp's contacts, a delayed angle, slip and remaining budget are visible.
        int Select(double observed){
            bool thumb=false,index=false,middle=false,ring=false,collision=false;
            for(int i=0;i<Body.Count;i++){
                var c=Body.Graph[i];
                if(c.Left)continue;
                collision|=c.Gap<-.00265;
                if(!(c.Confidence>=.7&&c.Gap<=0))continue;
                if(c.Index==4||c.Index==5)thumb=true;
                if(c.Index==9||c.Index==10)index=true;
                if(c.Index==14||c.Index==15)middle=true;
                if(c.Index==19||c.Index==20)ring=true;
            }
            if(!thumb||!(index||middle||ring)||Cost>=50)return -1;
            double bound=Math.Min(2,50-Cost),d=Math.Max(-bound,Math.Min(bound,-observed));
            int best=-1;double score=double.PositiveInfinity;
            for(int a=0;a<4;a++){
                if(!index&&a!=2||!middle&&a==1)continue;
                double pred=.5*(d*weights[a,0]+.5*(d*weights[a,1]+d*weights[a,2]));
                double mismatch=0;
                for(int j=0;j<3;j++)mismatch=Math.Max(mismatch,Math.Abs(d*weights[a,j]-pred));
                double risk=Body.Slip*80*Math.Abs(pred)*(a==2?.5:1);
                double q=Math.Abs(observed+pred)+risk+.45*costs[a]+.4*mismatch+
                    (collision&&a!=2?3:0)+.12/(.1+Math.Abs(pred));
                if(q<score){score=q;best=a;}
            }
            if(best>=0)for(int j=0;j<4;j++)command[j]=d*weights[best,j];
            return best;
        }

        public void Stop(string why="cancel"){
            Hint="";Array.Clear(command,0,4);Body.Stop(why);
        }

        public void Step(double manual,double noise,bool missingIndex=false,bool valid=true){
            if(End)return;
            if(!valid||!(Math.Abs(manual)<=2&&Math.Abs(noise)<=20)){Stop("tracking");return;}
            int k=Body.Steps;
            queue[k%3]=Math.Round(Body.Angle,1,MidpointRounding.ToEven)+noise+.3;
            double observed=queue[(k+1)%3];
            Hint="";
            if(Policy==Aid.Guard&&k>=45&&k<86&&NeedSupport()){
                Support=true;Angles[3]=(Angles[1]+Angles[2])*.5;Hint="brace";
            }
            previousHold=Body.Owner=="R";
            if(Body.Owner=="R"&&k>=45&&k<86&&Math.Abs(observed)>1.25&&Policy!=Aid.Manual){
                int a=Select(observed);
                if(a>=0){
                    Hint=names[a];
                    if(Apply){
                        double step=0;
                        for(int j=0;j<4;j++)step=Math.Max(step,Math.Abs(command[j]));
                        Peak=Math.Max(Peak,step);Cost+=step;
                        if(a==3)Wrist+=command[0];
                        else for(int j=0;j<4;j++)Angles[j]+=command[j];
                        if(a==2&&!Support){Angles[3]=(Angles[1]+Angles[2])*.5;Support=true;}
                    }
                }
            }
            var center=rest+new DPoint(0,.035*Math.Max(0,Math.Min(1,(k-7)/24.0)),0);
            Body.Pads(Pads,center,0,fingers:Support?4:3);
            for(int j=0;j<4;j++){
                Angles[j]+=manual;
                if(j==3&&!Support)continue;
                int id=4+5*j;
                double rad=(Angles[j]+Wrist)*Body.Radius/(Body.Radius+.007)*Math.PI/180;
                Pads[id]=center+(Pads[id]-center).Rotate(new DPoint(0,0,rad));
            }
            if(missingIndex)Pads[9].Z+=.3;
            Body.Tick(Pads,rightTrust:.98,adapt:Apply);
            if(Body.Stopped)Hint="";
        }
    }
}
