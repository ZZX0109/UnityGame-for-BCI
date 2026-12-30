using System;
using System.IO;
using Neuralife.VirtualHand.Tracking;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    // Explicit joint IDs: the storage index is not the XRHandJointID value.
    // Publish at most once per side per observation. Loss starts a fresh epoch,
    // including when just one wrist disappears. Never synthesize a missing hand.
    internal sealed class DailyInput : ITrackedJointEpochSource
    {
        public double Timestamp { get; private set; }
        // Offline pairs share a validated timestamp even when joint routing
        // rejects one hand. This is a UI clock, never a new contact sample.
        internal double PairTime => frames[0].UpdatedAt;
        public bool IsRunning { get; set; }
        public string TrackingOriginId => "Game04/TrackingSpace";
        public string InputSource { get; }
        readonly BareHandJointFrame[] frames;
        readonly long[] epochs = { 1, 1 };
        readonly double[] last = { -1, -1 };
        readonly bool[] present = new bool[2];
        readonly long[] observedInterruptions = new long[2];

        public DailyInput(BareHandJointFrame left, BareHandJointFrame right, bool replay)
        {
            frames = new[] {left, right};
            InputSource = replay ? "replay" : "device";
        }

        // UI only. Read the original frame at cancellation, before the next
        // update. Never feed a partial observation back into the joint router.
        internal string TrackingIssue(int side)
        {
            var f=frames[side];
            if(!IsRunning)return "追踪暂停";
            if(f.ValidJointCount==BareHandJointFrame.JointCount)return null;
            if(f.ValidJointCount==0)return "整手失追";
            if(!f.IsTracked)return "腕部失追";
            switch(DailyInteraction.DigitMask(DailyInteraction.JointMask(f)))
            {
                case 30:return "拇指缺失";
                case 29:return "食指缺失";
                case 27:return "中指缺失";
                case 23:return "无名指缺失";
                case 15:return "小指缺失";
                default:return "关节缺失";
            }
        }

        public long GetSourceEpoch(SeatedHandSide side) => epochs[side == SeatedHandSide.Left ? 0 : 1];

        public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
        {
            samples = null;
            int i = side == SeatedHandSide.Left ? 0 : 1;
            var f = frames[i];
            bool ready = IsRunning && f.IsTracked && f.ValidJointCount == BareHandJointFrame.JointCount;
            if (present[i] && (!ready || observedInterruptions[i] != f.Interruptions))
            {
                epochs[i]++;
                present[i] = false;
            }
            observedInterruptions[i] = f.Interruptions;
            if (!ready) return false;
            if (!(f.UpdatedAt > last[i]) || double.IsInfinity(f.UpdatedAt)) return false;
            Timestamp = last[i] = f.UpdatedAt;
            present[i] = true;
            samples = new TrackedJointSample[BareHandJointFrame.JointCount];
            for (int j = 0; j < samples.Length; ++j)
            {
                var id = XRHandJointIDUtility.FromIndex(j);
                samples[j].JointId = (int)id;
                samples[j].IsValid = f.TryGetJoint(id, out samples[j].Pose);
            }
            return true;
        }

        internal static bool ReadPair(TextReader reader, BareHandJointFrame left,
                                      BareHandJointFrame right, out Pose head,
                                      StreamTime.ManualHandStreamClock clock = null)
        {
            head = default;
            string a = reader.ReadLine(), b = reader.ReadLine();
            if (a == null && b == null) return false;
            if (b == null) throw new InvalidDataException("Incomplete hand pair");
            var l = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(a);
            var r = JsonUtility.FromJson<BareHandDualArmRig.ContactFrame>(b);
            if (l == null || r == null || l.side != "Left" || r.side != "Right" ||
                l.frame != r.frame || l.time != r.time || l.time < 0 || !DailyGripGuard.Finite(l.time) ||
                l.time <= left.UpdatedAt || !Valid(l) || !Valid(r))
                throw new InvalidDataException("Mismatched or non-monotone hand pair");
            head = l.head;
            float norm = Quaternion.Dot(head.rotation,head.rotation);
            if (!(head.position.sqrMagnitude < float.PositiveInfinity && norm > 1e-8f && norm < float.PositiveInfinity))
                throw new InvalidDataException("Invalid head pose");
            head.rotation = Quaternion.Normalize(head.rotation);
            // Advance only on a validated pair and before the provider polls.
            // Use the raw interval, never the clamped display interval.
            clock?.Advance(l.time);
            Load(l, left);
            Load(r, right);
            return true;
        }

        static bool Valid(BareHandDualArmRig.ContactFrame f) =>
            f.valid?.Length == BareHandJointFrame.JointCount && f.tracked?.Length == BareHandJointFrame.JointCount;

        static void Load(BareHandDualArmRig.ContactFrame sample, BareHandJointFrame f)
        {
            f.BeginFrame(sample.time);
            for (int i=0; i<sample.valid.Length; ++i)
                if (sample.valid[i]) f.SetJoint(XRHandJointIDUtility.FromIndex(i), sample.tracked[i]);
        }
    }
}
