using System.IO;
using System.Linq;
using UnityEngine;
using Neuralife.Integration;
using NUnit.Framework;

public class Arm7PinchSearch
{
    [Test] public void EstimateSeparateDemonstrations()
    {
        using var p=new BWearPreview(false,0,1,true);var m=p.Linkage;
        using var file=new StreamWriter(Path.Combine(Arm7Tests.Root,"pinch.csv"));
        file.WriteLine("pose,centerDistanceMm,tipDistanceMm,opposition,score,controls");
        var rng=new System.Random(436);
        foreach(int id in new[]{6,7,8,9}){
            int f=id==7?1:id==8?3:0;bool lateral=id==9;var q=new float[20];
            var target=new float[20];H39Motion.Pose(id,target);
            float gap=0,tip=0,opposition=0;
            float Score(){
                p.Pose(q,Quaternion.identity);
                Vector3 At(int finger)=>Vector3.Lerp(m.Fingers[finger,2].position,m.Fingers[finger,3].position,lateral&&finger==0?.25f:.82f);
                var thumb=At(4);var other=At(f);
                gap=1000*Vector3.Distance(thumb,other);tip=1000*Vector3.Distance(m.Fingers[f,3].position,m.Fingers[4,3].position);
                var u=(thumb-m.Fingers[4,2].position).normalized;var v=(other-m.Fingers[f,2].position).normalized;
                opposition=Vector3.Dot(u,v);
                var dir=m.Fingers[f,1].position-m.Fingers[f,0].position;
                var angle=Vector3.Angle(dir,m.Fingers[f,2].position-m.Fingers[f,1].position);
                float dist=Mathf.Max(0,angle-74)*100;
                for(int j=0;j<20;j++)dist+=Mathf.Pow(q[j]-target[j],2);
                return Mathf.Abs(gap-12)+Mathf.Max(0,opposition+(lateral?0:.27f))*4+dist*.45f+Mathf.Max(0,9-tip)*2;
            }
            float best=1e6f;var solution=new float[20];
            var channels=new[]{0,1,2,3,4+f*4,5+f*4,6+f*4,7+f*4};
            for(int seed=0;seed<20;seed++){
                target.CopyTo(q,0);
                if(seed>0)foreach(int j in channels)q[j]=(float)rng.NextDouble();
                q[5+4*f]=Mathf.Min(.68f,q[5+4*f]);
                float score=Score();
                for(float delta=.25f;delta>.0009f;delta*=.5f)
                    for(int rep=0;rep<4;rep++)foreach(int j in channels){
                        float start=q[j],opt=start;
                        foreach(int sign in new[]{-1,1}){
                            q[j]=Mathf.Clamp(start+delta*sign,0,j==5+4*f?.68f:1);float cost=Score();
                            if(cost<score){score=cost;opt=q[j];}
                        }
                        q[j]=opt;
                    }
                if(score<best){q.CopyTo(solution,0);best=score;}
            }
            solution.CopyTo(q,0);Score();
            file.WriteLine($"{id},{gap:R},{tip:R},{opposition:R},{best:R},"+string.Join("|",q.Select(x=>x.ToString("R"))));file.Flush();
        }
    }
}
