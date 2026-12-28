#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.R4Interaction.Tests
{
    public class DeskTests
    {
        const string Path="Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        PhysicalGraspLabDriver host;
        InteractionLab lab;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(Path,new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            host=Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.IsNull(host.contactDriver.ManualCandidateSelector);
            var old=host.GetComponent<BilateralTaskMenu>();
            if(old) old.enabled=false;
            lab=host.gameObject.AddComponent<InteractionLab>();
            lab.Build="playmode-fixture";
        }

        [UnityTearDown]
        public IEnumerator End()
        {
            if(lab) lab.StopTrial();
            yield return null;
        }

        [UnityTest,Timeout(120000)]
        public IEnumerator HostRemainsSingleAndReleasesEveryLayout()
        {
            foreach(int seed in new[]{17,81})
            for(int i=0;i<5;i++)
            {
                Assert.IsTrue(lab.SelectLayout(i,seed));
                lab.Begin();
                yield return new WaitForSeconds(1.1f);
                Assert.True(host.ManualContactReady);
                Assert.AreEqual(new[]{2,6,12,3,3}[i],host.ManualTargets.Count);
                Assert.AreEqual(0,host.executor.ActiveBindingCount);
                int step=lab.Step;
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(step+1,lab.Step);
                var boxes=Object.FindObjectsOfType<DeskProp>().Where(p=>p.LastBoxInside.HasValue).ToArray();
                Assert.AreEqual(i==1?3:i==2?7:0,boxes.Length);
                Assert.True(boxes.All(p=>p.Spec.Shape==Form.Block || p.Spec.Shape==Form.Eraser));
                lab.StopTrial();
                yield return null;
                Assert.IsNull(host.contactDriver.ManualCandidateSelector);
                Assert.AreEqual(0,Object.FindObjectsOfType<JawContacts>().Length);
                Assert.AreEqual(0,Object.FindObjectsOfType<DeskProp>().Length);
            }
        }

        [UnityTest]
        public IEnumerator FallingFruitRequiresActualPlateSupport()
        {
            // Independent collision fixture, no simulated hand or forced grab.
            var root=new GameObject("plate support fixture");
            try
            {
                var center=new Vector3(2,2,2);
                var plate=DeskProp.Part(root.transform,PrimitiveType.Cylinder,new Vector3(.15f,.005f,.15f),
                    center+Vector3.up*.0025f,Color.white);
                var fruit=DeskProp.Make(new Item(310,Form.Fruit,0,0),root.transform,center+Vector3.up*.055f,plate);
                var outside=DeskProp.Make(new Item(311,Form.Fruit,.115f,0),root.transform,center+Vector3.up*.055f,plate);
                Assert.False(fruit.OnBase);
                int stable=0;
                for(int i=0;i<120 && stable<fruit.Spec.SettleSteps;i++)
                {
                    yield return new WaitForFixedUpdate();
                    var offset=fruit.Body.position-center;
                    var zone=fruit.Footprint(new Vector2(offset.x,offset.z));
                    bool supported=fruit.Supported(fruit.Bottom,center.y+.005f);
                    fruit.State.Step(new Observation{Fresh=true,Inside=zone==PlateZone.Inside,
                        Supported=supported,Still=fruit.Still},fruit.Spec.SettleSteps,_=>{});
                    stable=supported && zone==PlateZone.Inside && fruit.Still?stable+1:0;
                    Assert.False(outside.OnBase);
                }
                Assert.AreEqual(fruit.Spec.SettleSteps,stable);
                Assert.False(fruit.State.Scored);
            }
            finally { Object.Destroy(root); }
        }

        [UnityTest]
        public IEnumerator RealTipContactsRequireBothPads()
        {
            var root=new GameObject("contact fixture");
            try
            {
                var spec=new ToolSpec(false);
                var location=new Vector3(2,2,2);
                var tool=DeskProp.Make(new Item(301,Form.Handle,0,0),root.transform,location,null);
                tool.Body.isKinematic=true;
                var jaws=tool.gameObject.AddComponent<JawContacts>();
                jaws.Build(spec);
                var fruit=DeskProp.Make(new Item(310,Form.Fruit,-spec.Reach,0),root.transform,location,null);
                fruit.Body.useGravity=false;
                fruit.Body.sleepThreshold=0;
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Assert.Zero(jaws.Tips[0].Id);
                Assert.Zero(jaws.Tips[1].Id);
                // Within the physics contact offset, but without actual overlap.
                jaws.SetGap(spec.Span+.0005f);
                Physics.SyncTransforms();
                for(int n=0;n<3;n++) yield return new WaitForFixedUpdate();
                Assert.False(jaws.Tips.Any(t=>t.WorkingFace));
                jaws.SetGap(spec.Min);
                Physics.SyncTransforms();
                for(int n=0;n<4;n++) yield return new WaitForFixedUpdate();
                foreach(var tip in jaws.Tips)
                {
                    Assert.AreEqual(fruit.Spec.Id,tip.Id);
                    Assert.Greater(tip.Dot,.75f);
                    Assert.LessOrEqual(tip.Depth,.002f);
                }
            }
            finally { Object.Destroy(root); }
        }

        [UnityTest]
        public IEnumerator TwoSnapshotsDoNotAdvanceOrFinishTheLiveTrial()
        {
            Assert.True(lab.SelectLayout(4,81));
            lab.Begin();
            yield return new WaitForSeconds(1.1f);
            Assert.True(host.ManualContactReady);
            int step=lab.Step;
            string id=lab.ActiveTrialId;
            lab.ExportSnapshot();
            lab.ExportSnapshot();
            Assert.AreEqual(step,lab.Step);
            Assert.AreEqual(id,lab.ActiveTrialId);
            Assert.Zero(lab.PendingExports);
            string root=System.IO.Path.Combine(Application.persistentDataPath,"NL-OTH");
            var copies=System.IO.Directory.GetDirectories(System.IO.Path.Combine(root,"snapshots"),id+"-*");
            Assert.AreEqual(2,copies.Length);
            string[] Read(string dir) => System.IO.File.ReadAllLines(System.IO.Path.Combine(dir,"events.jsonl"));
            string[] first=Read(copies[0]);
            CollectionAssert.AreEqual(first,Read(copies[1]));
            Assert.True(first.Last().Contains("\"status\":\"snapshot\""));
            Assert.AreEqual(step,JsonUtility.FromJson<PlacingRow>(first.Last()).step);
            yield return new WaitForFixedUpdate();
            Assert.Greater(lab.Step,step);
            lab.StopTrial();
            var final=Read(System.IO.Path.Combine(root,id));
            CollectionAssert.AreEqual(first.Take(first.Length-1),final.Take(first.Length-1));
            CollectionAssert.AreEqual(first,Read(copies[0]));
            Assert.Zero(lab.PendingExports);
        }

        [UnityTest]
        public IEnumerator TimeStopArchivesOnceAndRestartUsesNewTrial()
        {
            Assert.True(lab.SelectLayout(3,17));
            lab.Begin();
            yield return new WaitForSeconds(1.1f);
            string id=lab.ActiveTrialId;
            Assert.IsTrue(lab.Running);
            host.contactDriver.ManualIntent[1]=true;
            float speed=Time.timeScale;
            try
            {
                Time.timeScale=0;
                yield return null;
                yield return null;
                Assert.IsFalse(lab.Running);
                Assert.IsFalse(host.contactDriver.ManualIntent[1]);
                Assert.IsNull(host.contactDriver.ManualCandidateSelector);
                Assert.Zero(lab.PendingExports);
                string folder=System.IO.Path.Combine(Application.persistentDataPath,"NL-OTH",id);
                string[] rows=System.IO.File.ReadAllLines(System.IO.Path.Combine(folder,"events.jsonl"));
                Assert.True(System.IO.File.Exists(System.IO.Path.Combine(folder,"feedback.jsonl")));
                var footer=JsonUtility.FromJson<PlacingRow>(rows.Last());
                Assert.AreEqual(3,footer.last_frame.Length);
                Assert.True(footer.step>0 && footer.last_frame.All(x=>x.step==footer.step));
                CollectionAssert.AreEquivalent(new[]{301,310,311},footer.last_frame.Select(x=>x.object_id));
                Assert.AreEqual(1,rows.Count(r=>r.Contains("\"reason\":\"archive\"")));
                Assert.True(rows.Last().Contains("\"status\":\"interrupted\""));
                Assert.True(rows.Last().Contains("\"stop_reason\":\"TimeStopped\""));
            }
            finally { Time.timeScale=speed; }
            lab.Begin();
            yield return new WaitForSeconds(1.1f);
            Assert.True(lab.Running && id!=lab.ActiveTrialId);
            Assert.IsFalse(host.contactDriver.ManualIntent[1]);
            Assert.Zero(host.executor.ActiveBindingCount);
        }

        [UnityTest]
        public IEnumerator MissedLeftSampleDisarmsOnlyLeftInput()
        {
            lab.Begin();
            yield return new WaitForSeconds(1.1f);
            Assert.True(host.ManualContactReady);
            var driver=host.contactDriver;
            var read=driver.ManualCandidateSelector;
            Assert.IsNotNull(read);
            driver.ManualIntent[0]=driver.ManualIntent[1]=true;
            try
            {
                // Omit only the left observation. Both wrists remain in the scene.
                driver.ManualCandidateSelector=(side,tick)=>(int)side==0?0:read(side,tick);
                yield return new WaitForFixedUpdate();
                Assert.False(driver.ManualIntent[0]);
                Assert.True(driver.ManualIntent[1]);
            }
            finally { driver.ManualCandidateSelector=read; }
            for(int i=0;i<4;i++) yield return new WaitForFixedUpdate();
            Assert.False(driver.ManualIntent[0]);
            Assert.True(lab.Running);
        }

        [UnityTest]
        public IEnumerator DisconnectStopsAndDiscardsGrip()
        {
            lab.Begin();
            yield return new WaitForSeconds(1.1f);
            Assert.IsTrue(lab.Running);
            host.contactDriver.ManualIntent[1]=true;
            host.contactDriver.enabled=false;
            yield return null;
            yield return null;
            Assert.IsFalse(lab.Running);
            Assert.IsFalse(host.contactDriver.ManualIntent[1]);
            host.contactDriver.enabled=true;
            lab.Begin();
            yield return new WaitForSeconds(1.1f);
            Assert.AreEqual(0,host.executor.ActiveBindingCount);
        }

        [UnityTest,Timeout(150000)]
        public IEnumerator LeftCup() => Cup(SeatedHandSide.Left,101);
        [UnityTest,Timeout(150000)]
        public IEnumerator RightCup() => Cup(SeatedHandSide.Right,102);

        [System.Serializable]
        public struct FrameRow
        {
            public int object_id, step, owner, stable_steps;
            public bool placement_current, awaiting_rest;
        }

        [System.Serializable]
        public struct PlacingRow
        {
            public FrameRow[] last_frame;
            public string @event;
            public int settle_v, object_id, step, release_step, stable_from_step, stable_steps;
            public int departure_v, next_owner, drops;
            public bool release_signal, bound_after, source_fresh, prior_invalid, step_gap;
            public bool placement_current;
        }

        // Follow the same public IK and intent path as the panel. No pose writes.
        IEnumerator Cup(SeatedHandSide side,int id)
        {
            lab.Begin();
            yield return new WaitForSeconds(1.1f);
            var all=Object.FindObjectsOfType<DeskProp>();
            var cup=all.Single(p=>p.Spec.Id==id);
            var other=all.Single(p=>p.Spec.Id!=id);
            Assert.True(host.TrySetManualGripPose(side,id,null));
            for(int pass=0;pass<3;pass++)
            foreach(var axis in new[]{Vector3.forward,Vector3.right,Vector3.up})
            for(int i=0;i<28;i++)
            {
                Assert.True(host.TryGetManualPropAim(side,id,ManualGripPose.Wrap,out var error));
                float d=Vector3.Dot(error,axis);
                if(Mathf.Abs(d)<.0004f) break;
                Assert.True(host.TryNudgeManualWrist(side,axis*Mathf.Clamp(d,-.012f,.012f)));
                yield return new WaitForSeconds(.22f);
            }
            Assert.True(host.TrySetManualGripPose(side,id,ManualGripPose.Wrap));
            host.contactDriver.ManualIntent[(int)side-1]=true;
            yield return new WaitForSeconds(1);
            if(cup.Hand!=(int)side && host.contactDriver.TryGetManualGraspProximity(
                (Neuralife.VirtualHand.Interaction.FingerContactHand)((int)side-1),id,out var patch))
                Debug.Log($"CupWrap {side} mask={patch.SupportMask} gap mm="+string.Join("/",
                    Enumerable.Range(0,5).Select(j=>(patch.DistanceM(
                        (Neuralife.VirtualHand.Interaction.FingerContactFinger)j)*1000).ToString("F3"))));
            Assert.AreEqual((int)side,cup.Hand);
            Assert.IsFalse(other.Bound);
            yield return Shift(side,Vector3.up*.03f);
            Assert.IsTrue(cup.State.Lifted);
            yield return Shift(side,Vector3.left*cup.Spec.X);
            yield return Shift(side,Vector3.down*.027f);
            Assert.True(host.TrySetManualGripPose(side,id,null));
            host.contactDriver.ManualIntent[(int)side-1]=false;
            yield return new WaitForSeconds(2);
            Assert.True(cup.State.Scored && cup.State.Settled);
            Assert.IsFalse(other.State.Scored);
            Assert.AreEqual(0,host.executor.ActiveBindingCount);
            Assert.AreEqual(cup.Spec.SettleSteps,cup.State.Stable);
            Assert.True(cup.State.ReleaseStep.HasValue && cup.State.StableFrom.HasValue);
            int released=cup.State.ReleaseStep.Value, first=cup.State.StableFrom.Value;
            Assert.GreaterOrEqual(first,released);

            string trial=lab.ActiveTrialId;
            lab.StopTrial();
            Assert.Zero(lab.PendingExports);
            var file=System.IO.Path.Combine(Application.persistentDataPath,"NL-OTH",trial,"events.jsonl");
            var rows=System.IO.File.ReadAllLines(file).Select(JsonUtility.FromJson<PlacingRow>).ToArray();
            Assert.AreEqual(1,rows[0].settle_v);
            Assert.AreEqual(1,rows[0].departure_v);
            var release=rows.Single(r=>r.@event=="release" && r.object_id==id);
            Assert.AreEqual(released,release.step);
            Assert.True(release.release_signal && release.source_fresh);
            Assert.False(release.bound_after || release.prior_invalid || release.step_gap);
            Assert.Zero(release.next_owner);
            Assert.Zero(release.drops);
            var placed=rows.Single(r=>r.@event=="placed");
            Assert.AreEqual(id,placed.object_id);
            Assert.AreEqual(20,placed.stable_steps);
            Assert.AreEqual(first+placed.stable_steps-1,placed.step);
            Assert.AreEqual(released,placed.release_step);
            Assert.AreEqual(first,placed.stable_from_step);
            Assert.AreEqual(id,rows.Single(r=>r.placement_current).object_id);
            var last=rows.Last().last_frame.Single(r=>r.object_id==id);
            Assert.True(last.placement_current && !last.awaiting_rest);
            Assert.Zero(last.owner);
            Assert.AreEqual(20,last.stable_steps);
        }

        IEnumerator Shift(SeatedHandSide side,Vector3 total)
        {
            int n=Mathf.CeilToInt(total.magnitude/.006f);
            for(int k=0;k<n;k++)
            {
                Assert.True(host.TryNudgeManualWrist(side,total/n));
                yield return new WaitForSeconds(.25f);
            }
        }
    }
}
#endif
