#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction.Geometry;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.EyeTracking.Tests
{
    public class EyeLabPlayTests
    {
        const string Lab="Assets/NeuralifeEyeTracking/NeuralifeEyeTrackingLab.unity";
        const string Grasp="Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        static IEnumerator Load(string scene)
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(scene,new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator NineRegionsAndFiveTrajectories()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            Assert.IsNotNull(lab);
            lab.sensor.source=GazeSource.HeadDirection;
            yield return null;
            var camera=lab.sensor.view;
            var target=new RenderTexture(1440,810,24);
            camera.targetTexture=target;
            yield return null;
            camera.Render();
            var active=RenderTexture.active;
            RenderTexture.active=target;
            var tex=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            tex.ReadPixels(new Rect(0,0,target.width,target.height),0,0); tex.Apply();
            RenderTexture.active=active;
            camera.targetTexture=null;
            Directory.CreateDirectory("BuildOutput/EyeLab");
            File.WriteAllBytes("BuildOutput/EyeLab/Preview.png",tex.EncodeToPNG());
            Object.Destroy(tex); target.Release(); Object.Destroy(target);
            lab.secondsPerPoint=.55f;
            lab.Toggle();
            yield return new WaitForSecondsRealtime(5.8f);
            Assert.False(lab.Running);
            var rows=File.ReadAllLines(lab.LastFile);
            Assert.AreEqual(9,rows.Count(r=>r.Contains("\"region\"")));
            Assert.True(rows.Any(r=>r.Contains("\"heat_voxel\"")));
            Assert.True(rows.Any(r=>r.Contains("\"OneEuro\"")));
            Assert.True(rows.Any(r=>r.Contains("\"sample\"") && r.Contains("\"HeadDirection\"")));
            Assert.False(rows.Any(r=>r.Contains("OpenXREye")));
            lab.Switch(EyeTask.Pursuit);
            foreach(PursuitPath path in System.Enum.GetValues(typeof(PursuitPath)))
            {
                lab.path=path;
                lab.Toggle(); yield return new WaitForSecondsRealtime(.2f); lab.Toggle();
                Assert.True(File.ReadAllLines(lab.LastFile).Any(r=>r.Contains("Pursuit/"+path) && r.Contains("\"sample\"")));
            }
        }

        [UnityTest]
        public IEnumerator RaycastDwellSearchAndExternalBci()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            lab.sensor.source=GazeSource.HeadDirection;
            lab.Switch(EyeTask.Selection);
            lab.dwellSeconds=.15f;
            yield return null;
            lab.Toggle();
            var camera=lab.sensor.view.transform;
            var panel=lab.GetComponentInChildren<Canvas>().transform;
            camera.LookAt(panel.TransformPoint(new Vector3(-332,168,0)));
            yield return new WaitForSecondsRealtime(.45f);
            Assert.AreEqual(1,lab.SelectionCount);
            lab.Toggle();
            lab.method=ConfirmMode.BCI;
            lab.Toggle();
            yield return null; yield return null;
            Assert.AreEqual("1",lab.CurrentTarget);
            Assert.False(lab.SubmitBciConfirmation("2",GazeSensor.Now));
            Assert.False(lab.SubmitBciConfirmation("1",GazeSensor.Now-1));
            Assert.True(lab.SubmitBciConfirmation("1",GazeSensor.Now));
            yield return null; yield return null;
            Assert.AreEqual(1,lab.SelectionCount);
            lab.Switch(EyeTask.Search); lab.Toggle();
            yield return null;
            int n=int.Parse(lab.ExpectedTarget)-1;
            camera.LookAt(panel.TransformPoint(new Vector3(-34+(n%3-1)*298,-12+(1-n/3)*180,0)));
            yield return new WaitForSecondsRealtime(.5f);
            Assert.False(lab.Running);
            StringAssert.Contains("correct=1",lab.LastResult);
        }

        [UnityTest]
        public IEnumerator NearPinchCannotBeCompletedByDwellAlone()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            lab.sensor.source=GazeSource.HeadDirection;
            lab.method=ConfirmMode.NearPinch;
            lab.Switch(EyeTask.Selection);
            yield return null;
            lab.Toggle();
            var panel=lab.GetComponentInChildren<Canvas>().transform;
            lab.sensor.view.transform.LookAt(panel.TransformPoint(new Vector3(-332,168,0)));
            yield return new WaitForSecondsRealtime(.95f);
            Assert.AreEqual("1",lab.processing.LockedTarget);
            Assert.Zero(lab.SelectionCount);
            lab.Toggle();
        }

        [UnityTest]
        public IEnumerator SmallObjectAssistanceRequiresLineOfSight()
        {
            var ray=new Ray(new Vector3(80,80,80),Vector3.forward);
            var caster=new GazeRaycaster();
            var dot=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var wall=GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                dot.transform.position=ray.GetPoint(1)+Vector3.right*.026f;
                dot.transform.localScale=Vector3.one*.020f;
                var target=dot.GetComponent<Collider>();
                wall.transform.position=ray.GetPoint(.5f);
                wall.transform.localScale=Vector3.one*.1f;
                wall.SetActive(false);
                Physics.SyncTransforms();
                Assert.AreEqual(target,caster.Resolve(ray,c=>c==target,null,0,null,Vector3.zero,out _));
                Assert.True(caster.Assisted);
                wall.SetActive(true);
                Physics.SyncTransforms();
                Assert.IsNull(caster.Resolve(ray,c=>c==target,target,1,null,Vector3.zero,out _));
                dot.transform.position=ray.GetPoint(.3f);
                Physics.SyncTransforms();
                Assert.AreEqual(target,caster.Resolve(ray,c=>c==target,null,0,null,Vector3.zero,out _));
                Assert.False(caster.Assisted);
            }
            finally { Object.Destroy(dot); Object.Destroy(wall); }
            yield return null;
        }

        [UnityTest]
        public IEnumerator GuidedLiftUsesTheManualDeskAndRealPhysicalFeedback()
        {
            yield return Load(Grasp);
            var lab=Object.FindObjectOfType<PhysicalGraspLabDriver>();
            var gaze=lab.GetComponent<PhysicalGraspGaze>();
            Assert.True(lab.StartManualMode());
            lab.ManualSideView=true;
            yield return new WaitForSeconds(1.1f);
            const int id=404;
            const SeatedHandSide hand=SeatedHandSide.Left;
            var ball=Object.FindObjectsOfType<GraspGeometryTarget>().Single(x=>x.objectId==id);
            var camera=new GameObject("Manual desk camera proxy").AddComponent<Camera>();
            camera.enabled=false;
            camera.transform.SetPositionAndRotation(ball.transform.position+Vector3.up*.2f,Quaternion.Euler(90,0,0));
            gaze.sensor.view=camera;
            gaze.sensor.source=GazeSource.HeadDirection;
            gaze.Begin();
            Assert.False(gaze.StartLiftTrial(123456));
            Assert.True(gaze.StartLiftTrial(id));
            Assert.True(lab.TrySetManualGripPose(hand,id,null));
            Assert.True(lab.TryGetManualPropAim(hand,id,ManualGripPose.Pinch,out var aim));
            var axes=aim.y>.001f?new[]{Vector3.right,Vector3.up,Vector3.forward}:new[]{Vector3.right,Vector3.forward,Vector3.up};
            foreach(var axis in axes)
                for(int i=0;i<15;i++)
                {
                    Assert.True(lab.TryGetManualPropAim(hand,id,ManualGripPose.Pinch,out aim));
                    float v=Vector3.Dot(aim,axis), d=Mathf.Abs(v);
                    if(d<.0004f) break;
                    float step=d>=.018f?.02f:d>=.0045f?.005f:d>=.0008f?.001f:.0005f;
                    Assert.True(lab.TryNudgeManualWrist(hand,axis*(Mathf.Sign(v)*step)));
                    yield return new WaitForSeconds(step>=.005f?.26f:.1f);
                }
            Assert.True(lab.TrySetManualGripPose(hand,id,ManualGripPose.Pinch));
            yield return new WaitForSeconds(.62f);
            for(int i=0;i<2;i++)
            {
                Assert.True(lab.TryNudgeManualWrist(hand,Vector3.up*.02f));
                yield return new WaitForSeconds(.65f);
            }
            Assert.True(lab.TryGetManualGraspFeedback(id,out var feedback));
            Assert.AreEqual(ManualGraspState.Lifted,feedback.State);
            gaze.Stop();
            Object.Destroy(camera.gameObject);
            var data=File.ReadAllLines(gaze.LastFile);
            Assert.True(data.Any(s=>s.Contains("outcome=lifted")));
            Assert.True(data.Any(s=>s.Contains("reach_start") && s.Contains("Left")));
            Assert.True(data.Any(s=>s.Contains("constraint_acquired") && s.Contains("MANUAL")));
        }

        [UnityTest]
        public IEnumerator PhysicalSceneObservesExistingContactAndManualDesk()
        {
            yield return Load(Grasp);
            var lab=Object.FindObjectOfType<PhysicalGraspLabDriver>();
            var gaze=lab.GetComponent<PhysicalGraspGaze>();
            Assert.IsNotNull(gaze);
            Assert.IsNotNull(lab.experimentCamera);
            Assert.False(gaze.Recording);
            lab.StopAutoDemo();
            lab.SelectScenario((int)PhysicalGraspScenario.FinePinch);
            gaze.sensor.source=GazeSource.HeadDirection;
            lab.autoStepIntervalS=.02f;
            lab.resetSettleDelayS=.65f;
            lab.StartAutoDemo();
            var probe=new GameObject("Camera direction test, no eye device").AddComponent<Camera>();
            probe.enabled=false;
            var ball=lab.physicalBodies.Single(body=>body.objectId==101).body;
            probe.transform.SetPositionAndRotation(ball.position+Vector3.up*.15f,Quaternion.Euler(90,0,0));
            gaze.sensor.view=probe;
            gaze.Begin();
            yield return new WaitForSecondsRealtime(.38f);
            Assert.AreEqual("101",gaze.Hover);
            Assert.AreEqual("101",gaze.Metrics.Candidate);
            Assert.AreEqual(0,gaze.Metrics.Grabs,"Looking at the object may not create a grasp.");
            yield return new WaitForSecondsRealtime(3f);
            gaze.Stop();
            gaze.sensor.view=lab.experimentCamera;
            Object.Destroy(probe.gameObject);
            var samples=File.ReadAllLines(gaze.LastFile);
            Assert.True(samples.Any(s=>s.Contains("contact_Down") && s.Contains("REPLAY")));
            Assert.True(samples.Any(s=>s.Contains("constraint_acquired") && s.Contains("comparison=match;prior=101")));
            Assert.True(samples.Any(s=>s.Contains("intent_result") && s.Contains("prediction=match")));
            Assert.True(samples.Any(s=>s.Contains("first_fixation") && s.Contains("\"101\"")));
            Assert.False(samples.Any(s=>s.Contains("first_fixation") && s.Contains("\"202\"")));
            Assert.False(samples.Any(s=>s.Contains("OpenXREye")));
            Assert.True(lab.StartManualMode());
            yield return new WaitForSecondsRealtime(1.2f);
            Assert.True(lab.ManualContactReady);
            gaze.Begin();
            Assert.True(gaze.StartLiftTrial());
            Assert.False(gaze.StartLiftTrial());
            yield return new WaitForSecondsRealtime(.15f);
            gaze.Stop();
            Assert.True(File.ReadAllLines(gaze.LastFile).Any(s=>s.Contains("ManualDesk")));
            Assert.True(File.ReadAllLines(gaze.LastFile).Any(s=>s.Contains("trial_cancel")));
            Assert.AreEqual(0,gaze.Metrics.Grabs);
        }
    }
}
#endif
