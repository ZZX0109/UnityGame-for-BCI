using System;
using UnityEngine;
using System.Linq;
using System.IO;
using System.Globalization;

namespace Neuralife.G2
{
    public static class ArmRecord
    {
        public static bool Valid(Row r)
        {
            var f=r.solid?.arm;
            var a=new DexArm();
            if(f==null||!a.model.Legal(f.actual)||f.desired?.Length!=7||f.velocity?.Length!=7||
                !f.desired.All(float.IsFinite)||!f.velocity.All(float.IsFinite)||f.digest!=a.model.digest||
                !f.basePosition.Equals(a.root.position)||!Retarget.Finite(f.goal)||!Retarget.Finite(f.closest)||
                !(Math.Abs(Quaternion.Dot(f.rotation,f.rotation)-1)<.00001f)||!float.IsFinite(f.distance)||
                !float.IsFinite(f.ikMetres)||!float.IsFinite(f.ikDegrees)||f.stop==null)return false;
            var expected=Matrix4x4.TRS(a.mount.position,a.mount.rotation,Vector3.one);
            for(int i=0;i<16;i++)if(!(Math.Abs(expected[i]-f.installation[i])<1e-6f))return false;
            var pose=a.FK(f.actual);
            var c=AdaptiveGrip.Center(r.setup);
            return Vector3.Distance(pose.position,r.solid.wrist)<.000002f&&DexArm.Angle(pose.rotation,r.solid.wristQ)<.001f&&
                Math.Abs(f.angleError-DexArm.Angle(pose.rotation,f.rotation))<.001f&&
                Math.Abs(f.positionError-Vector3.Distance(pose.position+pose.rotation*c,f.goal+f.rotation*c))<.000002f;
        }
        public static bool Initial(Row r)
        {
            var home=new ArmDrive(r.setup);
            var a=r.solid.arm;
            for(int i=0;i<7;i++)
                if(Math.Abs(a.velocity[i])>ArmDrive.Acceleration*.025+.0001||
                    Math.Abs(a.actual[i]-home.actual[i]-a.velocity[i]*.025)>.000002)return false;
            return true;
        }
        public static bool Continuous(Row p,Row r)
        {
            var delta=r.input.time-p.input.time;
            var x=p.solid.arm;var y=r.solid.arm;
            if(Math.Abs(delta-.025)>1e-6&&!(delta>.15&&delta<=10&&y.stop=="input gap"))return false;
            for(int i=0;i<7;i++)
            {
                if((r.setup.armLocks&(1<<i))!=0&&Math.Abs(y.actual[i]-x.actual[i])>1e-6||Math.Abs(y.velocity[i])>ArmDrive.Limit(i)+1e-5||
                    Math.Abs(y.actual[i]-x.actual[i]-y.velocity[i]*.025)>.000002||
                    y.stop==""&&Math.Abs(y.velocity[i]-x.velocity[i])>ArmDrive.Acceleration*.025+.0001)return false;
            }
            return true;
        }
        public static void Csv(string path,Row[] rows)
        {
            using(var w=new StreamWriter(path))
            {
                string Col(string s,int n)=>string.Join(",",Enumerable.Range(1,n).Select(i=>s+i));
                w.WriteLine("time,stage,"+Col("arm",7)+","+Col("goal",7)+","+Col("finger",13)+","+Col("valid",8)+
                    ",rootX,rootY,rootZ,objectX,objectY,objectZ,pads,ground,errorM,errorDeg,clearance,nearest,stop");
                string V(float x)=>x.ToString("R",CultureInfo.InvariantCulture);
                string Q(float[] x,int n)=>x?.Length==n?string.Join(",",x.Select(V)):new string(',',n-1);
                string P(Vector3 v)=>V(v.x)+","+V(v.y)+","+V(v.z);
                foreach(var r in rows)
                {
                    var s=r.solid;var a=s.arm;
                    w.WriteLine(string.Join(",",r.input.time.ToString("R",CultureInfo.InvariantCulture),r.setup.request,
                        Q(a.actual,7),Q(a.desired,7),Q(r.feedback.q,13),string.Join(",",r.feedback.zones.Select(z=>z.valid?1:0)),
                        P(s.wrist),P(s.item.p),s.padMask,s.ground,V(a.positionError),V(a.angleError),V(a.distance),a.nearest,a.stop));
                }
            }
        }
    }
}
