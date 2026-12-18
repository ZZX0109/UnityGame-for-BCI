#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests.R19
{
    public sealed class EegPlaybackTests
    {
        const string Scene = "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        const string S002 = "Replays/eeg/eeg_S002_predictions.jsonl";
        const SeatedHandSide Right = SeatedHandSide.Right;
        PhysicalGraspLabDriver lab;
        EegHandPlayback eeg;

        [UnityTest]
        public IEnumerator R2VirtualOnlyIntent()
        {
            var menu=lab.GetComponent<BilateralTaskMenu>();
            Assert.NotNull(menu);
            string previous=Environment.GetEnvironmentVariable("NEURALIFE_R2_INPUTS");
            var tmp=Path.Combine(Application.temporaryCachePath,"r2-"+Guid.NewGuid().ToString("N"));
            try
            {
                var folder=Directory.CreateDirectory(Path.Combine(tmp,"SIM")).FullName;
                Environment.SetEnvironmentVariable("NEURALIFE_R2_INPUTS",tmp);
                Assert.True(menu.SelectSource(1));
                foreach(BilateralTaskId task in Enum.GetValues(typeof(BilateralTaskId)))
                {
                    // Valid closure in free air. No hand positioning or direct scorer input.
                    var file=Path.Combine(folder,task+".csv");
                    File.WriteAllText(file,$"R2_INTENT,{(int)task},SIM\n0,0,REST\n1,200,CLOSE\n2,400,HOLD\n3,600,HOLD\n4,800,HOLD\n5,1000,HOLD\n6,1200,OPEN\n7,1400,STOP\n");
                    Assert.True(menu.BeginTask(task));
                    bool moved=false,requested=false;
                    float before=-1;
                    double limit=Time.realtimeSinceStartupAsDouble+8;
                    while(menu.RightCommand!="STOP" && Time.realtimeSinceStartupAsDouble<limit)
                    {
                        yield return new WaitForFixedUpdate();
                        if(!lab.ManualContactReady) continue;
                        Assert.AreEqual("SIM",menu.RightSource);
                        Assert.True(lab.EegOwnsRightFingers);
                        float actual=lab.ManualArms.GetHandControlValue(Right,4);
                        if(before<0) before=actual;
                        if(lab.contactDriver.ManualIntent[1])
                        {
                            requested=true;
                            moved|=Mathf.Abs(actual-before)>.01f;
                        }
                        Assert.False(menu.HasScored || menu.HasAnyBinding);
                    }
                    Assert.AreEqual("STOP",menu.RightCommand);
                    Assert.True(moved && requested,task.ToString());
                    Assert.False(lab.contactDriver.ManualIntent[1]);
                    lab.UsePresetMode();
                    yield return null;
                    Assert.False(lab.EegOwnsRightFingers);
                }
                File.WriteAllText(Path.Combine(folder,"PourMilk.csv"),"R2_INTENT,2,SIM\n0,0,REST\n1,200,CLOSE\n2,400,STOP\n");
                Assert.True(menu.BeginTask(BilateralTaskId.PourMilk));
                Assert.AreEqual("STOP",menu.RightCommand);
                Assert.False(lab.contactDriver.ManualIntent[1]);
            }
            finally
            {
                lab.UsePresetMode();
                Environment.SetEnvironmentVariable("NEURALIFE_R2_INPUTS",previous);
                foreach(BilateralTaskId task in Enum.GetValues(typeof(BilateralTaskId)))
                    File.Delete(Path.Combine(tmp,"SIM",task+".csv"));
                Directory.Delete(Path.Combine(tmp,"SIM"));
                Directory.Delete(tmp);
            }
        }

        [UnityTest, Explicit("Run with the 20 independently generated Python clips")]
        public IEnumerator R2ClipInterop()
        {
            var menu=lab.GetComponent<BilateralTaskMenu>();
            var names=new[]{"MANUAL","SIM","FAULT","CUE","PRED"};
            for(int source=1;source<names.Length;source++)
            {
                Assert.True(menu.SelectSource(source));
                foreach(BilateralTaskId task in Enum.GetValues(typeof(BilateralTaskId)))
                {
                    Assert.True(menu.BeginTask(task));
                    Assert.AreEqual(names[source],menu.RightSource);
                    Assert.AreEqual("REST",menu.RightCommand,task.ToString());
                    yield return new WaitForFixedUpdate();
                    Assert.True(lab.EegOwnsRightFingers);
                    menu.StopIntent();
                    Assert.AreEqual("STOP",menu.RightCommand);
                    Assert.False(lab.contactDriver.ManualIntent[1] || menu.HasScored || menu.HasAnyBinding);
                    lab.UsePresetMode();
                    yield return null;
                }
            }
        }

        [UnitySetUp]
        public IEnumerator Desk()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(Scene, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            lab = UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            eeg = lab.GetComponent<EegHandPlayback>();
            Assert.That(eeg, Is.Not.Null);
            Assert.That(eeg.enabled, Is.False);
            Assert.That(eeg.Recording, Is.Null);
            Assert.That(lab.EegOwnsRightFingers, Is.False);
            lab.StopAutoDemo();
            lab.ResetLab();
        }

        [TearDown]
        public void Release()
        {
            if (eeg) eeg.StopPlayback();
        }

        float[] Target(SeatedHandSide side) => Enumerable.Range(0, 20)
            .Select(i => lab.ManualArms.GetHandControlValue(side, i)).ToArray();

        IEnumerator Manual()
        {
            Assert.That(lab.StartManualMode(), Is.True);
            yield return new WaitForSeconds(1.25f);
            Assert.That(lab.ManualContactReady, Is.True);
            eeg.enabled = true;
        }

        IEnumerator Until(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + 60;
            while (eeg.Position < seconds && (eeg.Waiting || eeg.HasControl) && Time.realtimeSinceStartupAsDouble < end)
                yield return new WaitForFixedUpdate();
            Assert.That(eeg.HasControl, Is.True, eeg.Status);
            Assert.That(eeg.Position, Is.GreaterThanOrEqualTo(seconds), eeg.Status);
        }

        [UnityTest]
        public IEnumerator S002ReproducesFalseClosuresAndPreservesOtherTargets()
        {
            yield return Manual();
            Assert.That(lab.TrySetManualGripPose(Right, 405, null), Is.True);
            yield return new WaitForSeconds(0.4f);
            var initial = Target(Right);
            var other = Target(SeatedHandSide.Left);
            var hand = lab.contactDriver.ActiveGraspHost.GetHand(Right);
            var wrist = lab.ManualArms.bodyController.rightWrist;
            var position = wrist.position;
            var rotation = wrist.rotation;
            var closed = PoseLibrary.FistPose(hand);
            Assert.That(eeg.LoadFile(S002, "R12"), Is.True, eeg.Status);
            Assert.That(eeg.Play(), Is.True, eeg.Status);
            foreach (var expected in new[]{ (2.5, "rest"), (6.6, "right"), (10.7, "right"), (14.8, "right"), (18.9, "rest") })
            {
                yield return Until(expected.Item1);
                Assert.That(eeg.Current?.Action, Is.EqualTo(expected.Item2));
                Assert.That(eeg.Position - expected.Item1, Is.LessThanOrEqualTo(Time.fixedDeltaTime + 1e-5));
                var request = expected.Item2 == "right" ? closed : initial;
                Assert.That(Target(Right), Is.EqualTo(request).Within(1e-5f));
                if (expected.Item1 == 6.6)
                {
                    Assert.That(lab.Records.Last().right_finger_source, Is.EqualTo("EEG_OFFLINE_PREDICTION"));
                    var folder = eeg.LogDirectory;
                    eeg.Pause();
                    Assert.False(lab.EegOwnsRightFingers);
                    Assert.That(Target(Right), Is.EqualTo(initial));
                    yield return new WaitForFixedUpdate();
                    Assert.True(eeg.Play(), eeg.Status);
                    yield return Until(6.7);
                    Assert.AreEqual(folder, eeg.LogDirectory);
                    Assert.That(Target(Right), Is.EqualTo(request).Within(1e-5f));
                }
                yield return Until(expected.Item1 + 0.5);
                Assert.That(Target(SeatedHandSide.Left), Is.EqualTo(other));
                Assert.That(Vector3.Distance(wrist.position, position), Is.LessThan(0.001f));
                Assert.That(Quaternion.Angle(wrist.rotation, rotation), Is.LessThan(0.2f));
                Assert.That(lab.executor.ActiveBindingCount, Is.Zero);
                if (expected.Item2 == "right")
                    Assert.That(hand.LastControls.Zip(initial, (a,b) => Mathf.Abs(a-b)).Max(), Is.GreaterThan(0.15f));
                Capture("S002-" + eeg.Current.Seq + "-" + eeg.Current.Action);
            }
            eeg.StopPlayback();
            Assert.That(eeg.Current, Is.Null);
            Assert.That(Target(Right), Is.EqualTo(initial));
            SaveTrace("S002-R12");
            Assert.That(lab.TrySetManualGripPose(Right, 405, ManualGripPose.Wrap), Is.True);
        }

        [UnityTest]
        public IEnumerator ExclusiveUntilReleaseAndNoStalePlaybackAfterReset()
        {
            eeg.enabled = true;
            Assert.That(eeg.LoadFile(S002), Is.True);
            lab.StartAutoDemo();
            Assert.That(eeg.Play(), Is.False);
            Assert.That(lab.ManualMode, Is.False);
            lab.StopAutoDemo();
            lab.ResetLab();
            Assert.That(eeg.Play(), Is.True);
            Assert.That(eeg.Waiting, Is.True);
            Assert.That(eeg.Position, Is.Zero);
            yield return Until(0.10);
            Assert.That(lab.TrySetManualGripPose(Right, 405, ManualGripPose.Wrap), Is.False);
            Assert.That(lab.TrySetManualGripPose(SeatedHandSide.Left, 404, null), Is.True);
            var recorder = lab.GetComponent<HoiRecorder>();
            recorder.Replay("does-not-exist.ndjson");
            Assert.That(recorder.ReplayEndReason, Is.EqualTo("eeg_active"));
            eeg.Pause();
            Assert.That(lab.EegOwnsRightFingers, Is.False);
            Assert.That(eeg.Paused, Is.True);
            Assert.That(lab.TrySetManualGripPose(Right, 405, null), Is.True);
            double paused = eeg.Position;
            var pose = Target(Right);
            yield return new WaitForSeconds(0.2f);
            Assert.That(eeg.Position, Is.EqualTo(paused));
            Assert.That(Target(Right), Is.EqualTo(pose));
            Assert.That(eeg.Play(), Is.True);
            yield return Until(paused + 0.1);
            Assert.That(eeg.Restart(), Is.True);
            Assert.That(eeg.Position, Is.Zero);
            yield return Until(0.05);
            Assert.That(eeg.Current, Is.Null);
            Assert.That(eeg.LoadFile(S002.Replace("predictions", "truth")), Is.False);
            Assert.That(eeg.LogDirectory, Is.Null);
            Assert.That(eeg.Recording, Is.Null);
            Assert.That(eeg.Play(), Is.False);
            Assert.That(lab.EegOwnsRightFingers, Is.False);
            Assert.That(eeg.LoadFile(S002), Is.True);
            Assert.That(eeg.Play(), Is.True);
            yield return Until(0.10);
            eeg.SendMessage("OnApplicationFocus", false);
            Assert.That(eeg.HasControl, Is.False);
            Assert.That(eeg.Play(), Is.True);
            yield return Until(0.10);
            eeg.enabled = false;
            Assert.That(lab.EegOwnsRightFingers, Is.False);
            eeg.enabled = true;
            Assert.That(eeg.Play(), Is.True);
            yield return Until(0.10);
            var old = lab.ManualArms;
            lab.ResetLab();
            Assert.That(lab.ManualArms, Is.Not.SameAs(old));
            yield return new WaitForSeconds(0.5f);
            Assert.That(eeg.HasControl || eeg.Waiting, Is.False);
            Assert.That(lab.TrySetManualGripPose(Right, 405, null), Is.True);
        }

        [UnityTest]
        public IEnumerator ThreeClassExpiryAndAutoRelease()
        {
            yield return Manual();
            var baseline = Target(Right);
            var hand = lab.contactDriver.ActiveGraspHost.GetHand(Right);
            var open = PoseLibrary.OpenPose(hand);
            var fist = PoseLibrary.FistPose(hand);
            string file = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N") + ".jsonl");
            try
            {
                string[] actions = { "OPEN", "REST", "CLOSE" };
                File.WriteAllLines(file, actions.Select((a, i) =>
                    "{\"schema\":\"eeg-hand/1\",\"dataset\":\"Fixture\",\"source\":\"prediction\",\"subject\":\"S02\"," +
                    "\"session\":\"ME\",\"run\":9,\"side\":\"R\",\"mode\":\"class\",\"score\":0.2," +
                    $"\"trial_id\":\"t{i}\",\"seq\":{i+1},\"time_s\":{i},\"duration_s\":0.5,\"action\":\"{a}\"}}"));
                Assert.That(eeg.LoadFile(file), Is.True, eeg.Status);
                foreach (float rate in new[] { 0.5f, 1f, 2f })
                {
                    eeg.Speed = rate;
                    Assert.That(eeg.Play(), Is.True, eeg.Status);
                    for (int i = 0; i < actions.Length; i++)
                    {
                        yield return Until(i + 0.15);
                        Assert.That(eeg.Current.Action, Is.EqualTo(actions[i]));
                        Assert.That(Target(Right), Is.EqualTo(PoseLibrary.Lerp(open, fist, i * 0.5f)).Within(1e-5f));
                        if (i == 2) break;
                        yield return Until(i + 0.65);
                        Assert.That(eeg.Current, Is.Null);
                        Assert.That(Target(Right), Is.EqualTo(baseline));
                    }
                    yield return new WaitForSeconds(0.90f);
                    Assert.That(eeg.HasControl, Is.False, eeg.Status);
                    Assert.That(Target(Right), Is.EqualTo(baseline));
                    Assert.That(eeg.Position, Is.EqualTo(2.5));
                    SaveTrace("fixture-" + (int)(rate * 100));
                }
            }
            finally { File.Delete(file); }
        }

        [UnityTest]
        public IEnumerator FiveIsolatedTargetsUseOnlyTheirOwnFlexionChannels()
        {
            yield return Manual();
            var baseline = Target(Right);
            var left = Target(SeatedHandSide.Left);
            var hand = lab.contactDriver.ActiveGraspHost.GetHand(Right);
            var open = PoseLibrary.OpenPose(hand);
            var fist = PoseLibrary.FistPose(hand);
            string path = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N") + ".jsonl");
            try
            {
                File.WriteAllLines(path, Enumerable.Range(0, 5).Select(digit =>
                    "{\"schema\":\"eeg-hand/1\",\"dataset\":\"Fixture\",\"source\":\"prediction\",\"subject\":\"S02\"," +
                    "\"session\":\"ME\",\"run\":9,\"side\":\"R\",\"mode\":\"fingers\",\"trial_id\":\"isolation\"," +
                    $"\"seq\":{digit+1},\"time_s\":{digit},\"duration_s\":0.75,\"values\":[" +
                    string.Join(",", Enumerable.Range(0, 5).Select(i => i == digit ? "1" : "0")) + "]}"));
                Assert.That(eeg.LoadFile(path), Is.True, eeg.Status);
                Assert.That(eeg.Play(), Is.True, eeg.Status);
                for (int digit = 0; digit < 5; digit++)
                {
                    yield return Until(digit + 0.60);
                    Assert.That(eeg.Current?.Seq, Is.EqualTo(digit + 1));
                    var requested = Target(Right);
                    bool changed = false;
                    for (int i = 0; i < requested.Length; i++)
                    {
                        float expected = i / 4 == digit && i % 4 != 3 ? fist[i] : open[i];
                        Assert.That(requested[i], Is.EqualTo(expected).Within(1e-5f), $"digit {digit}, control {i}");
                        changed |= Mathf.Abs(requested[i] - open[i]) > 1e-4f;
                    }
                    Assert.That(changed, Is.True, $"No flexion on digit {digit}");
                    Assert.That(Target(SeatedHandSide.Left), Is.EqualTo(left));
                    Assert.That(lab.executor.ActiveBindingCount, Is.Zero);
                }
                yield return new WaitForSeconds(0.5f);
                Assert.That(eeg.HasControl, Is.False);
                Assert.That(Target(Right), Is.EqualTo(baseline));
                SaveTrace("isolated-fingers");
            }
            finally { File.Delete(path); }
        }

        // Two full runs can exceed the runner's default three-minute wall-clock
        // timeout. Each run still has its own watchdog and per-step assertions.
        [UnityTest, Timeout(1800000)]
        public IEnumerator HeldOutRunsUsePredictionFilesAlone()
        {
            string root = Option("-eegRuns");
            if (string.IsNullOrEmpty(root)) Assert.Ignore("Supply -eegRuns with the prediction results directory");
            yield return Manual();
            var baseline = Target(Right);
            string rate = Option("-eegSpeed") ?? "1";
            Assert.That(rate == "0.5" || rate == "1" || rate == "2", Is.True, "Invalid -eegSpeed");
            eeg.Speed = rate == "2" ? 2f : rate == "0.5" ? 0.5f : 1f;
            string selected = Option("-eegSession");
            Assert.That(selected == null || selected == "ME" || selected == "MI", Is.True);
            // Let the test runner process several real fixed steps per display frame.
            // Preserve the original step size, route and source timestamps.
            float previousScale = Time.timeScale;
            try
            {
                Time.timeScale = 5;
                foreach (string session in selected == null ? new[] { "ME", "MI" } : new[] { selected })
                    yield return ReplaySession(root, session, baseline);
            }
            finally { Time.timeScale = previousScale; }
        }

        IEnumerator ReplaySession(string root, string session, float[] baseline)
        {
            string mode = Option("-eegMode") ?? "class";
            string dataset = Option("-eegDataset") ?? "Ofner2017";
            bool ecog = dataset == "MillerECoG";
            bool digit = dataset == "LeeUHD";
            Assert.That(dataset == "Ofner2017" || ((ecog || digit) && mode == "fingers" && session == "ME"), Is.True);
            Assert.That(mode == "class" || ((mode == "grip" || mode == "fingers") && session == "ME"), Is.True);
            var left = Target(SeatedHandSide.Left);
            var hand = lab.contactDriver.ActiveGraspHost.GetHand(Right);
            var open = PoseLibrary.OpenPose(hand);
            var fist = PoseLibrary.FistPose(hand);
            var runs = ecog ? new[] { "R01" } : digit && Option("-eegPilot") == "1"
                ? new[] { "R02" } : digit && Option("-eegDevelopment") == "1"
                ? new[] { "R07" } : new[] { "R09", "R10" };
            foreach (string run in runs)
            {
                var path = Path.Combine(ecog || digit ? root : Path.Combine(root, session), "predictions", run + ".jsonl");
                Assert.That(eeg.LoadFile(path), Is.True, eeg.Status);
                Assert.That(eeg.Recording.Dataset, Is.EqualTo(dataset));
                Assert.That(eeg.Recording.IsEcog, Is.EqualTo(ecog));
                if (ecog)
                {
                    Assert.That(eeg.Recording.Subject, Is.EqualTo("bp"));
                    Assert.That(eeg.Recording.Count, Is.EqualTo(30 * 16));
                }
                else if (digit)
                {
                    Assert.That(eeg.Recording.IsDigitCommand, Is.True);
                    Assert.That(eeg.Recording.Subject, Is.EqualTo("S2"));
                    Assert.That(eeg.Recording.Count, Is.EqualTo(25 * 3));
                }
                else Assert.That(eeg.Recording.Subject, Is.EqualTo("S02"));
                Assert.That(eeg.Recording.Session, Is.EqualTo(session));
                Assert.That(eeg.Recording.Run, Is.EqualTo(run));
                Assert.That(eeg.Recording.Mode, Is.EqualTo(mode));
                Assert.That(eeg.Play(), Is.True, eeg.Status);
                int seen = 0;
                EegDecision last = null;
                double timeout = Time.realtimeSinceStartupAsDouble + 900;
                while ((eeg.Waiting || eeg.HasControl) && Time.realtimeSinceStartupAsDouble < timeout)
                {
                    yield return new WaitForFixedUpdate();
                    if (eeg.Current == null || eeg.Current == last) continue;
                    last = eeg.Current;
                    Assert.That(last, Is.SameAs(eeg.Recording.Decisions[seen++]));
                    float grip = mode == "grip" ? (float)last.Grip :
                        last.Action == "OPEN" ? 0 : last.Action == "CLOSE" ? 1 : 0.5f;
                    if (mode != "class")
                    {
                        Assert.That(last.Action, Is.EqualTo(mode == "grip" ? "GRIP" : "FINGERS"));
                        Assert.That(last.Score, Is.EqualTo(-1d));
                        Assert.That(last.Duration, Is.EqualTo(digit ? (last.Seq % 3 == 2 ? 1d : 0.5d) : 0.125d));
                    }
                    Assert.That(Target(SeatedHandSide.Left), Is.EqualTo(left));
                    Assert.That(lab.executor.ActiveBindingCount, Is.Zero);
                    var expected = PoseLibrary.Lerp(open, fist, grip);
                    if (mode == "fingers")
                    {
                        Assert.That(last.Fingers, Has.Length.EqualTo(5));
                        for (int i = 0; i < 20; i++)
                            expected[i] = i % 4 == 3 ? open[i] :
                                Mathf.Lerp(open[i], fist[i], (float)last.Fingers[i / 4]);
                    }
                    Assert.That(Target(Right), Is.EqualTo(expected).Within(1e-5f));
                    Assert.That(eeg.Position - last.Time, Is.InRange(0d, eeg.Speed * Time.fixedDeltaTime + 1e-5));
                }
                Assert.That(seen, Is.EqualTo(eeg.Recording.Count), eeg.Status);
                Assert.That(eeg.Position, Is.EqualTo(eeg.Recording.Duration));
                Assert.That(eeg.HasControl, Is.False);
                Assert.That(Target(Right), Is.EqualTo(baseline));
                SaveTrace((ecog || digit ? dataset : session) + "-" + run);
            }
        }

        internal static string Option(string key)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, key);
            return i < 0 || i + 1 >= args.Length ? null : args[i + 1];
        }

        void SaveTrace(string name) => CopyTrace(eeg, name);

        internal static void CopyTrace(EegHandPlayback eeg, string name)
        {
            string folder = Option("-eegEvidence");
            if (string.IsNullOrEmpty(folder)) return;
            var destination = Directory.CreateDirectory(Path.Combine(folder, name));
            foreach (string file in new[] { "session.json", "control_trace.jsonl" })
                File.Copy(Path.Combine(eeg.LogDirectory, file), Path.Combine(destination.FullName, file), true);
        }

        void Capture(string name)
        {
            string folder = Option("-eegEvidence");
            if (string.IsNullOrEmpty(folder)) return;
            Directory.CreateDirectory(folder);
            var camera = lab.experimentCamera;
            const int width = 1440, height = 810;
            var surface = RenderTexture.GetTemporary(width, height, 24);
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            var old = camera.targetTexture;
            try
            {
                camera.targetTexture = surface;
                camera.Render();
                RenderTexture.active = surface;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = old;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(surface);
                UnityEngine.Object.Destroy(image);
            }
        }
    }
}
#endif
