// Optional host-side bindings. Include this file in an assembly that already references
// the source API and Neuralife.Sdk. Enable only the relevant SDK04_* symbol per host.
using System;
using Neuralife.Sdk;
#if SDK04_GLOVE
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;
#endif
#if SDK04_GAZE
using Neuralife.EyeTracking;
#endif
#if SDK04_EEG
using Neuralife.VirtualHand.Intent;
#endif
#if SDK04_GRASP
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
#endif

namespace Neuralife.Integration
{
    public sealed class HostBindings
    {
        private readonly LocalLab lab;
        private readonly string source, rawClock, sessionId;
        private bool IsCurrent => lab.ReadState().sessionId == sessionId;
        private readonly double rawAnchor, hostAnchor;
        private long next;

        // The caller provides a verified pair of timestamps referring to the same instant.
        public HostBindings(LocalLab lab, string source, string rawClock,
            double rawSeconds, double hostSeconds, long firstSequence = 0)
        {
            this.lab = lab;
            sessionId = lab.ReadState().sessionId ?? throw new InvalidOperationException("stopped");
            this.source = source;
            this.rawClock = rawClock;
            rawAnchor = rawSeconds;
            hostAnchor = hostSeconds;
            next = firstSequence;
        }

        private Frame Input(double seconds, string hand, string version, string nature,
            bool? assisted, long? rawSeq = null)
        {
            var f = lab.NewFrame(next++, hand);
            f.sampleTime = Adapters.ToSessionSeconds(seconds, "s", rawAnchor, hostAnchor);
            return Adapters.Original(f, source, nature, assisted, version, rawClock, seconds, "s", rawSeq);
        }

#if SDK04_GLOVE
        // No Connect, Disconnect or write to the underlying device.
        public string Poll(IGloveDataSource stream, SeatedHandSide side, double timeS, string version)
        {
            if (!IsCurrent) return "old_session";
            if (stream == null || !stream.IsConnected) return "missing_device";
            if (side != SeatedHandSide.Left && side != SeatedHandSide.Right) return "bad_hand";
            if (!stream.TryReadFrame(side, timeS, out var g)) return "no_new_frame";
            if (g == null || g.Hand != side || !g.Sane() || g.Role != "input") return "invalid_sample";
            var nature = g.Provenance == GloveProvenance.Assisted ? g.Origin : g.Provenance;
            if (nature == GloveProvenance.Assisted) return "unknown_origin";
            var f = Input(g.TimeS, side == SeatedHandSide.Left ? "left" : "right", version,
                nature.ToString().ToLowerInvariant(), g.Provenance == GloveProvenance.Assisted, g.Sequence);
            return lab.Observe(Adapters.Glove(f, Array.ConvertAll(g.Bend, x => (double)x), g.Unit,
                g.ValidMask, g.Epoch, g.Mirror, g.Fault, g.ReceivedS));
        }
#endif

#if SDK04_GAZE
        public string ObserveGaze(GazeFrame g, string version)
        {
            if (!IsCurrent) return "old_session";
            if (!g.Valid) return "invalid_sample";
            var nature = g.Source == GazeSource.OpenXREye ? "measured" :
                g.Source == GazeSource.HeadDirection ? "estimated" : "preset";
            var f = Input(g.Time, "none", version, nature, null);
            var o = g.Ray.origin;
            var d = g.Ray.direction;
            return lab.Observe(Adapters.Gaze(f, g.Source.ToString(),
                new double[] {o.x,o.y,o.z,d.x,d.y,d.z}, g.HeadTracked, g.Valid));
        }
#endif

#if SDK04_EEG
        public string ObserveEeg(IntentPacket p)
        {
            if (!IsCurrent) return "old_session";
            if (p.ValidateSchema() != IntentRefusalCode.None || p.ModalityLabel != IntentPacket.SignalLabelEeg)
                return "invalid_eeg";
            var f = Input(p.Time,"none",p.DecoderVersion,"estimated",null);
            return lab.Observe(Adapters.Eeg(f,p.Schema,p.Modality.ToString(),p.ClassId,
                p.Confidence,p.CalibrationEpoch));
        }
#endif

#if SDK04_GRASP
        public Action Subscribe(BimanualGraspCoordinator coordinator, string version, Action<string> rejected)
        {
            if (!IsCurrent) throw new InvalidOperationException("old_session");
            void Observe(GraspTransition g)
            {
                if (!IsCurrent) { rejected("old_session"); return; }
                if (g.TransitionSequence > long.MaxValue ||
                    (g.HasOwner && g.OwnerHand != FingerContactHand.Left && g.OwnerHand != FingerContactHand.Right))
                { rejected("bad_grasp"); return; }
                var hand = !g.HasOwner ? "none" : g.OwnerHand == FingerContactHand.Left ? "left" : "right";
                var f = Input(g.Time,hand,version,"estimated",null,(long)g.TransitionSequence);
                string reason = lab.Observe(Adapters.Grasp(f,g.Type.ToString(),g.ObjectId,g.HasOwner));
                if (reason != "") rejected(reason);
            }
            coordinator.TransitionEmitted += Observe;
            return () => coordinator.TransitionEmitted -= Observe;
        }
#endif

        // Tools/R2/feedback.py decoded rows only. The caller confirms a single source clock.
        public string Feedback(string device, string hand, string version, string kind,
            string unit, string clock, double rx, long seq, double[] measured,
            bool isRx, bool independent, string candidateNature = null)
        {
            if (!IsCurrent) return "old_session";
            if (clock != rawClock) return "wrong_clock";
            var nature = kind == "MEASURED" ? "measured" : kind == "FIXTURE" ? "preset" : candidateNature;
            if (nature == null) return "unknown_origin";
            return lab.Observe(Adapters.Feedback(Input(rx, hand, version, nature, null, seq),
                device, unit, measured, kind, isRx, independent));
        }
    }
}
