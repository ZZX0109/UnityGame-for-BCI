using System;
using System.Linq;
using System.IO;
using NUnit.Framework;
using Neuralife.Integration;
using UnityEngine;
public class ArmResidualTests
{
    [Test] public void FrozenTrialsAndOverload()
    {
        using var log=new StreamWriter(Path.Combine(Arm7Tests.Root,"residual.csv"));
        log.WriteLine("case,method,balanced,feasible,peak,rms,prefix100");
        using var pair=new StreamWriter(Path.Combine(Arm7Tests.Root,"load-pair.csv"));
        pair.WriteLine("case,i,axis,t,h,F,required,residual,a0,a1,force0,force1,fatigue0,fatigue1,category");
        foreach(string key in new[]{"right","left","zero","overload"}){
            var text=Arm7Run.Resource(key=="overload"?"right":key);
            if(key=="overload")text=text.Replace("\"payload_kg\": 0.5","\"payload_kg\": 30");
            foreach(bool forecast in new[]{false,true}){
                var r=Arm7Run.Solve(key,text,Arm7Run.Resource("profile"),forecast);
                var residual=r.Rows.SelectMany(f=>f.residual_nm).ToArray();
                var p=new Arm7.Solver(key,r.Profile,r.Side,r.Rows[0].payload_kg){Forecast=forecast};
                var future=r.Rows.Take(101).Concat(r.Rows.Skip(101).Reverse()).ToArray();
                for(int i=0;i<=100;i++)Assert.AreEqual(JsonUtility.ToJson(r.Rows[i]),JsonUtility.ToJson(p.Step(future[i])));
                if(key=="overload")Assert.True(r.Rows.Any(f=>!f.feasible));
                log.WriteLine(FormattableString.Invariant($"{key},{(forecast?"B":"A")},{r.Rows.Count(x=>x.balanced)},{r.Rows.Count(x=>x.feasible)},{residual.Max(Math.Abs):R},{Math.Sqrt(residual.Average(x=>x*x)):R},true"));
                if(forecast)continue;
                foreach(var f in r.Rows)for(int j=0;j<7;j++){
                    var z=r.Bare[f.index];int k=2*j;
                    Assert.AreEqual(z.required_nm[j]-f.support_n*f.h[j],f.required_nm[j],1e-10);
                    string cause=!f.feasible?"capacity":Math.Abs(f.residual_nm[j])<=.05?"within":
                        f.excite[k]>=1||f.excite[k+1]>=1?"saturation":f.activation[k]*f.activation[k+1]>.00001?"antagonist":
                        Math.Abs(f.dq_rad_s[j])<.005?"start-stop":"rate";
                    pair.WriteLine(FormattableString.Invariant($"{key},{f.index},{j},{f.unassisted_nm[j]:R},{f.h[j]:R},{f.support_n:R},{f.required_nm[j]:R},{f.residual_nm[j]:R},{z.activation[k]:R},{f.activation[k]:R},{z.force_n[k]:R},{f.force_n[k]:R},{z.fatigue[k]:R},{f.fatigue[k]:R},{cause}"));
                }
            }
        }
    }
}
