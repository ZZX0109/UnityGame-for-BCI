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
}
