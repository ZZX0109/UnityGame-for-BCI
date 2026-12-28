using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using NUnit.Framework;
using System.IO;
using System.Linq;

namespace Neuralife.G2.Play
{
    public sealed class ArmFaultTests
    {
        static readonly string D=Directory.CreateDirectory(Path.Combine(
            System.Environment.GetEnvironmentVariable("NL_ARM_EVIDENCE") ??
            Path.Combine(Path.GetTempPath(),"NeuralifeArm"),System.Guid.NewGuid().ToString("N"))).FullName+
            Path.DirectorySeparatorChar;
        InspireLab lab;
        readonly List<Row> rows=new List<Row>();
        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity",new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return null;lab=Object.FindObjectOfType<InspireLab>();
        }
        void Step(int n)
        {
            for(int k=0;k<n;k++){lab.Advance();rows.Add(lab.shown);}
        }
        void StartTrial(int shape=0)
        {
            rows.Clear();lab.StartAdaptive(shape,.044f,0,false,true);lab.paused=true;Step(18);
        }
        string Save(string name)
        {
            string path=D+"arm-"+name+".jsonl";
            File.WriteAllLines(path,rows.Select(r=>JsonUtility.ToJson(r)));
            return path;
        }
        [UnityTest] public IEnumerator PauseTakeoverAndTransforms()
        {
            yield return Load();StartTrial();
            Assert.True(lab.AutoPick());Step(225);
            int index=lab.cursor;var f=lab.shown.solid;
            Assert.True(lab.HasFive&&!f.ground);
            lab.stand.SetPositionAndRotation(new Vector3(.19f,.3f,-.6f),Quaternion.Euler(26,31,-13));
            yield return null;yield return null;
            Assert.AreEqual(index,lab.cursor);
            Assert.AreSame(f,lab.shown.solid);
            var a=new DexArm();var pose=a.FK(f.arm.actual);
            var hand=new FK(lab.model);hand.Set(lab.shown.feedback.q);
            Transform Find(string name)=>lab.stand.Find(name);
            Vector3 Point(Vector3 p)=>lab.stand.TransformPoint(FK.World(p));
            for(int i=0;i<7;i++)
            {
                var link=Find("Tienkung DEX/"+a.model.joints[i].link);
                Assert.Less((link.position-Point(a.links[i].position)).magnitude,1e-5f);
                Assert.Less(Quaternion.Angle(link.rotation,lab.stand.rotation*FK.World(a.links[i].rotation)),.1f);
            }
            for(int i=0;i<5;i++)
            {
                var pad=Find("Actual "+lab.model.nodes[hand.sensors[i]].link);
                var display=pad.TransformPoint(FK.World(new Vector3(0,.001f,-.005f)));
                Assert.Less((display-Point(pose.position+pose.rotation*hand.pad[i])).magnitude,.000002f);
                Assert.Less((display-Point(lab.shown.feedback.contacts[i].center)).magnitude,.000002f);
            }
            lab.Step();Assert.AreEqual(index+1,lab.cursor);
            lab.TakeArm();var p=lab.shown.solid.wrist;
            lab.Step();Assert.False(lab.AutoActive);
            Assert.Less((p-lab.shown.solid.wrist).magnitude,.005f);
            lab.paused=false;
            var deadline=Time.realtimeSinceStartup+1;
            while(lab.cursor==index+2&&Time.realtimeSinceStartup<deadline)yield return null;
            Assert.Greater(lab.cursor,index+2);
        }
        [UnityTest] public IEnumerator JointAndFingerControl()
        {
            yield return Load();StartTrial();lab.TakeArm(true);
            var hold=(float[])lab.shown.feedback.q.Clone();
            lab.SetFingerChannels(hold);
            Assert.Throws<System.ArgumentException>(()=>lab.SetFingerChannels(new float[20]));
            var old=lab.shown.solid.wrist;
            for(int i=0;i<7;i++)
            {
                lab.setup.armQ[i]+=.022f;Step(7);
                Assert.Less(Mathf.Abs(lab.shown.solid.arm.actual[i]-lab.setup.armQ[i]),1e-5f);
                CollectionAssert.AreEqual(hold,lab.shown.feedback.q);
            }
            Assert.Greater((old-lab.shown.solid.wrist).magnitude,.001f);
            var root=lab.shown.solid.wrist;
            for(int i=0;i<13;i++)
            {
                var q=(float[])hold.Clone();
                q[i]+=q[i]+.018f<lab.model.hi[i]?.018f:-.018f;
                lab.SetFingerChannels(q);Step(3);
                Assert.Less(Mathf.Abs(q[i]-lab.shown.feedback.q[i]),1e-5f);
                Assert.Less((lab.shown.solid.wrist-root).magnitude,.000002f);
            }
        }
        [UnityTest] public IEnumerator StopAndRecover()
        {
            yield return Load();StartTrial();
            var home=lab.shown.solid;
            lab.setup.armLocks=127;lab.setup.handGoal+=Vector3.right*.065f;
            Step(14);var locked=lab.shown.solid;
            Assert.AreEqual("all locked",locked.arm.stop);
            Assert.Less((home.wrist-locked.wrist).magnitude,1e-7f);
            Assert.Greater(locked.arm.positionError,.06f);
            var file=Save("locked");
            Assert.AreEqual(rows.Count,Recording.Load(file,lab.model).Length);
            lab.TakeArm();lab.setup.handGoal+=Vector3.right*1.4f;Step(4);
            StringAssert.Contains("IK",lab.shown.solid.arm.stop);
            lab.TakeArm();lab.setup.armPlate=true;lab.setup.handGoal+=Vector3.up*.13f;
            Step(60);var blocked=lab.shown.solid;
            Save("blocked");StringAssert.Contains("plate",blocked.arm.stop);
            Assert.LessOrEqual(blocked.arm.distance,0);
            lab.setup.armPlate=false;lab.TakeArm();Step(5);
            Assert.IsEmpty(lab.shown.solid.arm.stop);
            yield return null;
            StartTrial();Assert.True(lab.AutoPick());Step(232);
            Assert.True(lab.HasFive);
            lab.ArmGap();Step(3);
            Assert.False(lab.AutoActive);Assert.False(lab.CompletedTransfer);
            Assert.AreEqual("input gap",lab.shown.solid.arm.stop);
            Assert.Less(lab.shown.solid.item.p.z,.035f);
            Assert.AreEqual(rows.Count,Recording.Load(Save("gap"),lab.model).Length);
            StartTrial();lab.setup.friction=0;Assert.True(lab.AutoPick());
            while(lab.AutoActive&&rows.Count<950)Step(1);
            Step(30);Save("zero-friction");Assert.False(lab.CompletedTransfer);
            Assert.Less(lab.shown.solid.item.p.z,.03f);
        }
        [UnityTest] public IEnumerator ShapesAtZeroYaw()
        {
            yield return Load();
            for(int i=0;i<5;i++)
            {
                StartTrial(i);Assert.True(lab.AutoPick());
                while(lab.AutoActive&&rows.Count<950){Step(1);if(rows.Count%165==0)yield return null;}
                ArmRecord.Csv(D+"arm-zero"+i+".csv",rows.ToArray());
                TestContext.WriteLine($"shape {i} {rows.Count} {lab.notice} {lab.shown.solid.item.p:F5}");
                Assert.True(lab.CompletedTransfer,lab.notice);
            }
        }
        [UnityTest] public IEnumerator ReplayWithoutAnswers()
        {
            yield return Load();StartTrial();
            Assert.True(lab.AutoPick());while(lab.AutoActive&&rows.Count<950)Step(1);
            var file=Save("roundtrip");var replay=Recording.Load(file,lab.model);
            var runner=new Session(lab.model);
            float err=0;
            for(int i=0;i<replay.Length;i++)
            {
                var r=replay[i];var expect=r.solid;
                r.feedback=null;r.solid=null;r.target=null;
                var result=runner.Recompute(r,r.optimize);
                err=Mathf.Max(err,(expect.item.p-result.solid.item.p).magnitude);
                Assert.Less((result.solid.wrist-expect.wrist).magnitude,.000002f);
                if(i%120==0)yield return null;
            }
            TestContext.WriteLine($"max round-trip displacement {err} m");
            Assert.Less(err,.0001f);
            lab.inputPath=file;lab.Switch(Feed.Original);lab.paused=true;lab.Step();
            Assert.AreEqual(7,lab.shown.version);
            lab.Switch(Feed.Recompute);lab.Step();
            Assert.AreEqual(7,lab.shown.version);
            replay=Recording.Load(file,lab.model);
            replay[5].solid.arm.actual[0]+=.02f;
            Assert.False(ArmRecord.Valid(replay[5]));
            replay[6].solid.arm.velocity[1]=3;
            Assert.False(ArmRecord.Continuous(replay[5],replay[6]));
        }
    }
}
