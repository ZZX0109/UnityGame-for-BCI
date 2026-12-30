using System;
using System.Collections;
using System.IO;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.XR.Hands;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand
{
    public sealed class DailyTaskTests
    {
        const string ScenePath = "Assets/VirtualHand/Experiments/BareHandFreedom/DailyTaskLab.unity";
        const SeatedHandSide L = SeatedHandSide.Left, R = SeatedHandSide.Right;
        static void Fill(BareHandJointFrame frame, double time, int n = 26)
        {
            frame.BeginFrame(time);
            for (int i=0; i<n; i++)
                frame.SetJoint(XRHandJointIDUtility.FromIndex(i),new Pose(Vector3.right*i,Quaternion.identity));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ReacquisitionBetweenPollsSeparatesOnlyInterruptedHand(bool right, bool partial)
        {
            var leftFrame = new BareHandJointFrame();
            var rightFrame = new BareHandJointFrame();
            var input = new DailyInput(leftFrame, rightFrame, true) { IsRunning = true };
            Fill(leftFrame, 1); Fill(rightFrame, 1);
            Assert.True(input.TryGetJoints(L, out _));
            Assert.True(input.TryGetJoints(R, out _));
            var lost = right ? rightFrame : leftFrame;
            // Two XR updates before the next consumer poll. No call to
            // TryGetJoints while the wrist or partial frame is unavailable.
            if (partial) Fill(lost, 1.01, 25);
            else lost.Clear();
            Fill(leftFrame, 1.02); Fill(rightFrame, 1.02);
            Assert.True(input.TryGetJoints(L, out _));
            Assert.True(input.TryGetJoints(R, out _));
            Assert.AreEqual(2, input.GetSourceEpoch(right ? R : L));
            Assert.AreEqual(1, input.GetSourceEpoch(right ? L : R));
            Fill(lost, 1.03);
            Assert.True(input.TryGetJoints(right ? R : L, out _));
            Assert.AreEqual(2, input.GetSourceEpoch(right ? R : L));
        }

        [Test]
        public void RepeatedLossPollsAndExpiryDoNotDuplicateEpochs()
        {
            var frame = new BareHandJointFrame();
            var input = new DailyInput(frame, new BareHandJointFrame(), true) { IsRunning = true };
            Fill(frame, 1);
            Assert.True(input.TryGetJoints(L, out _));
            frame.Expire(1.2, .15);
            Fill(frame, 1.21);
            Assert.True(input.TryGetJoints(L, out _));
            Assert.AreEqual(2, input.GetSourceEpoch(L));
            Fill(frame, 1.22, 25);
            Assert.False(input.TryGetJoints(L, out _));
            frame.Clear();
            Assert.False(input.TryGetJoints(L, out _));
            Fill(frame, 1.23);
            Assert.True(input.TryGetJoints(L, out _));
            Assert.AreEqual(3, input.GetSourceEpoch(L));
        }

        [Test]
        public void JointIdsAndEpochsAreIndependentOnLossAndReacquisition()
        {
            var a = new BareHandJointFrame();
            var b = new BareHandJointFrame();
            var input = new DailyInput(a,b,true) { IsRunning = true };
            Fill(a,2); Fill(b,2);
            Assert.AreEqual("replay",input.InputSource);
            Assert.AreEqual("device",new DailyInput(a,b,false).InputSource);
            Assert.IsTrue(input.TryGetJoints(L,out var samples));
            Assert.AreEqual(26,samples.Length);
            for (int i=0; i<26; i++)
            {
                Assert.AreEqual(i+1,samples[i].JointId);
                Assert.AreEqual(i,samples[i].Pose.position.x);
            }
            Assert.IsFalse(input.TryGetJoints(L,out _));
            Assert.IsTrue(input.TryGetJoints(R,out _));
            Fill(a,3,25); Fill(b,3);
            Assert.IsFalse(input.TryGetJoints(L,out _));
            Assert.IsTrue(input.TryGetJoints(R,out _));
            Assert.AreEqual(2,input.GetSourceEpoch(L));
            Assert.AreEqual(1,input.GetSourceEpoch(R));
            Fill(a,4);
            Assert.IsTrue(input.TryGetJoints(L,out _));
            Fill(a,3);
            Assert.IsFalse(input.TryGetJoints(L,out _));
        }

        [Test]
        public void IncompleteAndMismatchedPairsCannotMutatePreviousHands()
        {
            var a = new BareHandJointFrame();
            var b = new BareHandJointFrame();
            Fill(a,2); Fill(b,2);
            foreach (string bad in new[] { "{}","{}\n{}","{\"side\":\"Left\",\"frame\":1}\n{\"side\":\"Right\",\"frame\":2}" })
                Assert.Throws<InvalidDataException>(() => DailyInput.ReadPair(new StringReader(bad),a,b,out _));
            Assert.AreEqual(2,a.UpdatedAt);
            Assert.AreEqual(26,b.ValidJointCount);
        }

        [Test]
        public void ReplayClockExpiresOnRecordedGapOnly()
        {
            var clock=new StreamTime.ManualHandStreamClock();
            var stream=new StreamTime.SegmentController(clock,.25);
            var l=new BareHandJointFrame();
            var r=new BareHandJointFrame();
            void Pair(double at)
            {
                var f=new BareHandDualArmRig.ContactFrame
                {
                    head=Pose.identity, time=at, side="Left",
                    valid=new bool[26], tracked=new Pose[26]
                };
                var left=JsonUtility.ToJson(f);
                f.side="Right";
                using var reader=new StringReader(left+"\n"+JsonUtility.ToJson(f));
                Assert.True(DailyInput.ReadPair(reader,l,r,out _,clock));
                Assert.AreEqual(at,clock.Now,1e-9);
            }
            Pair(1);
            Assert.True(stream.TryOpen("test","replay"));
            Pair(1.02);
            Assert.AreEqual(StreamTime.SegmentState.Open,stream.CheckTimeout());
            Assert.True(stream.Touch());
            Assert.Throws<InvalidDataException>(()=>Pair(1.01));
            Assert.AreEqual(1.02,clock.Now,1e-9);
            Pair(1.32);
            Assert.AreEqual(StreamTime.SegmentState.TimedOut,stream.CheckTimeout());
        }

        static string Recording()
        {
            var file = Environment.GetEnvironmentVariable("NEURALIFE_CONTACT_REPLAY");
            if (!File.Exists(file)) Assert.Ignore("Set NEURALIFE_CONTACT_REPLAY to an external paired PICO recording.");
            return file;
        }

        static IEnumerator Open(string file)
        {
            void Configure(Scene scene, LoadSceneMode mode)
            {
                if (scene.path == ScenePath)
                    Object.FindObjectOfType<DailyTaskLab>().replayPath = file;
            }
            SceneManager.sceneLoaded += Configure;
            try
            {
                EditorSceneManager.LoadSceneInPlayMode(ScenePath,new LoadSceneParameters(LoadSceneMode.Single));
                for (int n=0;n<12;n++) yield return null;
            }
            finally { SceneManager.sceneLoaded -= Configure; }
        }

        [UnityTest]
        public IEnumerator RecordedPairsDriveBothSkinsAcrossAllFiveResets()
        {
            Recording();
            yield return new EnterPlayMode();
            yield return Open(Recording());
            var lab = Object.FindObjectOfType<DailyTaskLab>();
            Assert.IsTrue(lab.Offline);
            foreach (DailyTaskLab.Activity activity in Enum.GetValues(typeof(DailyTaskLab.Activity)))
            {
                if (activity!=0) lab.Select(activity);
                for(int i=0; i<10; ++i) yield return null;
                Assert.IsNull(lab.Error);
                Assert.IsFalse(lab.Result.success);
                Assert.Greater(lab.Interaction.Revision(0),0);
                Assert.Greater(lab.Interaction.Revision(1),0);
                Assert.AreEqual(10,lab.World.Tips.Length);
                var skins = lab.arms.GetComponentsInChildren<ElenaSkinContactSampler>(true);
                Assert.AreEqual(2,skins.Length);
                foreach(var skin in skins) Assert.Greater(skin.BakedSnapshotCount,0);
                Assert.Greater(lab.Host.inputRouter.ControlWrites(L),0);
                Assert.Greater(lab.Host.inputRouter.ControlWrites(R),0);
                Debug.Log($"[Daily probe] {activity} {lab.Result.phase} samples={lab.Interaction.Revision(0)}/{lab.Interaction.Revision(1)} " +
                    $"bakes={skins[0].BakedSnapshotCount}/{skins[1].BakedSnapshotCount} {lab.Result.metrics}");
                Capture(lab);
            }
            if (Environment.GetEnvironmentVariable("NEURALIFE_DAILY_COMPLETE")=="1")
            {
                lab.Select(DailyTaskLab.Activity.PenCap);
                int pairs = 0;
                foreach (var line in File.ReadLines(Recording())) pairs++;
                pairs/=2;
                for (int i=0; i<=pairs && !lab.Finished && lab.Error==null; ++i) yield return null;
                Assert.IsNull(lab.Error);
                Assert.IsTrue(lab.Finished);
                var samplers = lab.arms.GetComponentsInChildren<ElenaSkinContactSampler>(true);
                Debug.Log($"[Daily replay] pairs={pairs} bakes={samplers[0].BakedSnapshotCount}/{samplers[1].BakedSnapshotCount} phase={lab.Result.phase}");
                Assert.AreEqual(pairs,samplers[0].BakedSnapshotCount);
                Assert.AreEqual(pairs,samplers[1].BakedSnapshotCount);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator EveryTaskDropsStaleTrackingWithoutScoringOrCarryingOwnership()
        {
            Recording();
            yield return new EnterPlayMode();
            string file = Path.GetTempFileName();
            try
            {
                // Repeat one replay input pair with a monotonic synthetic clock.
                // Interrupt only the left hand, then restore it, once per task.
                using (var source = File.OpenText(Recording()))
                using (var dest = File.CreateText(file))
                {
                    var left = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(source.ReadLine());
                    var right = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(source.ReadLine());
                    var validity = (bool[])left.valid.Clone();
                    for (int frame=1; frame<=320; ++frame)
                    {
                        left.frame=right.frame=frame;
                        left.time=right.time=frame/72.0;
                        left.valid=frame%60>=31 && frame%60<52 ? new bool[validity.Length] : validity;
                        dest.WriteLine(JsonUtility.ToJson(left));
                        dest.WriteLine(JsonUtility.ToJson(right));
                    }
                }
                yield return Open(file);
                var lab=Object.FindObjectOfType<DailyTaskLab>();
                foreach(DailyTaskLab.Activity mode in Enum.GetValues(typeof(DailyTaskLab.Activity)))
                {
                    lab.Select(mode);
                    var old=lab.World;
                    Assert.IsTrue(old.Table.enabled);
                    Assert.IsFalse(old.Table.isTrigger);
                    Assert.IsFalse(lab.Result.success);
                    for(int k=0;k<29;k++)yield return null;
                    Assert.IsNull(lab.Error);
                    Assert.IsFalse(old.Tracked(true),mode.ToString());
                    Assert.IsTrue(old.Tracked(false));
                    Assert.IsFalse(lab.Result.success || old.BothHeld);
                    foreach(int id in old.Bodies.Keys){
                        Assert.IsFalse(old.Released(id));
                        Assert.IsTrue(old.Bodies[id].GetComponentsInChildren<Collider>().Length>0);
                    }
                    lab.Select(mode);
                    Assert.IsFalse(old.Root.gameObject.activeSelf);
                    foreach(int id in lab.World.Bodies.Keys)Assert.IsFalse(lab.World.Held(id));
                    for(int k=0;k<31;k++)yield return null;
                    Assert.IsNull(lab.Error);
                    Assert.IsTrue(lab.World.Tracked(true) && lab.World.Tracked(false));
                    Assert.IsFalse(lab.Result.success);
                    Debug.Log("[Daily recovery] "+mode+" left lost, right live, reset, both restored");
                }
            }
            finally
            {
                var lab = Object.FindObjectOfType<DailyTaskLab>();
                if (lab) Object.DestroyImmediate(lab);
                File.Delete(file);
            }
            yield return new ExitPlayMode();
        }

        // A separate contact fixture. Keep a recorded pose still, advance only its
        // timestamp, add two pads to a test body, then invalidate just one side.
        // This is a synthetic integration test, not a recorded successful task.
        [UnityTest]
        public IEnumerator OnePadCannotGrabTwoPadsBindAndTrackingLossCancels()
        {
            Recording();
            yield return new EnterPlayMode();
            string path = System.IO.Path.GetTempFileName();
            using (var src = File.OpenText(Recording()))
            using (var dst = File.CreateText(path))
            {
                var a = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(src.ReadLine());
                var b = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(src.ReadLine());
                while (Vector3.Distance(a.tracked[5].position,a.tracked[10].position)<.065f)
                {
                    Assert.IsFalse(src.EndOfStream,"Fixture requires a recording that includes an open hand");
                    a = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(src.ReadLine());
                    b = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(src.ReadLine());
                }
                for (int i=1; i<=60; ++i)
                {
                    a.time = b.time = i/72.0;
                    a.frame = b.frame = i;
                    if (i>=40) Array.Clear(a.valid,0,a.valid.Length);
                    dst.WriteLine(JsonUtility.ToJson(a));
                    dst.WriteLine(JsonUtility.ToJson(b));
                }
            }
            try
            {
                yield return Open(path);
                var lab = Object.FindObjectOfType<DailyTaskLab>();
                Assert.IsNull(lab.Error);
                Assert.IsTrue(lab.World.Tracked(true));
                var left = Array.Find(lab.arms.GetComponentsInChildren<ElenaSkinContactSampler>(true),
                    s => s.hand == FingerContactHand.Left);
                Assert.IsTrue(left.TryGetTipTransform(FingerContactFinger.Thumb,out var thumb,out _));
                Assert.IsTrue(left.TryGetTipTransform(FingerContactFinger.Index,out var index,out _));
                var w = lab.World;
                var cap = w.Bodies[2];
                cap.useGravity = false;
                cap.velocity = cap.angularVelocity = Vector3.zero;
                cap.transform.position = (thumb.position+index.position)*.5f;
                Physics.SyncTransforms();
                w.Grips.Clear();
                w.Ids.Clear();
                void Pad(Transform at)
                {
                    var sphere = cap.gameObject.AddComponent<SphereCollider>();
                    sphere.center = cap.transform.InverseTransformPoint(at.position);
                    sphere.radius = .013f;
                    w.Grip(2,sphere,true);
                    Physics.SyncTransforms();
                }
                Pad(thumb);
                for (int i=0;i<6;i++) yield return null;
                Assert.IsFalse(w.Held(2));
                Assert.AreEqual(1,lab.Interaction.Mask(0),$"thumb={thumb.position:F4} fixture={w.Grips[0].bounds.center:F4} surface_gap={lab.Interaction.SkinGap(0,0):F6} scale={left.skinRenderer.transform.lossyScale:F5} id={lab.Interaction.Target(0)}");
                Pad(index);
                for (int i=0;i<8;i++) yield return null;
                Assert.IsNull(lab.Error);
                Assert.AreEqual(3,lab.Interaction.Mask(0));
                Assert.IsTrue(w.Pinched(2));
                Assert.AreEqual(1,cap.GetComponents<ConfigurableJoint>().Length);
                Assert.IsFalse(lab.Result.success);
                for (int i=0;i<23;i++) yield return null;
                Assert.IsNull(lab.Error);
                Assert.IsFalse(w.Tracked(true));
                Assert.IsTrue(w.Tracked(false));
                Assert.IsFalse(w.Held(2));
                Assert.IsFalse(w.Released(2));
            }
            finally
            {
                var lab = Object.FindObjectOfType<DailyTaskLab>();
                if (lab) Object.DestroyImmediate(lab);
                File.Delete(path);
            }
            yield return new ExitPlayMode();
        }

        // Controlled bench test with the unmodified marker cap geometry. Only
        // the fixture setup places the cap. All subsequent motion is via R19.
        [UnityTest]
        public IEnumerator SuspendedMarkerCapFollowsRoutedWristAndReleasesWhenDigitsSeparate()
        {
            Recording();
            yield return new EnterPlayMode();
            string path = System.IO.Path.GetTempFileName();
            using (var src = File.OpenText(Recording()))
            using (var dst = File.CreateText(path))
            {
                BareHandDualArmRig.ContactFrame a,b;
                float distance;
                do
                {
                    Assert.IsFalse(src.EndOfStream,"Need a 28–31 mm pinch pose for the marker test fixture");
                    a = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(src.ReadLine());
                    b = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(src.ReadLine());
                    distance = Vector3.Distance(a.tracked[5].position,a.tracked[10].position);
                }
                while (distance < .028f || distance > .031f);
                var original = (Pose[])a.tracked.Clone();
                var apart = (original[5].position-original[10].position).normalized;
                for (int i=1;i<=110;i++)
                {
                    a.time = b.time = i/72.0;
                    a.frame = b.frame = i;
                    float travel = .015f * Mathf.InverseLerp(30,60,i);
                    float spread = .045f * Mathf.InverseLerp(75,89,i);
                    for(int j=0;j<26;j++)
                    {
                        float sign = j>=3 && j<=5 ? (j-2)/3f : j>=8 && j<=10 ? -(j-7)/3f : 0;
                        a.tracked[j].position = original[j].position + Vector3.up*travel + apart*(sign*spread);
                    }
                    dst.WriteLine(JsonUtility.ToJson(a));
                    dst.WriteLine(JsonUtility.ToJson(b));
                }
            }
            try
            {
                yield return Open(path);
                var lab = Object.FindObjectOfType<DailyTaskLab>();
                var w = lab.World;
                var hand = Array.Find(lab.arms.GetComponentsInChildren<ElenaSkinContactSampler>(true),
                    s => s.hand == FingerContactHand.Left);
                Assert.IsTrue(hand.TryGetTipTransform(FingerContactFinger.Thumb,out var thumb,out _));
                Assert.IsTrue(hand.TryGetTipTransform(FingerContactFinger.Index,out var index,out _));
                var cap = w.Bodies[2];
                cap.useGravity = false;
                cap.velocity = cap.angularVelocity = Vector3.zero;
                var axis = Vector3.Cross(index.position-thumb.position,hand.PalmReference.position-thumb.position).normalized;
                // The imported end bones have different offsets from their pads.
                // Center the actual 28 mm ring slightly toward the thumb.
                cap.transform.SetPositionAndRotation(Vector3.Lerp(thumb.position,index.position,.4f)-axis*.012f,
                    Quaternion.FromToRotation(Vector3.right,axis));
                Physics.SyncTransforms();
                var spawn = new Pose(cap.position,cap.rotation);
                for(int i=0;i<12;i++)
                {
                    yield return null;
                    if (w.Executor.TryGetBinding(2,out var bs))
                        Assert.Less(Vector3.Distance(spawn.position,bs.AnchorBody.position),.001f);
                    Assert.Less(Vector3.Distance(spawn.position,cap.position),.001f);
                    Assert.Less(Quaternion.Angle(spawn.rotation,cap.rotation),1f);
                }
                Assert.IsNull(lab.Error);
                Assert.IsTrue(w.Pinched(2),$"mask={lab.Interaction.Mask(0)} gaps={lab.Interaction.SkinGap(0,0):F6}/{lab.Interaction.SkinGap(0,1):F6}");
                Vector3 start = cap.position;
                for (int i=0;i<46;i++)
                {
                    yield return null;
                    Assert.IsNull(lab.Error);
                    Assert.IsTrue(w.Pinched(2));
                }
                Vector3 delta = cap.position-start;
                Debug.Log($"[Daily marker] wrist_input_mm=15 measured_mm={delta*1000f:F3} phase={lab.Result.phase}");
                Assert.That(delta.y,Is.InRange(.009f,.021f));
                Assert.Less(Vector3.ProjectOnPlane(delta,Vector3.up).magnitude,.006f);
                for(int i=0;i<29;i++) yield return null;
                Assert.IsNull(lab.Error);
                Assert.IsTrue(w.Tracked(true));
                Assert.IsFalse(w.Held(2));
                Assert.IsTrue(w.Released(2));
                Assert.IsFalse(lab.Result.success);
            }
            finally
            {
                var lab = Object.FindObjectOfType<DailyTaskLab>();
                if (lab) Object.DestroyImmediate(lab);
                File.Delete(path);
            }
            yield return new ExitPlayMode();
        }

        static void Capture(DailyTaskLab lab)
        {
            string target = Environment.GetEnvironmentVariable("NEURALIFE_DAILY_OUTPUT");
            if (string.IsNullOrEmpty(target)) return;
            var camera = lab.view;
            var previous = RenderTexture.active;
            var oldTarget = camera.targetTexture;
            var oldRotation = camera.transform.rotation;
            var field = camera.fieldOfView;
            var texture = new Texture2D(1440,900,TextureFormat.RGB24,false);
            var rt = RenderTexture.GetTemporary(1440,900,24);
            try
            {
                camera.targetTexture = rt;
                camera.fieldOfView = 64;
                camera.transform.LookAt(lab.World.Root.position + Vector3.up*.16f);
                camera.Render();
                RenderTexture.active = rt;
                texture.ReadPixels(new Rect(0,0,1440,900),0,0);
                texture.Apply();
                File.WriteAllBytes(target+"-"+lab.Current+".png",texture.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = oldTarget;
                camera.transform.rotation = oldRotation;
                camera.fieldOfView = field;
                RenderTexture.ReleaseTemporary(rt);
                Object.Destroy(texture);
            }
        }
    }
}
