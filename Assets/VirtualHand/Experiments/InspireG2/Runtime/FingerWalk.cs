using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    // Outputs joint commands and a wrist reference only. No write access to a rigid body.
    public sealed class FingerWalk
    {
        public const float BallRadius=.01875f;
        public const float HalfStroke=15;
        public static bool Active(Arena a)=>a==Arena.Transfer||a==Arena.Spool||a==Arena.Bead;
        public static float Height(Arena mode)=>mode==Arena.Spool?MeshWorkpiece.HalfHeight:mode==Arena.Bead?MeshWorkpiece.BeadHalfHeight:BallRadius;
        public static Vector3 Start(Setup cfg)=>new Vector3(cfg.spawn.x,cfg.spawn.y,Height(cfg.arena));
        public static Vector3 Park(Setup cfg)=>Start(cfg)+new Vector3(.010f,-.020f,.068f);
        public static readonly Vector3 Center=DexterousPose.Origin;
        readonly DexterousPose ik;
        public readonly Quaternion wrist;
        readonly Vector3[] direction=new Vector3[3],targets=new Vector3[3];
        readonly Arena mode;
        float opening,shift,angle,requestedAngle,requestedShift;
        int remaining,sign,tick;
        bool closing;
        public bool Walking=>remaining>0;
        public int Exchanges{get;private set;}
        public bool WasUnloaded{get;private set;}
        public int SignRequested=>sign;
        int priorMask;
        public int Completed{get;private set;}
        public bool Closed=>closing&&opening<=0;
        public bool Open=>!closing&&opening>=1;
        public float Shift=>shift;
        public float Stroke=>angle;
        public int Swing{get;private set;}
        public float Error=>ik.Residual;
        public string fault{get;private set;}="";
        public FingerWalk(Mechanism m,Arena arena)
        {
            if(!Active(arena))throw new ArgumentException();
            mode=arena;opening=1;
            var fk=new FK(m);fk.Set(DexterousPose.Neutral());
            ik=new DexterousPose(m);
            Vector3 x=(fk.pad[0]-Center).normalized;
            Vector3 z=-Vector3.Cross(fk.pad[1]-fk.pad[0],fk.pad[2]-fk.pad[0]).normalized;
            Vector3 y=Vector3.Cross(z,x).normalized;
            wrist=Quaternion.Inverse(Quaternion.LookRotation(z,y));
            for(int i=0;i<3;i++)direction[i]=(wrist*(fk.pad[i]-Center)).normalized;
        }
        public void Grip(bool close)
        {
            if(!close){remaining=tick=0;Swing=0;}
            closing=close;fault="";
        }
        public void Goal(float millimetres,float degrees)
        {
            if(!float.IsFinite(millimetres+degrees))throw new ArgumentException();
            if(Walking)return;
            requestedShift=Clamp(millimetres,-4,5);
            requestedAngle=Clamp(degrees,-HalfStroke,HalfStroke);
        }
        public bool Walk(int strokes,int directionSign)
        {
            if(!Closed||Walking||strokes<1||strokes>24||(directionSign!=1&&directionSign!=-1))return false;
            requestedShift=0;remaining=strokes;sign=directionSign;tick=Completed=Exchanges=0;WasUnloaded=false;priorMask=7;fault="";
            return true;
        }
        public void Stop(){remaining=tick=0;requestedAngle=angle;Swing=0;}
        public float[] Next(SolidFrame last)
        {
            float loose=0,swingAngle=0;Swing=0;
            if(Walking&&last!=null)
            {
                int mask=last.mask&7;
                if(mask==5||mask==3)WasUnloaded=true;
                if(mask==7&&(priorMask==3||priorMask==5))Exchanges++;
                priorMask=mask;
            }
            if(Walking&&last!=null&&(last.ground||((last.mask&7)!=7&&(last.mask&7)!=3&&(last.mask&7)!=5)))
            {Stop();fault="支撑不足，换指已停";}
            // Never lift the next pad until the returning pad has regained load.
            if(Walking&&last!=null&&(tick==40||tick==72)&&(last.mask&7)!=7)
            {Stop();fault="等待三指重新承载，请调整抓取位置";}
            if(Walking&&Abs(shift)<.001f)
            {
                // A power stroke, then two separate unloading / return / loading intervals.
                // On release the other two digits must still support the item.
                if(tick<40)
                {
                    angle=MoveTowards(angle,sign*HalfStroke,Abs(HalfStroke*sign-angle)/(40-tick));
                }
                else
                {
                    int e=(tick-40)%32;
                    int digit=(tick-40)/32+1;
                    Swing=sign==1?digit:3-digit;
                    loose=.002f*Clamp01(Min((e+1)/7f,(31-e)/7f));
                    swingAngle=mode==Arena.Spool?sign*HalfStroke: Lerp(sign*HalfStroke,-sign*HalfStroke,(e-6)/18f);
                }
                tick++;
                if(tick==104)
                {
                    tick=0;remaining--;Completed++;
                    angle=requestedAngle=mode==Arena.Spool?sign*HalfStroke:-sign*HalfStroke;
                    if(mode==Arena.Spool)sign=-sign;
                }
            }
            else angle=MoveTowards(angle,requestedAngle,.45f);
            shift=MoveTowards(shift,requestedShift,.125f);
            opening=MoveTowards(opening,closing?0:1,.04f);
            var inverse=Quaternion.Inverse(wrist);
            for(int i=0;i<3;i++)
            {
                bool rewind=Swing==i&&i!=0;
                float bend=rewind?swingAngle:mode!=Arena.Spool&&Swing!=0&&i!=0&&(sign==1?i<Swing:i>Swing)?-sign*HalfStroke:angle;
                float radius=Lerp(.02390f,mode==Arena.Spool?.02868f:.0274f,opening)+(rewind?loose:0);
                var dir=Quaternion.AngleAxis(bend,mode==Arena.Spool?Vector3.forward:Vector3.right)*direction[i];
                targets[i]=Center+inverse*(dir*radius+Vector3.up*(shift*.001f));
            }
            return ik.SolvePads(targets);
        }
    }
}
