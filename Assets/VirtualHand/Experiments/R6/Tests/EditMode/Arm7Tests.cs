using System;
using System.Linq;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Neuralife.Integration;
using static Neuralife.Integration.Arm7;
public class Arm7Tests
{
    public static string Root=>Environment.GetEnvironmentVariable("B_WEAR_OUT")??Application.temporaryCachePath;
    [Test] public void SemanticSidesAndAxes()
    {
        Assert.AreEqual(2,Side(0));Assert.AreEqual(1,Side(1));
        Assert.AreEqual(0,BSide(Tracked("Right")));Assert.AreEqual(1,BSide(Tracked("Left")));
        Assert.Throws<InvalidDataException>(()=>Side(2));Assert.Throws<InvalidDataException>(()=>BSide(0));
        Assert.Throws<InvalidDataException>(()=>Tracked("0"));
        Assert.AreEqual(new[]{1,0,2,3,4,5,6},Order);
        Assert.AreEqual(new[]{-3d,-2,-1},new V(1,2,3).Axial().Array());
        using(var file=new StreamWriter(Path.Combine(Root,"axes.csv"))){
            file.WriteLine("side,index,name,order,x,y,z");
            foreach(int side in new[]{1,2})for(int j=0;j<7;j++){
                var v=Local(side)[j].Axial();file.WriteLine($"{side},{j},{Names[j]},{Array.IndexOf(Order,j)},{v.x},{v.y},{v.z}");
            }
        }
    }
    [TestCase("right")][TestCase("left")][TestCase("zero")]
    public void PureSolver(string key)
    {
        var run=Arm7Run.Solve(key);
        run.Audit(Path.Combine(Root,"solver-"+key+".ndjson"));
        Assert.AreEqual(201,run.Rows.Length);Assert.AreEqual(44,run.Rows.Count(f=>f.balanced));
        string folder=Path.Combine(Root,"sync-"+key);
        if(!Directory.Exists(folder))Arm7Export.Write(run,folder);
        var solver=new Solver(key,run.Profile,run.Side,.5);
        var other=Arm7Run.Solve(key=="right"?"left":"right");
        using(var file=new StreamWriter(Path.Combine(Root,"state-"+key+".csv"))){
            file.WriteLine("frame,recomputed,otherSide");
            foreach(var target in new[]{200,57,0,100}){
                solver=new Solver(key,run.Profile,run.Side,.5);
                Frame result=null;
                for(int i=0;i<=target;i++)result=solver.Step(run.Rows[i]);
                Assert.AreEqual(JsonUtility.ToJson(run.Rows[target]),JsonUtility.ToJson(result));
                file.WriteLine($"{target},true,{other.Side}");
            }
            Assert.Throws<InvalidDataException>(()=>solver.Step(run.Rows[100]));
        }
        foreach(var f in run.Rows){
            Assert.AreEqual(run.Bare[f.index].required_nm,f.unassisted_nm);
            Assert.AreEqual(f.required_nm[5],f.unassisted_nm[5]);Assert.AreEqual(f.required_nm[6],f.unassisted_nm[6]);
        }
    }
    [TestCase("right")][TestCase("left")][TestCase("zero")]
    public void Playback(string key)
    {
        string home=Environment.GetEnvironmentVariable("ARM7_RESULTS");
        if(string.IsNullOrEmpty(home))Assert.Ignore("optional arm_lab.py results path");
        var run=Arm7Run.Import(key,Path.Combine(home,key,"results.json"));
        run.Audit(Path.Combine(Root,"l1-"+key+".ndjson"));
        Assert.AreEqual(201,run.Rows.Length);Assert.AreEqual(44,run.Rows.Count(f=>f.balanced));
    }
    [Test] public void IndependentUnityAxes()
    {
        using var file=new StreamWriter(Path.Combine(Root,"axis-poses.csv"));
        file.WriteLine("side,axis,angleDeg,maxJointErrorMm");
        foreach(int side in new[]{1,2}){
            var p=Arm7Run.Solve(side==2?"right":"left").Profile;
            var signed=side==2?1f:-1f;
            var axes=new[]{Vector3.left,signed*Vector3.forward,signed*Vector3.down,
                           Vector3.left,signed*Vector3.down,Vector3.left,signed*Vector3.forward};
            // Start with a flexed elbow so both signs remain within its range.
            for(int axis=-1;axis<7;axis++)foreach(int sign in new[]{-1,1}){
                if(axis==-1&&sign<0)continue;
                var deg=new float[7];
                if(axis>=0)deg[axis]=sign*12+(axis==3?20:0);
                var s=new Sample{q_rad=deg.Select(x=>x*System.Math.PI/180).ToArray(),
                    dq_rad_s=new double[7],ddq_rad_s2=new double[7]};
                var f=new Solver("axis",p,side,0).Step(s);
                var q=Quaternion.identity;
                var tip=Vector3.zero;
                float worst=0;
                foreach(int j in new[]{1,0,2,3,4,5,6}){
                    q*=Quaternion.AngleAxis(deg[j],axes[j]);
                    int k=j==2?0:j==4?1:j==6?2:-1;
                    if(k<0)continue;
                    tip+=q*Vector3.down*(float)p.lengths_m[k];
                    var v=f.Joint(k+1);
                    var expected=new Vector3((float)v.z,(float)v.y,(float)v.x);
                    worst=Mathf.Max(worst,1000*Vector3.Distance(tip,expected));
                }
                file.WriteLine(System.FormattableString.Invariant($"{side},{axis},{(axis<0?0:deg[axis])},{worst:R}"));
                Assert.Less(worst,.001f);
            }
        }
    }
    [Test] public void EstimatedCupSegment()
    {
        var home=Environment.GetEnvironmentVariable("ARM7_HOME");
        if(string.IsNullOrEmpty(home)||!File.Exists(Path.Combine(home,"Cup","results","results.json")))
            Assert.Ignore("requires generated synthetic cup segment");
        var receipt=Arm7Run.Import("cup",Path.Combine(home,"Cup","results","results.json"));
        var trial=File.ReadAllText(Path.Combine(home,"Cup","trial.json"));
        var local=Arm7Run.Solve("cup",trial,Arm7Run.Resource("profile"));
        var forecast=Arm7Run.Solve("cup",trial,Arm7Run.Resource("profile"),true);
        using var file=new StreamWriter(Path.Combine(Root,"cup-replay.csv"));
        file.WriteLine("i,t,peakTorqueDiff,peakForceDiff,peakResidualA,peakResidualB,balancedA,balancedB");
        Assert.AreEqual(receipt.Rows.Length,local.Rows.Length);
        Assert.AreEqual(260,local.Rows.Length);
        double Diff(double[] x,double[] y)=>x.Zip(y,(m,n)=>Math.Abs(m-n)).Max();
        for(int i=0;i<local.Rows.Length;i++){
            var f=local.Rows[i];var g=receipt.Rows[i];var alt=forecast.Rows[i];
            double nm=Diff(f.required_nm,g.required_nm),muscle=Diff(f.force_n,g.force_n);
            file.WriteLine(FormattableString.Invariant($"{i},{f.t_s:R},{nm:R},{muscle:R},{f.residual_nm.Max(x=>Math.Abs(x)):R},{alt.residual_nm.Max(x=>Math.Abs(x)):R},{f.balanced},{alt.balanced}"));
            Assert.Less(nm,1e-8);Assert.Less(muscle,1e-6);Assert.AreEqual(f.balanced,g.balanced);
        }
        receipt.Audit(Path.Combine(Root,"cup-l1.ndjson"));
        local.Audit(Path.Combine(Root,"cup-l3.ndjson"));
    }
}
