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

        [Test]
        public void AlignmentNeedsFreshEyeSamplesAtAllSeventeenPoints()
        {
            var check=new VrEyeCheck();
            double time=1;
            void Sample(GazeSource source, bool valid, double stamp, Vector3 direction)
            {
                time+=.05;
                check.Observe(new GazeFrame(time,source,new Ray(Vector3.zero,direction),Pose.identity,
                    valid,true,"synthetic",stamp),Vector3.forward);
            }
            for(int i=0;i<15;i++) Sample(GazeSource.HeadDirection,true,time,Vector3.forward);
            for(int i=0;i<15;i++) Sample(GazeSource.OpenXREye,true,2,Vector3.forward);
            for(int i=0;i<15;i++) Sample(GazeSource.OpenXREye,true,time,Vector3.right);
            Assert.Zero(check.Index);
            for(int i=0;i<7;i++) Sample(GazeSource.OpenXREye,true,time,Vector3.forward);
            Sample(GazeSource.OpenXREye,false,time,Vector3.forward);
            for(int i=0;i<7;i++) Sample(GazeSource.OpenXREye,true,time,Vector3.forward);
            Assert.Zero(check.Index);
            for(int i=0;i<11;i++) Sample(GazeSource.OpenXREye,true,time,Vector3.forward);
            Assert.AreEqual(1,check.Index);
            for(int i=0;i<250;i++) Sample(GazeSource.OpenXREye,true,time,Vector3.forward);
            Assert.True(check.Failed,"A stationary eye ray cannot define an affine map");
            Assert.True(check.Active);
            Assert.False(check.Correcting);
        }

        [TestCase(true,false)]
        [TestCase(false,false)]
        [TestCase(true,true)]
        public void TwelvePointFitRequiresIndependentValidation(bool bias,bool corruptValidation)
        {
            var check=new VrEyeCheck();
            var origin=new Vector3(.2f,1.4f,.1f);
            double time=0;
            var locations=new System.Collections.Generic.HashSet<Vector2>();
            GazeFrame Eye(Vector3 local,Quaternion head)
            {
                time+=.02;
                return new GazeFrame(time,GazeSource.OpenXREye,new Ray(origin,head*local.normalized),
                    new Pose(origin,head),true,true,"synthetic",time);
            }
            Vector3 Misaligned(Vector3 goal) => bias ?
                new Vector3(1.05f*goal.x+.06f*goal.y+.09f,.95f*goal.y-.04f,1) : goal;
            for(int i=0;i<17;i++)
            {
                Assert.True(check.Active);
                Assert.True(locations.Add(check.Point));
                var p=check.Point/1200;
                var goal=new Vector3(p.x,p.y,1);
                var head=Quaternion.Euler(3,21,0);
                var target=origin+head*goal;
                var measured=Misaligned(goal);
                if(corruptValidation && i==16) measured.x-=.13f;
                for(int j=0;j<60 && i==check.Index;j++)
                {
                    var f=Eye(measured,head);
                    Assert.AreEqual(f.Ray,check.Apply(f,f.Ray),"No application before validation");
                    check.Observe(f,target);
                }
                Assert.AreEqual(i+1,check.Index);
            }
            Assert.AreEqual(corruptValidation,check.Failed);
            if(corruptValidation)
            {
                Assert.Greater(check.CandidateWorst,1.75f);
                Assert.AreEqual(check.RawMean,check.Mean,.0001f);
                Assert.AreNotEqual(check.CandidateMean,check.RawMean);
            }
            if(bias) Assert.Less(check.Vertical,0);
            Assert.AreEqual(bias && !corruptValidation,check.Correcting);
            Assert.AreEqual(corruptValidation,check.Active);
            var pose=Quaternion.Euler(-8,-28,12);
            var desired=new Vector3(-.19f,.08f,1);
            var sample=Eye(Misaligned(desired),pose);
            var pipeline=new GazeProcessing();
            pipeline.Process(sample,check);
            float before=Vector3.Angle(sample.Ray.direction,pose*desired);
            float after=Vector3.Angle(pipeline.Interaction.direction,pose*desired);
            if(bias) Assert.Greater(before,3);
            if(corruptValidation) Assert.AreEqual(before,after,.05);
            else Assert.Less(after,.05f);
            Assert.AreEqual(origin,pipeline.Interaction.origin);
            Assert.AreEqual(before,Vector3.Angle(sample.Ray.direction,pose*desired),.001);
            var other=new GazeFrame(4,GazeSource.HeadDirection,sample.Ray,sample.Head,true,true,"test");
            Assert.AreEqual(other.Ray,check.Apply(other,other.Ray));
            Debug.Log($"Synthetic gaze: raw={before:F3} applied={after:F3} "+check.Metadata);
        }

        [UnityTest]
        public IEnumerator CalibratedRaySelectsOnlyOneNumberWhileRawRayMisses()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            lab.Switch(EyeTask.Selection);
            var board=lab.Board;
            Physics.SyncTransforms();
            var origin=lab.sensor.view.transform.position;
            var head=lab.sensor.view.transform.rotation;
            var check=new VrEyeCheck();
            double t=1;
            GazeFrame Sample(Vector3 target)
            {
                var aim=Quaternion.Inverse(head)*(target-origin);
                aim.x+=.09f*aim.z;
                t+=.02;
                return new GazeFrame(t,GazeSource.OpenXREye,new Ray(origin,head*aim.normalized),
                    new Pose(origin,head),true,true,"synthetic",t);
            }
            for(int i=0;i<17;i++)
            {
                var target=board.Root.TransformPoint(check.Point);
                for(int j=0;j<60 && i==check.Index;j++) check.Observe(Sample(target),target);
                Assert.AreEqual(i+1,check.Index);
            }
            Assert.True(check.Correcting);
            int selected=0;
            var dwell=new GazeSelection();
            for(int i=0;i<100;i++)
            {
                var s=Sample(board.Targets[0].Transform.position);
                lab.processing.Process(s,check);
                Assert.AreNotEqual("1",board.Hit(s.Ray)?.Id);
                var hit=board.Hit(lab.processing.Interaction)?.Id;
                Assert.AreEqual("1",hit);
                if(dwell.Step(s,hit,ConfirmMode.Dwell,lab.dwellSeconds,false)) selected++;
            }
            Assert.AreEqual(1,selected);
        }

        // Inject head-local vertical bias into OpenXR-shaped frames, not into the UI.
        static void PointSample(VrEyeCheck c, float error=0, float pitch=0)
        {
            var p=c.Point/960;
            var pose=new Pose(new Vector3(.15f,1.55f,-.24f),Quaternion.Euler(pitch,28,0));
            var origin=pose.position+pose.rotation*new Vector3(0,.008f,.02f);
            Vector3 goal=new Vector3(p.x,p.y,1);
            var measured=Quaternion.AngleAxis(error,Vector3.right)*goal;
            measured/=measured.z;
            measured+=new Vector3(.14f,-.10f,0);
            for(int i=0;i<60;i++)
            {
                double t=1+c.Index*2+i*.02;
                var frame=new GazeFrame(t,GazeSource.OpenXREye,new Ray(origin,pose.rotation*measured.normalized),
                    pose,true,true,"synthetic",t);
                if(c.Observe(frame,origin+pose.rotation*goal)) return;
            }
            Assert.Fail("Did not acquire point "+c.Index);
        }

        static void WithBias(VrEyeCheck c,float typical,float worst)
        {
            for(int i=0;i<17;i++)
            {
                Assert.AreEqual(i,c.Index);
                PointSample(c,i==14?worst:i<12?0:typical,(i%3-1)*4);
            }
        }

        [Test]
        public void TrainingPolicyChecksRecordedAggregatesAndRejectsRegression()
        {
            // Recorded summaries only. The original per-frame gaze is unavailable.
            Assert.True(VrEyeCheck.TrainingImproves(9.31f,10.73f,1.52f,2.53f));
            Assert.True(VrEyeCheck.TrainingImproves(9.34f,10.38f,1.07f,2.08f));
            Assert.False(VrEyeCheck.TrainingImproves(9.34f,10.38f,1.07f,3.01f));
            Assert.False(VrEyeCheck.TrainingImproves(9.34f,10.38f,2.01f,2.8f));
            Assert.False(VrEyeCheck.TrainingImproves(1.6f,2.1f,1.2f,2.4f));
            Assert.False(VrEyeCheck.TrainingImproves(1.4f,2.8f,1.5f,2.4f));
        }

        [TestCase(1.27f,2.62f)]
        [TestCase(.82f,2.18f)]
        public void TrainingRetainsGazeAndNeedsFreshIndependentVerification(float typical,float worst)
        {
            var c=new VrEyeCheck();
            WithBias(c,typical,worst);
            Debug.Log($"Synthetic raw vertical={c.Vertical:F2} mapped={c.CorrectedVertical:F2} "+c.Metadata);
            Assert.Less(c.Vertical,-4);
            Assert.Less(Mathf.Abs(c.CorrectedVertical),2);
            Assert.True(c.TrainingOnly && c.Correcting && !c.Active && !c.Strict);
            Assert.AreEqual(14,c.RetryIndex);
            StringAssert.Contains("strict_pass=0",c.Metadata);
            var head=new Pose(Vector3.zero,Quaternion.Euler(11,-31,2));
            var ray=new Ray(head.position,head.rotation*new Vector3(.14f,-.10f,1).normalized);
            var frame=new GazeFrame(0,GazeSource.OpenXREye,ray,head,true,true,"synthetic",0);
            Assert.Less(Vector3.Angle(head.rotation*Vector3.forward,c.Apply(frame,ray).direction),.05f);
            var bad=c.Repeat();
            Assert.False(bad.Correcting);
            PointSample(bad,5);
            Assert.True(bad.Failed);
            Assert.False(bad.BetterThan(c));
            Assert.True(c.Correcting);
            var retry=c.Repeat();
            Assert.AreEqual(14,retry.Index);
            PointSample(retry);
            Assert.True(retry.Measured && retry.TrainingOnly && !retry.Strict);
            Assert.True(retry.BetterThan(c));
            Assert.AreEqual(-1,retry.RetryIndex);
            var verify=retry.Repeat();
            for(int i=12;i<17;i++)
            {
                Assert.AreEqual(i,verify.Index);
                Assert.False(verify.Correcting);
                PointSample(verify);
            }
            Assert.True(verify.Strict && verify.Correcting && !verify.TrainingOnly);
            Assert.True(verify.BetterThan(retry));
            StringAssert.Contains("strict_pass=1",verify.Metadata);
        }

        [Test]
        public void SingleBadFitSampleNeedsOnlyItsReplacement()
        {
            var c=new VrEyeCheck();
            for(int i=0;i<12;i++) PointSample(c,i==3?6:0);
            Assert.True(c.Failed && !c.Correcting);
            Assert.AreEqual(3,c.RetryIndex);
            var retry=c.Repeat();
            Assert.AreEqual(3,retry.Index);
            PointSample(retry);
            Assert.False(retry.Failed);
            Assert.AreEqual(12,retry.Index);
            for(int i=12;i<17;i++) PointSample(retry);
            Assert.True(retry.Strict && retry.Correcting);
        }

        [UnityTest]
        public IEnumerator TrainingMenuRetakeKeepsPriorWhenReplacementFails()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            var ui=lab.Board;
            var cam=lab.sensor.view;
            cam.fieldOfView=54;
            lab.CaptureAnchor(true);
            lab.sensor.source=GazeSource.OpenXREye;
            lab.StartAlignment();
            var c=lab.Alignment;
            WithBias(c,.82f,2.18f);
            lab.AcceptCalibration();
            lab.Switch(EyeTask.Selection);
            yield return null;
            Assert.AreEqual(EyeLabBoard.Phase.Choose,ui.Stage);
            Assert.True(ui.Calibration.Image.gameObject.activeInHierarchy);
            CapturePanel(cam,"training",4);
            ui.More.Press();
            yield return null;
            CapturePanel(cam,"vertical",4);
            ui.More.Press();
            yield return null;
            Assert.True(lab.HandleVrMenu(ui.Calibration,null,true,1));
            Assert.AreEqual(14,lab.Alignment.Index);
            PointSample(lab.Alignment,5);
            lab.Switch(lab.task);
            yield return null;
            Assert.AreEqual(EyeLabBoard.Phase.Retry,ui.Stage);
            Assert.AreSame(c,lab.ActiveMapping,"Replacement failure must restore the old mapping without a click");
            var probe=new Ray(cam.transform.position,cam.transform.rotation*new Vector3(.14f,-.10f,1).normalized);
            var sample=new GazeFrame(1,GazeSource.OpenXREye,probe,new Pose(cam.transform.position,cam.transform.rotation),
                true,true,"synthetic",1);
            lab.processing.Process(sample,lab.ActiveMapping);
            var center=ui.Intersection(lab.processing.Interaction);
            Assert.Less(Vector3.Distance(center.Value,ui.Root.position),.002f);
            lab.DrawComparison(sample,center,ui.Intersection(probe),null,null);
            Assert.Less(ui.Root.Find("Gaze point").GetComponent<RectTransform>().anchoredPosition.magnitude,1);
            CapturePanel(cam,"keep-previous",4);
            Physics.SyncTransforms();
            foreach(var item in new[]{ui.Calibration,ui.More,ui.Source})
                Assert.AreSame(item,ui.Hit(new Ray(cam.transform.position,item.Transform.position-cam.transform.position)));
            Assert.True(lab.HandleVrMenu(ui.Source,null,true,2));
            Assert.AreSame(c,lab.Alignment);
            Assert.AreEqual(GazeSource.OpenXREye,lab.sensor.source);
            Assert.True(c.Correcting && !c.Strict);
            Assert.True(lab.HandleVrMenu(ui.Calibration,null,true,3));
            PointSample(lab.Alignment);
            lab.AcceptCalibration();
            lab.Switch(lab.task);
            yield return null;
            Assert.True(lab.Alignment.TrainingOnly);
            CapturePanel(cam,"verify",4);
            Assert.True(lab.HandleVrMenu(ui.Calibration,null,true,4));
            Assert.True(lab.Alignment.Rechecking && lab.Alignment.Index==12);
        }

        [UnityTest]
        public IEnumerator ManualTrimAndRetakeRequireTrigger()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            var ui=lab.Board;
            var cam=lab.sensor.view;
            cam.fieldOfView=54;
            lab.CaptureAnchor(true);
            lab.sensor.source=GazeSource.OpenXREye;
            lab.StartAlignment();
            var c=lab.Alignment;
            WithBias(c,.82f,2.18f);
            lab.AcceptCalibration();
            lab.Switch(EyeTask.Selection);
            yield return null;
            double now=5;
            void BlockHold(EyeLabBoard.Item item)
            {
                for(int i=0;i<36;i++,now+=.1)
                    Assert.False(lab.HandleVrMenu(item,item,false,now));
                Assert.False(lab.HandleVrMenu(item,null,true,now,true),"Pinch cannot start a retake");
                now+=1;
            }
            void Click(EyeLabBoard.Item item)
            {
                Physics.SyncTransforms();
                var origin=cam.transform.position;
                Assert.AreSame(item,ui.Hit(new Ray(origin,item.Transform.position-origin)));
                Assert.True(lab.HandleVrMenu(item,null,true,now));
                now+=1;
            }
            BlockHold(ui.Calibration);
            Assert.AreSame(c,lab.Alignment);
            Click(ui.More);
            yield return null;
            Click(ui.Diagnostics);
            yield return null;
            Assert.AreEqual(EyeLabBoard.Phase.Diagnostics,ui.Stage);
            BlockHold(ui.Nudges[0]);
            Assert.AreEqual(Vector2.zero,c.Trim);
            Click(ui.Nudges[1]);
            Click(ui.Nudges[2]);
            Assert.AreEqual(new Vector2(.25f,.25f),c.Trim);
            var head=new Pose(cam.transform.position,cam.transform.rotation);
            var ray=new Ray(head.position,head.rotation*new Vector3(.14f,-.10f,1).normalized);
            var sample=new GazeFrame(6,GazeSource.OpenXREye,ray,head,true,true,"synthetic",6);
            lab.processing.Process(sample,lab.ActiveMapping);
            var mapped=lab.processing.Interaction;
            Assert.Less(Vector2.Distance(c.Trim,VrEyeCheck.Angles(Quaternion.Inverse(head.rotation)*mapped.direction)),.005f);
            lab.DisplayDiagnostics(sample,mapped);
            lab.DrawComparison(sample,ui.Intersection(mapped),ui.Intersection(ray),ui.Reference,null);
            Assert.False(ui.Root.Find("Head pointer").GetComponent<UnityEngine.UI.Image>().enabled);
            var raw=ui.Root.Find("Raw eye").GetComponent<UnityEngine.UI.Image>();
            var adjusted=ui.Root.Find("Gaze point").GetComponent<UnityEngine.UI.Image>();
            Assert.True(raw.enabled && adjusted.enabled);
            Assert.Greater(Vector2.Distance(raw.rectTransform.anchoredPosition,adjusted.rectTransform.anchoredPosition),50);
            CapturePanel(cam,"diagnostics",4);
            lab.DrawComparison(default,null,null,null,null);
            Assert.False(raw.enabled || adjusted.enabled);
            var target=ui.Reference;
            Click(ui.NextMark);
            Assert.AreNotEqual(target,ui.Reference);
            Click(ui.Nudges[4]);
            Assert.AreEqual(Vector2.zero,c.Trim);
            Click(ui.Nudges[0]);
            Click(ui.Nudges[3]);
            Click(ui.More);
            Click(ui.More);
            Click(ui.Calibration);
            PointSample(lab.Alignment,5);
            lab.Switch(lab.task);
            yield return null;
            BlockHold(ui.Calibration);
            BlockHold(ui.More);
            Assert.AreSame(c,lab.ActiveMapping);
            Assert.AreEqual(new Vector2(-.25f,-.25f),lab.ActiveMapping.Trim);
            Click(ui.Source);
            Assert.AreSame(c,lab.Alignment);
        }

        [Test]
        public void TrimDoesNotAlterRawOrCertifyUnvalidatedOffsets()
        {
            var c=new VrEyeCheck();
            WithBias(c,0,0);
            Assert.True(c.Strict);
            var head=new Pose(Vector3.zero,Quaternion.Euler(12,36,-8));
            var ray=new Ray(head.position,head.rotation*new Vector3(.14f,-.10f,1).normalized);
            var sample=new GazeFrame(4,GazeSource.OpenXREye,ray,head,true,true,"synthetic",4);
            for(int i=0;i<40;i++) c.Nudge(Vector2.up);
            Assert.AreEqual(6,c.Trim.y);
            Assert.Less(Vector2.Distance(new Vector2(0,6),
                VrEyeCheck.Angles(Quaternion.Inverse(head.rotation)*c.Apply(sample,ray).direction)),.01f);
            Assert.AreEqual(ray.direction,sample.Ray.direction);
            StringAssert.Contains("app_calibration=manual_training",c.Metadata);
            StringAssert.Contains("strict_pass=0",c.Metadata);
            var headOnly=new GazeFrame(4,GazeSource.HeadDirection,ray,head,true,true,"synthetic",4);
            Assert.AreEqual(ray.direction,c.Apply(headOnly,ray).direction);
            c.Nudge(Vector2.zero);
            StringAssert.Contains("strict_pass=1",c.Metadata);
        }

        static void CapturePanel(Camera camera,string name,int samples=1)
        {
            string folder=System.Environment.GetEnvironmentVariable("NL_EYE_SCREEN");
            if(!string.IsNullOrEmpty(folder))
            {

                var rt=RenderTexture.GetTemporary(1280,800,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default,samples);
                var resolved=RenderTexture.GetTemporary(1280,800,0,RenderTextureFormat.ARGB32);
                var old=RenderTexture.active;
                var before=camera.targetTexture;
                var tex=new Texture2D(1280,800,TextureFormat.RGB24,false);
                try
                {
                    camera.targetTexture=rt;
                    camera.Render();
                    Assert.AreEqual(samples,rt.antiAliasing);
                    Graphics.Blit(rt,resolved);
                    RenderTexture.active=resolved;
                    tex.ReadPixels(new Rect(0,0,1280,800),0,0);
                    tex.Apply();
                    File.WriteAllBytes(Path.Combine(folder,name+".png"),tex.EncodeToPNG());
                }
                finally
                {
                    camera.targetTexture=before;
                    RenderTexture.active=old;
                    RenderTexture.ReleaseTemporary(rt);
                    RenderTexture.ReleaseTemporary(resolved);
                    Object.Destroy(tex);
                }
            }
        }

        [UnityTest]
        public IEnumerator StereoPanelFilteringPreservesTargetGeometry()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            var board=lab.Board;
            var camera=lab.sensor.view;
            lab.CaptureAnchor(true);
            lab.Switch(EyeTask.Selection);
            lab.sensor.source=GazeSource.HeadDirection;
            lab.Toggle();
            Assert.True(lab.Running);
            yield return null;
            var sprite=board.Targets[0].Image.sprite.texture;
            Assert.Greater(sprite.mipmapCount,1);
            Assert.AreEqual(FilterMode.Trilinear,sprite.filterMode);
            var canvas=board.Root.GetComponent<Canvas>();
            var centers=board.Targets.Select(t=>t.Transform.position).ToArray();
            camera.fieldOfView=72;
            camera.transform.Rotate(2,4,6);
            CapturePanel(camera,"panel-1x");
            canvas.scaleFactor=2;
            Canvas.ForceUpdateCanvases();
            CapturePanel(camera,"panel-4x",4);
            Physics.SyncTransforms();
            for(int i=0;i<centers.Length;i++)
            {
                Assert.AreEqual(centers[i],board.Targets[i].Transform.position);
                var origin=camera.transform.position;
                Assert.AreSame(board.Targets[i],board.Hit(new Ray(origin,centers[i]-origin)));
            }
        }

        [UnityTest]
        public IEnumerator RestartFromLeftButtonPreservesPanelPose()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            var ui=lab.Board;
            var camera=lab.sensor.view;
            var head=camera.transform;
            lab.sensor.source=GazeSource.OpenXREye;
            lab.StartAlignment();
            yield return null;
            var center=ui.Root.position;
            var axis=ui.Root.rotation;
            var facing=head.rotation;
            for(int attempt=0;attempt<2;attempt++)
            {
                head.LookAt(ui.Calibration.Transform);
                Physics.SyncTransforms();
                var button=ui.Hit(new Ray(head.position,head.forward));
                Assert.AreSame(ui.Calibration,button);
                double start=attempt*3;
                for(int i=0;i<12;i++)
                    Assert.False(lab.HandleVrMenu(button,null,false,start+i*.1));
                Assert.True(lab.HandleVrMenu(button,null,false,start+1.21));
                head.rotation=facing;
                lab.HandleVrMenu(null,null,false,start+1.3);
                float yaw=Quaternion.Angle(axis,ui.Root.rotation);
                float shift=Vector3.Distance(center,ui.Root.position);
                Debug.Log($"Restart {attempt+1}: yaw={yaw:F4} deg, translation={shift*1000:F3} mm");
                Assert.Less(yaw,.01f);
                Assert.Less(shift,.0001f);
            }
        }

        [UnityTest]
        public IEnumerator VrPanelZoomKeepsAllTargetsAndMenusInView()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            var ui=lab.Board;
            var camera=lab.sensor.view;
            var head=camera.transform;
            head.SetPositionAndRotation(new Vector3(.15f,1.55f,-.2f),Quaternion.Euler(0,17,0));
            var forward=head.rotation;
            var origin=head.position;
            lab.sensor.source=GazeSource.OpenXREye;
            lab.CaptureAnchor(true);
            lab.StartAlignment();
            yield return null;
            var center=ui.Root.position;
            var scale=ui.Root.localScale.x;
            Assert.AreEqual(.0015f*1.25f,scale,1e-6);
            Assert.AreEqual(1.8f,Vector3.Distance(origin,center),.0001f);
            var projection=Matrix4x4.Perspective(90f,1,.05f,10f);
            Assert.AreEqual(1.25f,NeuralifeEyeTrackingLab.LimitZoom(projection,.033f,1.8f),.001f);
            projection.m02=.19f;
            float limited=NeuralifeEyeTrackingLab.LimitZoom(projection,.033f,1.8f);
            Assert.That(limited,Is.InRange(1f,1.24f));
            Assert.LessOrEqual(limited*.65f+.033f/1.8f,.81f*.96f+.0001f);
            var corners=new Vector3[4];
            ((RectTransform)ui.Root).GetWorldCorners(corners);
            foreach(float side in new[]{-1f,1f})
            foreach(var corner in corners)
            {
                var v=Quaternion.Inverse(forward)*(corner-origin)-Vector3.right*(side*.033f);
                Assert.Less(Mathf.Abs(v.x/v.z),.96f);
                Assert.Less(Mathf.Abs(v.y/v.z),.96f);
            }
            var originalFov=camera.fieldOfView;
            camera.fieldOfView=70;
            CapturePanel(camera,"eyePanelCalibration");
            head.LookAt(ui.Calibration.Transform);
            var ray=new Ray(head.position,head.forward);
            Physics.SyncTransforms();
            Assert.AreSame(ui.Calibration,ui.Hit(ray));
            for(int i=0;i<=12;i++) lab.HandleVrMenu(ui.Calibration,null,false,i*.101);
            Assert.AreEqual(center,ui.Root.position);
            Assert.Less(Quaternion.Angle(forward,ui.Root.rotation),.01f);
            lab.HandleVrMenu(null,null,false,1.5);
            lab.HandleVrMenu(ui.Source,null,true,2);
            lab.Switch(EyeTask.Selection);
            Assert.AreEqual(center,ui.Root.position);
            head.rotation=forward;
            yield return null;
            Physics.SyncTransforms();
            // All prior controls must still be reachable, now on their respective pages.
            void CheckHit(EyeLabBoard.Item button)
            {
                Assert.True(button.Image.gameObject.activeInHierarchy);
                Assert.AreSame(button,ui.Hit(new Ray(origin,button.Transform.position-origin)));
            }
            foreach(var button in ui.Tabs.Concat(new[]{ui.Start,ui.More})) CheckHit(button);
            CapturePanel(camera,"eyePanelSelection");
            lab.Toggle();
            Physics.SyncTransforms();
            foreach(var button in ui.Targets) CheckHit(button);
            lab.Toggle();
            ui.More.Press();
            ui.More.Press();
            Physics.SyncTransforms();
            foreach(var button in new[]{ui.Calibration,ui.Method,ui.Value}) CheckHit(button);
            head.LookAt(ui.Method.Transform);
            ui.Method.Press();
            Assert.AreEqual(center,ui.Root.position);
            lab.Switch(EyeTask.NinePoints);
            ui.Value.Press();
            Assert.Less(Vector3.Distance(origin+forward*Vector3.forward*2.4f,ui.Root.position),.0001f);
            Assert.Less(Quaternion.Angle(forward,ui.Root.rotation),.01f);
            camera.fieldOfView=originalFov;
            Debug.Log($"VR mock panel: zoom={scale/.0015f:F2}, both eyes in view, edge hit tests passed");
        }

        [UnityTest]
        public IEnumerator FocusedStagesExposeOnlyLiveControls()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            var ui=lab.Board;
            var cam=lab.sensor.view;
            cam.fieldOfView=54;
            ui.Root.GetComponent<Canvas>().scaleFactor=2;
            lab.CaptureAnchor(true);
            lab.Switch(EyeTask.Selection);
            // Valid simulated head input can exercise layout but must never advance calibration.
            lab.sensor.source=GazeSource.HeadDirection;
            lab.StartAlignment();
            yield return null;
            yield return null;
            void Shot(EyeLabBoard.Phase phase,string name,int targets)
            {
                Assert.AreEqual(phase,ui.Stage);
                Assert.AreEqual(targets,ui.Targets.Count(t=>t.Image.gameObject.activeInHierarchy));
                Assert.False(ui.Root.Find("Base").gameObject.activeInHierarchy);
                Assert.False(ui.Values.gameObject.activeInHierarchy);
                Physics.SyncTransforms();
                foreach(var c in ui.Root.GetComponentsInChildren<BoxCollider>())
                {
                    var origin=cam.transform.position;
                    Assert.AreSame(c,ui.Hit(new Ray(origin,c.transform.position-origin))?.Collider);
                }
                Canvas.ForceUpdateCanvases();
                CapturePanel(cam,name,4);
            }
            Shot(EyeLabBoard.Phase.Sampling,"01-calibration",1);
            Assert.Zero(lab.Alignment.Index);
            Assert.AreEqual(1,ui.Root.GetComponentsInChildren<BoxCollider>().Length);
            Assert.False(lab.HandleVrMenu(ui.Source,null,true,1));
            var fit=lab.Alignment;
            for(int i=0;i<300 && !fit.Failed;i++)
            {
                double t=i*.05;
                fit.Observe(new GazeFrame(t,GazeSource.OpenXREye,new Ray(Vector3.zero,Vector3.forward),
                    Pose.identity,true,true,"synthetic",t),Vector3.forward);
            }
            lab.sensor.source=GazeSource.OpenXREye;
            lab.Switch(EyeTask.Selection);
            yield return null;
            Shot(EyeLabBoard.Phase.Retry,"02-retry",2);
            Assert.True(lab.HandleVrMenu(ui.Source,null,true,2));
            Assert.False(lab.HandleVrMenu(ui.Start,null,true,2.03));
            for(int i=1;i<=15;i++) Assert.False(lab.HandleVrMenu(ui.Start,null,false,2.03+i*.05));
            lab.HandleVrMenu(null,null,false,2.9);
            Assert.AreEqual(GazeSource.OpenXREye,lab.sensor.source);
            yield return null;
            Shot(EyeLabBoard.Phase.Choose,"03-choose",0);
            Assert.True(lab.HandleVrMenu(ui.More,null,true,3));
            yield return null;
            Shot(EyeLabBoard.Phase.Settings,"04-settings",0);
            Assert.True(lab.HandleVrMenu(ui.More,null,true,4));
            lab.sensor.source=GazeSource.HeadDirection;
            Assert.True(lab.HandleVrMenu(ui.Start,null,true,5));
            yield return null;
            Shot(EyeLabBoard.Phase.Playing,"05-running",9);
            Assert.False(ui.Root.Find("Gaze point").GetComponent<UnityEngine.UI.Image>().enabled);
            Assert.AreEqual(10,ui.Root.GetComponentsInChildren<BoxCollider>().Length);
            Assert.False(lab.HandleVrMenu(ui.Calibration,null,true,6));
            Assert.True(lab.Running);
            lab.Toggle();
            yield return null;
            Shot(EyeLabBoard.Phase.Result,"06-result",0);
            Assert.AreEqual(2,ui.Root.GetComponentsInChildren<BoxCollider>().Length);
            ui.More.Press();
            ui.Tabs[0].Press();
            lab.Toggle();
            yield return null;
            Shot(EyeLabBoard.Phase.Playing,"07-nine",9);
            StringAssert.DoesNotContain("原始视线",ui.Hint.text);
            lab.Toggle();
        }

        [UnityTest]
        public IEnumerator FailedFitOffersUnverifiedEyesWithoutHeadSubstitution()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            var ui=lab.Board;
            lab.sensor.source=GazeSource.OpenXREye;
            lab.Switch(EyeTask.Selection);
            lab.StartAlignment();
            var fit=lab.Alignment;
            fit.TryRaw();
            Assert.False(fit.RawTrial);
            for(int i=0;i<300 && !fit.Failed;i++)
            {
                double t=i*.05;
                var frame=new GazeFrame(t,GazeSource.OpenXREye,new Ray(Vector3.zero,Vector3.forward),
                    Pose.identity,true,true,"synthetic",t);
                fit.Observe(frame,Vector3.forward);
            }
            Assert.AreEqual("coverage",fit.Failure);
            lab.Switch(lab.task);
            yield return null;
            Assert.AreEqual(2,ui.Targets.Count(t=>t.Image.gameObject.activeSelf));
            Assert.False(lab.HandleVrMenu(null,ui.Targets[0],false,0));
            CapturePanel(lab.sensor.view,"eyeRetry");
            lab.Toggle();
            Assert.False(lab.Running);
            for(int i=0;i<=11;i++) Assert.False(lab.HandleVrMenu(ui.Source,null,false,i*.1));
            Assert.True(lab.HandleVrMenu(ui.Source,null,false,1.21));
            for(int i=13;i<=30;i++) Assert.False(lab.HandleVrMenu(ui.Source,null,false,i*.1));
            Assert.AreEqual(GazeSource.OpenXREye,lab.sensor.source);
            Assert.True(fit.Failed && fit.RawTrial && !fit.Active && !fit.Correcting);
            StringAssert.Contains("app_calibration=unverified_raw",fit.Metadata);
            Assert.True(ui.Start.Image.gameObject.activeSelf);
            yield return null;
            foreach(var item in ui.Targets)
                Assert.AreEqual(ui.Targets[2].Label.color,item.Label.color);
            CapturePanel(lab.sensor.view,"eyeRaw");
            lab.Toggle();
            Assert.False(lab.Running,"No eye device in Editor. No fallback or trial allowed.");
            Assert.IsNull(lab.LastFile);
            lab.StartAlignment();
            Assert.AreNotSame(fit,lab.Alignment);
            Assert.False(lab.Alignment.RawTrial);
        }

        [UnityTest]
        public IEnumerator VrMenuWithoutControllerAndStartupGate()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            var ui=lab.Board;
            lab.sensor.source=GazeSource.HeadDirection;
            lab.Switch(EyeTask.Selection);
            lab.sensor.source=GazeSource.OpenXREye;
            lab.StartAlignment();
            lab.Toggle();
            Assert.False(lab.Running);
            Assert.False(ui.Start.Image.gameObject.activeSelf);
            yield return null;
            Physics.SyncTransforms();
            var from=lab.sensor.view.transform.position;
            var calibration=ui.Hit(new Ray(from,ui.Calibration.Transform.position-from));
            Assert.AreSame(ui.Calibration,calibration);
            Assert.IsNull(lab.LastFile);
            CapturePanel(lab.sensor.view,"eye12Preview");
            for(int i=0;i<=11;i++) Assert.False(lab.HandleVrMenu(calibration,null,false,i*.1));
            Assert.True(lab.HandleVrMenu(calibration,null,false,1.21));
            for(int i=13;i<35;i++) Assert.False(lab.HandleVrMenu(calibration,null,false,i*.1));
            Assert.IsNull(lab.LastFile);
            Assert.False(lab.HandleVrMenu(null,null,false,3.5));
            for(int i=0;i<=11;i++) Assert.False(lab.HandleVrMenu(ui.Source,null,false,4+i*.1));
            Assert.True(lab.HandleVrMenu(ui.Source,null,false,5.21));
            Assert.True(ui.Start.Image.gameObject.activeSelf);
            lab.sensor.source=GazeSource.HeadDirection;
            lab.Switch(EyeTask.NinePoints);
            for(int i=0;i<=11;i++) Assert.False(lab.HandleVrMenu(null,ui.Tabs[3],false,6+i*.1));
            Assert.True(lab.HandleVrMenu(null,ui.Tabs[3],false,7.21));
            Assert.AreEqual(EyeTask.Selection,lab.task);
            for(int i=0;i<=11;i++) Assert.False(lab.HandleVrMenu(ui.Start,null,false,8+i*.1));
            Assert.True(lab.HandleVrMenu(ui.Start,null,false,9.21));
            for(int i=93;i<115;i++) Assert.False(lab.HandleVrMenu(ui.Start,null,false,i*.1));
            Assert.True(lab.Running);
            Assert.Zero(lab.SelectionCount);
            lab.Toggle();
        }

        [UnityTest]
        public IEnumerator NinePointsReportsMissingRegionsAndSeparateRetry()
        {
            yield return Load(Lab);
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            lab.sensor.source=GazeSource.HeadDirection;
            lab.Switch(EyeTask.NinePoints);
            yield return null;
            lab.secondsPerPoint=.55f;
            lab.Toggle();
            var camera=lab.sensor.view.transform;
            var initial=camera.rotation;
            double deadline=GazeSensor.Now+10;
            while(lab.Running && GazeSensor.Now<deadline)
            {
                // A camera ray facing away from the panel yields no scorable points in regions 3 and 7.
                bool miss=lab.ExpectedTarget=="3" || lab.ExpectedTarget=="7";
                camera.rotation=miss?initial*Quaternion.Euler(0,180,0):initial;
                yield return null;
            }
            camera.rotation=initial;
            Assert.False(lab.Running);
            StringAssert.StartsWith("complete;",lab.LastResult);
            StringAssert.Contains("coverage=7/9",lab.LastResult);
            StringAssert.Contains("missing_ids=3|7",lab.LastResult);
            string original=lab.LastFile;
            var rows=File.ReadAllLines(original);
            StringAssert.Contains("planned_ids=1|2|3|4|5|6|7|8|9",rows[1]);
            Assert.AreEqual(9,rows.Count(r=>r.Contains("profile_frames=")));
            Assert.True(rows.Any(r=>r.Contains("\"profile_rejected\"")));
            Assert.False(rows.Any(r=>r.Contains("\"profile_ready\"")));
            StringAssert.Contains("device_model=",rows[1]);
            StringAssert.Contains("calibration=unknown",rows[1]);
            StringAssert.Contains("input_clock=unavailable",rows[1]);
            Assert.True(lab.GetComponentsInChildren<UnityEngine.UI.Text>().Any(t=>
                t.text=="补测缺失点" || t.text=="Retry missing"));
            lab.RetryMissing();
            Assert.True(lab.Running);
            Assert.AreEqual("3",lab.ExpectedTarget);
            deadline=GazeSensor.Now+4;
            while(lab.Running && GazeSensor.Now<deadline) yield return null;
            Assert.False(lab.Running);
            StringAssert.Contains("coverage=2/2",lab.LastResult);
            var retry=File.ReadAllLines(lab.LastFile);
            StringAssert.Contains("planned_ids=3|7;retry_of="+Path.GetFileName(original),retry[1]);
            CollectionAssert.AreEqual(new[]{"3","7"},retry.Where(r=>r.Contains("\"region\""))
                .Select(r=>r.Split(',')[25].Trim('"')).ToArray());
            lab.Toggle();
            yield return null;
            lab.Toggle();
            StringAssert.StartsWith("stopped;",lab.LastResult);
            Assert.AreEqual("1",lab.ExpectedTarget);
            lab.sensor.source=GazeSource.SimulatedMouse;
            yield return null;
            lab.sensor.source=GazeSource.HeadDirection;
            yield return null;
            lab.RetryMissing();
            Assert.False(lab.Running,"A source change must discard the pending retry.");
            CollectionAssert.AreEqual(rows,File.ReadAllLines(original));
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
            yield return new WaitForSeconds(.18f);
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
            for(int i=0;i<2;i++)
            {
                Assert.True(lab.TryNudgeManualWrist(hand,Vector3.down*.02f));
                yield return new WaitForSeconds(.65f);
            }
            Assert.True(lab.TrySetManualGripPose(hand,id,null));
            yield return new WaitForSeconds(1.2f);
            Assert.True(lab.TryGetManualGraspFeedback(id,out var placed));
            Assert.AreEqual(ManualGraspState.Placed,placed.State);
            gaze.Stop();
            Object.Destroy(camera.gameObject);
            var data=File.ReadAllLines(gaze.LastFile);
            Assert.True(data.Any(s=>s.Contains("outcome=lifted")));
            var events=data.Where(s=>s.Contains("\"attempt_")).ToArray();
            Assert.True(events.Any(s=>s.Contains("\"attempt_look\"") && s.Contains("sustained_raw_hit")));
            var end=events.Single(s=>s.Contains("\"attempt_end\""));
            StringAssert.Contains("outcome=placed",end);
            StringAssert.Contains("contact_id=404",end);
            StringAssert.Contains("\"MANUAL\",\"404\"",end);
            CollectionAssert.AreEqual(new[]{"attempt_begin","attempt_bound","attempt_lifted","attempt_released","attempt_end"},
                events.Where(s=>!s.Contains("\"attempt_look\"")).Select(s=>s.Split(',')[2].Trim('"')).ToArray());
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
            Assert.True(samples.Any(s=>s.Contains("constraint_acquired") && s.Contains("comparison=unscored;reason=clock_uncalibrated")));
            Assert.True(samples.Any(s=>s.Contains("intent_result") && s.Contains("prediction=match")));
            // Check the published contact stream rather than just the predictor's internal state.
            string Episode(string line) => System.Text.RegularExpressions.Regex.Match(line,@"episode_id=([0-9]+)").Groups[1].Value;
            var result=samples.First(s=>s.Contains("intent_result") && s.Contains("prediction=match"));
            string episode=Episode(result);
            Assert.IsNotEmpty(episode);
            var observed=samples.Where(s=>Episode(s)==episode).ToArray();
            Assert.AreEqual(1,observed.Count(s=>s.Contains("intent_before_contact")));
            Assert.AreEqual(1,observed.Count(s=>s.Contains("intent_result")));
            Assert.True(observed[0].Contains("intent_before_contact"));
            Assert.True(observed[1].Contains("contact_Down") && observed[1].Contains("remaining=1"));
            Assert.Greater(System.Array.IndexOf(observed,result),1);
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
            Assert.True(File.ReadAllLines(gaze.LastFile).Any(s=>s.Contains("attempt_end") && s.Contains("outcome=cancelled")));
            gaze.Begin();
            Assert.True(gaze.StartLiftTrial());
            var eeg=lab.GetComponent<EegHandPlayback>();
            eeg.enabled=true;
            Assert.True(eeg.LoadFile("Replays/eeg/eeg_S002_predictions.jsonl","R12"),eeg.Status);
            Assert.True(eeg.Play(),eeg.Status);
            yield return new WaitForSecondsRealtime(.3f);
            Assert.True(lab.EegOwnsRightFingers,eeg.Status);
            Assert.IsNull(gaze.RequestedObject);
            Assert.False(gaze.StartLiftTrial());
            eeg.StopPlayback();
            gaze.Stop();
            Assert.True(File.ReadAllLines(gaze.LastFile).Any(s=>s.Contains("Replay/EEG_Right")));
            Assert.True(File.ReadAllLines(gaze.LastFile).Any(s=>s.Contains("ManualDesk")));
            Assert.True(File.ReadAllLines(gaze.LastFile).Any(s=>s.Contains("trial_cancel")));
            Assert.True(File.ReadAllLines(gaze.LastFile).Any(s=>s.Contains("attempt_end") && s.Contains("outcome=cancelled")));
            Assert.AreEqual(0,gaze.Metrics.Grabs);
        }
    }
}
#endif
