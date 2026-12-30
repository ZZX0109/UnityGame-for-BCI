using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Neuralife.Integration;
public class H39FilmTests
{
    static bool Film=>Environment.GetEnvironmentVariable("B39_FILM")=="1"&&!string.IsNullOrEmpty(H39Tests.Output);
    static void Folder(string name){if(Film)Directory.CreateDirectory(Path.Combine(H39Tests.Output,name));}
    static void Shoot(BWearPreview p,string group,int index)
    {
        if(Film)H39Tests.Photo(p,group+"/"+index.ToString("D4"));
    }
    [Test]
    public void MatchedShotsAndMovement()
    {
        using var p=new BWearPreview();
        float[] a=new float[20],q=new float[20],b=new float[20];
        var areas=new[]{true,true,true};
        p.Station=-1;p.Sample(0);
        foreach(int i in new[]{0,1,3,5,6})
        {
            p.Render(i,false);H39Tests.Photo(p,"switch-"+i);
        }
        foreach(int id in new[]{0,6,7,8,9,11,12,13})
        {
            H39Motion.Pose(id,q);p.Animate(0,0,0,q,Quaternion.identity);
            p.Prop=id==9?1:id==11?2:0;
            p.Station=7;p.Render(5,false);H39Tests.Photo(p,"pose-"+id);
        }
        p.Prop=0;
        Folder("Hand");Folder("Arm");Folder("Pair");
        int n=0;H39Motion.Pose(0,a);
        foreach(int mode in new[]{0,1,5})
        {
            p.Station=-1;p.Animate(0,0,0,a,Quaternion.identity);
            p.Render(mode,false);
            for(int j=0;j<18;j++)Shoot(p,"Hand",n++);
        }
        for(int id=1;id<=13;id++)
        {
            H39Motion.Pose(id,b);
            int frames=id==13?32:16;
            for(int i=1;i<=frames;i++)
            {
                float t=i/(float)frames;
                for(int j=0;j<20;j++)q[j]=Mathf.Lerp(a[j],b[j],Mathf.SmoothStep(0,1,id==13?t*6-(j/4+4)%5:t*1.35f));
                p.Animate(0,0,0,q,Quaternion.identity);
                p.ShapeByPose(1,areas,true,q,0);
                p.Prop=id==9?1:id==11?2:0;
                p.Station=id>=6?7:-1;
                var state=p.BoneState();
                if(Film||i==frames){p.Render(0,false);p.Render(5,false);}
                Shoot(p,"Hand",n++);
                CollectionAssert.AreEqual(state,p.BoneState());
            }
            Array.Copy(b,a,20);
        }
        H39Motion.Pose(11,b);
        for(int i=0;i<183;i++)
        {
            float T(float start,float length)=>Mathf.SmoothStep(0,1,(i-start)/length);
            float lift=T(6,35)*.71f,curl=T(35,36)*.71f;
            float roll=T(58,25)*72-T(82,20)*48;
            float close=T(100,29)*(1-T(162,20));
            for(int j=0;j<20;j++)q[j]=Mathf.Lerp(a[j],b[j],close);
            p.Animate(lift,curl,roll,q,Quaternion.Euler(-14*T(81,23),9*T(83,22),0));
            p.Prop=i>=100&&i<=178?2:0;
            p.ShapeByPose(1,areas,true,q,roll);
            p.Station=i<136?4:6;
            if(Film||i%30==0)p.Render(7,false);
            Shoot(p,"Arm",i);
        }
        using var left=new BWearPreview(true);
        for(int i=0;i<81;i++)
        {
            float u=Mathf.SmoothStep(0,1,Mathf.PingPong(i/40f,1));
            p.Animate(.75f,.54f,25,q,Quaternion.identity);
            left.Animate(.75f,.41f,24,q,Quaternion.identity);
            p.ReachAcross(u*53);left.ReachAcross(u*53);
            var r0=p.BoneState();var l0=left.BoneState();
            if(Film||i%20==0)
            {
                p.PairView(left,false);p.PairView(left,true);
                if(i%20==0)H39Tests.Photo(p,"bilateral-"+i);
            }
            Shoot(p,"Pair",i);
            CollectionAssert.AreEqual(r0,p.BoneState());CollectionAssert.AreEqual(l0,left.BoneState());
            Assert.AreNotSame(p.Linkage.Palm,left.Linkage.Palm);
            Assert.AreNotEqual(p.Linkage.Palm.GetInstanceID(),left.Linkage.Palm.GetInstanceID());
            Assert.True(p.Linkage.Palm.IsChildOf(p.Linkage.Upper));
            Assert.True(left.Linkage.Palm.IsChildOf(left.Linkage.Upper));
            Assert.False(left.Linkage.Palm.IsChildOf(p.Linkage.Upper));
        }
    }
    [Test]
    public void PolicyFilm()
    {
        using var p=new BWearPreview();
        var study=BStudy.Example(1);
        var csv=new StringBuilder("input,policy,frame,ms,intervention,phase,itemY,held,complete,reason\n");
        for(int mode=0;mode<3;mode++)
        {
            var trace=study.paths[mode];string folder="Policy"+mode;Folder(folder);
            p.Station=-1;
            for(int i=0;i<trace.Count;i++)
            {
                var tick=trace[i];
                bool assist=tick.aid.sqrMagnitude>1e-16f||Array.Exists(tick.assist,x=>Mathf.Abs(x)>1e-8f);
                csv.AppendLine(FormattableString.Invariant($"{study.Hash},{mode},{i},{tick.ms},{assist},{tick.phase},{tick.item.y:R},{tick.held},{tick.complete},{tick.reason}"));
                if(i%5!=0)continue;
                p.Animate(0,0,0,tick.q,tick.wrist);
                if(Film||i==225){p.Render(5,false);Shoot(p,folder,i/5);}
                if(i==225)H39Tests.Photo(p,folder+"-225");
            }
        }
        if(!string.IsNullOrEmpty(H39Tests.Output))File.WriteAllText(Path.Combine(H39Tests.Output,"policy.csv"),csv.ToString());
    }
}
