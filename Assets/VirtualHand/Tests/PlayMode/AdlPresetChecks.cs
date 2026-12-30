#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.Interaction.Grasp.Preview;
using UnityEngine.TestTools;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using NUnit.Framework;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
namespace Neuralife.VirtualHand.PlayTests
{
 // Observe the same frame as DemoCapture after lab framing and skin
 // updates. WaitForEndOfFrame is unavailable in the batch editor.
 [DefaultExecutionOrder(32000)]
 public sealed class DeskFrameObserver : MonoBehaviour
 {
   public System.Action Sample;
   void LateUpdate()
   {
     var action=Sample;
     Sample=null;
     action?.Invoke();
   }
 }

 public class AdlPresetChecks
 {
  [UnityTest,Timeout(120000)]
  public IEnumerator FirstCutFrameUsesTheSeatedForearmsBeforeInput()
  {
   yield return EditorSceneManager.LoadSceneInPlayMode("Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
       new LoadSceneParameters(LoadSceneMode.Single));
   yield return null;
   var menu=Object.FindObjectOfType<BilateralTaskMenu>();
   Assert.True(menu.BeginTask(BilateralTaskId.CutPotato));
   var observer=menu.gameObject.AddComponent<DeskFrameObserver>();
   yield return new WaitForSeconds(1.2f);
   var app=menu.GetComponent<AdlPresetPlayer>();
   var lab=menu.lab;
   var camera=lab.experimentCamera;
   Assert.True(app.Play(),app.Message);
   // The playing scene uses automatic aspect. Frame the same area as
   // the 1440 x 900 player even when the editor Game view is narrower.
   camera.aspect=1440f/900f;
   (int side,int left,int right) Measure(string label){
     var target=RenderTexture.GetTemporary(1440,900,24,RenderTextureFormat.ARGB32);
     var buffer=new Texture2D(1440,900,TextureFormat.RGB24,false);
     var old=camera.targetTexture;
     var active=RenderTexture.active;
     try {
       camera.targetTexture=target;
       camera.Render();
       RenderTexture.active=target;
       buffer.ReadPixels(new Rect(0,0,1440,900),0,0);buffer.Apply();
       var dir=System.Environment.GetEnvironmentVariable("NL_HAND_OUTPUT");
       if(!string.IsNullOrEmpty(dir)){
         System.IO.Directory.CreateDirectory(dir);
         System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,label+".png"),buffer.EncodeToPNG());
       }
       var pixels=buffer.GetPixels32();
       int Count(int a,int b,int top,int bottom){
         int n=0;
         for(int y=top;y<bottom;y++)
         for(int x=a;x<b;x++){
           var c=pixels[(899-y)*1440+x];
           if(c.r>60 && c.r>c.g+12 && c.g>=c.b)n++;
         }
         return n;
       }
       int left=Count(220,440,720,860),right=Count(1000,1220,720,860);
       int l=Count(440,674,684,842),r=Count(766,1000,684,842);
       Debug.Log($"[CutStart] {label} left={left} right={right} center={l}/{r} input={app.Frame} step={lab.ManualStep}");
       return (left+right,l,r);
     } finally {
       camera.targetTexture=old;RenderTexture.active=active;
       RenderTexture.ReleaseTemporary(target);Object.Destroy(buffer);
     }
   }
   try {
     Assert.Zero(app.Frame);
     Assert.Zero(lab.executor.ActiveBindingCount);
     int launched=Time.frameCount,captured=-1,input=-1,step=-1;
     CameraClearFlags startupBackground=default;
     (int side,int left,int right) first=default,next=default;
     observer.Sample=()=>{
       captured=Time.frameCount;
       startupBackground=camera.clearFlags;
       input=app.Frame;
       step=lab.ManualStep;
       first=Measure("cut-initial");
     };
     yield return null;
     yield return null;
     observer.Sample=()=>next=Measure("cut-next");
     yield return null;
     Assert.AreEqual(launched,captured,"The startup frame must not be skipped");
     Assert.Zero(input);
     Assert.Zero(step);
     Assert.AreEqual(CameraClearFlags.SolidColor,startupBackground,"Missing desk camera framing");
     Assert.Greater(first.left,900,"First left forearm missing");
     Assert.Greater(first.right,900,"First right forearm missing");
     Assert.Greater(next.left,900,"Next left forearm missing");
     Assert.Greater(next.right,900,"Next right forearm missing");
     Assert.Zero(next.side,"Forearm outside the seated corridor after startup");
     Assert.Zero(first.side,"Forearm outside the seated corridor on the first render");
   } finally {
     observer.Sample=null;
     camera.ResetAspect();
     Object.Destroy(observer);
     if(app.Running)app.ResetDesk(false);
   }
  }

  // Compare the production selector with a full vertex scan of the
  // accepted Elena mesh. Pause only this probe, never the scored replay.
  [UnityTest,Timeout(120000)]
  public IEnumerator VerifyKitchenContactSampling(){
   yield return EditorSceneManager.LoadSceneInPlayMode("Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
       new LoadSceneParameters(LoadSceneMode.Single));
   yield return null;
   var menu=Object.FindObjectOfType<BilateralTaskMenu>();
   Assert.True(menu.BeginTask(BilateralTaskId.CutPotato));
   yield return new WaitForSeconds(1.2f);
   var app=menu.GetComponent<AdlPresetPlayer>();
   Assert.True(app.Play(),app.Message);
   try {
     foreach(int frame in new[]{120,280}){
       while(app.Running && !app.Completed && app.Frame<frame)yield return null;
       Assert.AreEqual(frame,app.Frame);
       app.SetPause(true);
       var lab=menu.lab;
       int held=0;
       foreach(var item in lab.ManualTargets){
         if(lab.executor.TryGetBinding(item.objectId,out var binding) && binding.Valid) held++;
         for(int h=0;h<2;h++){
           Assert.True(lab.contactDriver.TryGetLatestAuthorizedPalm((FingerContactHand)h,out var key,out _,out _));
           var sampler=lab.ManualSampler(h==0 ? SeatedHandSide.Left : SeatedHandSide.Right);
           Assert.True(sampler.TryReadAcceptedSkin(key.Epoch,key.Revision,out var points));
           var labels=sampler.DistalFingerByVertex;
           var local=item.transform.worldToLocalMatrix;
           var best=Enumerable.Repeat(float.PositiveInfinity,5).ToArray();
           var vertex=Enumerable.Repeat(-1,5).ToArray();
           float all=float.PositiveInfinity, others=float.PositiveInfinity;
           for(int i=0;i<points.Count;i++){
             if(!item.TryProjectLocal(local.MultiplyPoint3x4(points[i]),out _,out _,out float d))continue;
             int f=labels[i];
             all=Mathf.Min(all,d);
             if(f!=0 && f!=1)others=Mathf.Min(others,d);
             if(f<0 || d>=best[f])continue;
             vertex[f]=i; best[f]=d;
           }
           bool Sample(bool retain,out Neuralife.VirtualHand.Interaction.Geometry.ElenaSkinContactSampler.SkinSample[] pads,
               out float whole,out float other,out int mask) =>
             sampler.TrySampleObjectClearance(item,key.Epoch,key.Revision,out pads,out whole,out other,out mask,
               retain?VirtualHandHost.ManualContactExitM:VirtualHandHost.ManualContactEnterM,retain?-.1f:-.4f);
           foreach(bool retain in new[]{false,true}){
             Assert.True(Sample(retain,out var pads,out float whole,out float other,out int mask));
             Assert.AreEqual(all,whole);
             Assert.AreEqual(others,other);
             for(int f=0;f<5;f++)
               Assert.AreEqual(vertex[f],pads[f].DeeperDistalVertex??pads[f].SourceVertexIndex);
             Debug.Log($"[KitchenPads] frame={frame} prop={item.objectId} hand={h} retain={retain} mask={mask} gap={whole:R} other={other:R} selected={string.Join(",",pads.Select(p=>p.SourceVertexIndex))}");
           }
           if(frame!=280)continue;
           // Alternate entry and exit hysteresis so every call must rescan.
           using var events=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory,
               "GC.Alloc",1024,Unity.Profiling.ProfilerRecorderOptions.CollectOnlyOnCurrentThread |
               Unity.Profiling.ProfilerRecorderOptions.StartImmediately);
           var timer=new System.Diagnostics.Stopwatch();
           bool valid=true;
           int start=events.Count;
           var control=new byte[65536];
           int calibration=events.Count-start;
           System.GC.KeepAlive(control);
           int before=events.Count;
           timer.Start();
           for(int n=0;n<64;n++) valid &= Sample((n&1)!=0,out _,out _,out _,out _);
           timer.Stop();
           int end=events.Count;
           Assert.True(valid);
           Assert.Greater(calibration,0);
           Assert.Less(end,1024);
           Debug.Log($"[KitchenScan] prop={item.objectId} hand={h} vertices={points.Count} calls=64 ms={timer.Elapsed.TotalMilliseconds:F3} calibration={calibration} events={end-before}");
         }
       }
       Assert.AreEqual(frame==120?0:2,held);
       app.SetPause(false);
     }
   }finally{ if(app.Running)app.ResetDesk(false); }
  }

  [UnityTest,Timeout(900000)] public IEnumerator B1_Pour()=>Run(BilateralTaskId.PourMilk);
  // Release the secondary intent at an observed two-hand support. The
  // next soft target may follow the owner, but must not snap back to the
  // original one-hand pose. Never seed a grip or move a physical object.
  [UnityTest,Timeout(120000)]
  public IEnumerator TraySecondaryReleaseKeepsOwnerReference(){
   yield return EditorSceneManager.LoadSceneInPlayMode("Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
       new LoadSceneParameters(LoadSceneMode.Single));
   yield return null;
   var menu=Object.FindObjectOfType<BilateralTaskMenu>();
   Assert.True(menu.BeginTask(BilateralTaskId.CarryTray));
   yield return new WaitForSeconds(1.2f);
   var lab=menu.lab;
   var player=menu.GetComponent<AdlPresetPlayer>();
   Assert.True(player.Play(),player.Message);
   var tick=new WaitForFixedUpdate();
   Pose Relative(PhysicalGraspBindingSnapshot x){
     Assert.True(lab.contactDriver.TryGetLatestAuthorizedPalm(x.OwnerHand,out var key,out var raw,out _));
     Assert.AreEqual(x.SourceEpoch,key.Epoch);
     var inv=Quaternion.Inverse(raw.rotation);
     return new Pose(inv*(x.DesiredWorldPositionM-raw.position),inv*x.DesiredWorldRotationXyzw);
   }
   bool exercised=false;
   try {
     while(player.Running && !player.Completed){
       yield return null;
       if(player.Completed || !menu.TwoSupports || menu.HasScored ||
          !lab.executor.TryGetBinding(610,out var held) || !held.Valid || held.Separated ||
          !lab.TryGetManualGraspFeedback(610,out var state) || state.State!=ManualGraspState.Lifted)continue;
       var before=Relative(held);
       float offset=Vector3.Distance(before.position,held.PalmRelativePositionM);
       if(offset<.00001f)continue;
       int step=lab.ManualStep;
       int primary=(int)held.OwnerHand;
       var intent=lab.contactDriver.ManualIntent;
       Assert.True(intent[primary] && intent[1-primary]);
       // Stop only the input routine, as in AbortTray. Cancel must leave
       // the current contacts, clock and ownership available for a live step.
       player.enabled=false;
       Assert.False(player.Running);
       Assert.True(lab.ManualContactReady && menu.TwoSupports && Time.timeScale>0f);
       Assert.AreEqual(step,lab.ManualStep);
       Assert.True(lab.executor.TryGetBinding(610,out var preserved) && preserved.Valid && !preserved.Separated);
       Assert.AreEqual(held.BindingGeneration,preserved.BindingGeneration);
       Assert.AreEqual(held.OwnerHand,preserved.OwnerHand);
       Assert.AreSame(intent,lab.contactDriver.ManualIntent);
       Assert.True(intent[primary] && intent[1-primary],"Stopping the input player revoked hand intent");
       intent[1-primary]=false;
       yield return tick;
       Assert.AreEqual(step+1,lab.ManualStep);
       Assert.True(lab.executor.TryGetBinding(610,out var one) && one.Valid && !one.Separated);
       Assert.AreEqual(held.BindingGeneration,one.BindingGeneration);
       Assert.AreEqual(held.OwnerHand,one.OwnerHand);
       Assert.Greater(one.SourceRevision,held.SourceRevision);
       Assert.AreEqual(1,lab.executor.ActiveBindingCount);
       Assert.False(menu.TwoSupports || menu.HasScored);
       var after=Relative(one);
       float jump=Vector3.Distance(before.position,after.position);
       float angle=Quaternion.Angle(before.rotation,after.rotation);
       Debug.Log($"[TrayRelease] step={step} owner={one.OwnerHand} generation={one.BindingGeneration} rawOffsetMm={offset*1000:F6} jumpMm={jump*1000:F6} angleDeg={angle:F6} before={before.position:F7} after={after.position:F7}");
       Assert.LessOrEqual(jump,.000001f,"Single-hand fallback lost the current relative target");
       Assert.LessOrEqual(angle,.06f);
       intent[primary]=false;
       for(int i=0;i<16;i++)yield return tick;
       Assert.False(menu.HasAnyBinding || menu.HasScored);
       exercised=true;
       break;
     }
     Assert.True(exercised,"Missing lifted two-hand evidence distinct from initial one-hand pose");
   }
   finally {
     if(player.Running)player.ResetDesk(false);
     player.enabled=true;
     lab.contactDriver.ManualIntent[0]=lab.contactDriver.ManualIntent[1]=false;
   }
  }

  [UnityTest,Timeout(900000)] public IEnumerator B_Tray()=>Run(BilateralTaskId.CarryTray);
  [UnityTest,Timeout(900000)] public IEnumerator D_RepeatTray()=>Run(BilateralTaskId.CarryTray);
  [UnityTest,Timeout(900000)] public IEnumerator C_Cut()=>Run(BilateralTaskId.CutPotato);
  [UnityTest,Timeout(900000)] public IEnumerator A0_Cap()=>Run(BilateralTaskId.CapPen);
  [UnityTest,Timeout(900000)] public IEnumerator A0_RepeatCap()=>Run(BilateralTaskId.CapPen);
  [UnityTest,Timeout(900000)] public IEnumerator A1_Lid()=>Run(BilateralTaskId.UnscrewLid);
  [UnityTest] public IEnumerator AbortPour()=>Interrupt(BilateralTaskId.PourMilk);
  [UnityTest] public IEnumerator AbortTray()=>Interrupt(BilateralTaskId.CarryTray);
  [UnityTest] public IEnumerator AbortCut()=>Interrupt(BilateralTaskId.CutPotato);
  [UnityTest] public IEnumerator AbortCap()=>Interrupt(BilateralTaskId.CapPen);
  [UnityTest] public IEnumerator AbortLid()=>Interrupt(BilateralTaskId.UnscrewLid);

  // Closing in empty space must not grant ownership. After a real first
  // binding, interrupt the input player only. Leave Host and physics live.
  IEnumerator Interrupt(BilateralTaskId task){
   yield return EditorSceneManager.LoadSceneInPlayMode("Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",new LoadSceneParameters(LoadSceneMode.Single));
   yield return null;
   var menu=Object.FindObjectOfType<BilateralTaskMenu>();
   Assert.True(menu.BeginTask(task));
   yield return new WaitForSeconds(1.2f);
   var lab=menu.lab;
   Assert.True(lab.ManualContactReady);
   Assert.True(lab.DeskTable.enabled && !lab.DeskTable.isTrigger);
   var intent=lab.contactDriver.ManualIntent;
   intent[0]=intent[1]=true;
   for(int i=0;i<12;i++){
     yield return new WaitForFixedUpdate();
     Assert.False(menu.HasAnyBinding || menu.HasScored,task+" empty grasp");
   }
   intent[0]=intent[1]=false;
   var app=menu.GetComponent<AdlPresetPlayer>();
   Assert.True(app.Play(),app.Message);
   float limit=Time.realtimeSinceStartup+100;
   while(!menu.HasAnyBinding && !app.Completed && Time.realtimeSinceStartup<limit)yield return null;
   Assert.True(menu.HasAnyBinding,task+" "+app.Message);
   Assert.False(menu.HasScored);
   CheckConflict(lab);
   int frame=app.Frame;
   app.enabled=false;
   Assert.False(app.Running);
   lab.contactDriver.ManualIntent[0]=lab.contactDriver.ManualIntent[1]=false;
   for(int i=0;i<16;i++)yield return new WaitForFixedUpdate();
   Assert.False(menu.HasAnyBinding || menu.HasScored,task+" premature release");
   app.enabled=true;
   Assert.True(menu.BeginTask(task));
   yield return new WaitForSeconds(.5f);
   Assert.True(lab.ManualContactReady);
   Assert.False(menu.HasAnyBinding || menu.HasScored);
   Debug.Log($"[ADL interrupt] {task} empty=0 firstBinding={frame} released=1 restart=1 score=0");
  }

  static void CheckConflict(PhysicalGraspLabDriver lab){
   var executor=lab.executor;
   foreach(var obj in lab.ManualTargets){
     if(!executor.TryGetBinding(obj.objectId,out var prior)||!prior.Valid)continue;
     var other=prior.OwnerHand==FingerContactHand.Left?FingerContactHand.Right:FingerContactHand.Left;
     // Inject one invalid competing *command* at the executor boundary, never
     // a successful grasp or ownership transfer. No device input is involved.
     ulong seq=executor.LastAcceptedCommandSequence+1;
     var command=new GraspPreviewCommand(GraspPreviewCommandType.Attach,obj.objectId,other,null,
       prior.Mode,default,new GraspObservationIdentity(other,prior.SourceEpoch+1,prior.SourceRevision+1),
       new Pose(prior.ActualWorldPositionM,prior.ActualWorldRotationXyzw),
       new Pose(prior.AnchorBody.position,prior.AnchorBody.rotation),true,seq,prior.LastTransitionSequence+1,1);
     Assert.False(executor.TryExecute(command,out var result));
     Assert.AreEqual(PhysicalGraspRefusal.AlreadyBound,result.Refusal);
     Assert.True(executor.TryGetBinding(obj.objectId,out var after));
     Assert.AreEqual(prior.BindingGeneration,after.BindingGeneration);
     Assert.AreEqual(prior.OwnerHand,after.OwnerHand);
     Assert.AreEqual(seq-1,executor.LastAcceptedCommandSequence);
     var shape=prior.Joint.GetComponentsInChildren<Collider>().First(c=>c.enabled&&!c.isTrigger);
     Assert.False(Physics.GetIgnoreCollision(shape,lab.DeskTable));
     Assert.False(Physics.GetIgnoreLayerCollision(shape.gameObject.layer,lab.DeskTable.gameObject.layer));
     // Test overlap and separation using hypothetical poses, without moving
     // either live body or altering the collision matrix.
     var table=lab.DeskTable;
     Vector3 center=shape.transform.position+table.bounds.center-shape.bounds.center;
     bool Hit(Vector3 at)=>Physics.ComputePenetration(shape,at,shape.transform.rotation,table,
       table.transform.position,table.transform.rotation,out _,out _);
     Assert.True(Hit(center));
     Assert.False(Hit(center+Vector3.up*(shape.bounds.size.y+table.bounds.size.y+.05f)));
     return;
   }
   Assert.Fail("Missing physical binding");
  }

  [UnityTest,Timeout(900000)]
  public IEnumerator TrayControlsStayFixedBetweenPhysicsTicks()=>Run(BilateralTaskId.CarryTray,true);

  IEnumerator Run(BilateralTaskId task,bool verifyPhysicsWrites=false){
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
   var peaks=new System.Collections.Generic.Dictionary<(int item,int hand),
      (int frame,int mask,int owner,float depth,int vertex,Vector3 local,Vector3 normal,float sampled,int count)>();
   var previousSurface=new System.Collections.Generic.Dictionary<(int item,int hand),
      (int step,Matrix4x4 local,float gap,int owner,Vector3 speed)>();
   var transitions=new System.Collections.Generic.Dictionary<(int item,int hand),
      (int frame,int priorOwner,float priorGap,float movingGap,float finalGap,Vector3 velocity)>();
   var owners=new System.Collections.Generic.Dictionary<int,int>();
   var stepCosts = new System.Collections.Generic.List<(int frame, int owners, double arm, double manual)>(2048);
   int unsynced=0, peakFrame=0;
   var sampled=verifyPhysicsWrites ? new float[40] : null;
   int checks=0, firstMismatch=-1;
   // Track the release of the cap and food in fixed-step order. Keep
   // formatting and logging outside the simulation loop.
   var motion=new System.Collections.Generic.List<(int step,int frame,int owner,bool intent,
       float gap,Vector3 center,Vector3 velocity,Vector3 angular,Vector3 wrist)>(
       task==BilateralTaskId.UnscrewLid?16384:task==BilateralTaskId.CutPotato?2048:0);
   int worstMotion=-1;
   var opening=new System.Collections.Generic.List<(int id,int hand,int frame,int since,
       float gap,Vector3 requested,Vector3 applied,int step,Neuralife.VirtualHand.Interaction.Geometry.GraspGeometryTarget prop)>(768);
   var solved=new System.Collections.Generic.List<(int id,int frame,int tick,float gap)>(768);
   bool capture=System.Environment.GetEnvironmentVariable("NL_ADL_CAPTURE")=="1";
   var captured=new System.Collections.Generic.HashSet<int>();
   int checkedCount=0;
   var releasedAt=new System.Collections.Generic.Dictionary<(int item,int hand),int>();
   int missingReleaseSamples=0;
   int collections=System.GC.CollectionCount(0);
   var trialStart=Time.realtimeSinceStartupAsDouble;
   void SampleStep(PhysicalGraspLabDriver driver){
     int bindings=0;
     foreach(var item in driver.ManualTargets){
       int id=item.objectId;
       var body=item.GetComponent<Rigidbody>();
       int owner=driver.executor.TryGetBinding(id,out var snapshot)&&snapshot.Valid?(int)snapshot.OwnerHand:-1;
       for(int h=0;h<2;h++){
         var pair=(id,h);
         bool released=false;
         int since=0;
         if(task==BilateralTaskId.UnscrewLid || task==BilateralTaskId.CutPotato){
           if(owner>=0 || driver.contactDriver.ManualIntent[h]) releasedAt.Remove(pair);
           else if(owners.TryGetValue(id,out var prior) && prior==h)releasedAt[pair]=driver.ManualStep;
           if(releasedAt.TryGetValue(pair,out var start)){
             since=driver.ManualStep-start;
             released=since<12;
           }
         }
         if(!driver.contactDriver.TryGetManualGraspProximity(
             (Neuralife.VirtualHand.Interaction.FingerContactHand)h,id,out var p)||
             float.IsNaN(p.MinimumSkinDistanceM)||float.IsInfinity(p.MinimumSkinDistanceM)){
           if(released)missingReleaseSamples++;
           continue;
         }
         if(released){
           var side=h==0 ? SeatedHandSide.Left : SeatedHandSide.Right;
           var actual=driver.ManualSampler(side).handDriver.LastControls;
           var arm=driver.ManualArms;
           opening.Add((id,h,app.Frame,since,p.MinimumSkinDistanceM,
             new Vector3(arm.GetHandControlValue(side,4),arm.GetHandControlValue(side,5),arm.GetHandControlValue(side,6)),
             new Vector3(actual[4],actual[5],actual[6]),driver.ManualStep,item));
         }
         measured++;
         depth=Mathf.Max(depth,-p.MinimumSkinDistanceM);
         bool adjacent=previousSurface.TryGetValue(pair,out var lastSurface) &&
             lastSurface.step+1==driver.ManualStep;
         if(body && ((task==BilateralTaskId.UnscrewLid && id==607 && h==1) ||
                     (task==BilateralTaskId.CutPotato && id==603 && h==0))){
           var wrist=driver.ManualWrist(h==0 ? SeatedHandSide.Left : SeatedHandSide.Right);
           if(worstMotion<0 || p.MinimumSkinDistanceM<motion[worstMotion].gap)worstMotion=motion.Count;
           motion.Add((driver.ManualStep,app.Frame,owner,driver.contactDriver.ManualIntent[h],
               p.MinimumSkinDistanceM,body.worldCenterOfMass,body.velocity,body.angularVelocity,wrist.position));
         }
         previousSurface[pair]=(driver.ManualStep,item.transform.worldToLocalMatrix,p.MinimumSkinDistanceM,
             owner,body ? body.velocity : Vector3.zero);
         if(p.MinimumSkinDistanceM>=0)continue;
         peaks.TryGetValue(pair,out var peak);
         peak.count++;
         if(-p.MinimumSkinDistanceM>peak.depth){
           peak.depth=-p.MinimumSkinDistanceM;
           peak.frame=app.Frame;
           peak.mask=p.SupportMask;
           peak.owner=owner;
           transitions.Remove(pair);
           peak.vertex=-1;
           peak.sampled=float.PositiveInfinity;
           peak.local=peak.normal=Vector3.zero;
           if(driver.contactDriver.TryGetLatestAuthorizedPalm((FingerContactHand)h,out var key,out _,out _) &&
              driver.ManualSampler(h==0 ? SeatedHandSide.Left : SeatedHandSide.Right)
                .TryReadAcceptedSkin(key.Epoch,key.Revision,out var skin)){
             // Compare the two accepted skins in the same previous prop frame.
             // Then change only the prop pose. These are ordered gap changes,
             // not estimates of individual forces or of a continuous sweep.
             if(adjacent){
               float handGap=float.PositiveInfinity;
               for(int k=0;k<skin.Count;k++){
                 var xyz=lastSurface.local.MultiplyPoint3x4(skin[k]);
                 if(item.TryProjectLocal(xyz,out _,out _,out float distance))
                   handGap=Mathf.Min(handGap,distance);
               }
               transitions[pair]=(app.Frame,lastSurface.owner,lastSurface.gap,handGap,
                   p.MinimumSkinDistanceM,lastSurface.speed);
             }
             var toLocal=item.transform.worldToLocalMatrix;
             for(int k=0;k<skin.Count;k++){
               var point=toLocal.MultiplyPoint3x4(skin[k]);
               if(!item.TryProjectLocal(point,out _,out var n,out float gap)||gap>=peak.sampled)continue;
               peak.sampled=gap;peak.vertex=k;peak.local=point;peak.normal=n;
             }
           }
         }
         peaks[pair]=peak;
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
     var arms=driver.ManualArms;
     if(verifyPhysicsWrites){
       for(int h=0;h<2;h++)
         System.Array.Copy(arms.handHost.GetHand(h==0 ? SeatedHandSide.Left : SeatedHandSide.Right).LastControls,0,sampled,h*20,20);
     }
     if(arms && arms.DeskControlTime==Time.fixedTimeAsDouble)
       stepCosts.Add((app.Frame,bindings,arms.DeskControlMs,driver.LastManualMs));
     else unsynced++;
   }
   // ManualStepCompleted precedes PhysX. Read the same accepted hand
   // against the integrated body once on the next render update.
   void AfterSolve(){
     var lab=menu.lab;
     while(checkedCount<opening.Count){
       var m=opening[checkedCount++];
       if(lab.ManualStep!=m.step || !lab.contactDriver.TryGetLatestAuthorizedPalm(
           (FingerContactHand)m.hand,out var key,out _,out _) ||
           !lab.ManualSampler(m.hand==0 ? SeatedHandSide.Left : SeatedHandSide.Right)
               .TryReadAcceptedSkin(key.Epoch,key.Revision,out var skin))continue;
       var toLocal=m.prop.transform.worldToLocalMatrix;
       float gap=float.PositiveInfinity;
       for(int k=0;k<skin.Count;k++)
         if(m.prop.TryProjectLocal(toLocal.MultiplyPoint3x4(skin[k]),out _,out _,out float d))
           gap=Mathf.Min(gap,d);
       if(float.IsFinite(gap))solved.Add((m.id,m.frame,m.since,gap));
       if(capture && (m.since==0 || m.since==5) && captured.Add(10*m.id+m.since))
         R19.PhysicalGraspLabScenePlayModeTests.CaptureScene(lab.experimentCamera ? lab.experimentCamera : Camera.main,
           System.Environment.GetEnvironmentVariable("NL_HAND_OUTPUT"),$"{task}-{m.id}-{m.frame}.png");
     }
   }
   menu.lab.ManualStepCompleted+=SampleStep;
   double prev=Time.realtimeSinceStartupAsDouble;
   var times=new System.Collections.Generic.List<double>();
   int lastTick=0, burst=0; double maxInterval=0;
   float end=Time.realtimeSinceStartup+650;
   int last=-1;
   bool held=false;
   while(app.Running && !app.Completed && Time.realtimeSinceStartup<end){
     if(checkedCount<opening.Count)AfterSolve();
     if(task==BilateralTaskId.PourMilk && app.Frame>=180 && app.Frame<330 && !held){
       var left=menu.lab.ManualWrist(Neuralife.VirtualHand.SeatedHandSide.Left);
       var right=menu.lab.ManualWrist(Neuralife.VirtualHand.SeatedHandSide.Right);
       Assert.True(menu.lab.executor.TryGetBinding(601,out var lc)&&lc.Valid && menu.lab.executor.TryGetBinding(602,out var rc)&&rc.Valid);
       Assert.True(left.position.x<-.12f && right.position.x>.12f && left.position.y<.188f && right.position.y<.24f);
       Debug.Log("[ADL Wall] "+left.position+" "+right.position);
       held=true;
     }
     if(verifyPhysicsWrites && app.Frame>0){
       for(int h=0;h<2;h++){
         var visible=menu.lab.ManualArms.handHost.GetHand(h==0 ? SeatedHandSide.Left : SeatedHandSide.Right).LastControls;
         for(int k=0;k<20;k++)
           if(visible[k]!=sampled[h*20+k] && firstMismatch<0)firstMismatch=app.Frame;
       }
       checks++;
     }
     double now=Time.realtimeSinceStartupAsDouble;
     if(lastTick>0)times.Add(1000*(now-prev));
     if(app.Frame!=lastTick && 1000*(now-prev)>maxInterval){
       maxInterval=1000*(now-prev);
       peakFrame=app.Frame;
     }
     burst=Mathf.Max(burst,app.Frame-lastTick);prev=now;lastTick=app.Frame;
     if(app.Frame/250!=last){last=app.Frame/250;Debug.Log("[ADL Progress] "+task+" "+app.Frame+" "+menu.Status);}
     yield return null;
   }
   menu.lab.ManualStepCompleted-=SampleStep;
   AfterSolve();
   if(verifyPhysicsWrites){
     Debug.Log($"[ADL Render] checks={checks} firstMismatch={firstMismatch}");
     Assert.Greater(checks,0);
     Assert.AreEqual(-1,firstMismatch,"Render updates changed the applied desk pose between physics steps");
   }
   double seconds=Time.realtimeSinceStartupAsDouble-trialStart;
   Debug.Log($"[ADL Contact] {task} samples={measured} peakOwners={peakBindings} heldObjectTicks={heldTicks} lossWithIntent={lostWithIntent} depthMm={depth*1000:F3} slipMm={slip*1000:F3} duration={seconds:F2} renderFps={times.Count/seconds:F1}");
   if(task==BilateralTaskId.UnscrewLid || task==BilateralTaskId.CutPotato){
     Debug.Log($"[ADL Opens] {task} missing={missingReleaseSamples} gc0={System.GC.CollectionCount(0)-collections}");
     foreach(var group in solved.GroupBy(m=>m.id)){
       var worst=group.OrderBy(m=>m.gap).First();
       Debug.Log($"[ADL Solved] {task} id={group.Key} samples={group.Count()} negative={group.Count(m=>m.gap<0)} minMm={1000*worst.gap:F4} frame={worst.frame} tick={worst.tick}");
     }
     foreach(var group in opening.GroupBy(m=>m.id)){
       var worst=group.OrderBy(m=>m.gap).First();
       int start=worst.frame-worst.since;
       Debug.Log($"[ADL Release] {task} id={group.Key} hand={worst.hand} events={group.Count(m=>m.since==0)} samples={group.Count()} negative={group.Count(m=>m.gap<0)} minMm={1000*worst.gap:F4} frame={worst.frame} tick={worst.since}");
       foreach(var m in group.Where(m=>m.frame-m.since==start && m.since<6))
         Debug.Log($"[ADL Open] {task} id={m.id} frame={m.frame} tick={m.since} mm={1000*m.gap:F4} request={m.requested:F5} applied={m.applied:F5}");
     }
   }
   if(worstMotion>=0){
     for(int i=Mathf.Max(0,worstMotion-12);i<=Mathf.Min(motion.Count-1,worstMotion+5);i++){
       var m=motion[i];
       Debug.Log($"[ADL Motion] {task} step={m.step} frame={m.frame} owner={m.owner} intent={m.intent} gapMm={1000*m.gap:F4} comMm={1000*m.center:F4} velocityMmS={1000*m.velocity:F3} angularRadS={m.angular:F4} wristMm={1000*m.wrist:F4}");
     }
   }
   foreach(var entry in transitions){
     var s=entry.Value;
     Debug.Log($"[ADL Gap] {task} id={entry.Key.item} hand={entry.Key.hand} frame={s.frame} priorOwner={s.priorOwner} priorMm={1000*s.priorGap:F4} skinDeltaMm={1000*(s.movingGap-s.priorGap):F4} propDeltaMm={1000*(s.finalGap-s.movingGap):F4} finalMm={1000*s.finalGap:F4} priorVelocityMmS={1000*s.velocity:F2}");
   }
   foreach(var entry in peaks){
     var peak=entry.Value;
     Debug.Log($"[ADL Depth] {task} id={entry.Key.item} hand={entry.Key.hand} frame={peak.frame} owner={peak.owner} mask={peak.mask} depthMm={peak.depth*1000:F4} vertex={peak.vertex} localMm={peak.local*1000:F3} normal={peak.normal:F3} sampleMm={peak.sampled*1000:F4} negative={peak.count}");
   }
   times.Sort();
   // Keep rendering intervals separate from same-tick arm and grasp costs.
   // Sort and format only after playback has stopped.
   stepCosts.Sort((a,b)=>(a.arm+a.manual).CompareTo(b.arm+b.manual));
   if(stepCosts.Count>0){
     var p95=stepCosts[stepCosts.Count*95/100];
     Debug.Log($"[ADL Steps] {task} synced={stepCosts.Count} unsynced={unsynced} p95={p95.arm+p95.manual:F3} intervalPeakFrame={peakFrame}");
     for(int i=1;i<=Mathf.Min(5,stepCosts.Count);i++){
       var s=stepCosts[stepCosts.Count-i];
       Debug.Log($"[ADL Peak] {task} frame={s.frame} owners={s.owners} arm={s.arm:F3} manual={s.manual:F3}");
     }
   }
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
   if(task==BilateralTaskId.UnscrewLid || task==BilateralTaskId.CutPotato){
     Assert.Zero(lostWithIntent,"Binding lost while the hand was still gripping");
     Assert.Zero(missingReleaseSamples,"Missing skin samples after release");
     Assert.AreEqual(opening.Count,solved.Count,"Missed an integrated release pose");
     foreach(int id in task==BilateralTaskId.UnscrewLid ? new[]{607} : new[]{603,605}){
       var item=opening.Where(m=>m.id==id).ToList();
       int count=item.Count(m=>m.since==0);
       Assert.Greater(count,0,$"{task} object {id} never released");
       Assert.AreEqual(12*count,item.Count,$"{task} object {id} incomplete opening");
       var before=item.OrderBy(m=>m.gap).First();
       var after=solved.Where(m=>m.id==id).OrderBy(m=>m.gap).First();
       Assert.GreaterOrEqual(before.gap,0f,$"{task} object {id} before solve, frame {before.frame}");
       Assert.GreaterOrEqual(after.gap,0f,$"{task} object {id} after solve, frame {after.frame}");
     }
   }
  }
 }
}
#endif
