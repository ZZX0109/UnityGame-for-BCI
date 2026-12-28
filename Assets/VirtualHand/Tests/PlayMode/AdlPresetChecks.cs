#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using NUnit.Framework;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
namespace Neuralife.VirtualHand.PlayTests
{
 public class AdlPresetChecks
 {
  [UnityTest,Timeout(900000)] public IEnumerator B1_Pour()=>Run(BilateralTaskId.PourMilk);
  [UnityTest,Timeout(900000)] public IEnumerator B_Tray()=>Run(BilateralTaskId.CarryTray);
  [UnityTest,Timeout(900000)] public IEnumerator D_RepeatTray()=>Run(BilateralTaskId.CarryTray);
  [UnityTest,Timeout(900000)] public IEnumerator C_Cut()=>Run(BilateralTaskId.CutPotato);
  [UnityTest,Timeout(900000)] public IEnumerator A0_Cap()=>Run(BilateralTaskId.CapPen);
  [UnityTest,Timeout(900000)] public IEnumerator A0_RepeatCap()=>Run(BilateralTaskId.CapPen);
  [UnityTest,Timeout(900000)] public IEnumerator A1_Lid()=>Run(BilateralTaskId.UnscrewLid);
  IEnumerator Run(BilateralTaskId task){
   yield return EditorSceneManager.LoadSceneInPlayMode("Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",new LoadSceneParameters(LoadSceneMode.Single));
   yield return null;
   var menu=Object.FindObjectOfType<BilateralTaskMenu>();
   Assert.True(menu.BeginTask(task));
   yield return new WaitForSeconds(1.2f);
   if(task==BilateralTaskId.CapPen){
     foreach(var id in new[]{608,609}){
       var item=menu.lab.ManualTargets.Single(x=>x.objectId==id).transform;
       Assert.Less(Mathf.Abs(item.up.y),.02f,"笔及笔帽应平放");
       Assert.That(item.position.y,Is.EqualTo(id==608?.006f:.008f).Within(.0006f));
     }
   }
   var app=menu.GetComponent<AdlPresetPlayer>();
   Assert.IsNotNull(app);
   float previousMax=Time.maximumDeltaTime;
   Assert.IsTrue(app.Play(),app.Message);
   if(task==BilateralTaskId.PourMilk){
     while(app.Frame<8&&!app.Completed)yield return null;
     app.SetPause(true); yield return null;
     int hold=app.Frame;yield return null;Assert.AreEqual(hold,app.Frame);
     app.Step();yield return new WaitForSecondsRealtime(.45f);Assert.AreEqual(hold+1,app.Frame);
     app.ResetDesk(true);Assert.True(app.Running,app.Message);
   }
   if(task==BilateralTaskId.PourMilk){app.CycleSpeed();Assert.AreEqual(2f,Time.timeScale);}
   // Read only the accepted skin sample and the executor binding from the same physics tick.
   int measured=0, heldTicks=0, lostWithIntent=0, peakBindings=0;
   float depth=0, slip=0;
   var owners=new System.Collections.Generic.Dictionary<int,int>();
   var trialStart=Time.realtimeSinceStartupAsDouble;
   void SampleStep(PhysicalGraspLabDriver driver){
     int bindings=0;
     foreach(var item in driver.ManualTargets){
       int id=item.objectId;
       for(int h=0;h<2;h++){
         if(!driver.contactDriver.TryGetManualGraspProximity(
             (Neuralife.VirtualHand.Interaction.FingerContactHand)h,id,out var p)||
             float.IsNaN(p.MinimumSkinDistanceM)||float.IsInfinity(p.MinimumSkinDistanceM))continue;
         measured++;
         depth=Mathf.Max(depth,-p.MinimumSkinDistanceM);
       }
       if(driver.executor.TryGetBinding(id,out var binding)&&binding.Valid){
         owners[id]=(int)binding.OwnerHand;
         bindings++;heldTicks++;
         slip=Mathf.Max(slip,binding.SlipM);
       }else if(owners.TryGetValue(id,out var previous)){
         if(driver.contactDriver.ManualIntent[previous])lostWithIntent++;
         owners.Remove(id);
       }
     }
     peakBindings=Mathf.Max(peakBindings,bindings);
   }
   menu.lab.ManualStepCompleted+=SampleStep;
   double prev=Time.realtimeSinceStartupAsDouble;
   var times=new System.Collections.Generic.List<double>();
   int lastTick=0, burst=0; double maxInterval=0;
   float end=Time.realtimeSinceStartup+650;
   int last=-1;
   bool held=false;
   while(app.Running && !app.Completed && Time.realtimeSinceStartup<end){
     if(task==BilateralTaskId.PourMilk && app.Frame>=180 && app.Frame<330 && !held){
       var left=menu.lab.ManualWrist(Neuralife.VirtualHand.SeatedHandSide.Left);
       var right=menu.lab.ManualWrist(Neuralife.VirtualHand.SeatedHandSide.Right);
       Assert.True(menu.lab.executor.TryGetBinding(601,out var lc)&&lc.Valid && menu.lab.executor.TryGetBinding(602,out var rc)&&rc.Valid);
       Assert.True(left.position.x<-.12f && right.position.x>.12f && left.position.y<.188f && right.position.y<.24f);
       Debug.Log("[ADL Wall] "+left.position+" "+right.position);
       held=true;
     }
     double now=Time.realtimeSinceStartupAsDouble;
     if(lastTick>0)times.Add(1000*(now-prev));
     if(app.Frame!=lastTick)maxInterval=System.Math.Max(maxInterval,1000*(now-prev));
     burst=Mathf.Max(burst,app.Frame-lastTick);prev=now;lastTick=app.Frame;
     if(app.Frame/250!=last){last=app.Frame/250;Debug.Log("[ADL Progress] "+task+" "+app.Frame+" "+menu.Status);}
     yield return null;
   }
   menu.lab.ManualStepCompleted-=SampleStep;
   double seconds=Time.realtimeSinceStartupAsDouble-trialStart;
   Debug.Log($"[ADL Contact] {task} samples={measured} peakOwners={peakBindings} heldObjectTicks={heldTicks} lossWithIntent={lostWithIntent} depthMm={depth*1000:F3} slipMm={slip*1000:F3} duration={seconds:F2} renderFps={times.Count/seconds:F1}");
   times.Sort();
   if(times.Count>1)Debug.Log($"[ADL Timing] {task} frames={times.Count} p50={times[times.Count/2]:F1} p95={times[times.Count*95/100]:F1} maxTicks={burst} worst={maxInterval:F1} end={app.Message}");
   Debug.Log("[ADL Result] "+task+" "+app.Frame+" score="+app.Scored+" "+menu.Status);
   if(task==BilateralTaskId.PourMilk){
     foreach(var prop in menu.lab.ManualTargets){
       var tr=prop.transform;
       Debug.Log("[ADL Placed] "+prop.objectId+" "+tr.position+" tilt="+Vector3.Angle(tr.up,Vector3.up));
       Assert.Less(Vector3.Angle(tr.up,Vector3.up),3f);
       Assert.Less(Mathf.Abs(tr.position.y-.094f),.004f);
     }
     Assert.True(held && !menu.HasAnyBinding && menu.ReceivedL>=.2f && menu.ReceivedL<=.3f);
   }
   if(task==BilateralTaskId.CutPotato)Assert.False(menu.HasAnyBinding);
   if(task==BilateralTaskId.CarryTray)Assert.True(menu.HasScored && menu.TwoSupports && menu.lab.executor.TryGetBinding(610,out var tray) && tray.Valid,"必须保持真实盘沿抓握及双手支撑");
   if(task==BilateralTaskId.CapPen)Assert.True(menu.CapRetained && !menu.HasAnyBinding);
   if(task==BilateralTaskId.UnscrewLid)Assert.GreaterOrEqual(menu.Turns,3);
   Assert.LessOrEqual(burst,task==BilateralTaskId.PourMilk?2:1,"Too many fixed steps on a single frame");
   int n=app.Frame;int total=app.Total;bool scored=app.Scored && !app.Message.Contains("中止");
   app.ResetDesk(false);
   yield return new WaitForSeconds(.2f);
   Assert.IsFalse(app.Running);Assert.AreEqual(previousMax,Time.maximumDeltaTime);
   Assert.True(menu.lab.ManualMode && menu.lab.showOnGui && !menu.HasAnyBinding && Time.timeScale==1);
   Assert.AreEqual(total,n);Assert.True(scored);
  }
 }
}
#endif
