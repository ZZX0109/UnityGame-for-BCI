using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Serialize synchronously while the route's live buffers still describe this step.
    internal sealed class EegSessionTrace : IDisposable
    {
        [Serializable]
        sealed class Session
        {
            public string source, side = "R", mapping = "right-hand/1";
            public string clock = "Unity FixedUpdate, seconds from run origin";
            public string dataset, subject, session, run, mode, file, sha256, model, revision, unity, endReason;
            public float speed, fixedDeltaTime, openGrip, restGrip, closeGrip;
            public float[] initial20, open20, fist20;
            public int available, received, submitted, applied, skipped, rejected;
            public bool restored;
        }

        [Serializable]
        sealed class Sample
        {
            public string kind, action, trial_id, reason;
            public long step, revision;
            public int seq, line, bindings;
            public double time_s, duration_s, score, grip, playback_s, delay_s, fixed_s;
            public double[] fingers;
            public float[] requested20, applied20;
            public bool targetAccepted, routed, tableLimited, held, paused;
            public bool contactObserved;
            public int closestObject;
            public float skinClearanceM;
            public float maxDifference;
            public Vector3 wristPosition;
            public Quaternion wristRotation;
        }

        readonly Session info;
        readonly StreamWriter writer;
        readonly Sample sample = new Sample { applied20 = new float[20] };
        public readonly string Folder;

        public EegSessionTrace(string file, EegRecording data, HandRigDriver hand,
            float speed, Vector3 grips, float[] initial, float[] open, float[] fist)
        {
            Folder = Path.Combine(Application.persistentDataPath, "EEGHand",
                DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff") + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Folder);
            info = new Session {
                source = data.IsEcog ? "ECOG_OFFLINE_PREDICTION" :
                    data.IsDigitCommand ? "EEG_DIGIT_COMMAND" : "EEG_OFFLINE_PREDICTION",
                dataset = data.Dataset, subject = data.Subject, session = data.Session,
                run = data.Run, mode = data.Mode, file = Path.GetFileName(file), sha256 = data.Sha256,
                available = data.Count, initial20 = initial, open20 = open, fist20 = fist,
                model = hand.nativeProfile ? hand.nativeProfile.name : hand.name,
                revision = Revision(), unity = Application.unityVersion,
                speed = speed, fixedDeltaTime = Time.fixedDeltaTime,
                openGrip = grips.x, restGrip = grips.y, closeGrip = grips.z, endReason = "active"
            };
            Save();
            writer = new StreamWriter(Path.Combine(Folder, "control_trace.jsonl"), false, new UTF8Encoding(false));
        }

        static string Revision()
        {
#if UNITY_EDITOR
            try
            {
                string git = Path.Combine(Application.dataPath, "..", ".git");
                string head = File.ReadAllText(Path.Combine(git, "HEAD")).Trim();
                return head.StartsWith("ref: ", StringComparison.Ordinal)
                    ? File.ReadAllText(Path.Combine(git, head.Substring(5))).Trim() : head;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
#endif
            return Application.buildGUID;
        }

        public void Write(string kind, EegDecision row, EegTimeline clock, long step,
            float[] request, bool accepted, bool routed, PhysicalGraspLabDriver lab,
            HandRigDriver hand, bool paused, string reason = "")
        {
            var s = sample;
            s.kind = kind;
            s.reason = reason;
            s.step = step;
            s.seq = row?.Seq ?? 0;
            s.line = row?.Line ?? 0;
            s.trial_id = row?.TrialId ?? "";
            s.action = row?.Action ?? "NO_DATA";
            s.time_s = row?.Time ?? -1;
            s.duration_s = row?.Duration ?? 0;
            s.score = row?.Score ?? -1;
            s.grip = row?.Grip ?? -1;
            s.fingers = row?.Fingers;
            s.playback_s = clock.Position;
            s.delay_s = row == null || kind == "sample" ? 0 : clock.Position - row.Time;
            s.fixed_s = Time.fixedTimeAsDouble;
            s.paused = paused;
            s.targetAccepted = accepted;
            s.routed = routed;
            s.requested20 = request;
            s.maxDifference = 0;
            var arms = lab.ManualArms;
            s.revision = arms.RightFrame.revision;
            s.wristPosition = arms.bodyController.rightWrist.position;
            s.wristRotation = arms.bodyController.rightWrist.rotation;
            s.tableLimited = arms.IsGraspTableLimited(SeatedHandSide.Right);
            s.bindings = lab.executor.ActiveBindingCount;
            s.held = lab.HasGrasp;
            s.contactObserved = lab.TryReadRightClearance(out s.closestObject, out s.skinClearanceM);
            Array.Copy(hand.LastControls, s.applied20, 20);
            if (request != null)
                for (int i = 0; i < 20; i++)
                    s.maxDifference = Mathf.Max(s.maxDifference, Mathf.Abs(request[i] - s.applied20[i]));
            writer.WriteLine(JsonUtility.ToJson(s));
            if (kind != "sample" || paused || step % 25 == 0) writer.Flush();
            if (row != null && kind == "submit" && accepted) info.submitted++;
            if (row != null && kind == "applied" && routed) info.applied++;
            if (kind == "rejected") info.rejected++;
        }

        public void Finish(EegTimeline clock, string reason, bool restored)
        {
            info.received = clock.ReceivedCount;
            info.skipped = clock.SkippedCount;
            info.endReason = reason;
            info.restored = restored;
            writer.Flush();
            Save();
        }

        void Save() => File.WriteAllText(Path.Combine(Folder, "session.json"),
            JsonUtility.ToJson(info, true), new UTF8Encoding(false));

        public void Dispose() => writer.Dispose();
    }
}
