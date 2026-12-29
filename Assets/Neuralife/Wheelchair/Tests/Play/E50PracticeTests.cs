using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        void PracticeImage(string name)
        {
            if(string.IsNullOrEmpty(evidence) || SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)return;
            string folder=Directory.CreateDirectory(Path.Combine(evidence,"Reach","Views")).FullName;
            var cam=Camera.main;
            var prev=RenderTexture.active;
            var old=cam.targetTexture;
            var rt=RenderTexture.GetTemporary(Screen.width,Screen.height,24);
            var pixels=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
            try
            {
                cam.targetTexture=rt;
                Canvas.ForceUpdateCanvases();
                cam.Render();
                RenderTexture.active=rt;
                pixels.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                pixels.Apply();
                File.WriteAllBytes(Path.Combine(folder,name+".png"),pixels.EncodeToPNG());
            }
            finally
            {
                cam.targetTexture=old;RenderTexture.active=prev;
                Object.Destroy(pixels);RenderTexture.ReleaseTemporary(rt);
            }
        }

        [UnityTest] public IEnumerator E50PracticeStableReadOnlyAndLocked([ValueSource(nameof(Starts))]int steps)
        {
            yield return LoadE50();
            approachSteps=steps;
            var simulation=Physics.simulationMode;
            Physics.simulationMode=SimulationMode.Script;
            try
            {
                WithMouse(step=>
                {
                    IE50ReachReader reader=room;
                    Assert.IsFalse(room.ReachPractice);
                    Assert.AreEqual(ReachState.Off,reader.ReachAdvice.State);
                    DriveToTable(step,out var parked,false);
                    var yaw=axle.rotation;
                    var eye=Camera.main.transform;
                    var origin=eye.position;
                    var facing=eye.rotation;
                    PracticeImage("off-"+steps);
                    step(Vector2.zero,false,Key.F7);
                    var first=reader.ReachAdvice;
                    Assert.AreEqual(steps==385?ReachState.EndpointOut:steps==388?ReachState.PathOut:ReachState.Ready,first.State,first.Obstacle);
                    Assert.AreEqual(steps==385 || steps==388,first.HasSuggestion);
                    if(first.HasSuggestion)
                    {
                        Assert.Greater(first.SuggestedMargin,first.Margin);
                        Assert.Greater(first.SuggestedMargin,0);
                    }
                    int atStart=room.ReachChecks;
                    for(int i=0;i<100;i++)
                    {
                        step(Vector2.zero,false);
                        var now=reader.ReachAdvice;
                        Assert.AreEqual(first.State,now.State);
                        Assert.AreEqual(first.SuggestedAxle,now.SuggestedAxle);
                        Assert.AreEqual(first.SuggestedYaw,now.SuggestedYaw);
                        Assert.AreEqual(first.Margin,now.Margin,.000001f);
                    }
                    Assert.That(room.ReachChecks-atStart,Is.InRange(9,10));
                    Assert.AreEqual(origin,eye.position);
                    Assert.AreEqual(facing,eye.rotation);
                    Assert.AreEqual(parked,axle.position);
                    Assert.AreEqual(yaw,axle.rotation);
                    Assert.IsNull(room.Cup.Options);
                    Assert.IsNull(room.Guard.Hit);
                    if(!string.IsNullOrEmpty(evidence))
                    {
                        var dir=Directory.CreateDirectory(Path.Combine(evidence,"Reach","Views"));
                        File.WriteAllText(Path.Combine(dir.FullName,steps+".txt"),System.FormattableString.Invariant(
                            $"state={first.State} phase={first.Stage} margin_m={first.Margin:R} frames=100 changes=0 evaluations={room.ReachChecks-atStart} eye={origin:F6} view={facing:F6}"));
                    }
                    PracticeImage("on-"+steps);
                    step(Vector2.zero,false,Key.F8);
                    Assert.IsFalse(reader.ReachAdvice.Batch);
                    step(Vector2.zero,false);
                    Assert.AreEqual(ReachState.Ready,reader.ReachAdvice.State);
                    step(Vector2.zero,false,Key.F8);
                    step(Vector2.zero,false,Key.C);
                    Assert.IsTrue(room.AtTable && reader.ReachAdvice.Locked);
                    Assert.IsFalse(reader.ReachAdvice.Batch,"C enters the single-cup layout until N");
                    Assert.IsFalse(reader.ReachAdvice.HasSuggestion);
                    step(Vector2.zero,false,Key.N);
                    step(Vector2.zero,false,count:12);
                    Assert.IsFalse(reader.ReachAdvice.HasSuggestion || room.Authorized);
                    Assert.AreEqual(first.State,reader.ReachAdvice.State,reader.ReachAdvice.Obstacle);
                    PracticeImage("locked-"+steps);
                    step(Vector2.zero,false,Key.Escape);
                    Assert.IsFalse(reader.ReachAdvice.HasSuggestion);
                    step(Vector2.zero,false,Key.F7);
                    Assert.AreEqual(ReachState.Off,reader.ReachAdvice.State);
                    Assert.AreEqual(parked,axle.position);
                    room.FlushTrial();
                    StringAssert.DoesNotContain(",cup_placed,",ReadLog("events.csv"));
                },true);
            }
            finally { approachSteps=387;Physics.simulationMode=simulation; }
        }

        [UnityTest] public IEnumerator E50PracticeRejectsOcclusionBlockedPathsAndNoSolution()
        {
            yield return LoadE50();
            WithMouse(step=>
            {
                step(Vector2.zero,true,Key.F7);
                Assert.AreEqual(ReachState.NotParked,room.ReachAdvice.State);
                Assert.IsFalse(room.ReachAdvice.HasSuggestion);
                DriveToTable(step,out var parked,false);
                step(Vector2.zero,false,count:12);
                Assert.AreEqual(ReachState.Ready,room.ReachAdvice.State);
                var wall=GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name="Practice obstacle";
                try
                {
                    var cam=Camera.main.transform;
                    var a=room.Cup.LayoutCup(0);
                    wall.transform.position=Vector3.Lerp(cam.position,a,.45f);
                    wall.transform.localScale=Vector3.one*.055f;
                    Physics.SyncTransforms();
                    step(Vector2.zero,false,count:12);
                    Assert.AreEqual(ReachState.Occluded,room.ReachAdvice.State);
                    Assert.AreEqual(wall.name,room.ReachAdvice.Obstacle);
                    PracticeImage("occluded");
                    wall.transform.position=a+Vector3.up*.17f;
                    wall.transform.localScale=Vector3.one*.032f;
                    Physics.SyncTransforms();
                    step(Vector2.zero,false,count:12);
                    Assert.AreEqual(ReachState.Blocked,room.ReachAdvice.State);
                    Assert.AreEqual(wall.name,room.ReachAdvice.Obstacle);
                    PracticeImage("blocked");
                    wall.SetActive(false);
                    Physics.SyncTransforms();
                    float old=room.tableReachMetres;
                    room.tableReachMetres=.30f;
                    step(Vector2.zero,false,count:12);
                    Assert.AreEqual(ReachState.EndpointOut,room.ReachAdvice.State);
                    Assert.IsFalse(room.ReachAdvice.HasSuggestion);
                    PracticeImage("no-solution");
                    room.tableReachMetres=old;
                    Assert.AreEqual(parked,axle.position);
                    Assert.IsFalse(room.Authorized);
                }
                finally { Object.Destroy(wall); }
            });
        }

        [UnityTest] public IEnumerator E50PracticeGridAndCandidateSafety()
        {
            yield return LoadE50();
            WithMouse(step=>
            {
                DriveToTable(step,out var original,false);
                var q=axle.rotation;
                var target=room.Task.Target;
                var ws=new E50Workspace(room,Camera.main);
                var rows=new StringBuilder("dx_cm,dz_cm,dyaw_deg,clear,state,margin_mm,stage,slot,has_suggestion,delta_x_mm,delta_z_mm,delta_yaw_deg,better_mm\n");
                int valid=0,ready=0,hints=0;
                for(int yaw=-10;yaw<=10;yaw+=5)
                for(int z=10;z>=-10;z-=5)
                for(int x=-10;x<=10;x+=5)
                {
                    var p=new Vector3(target.x+x*.01f,0,target.y+z*.01f);
                    var pose=Quaternion.Euler(0,90+yaw,0);
                    bool clear=ws.ClearPose(p,pose);
                    var result=ws.Evaluate(p,pose,true,false,clear);
                    if(clear)valid++;
                    if(clear && result.State==ReachState.Ready)ready++;
                    var delta=result.HasSuggestion?result.SuggestedAxle-p:Vector3.zero;
                    var angle=result.HasSuggestion?Mathf.DeltaAngle(90+yaw,result.SuggestedYaw):0;
                    if(result.HasSuggestion)
                    {
                        ++hints;
                        Assert.IsTrue(clear);
                        var adjusted=Quaternion.Euler(0,result.SuggestedYaw,0);
                        Assert.IsTrue(ws.ClearPose(result.SuggestedAxle,adjusted));
                        var verify=ws.Evaluate(result.SuggestedAxle,adjusted,true,false,false);
                        Assert.AreEqual(ReachState.Ready,verify.State);
                        Assert.Greater(verify.Margin,result.Margin);
                        Assert.AreEqual(verify.Margin,result.SuggestedMargin,.00001f);
                    }
                    rows.AppendLine(System.FormattableString.Invariant($"{x},{z},{yaw},{clear},{result.State},{result.Margin*1000:R},{result.Stage},{result.Slot},{result.HasSuggestion},{delta.x*1000:R},{delta.z*1000:R},{angle:R},{result.SuggestedMargin*1000:R}"));
                }
                if(!string.IsNullOrEmpty(evidence))
                    File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(evidence,"Reach")).FullName,"grid.csv"),rows.ToString());
                Assert.AreEqual(65,valid);
                Assert.That(ready,Is.InRange(1,valid-1));
                Assert.Greater(hints,0);
                Assert.AreEqual(original,axle.position);Assert.AreEqual(q,axle.rotation);
                Assert.IsTrue(room.Task.Docked);Assert.IsNull(room.FirstContact);
            });
        }
    }
}
