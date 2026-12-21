using System;
using System.Linq;

namespace Neuralife.Sdk
{
    /// Value projections. Host code retains ownership of device SDKs and all subscriptions.
    public static class Adapters
    {
        private static readonly string[] Fingers = { "thumb", "index", "middle", "ring", "little" };
        private static readonly string[] Joints = { "littleMcp", "ringMcp", "middleMcp", "middleSpread",
            "indexMcp", "indexSpread", "littlePip", "ringPip", "middlePip", "indexPip",
            "thumbSpread", "thumbMcp", "thumbDip" };
        private static readonly double[] Min = {90,90,90,-15,90,-15,105,105,105,105,65,125,150};
        private static readonly double[] Max = {165,165,165,15,165,15,190,190,190,190,175,160,204};
        private static readonly string[] Ray = { "originX", "originY", "originZ", "dirX", "dirY", "dirZ" };
        private static readonly string[] Confidence = { "confidence" };
        private static readonly string[] Events = { "GraspAcquired","GraspMaintained","GraspReleased",
            "GraspCancelled","HandoverPending","HandoverCompleted","HandoverAborted" };

        internal static bool IsHand(string h) => h == "left" || h == "right";

        // sampleTime is in session seconds. Source clocks never get compared to the host clock.
        public static Frame Original(Frame envelope, string source, string nature, bool? assisted,
            string version, string rawClock, double rawTime, string rawUnit, long? rawSeq = null)
        {
            var f = envelope.Copy();
            f.source = source;
            f.nature = nature;
            f.assisted = assisted;
            f.deviceVersion = version;
            f.rawClock = rawClock;
            f.rawTime = rawTime;
            f.rawUnit = rawUnit;
            f.rawSeq = rawSeq;
            return f;
        }

        // An anchor pair must come from the host. Receipt time is not a synchronization point.
        public static double ToSessionSeconds(double raw, string unit, double rawAnchor, double sessionAnchor)
        {
            double scale = unit == "s" ? 1 : unit == "ms" ? .001 : unit == "us" ? .000001 : double.NaN;
            var result = sessionAnchor + (raw - rawAnchor) * scale;
            if (!Wire.Finite(result) || raw < 0 || rawAnchor < 0 || sessionAnchor < 0 || result < 0)
                throw new ArgumentException("bad_clock_mapping");
            return result;
        }

        private static Frame Vector(Frame header, string device, string units, string basis,
            string[] names, double[] values)
        {
            var f = header.Copy();
            f.device = device;
            f.layer = "input";
            f.units = units;
            f.space = basis;
            f.channels = (string[])names.Clone();
            f.values = (double[])values?.Clone();
            return f;
        }

        public static Frame Glove(Frame header, double[] bends, string unit, int mask,
            int epoch, bool mirror, string fault, double? receivedS = null)
        {
            var f = Vector(header, "glove", unit, "anatomical", Fingers, bends);
            f.epoch = epoch;
            f.mirrored = mirror;
            f.rawReceived = receivedS;
            if (mask != 31 || !string.IsNullOrEmpty(fault)) f.validity = "invalid";
            return f;
        }

        public static Frame Gaze(Frame header, string profile, double[] worldRay, bool tracked, bool valid)
        {
            var f = Vector(header, "gaze", "m,m,m,1,1,1", "unity-world", Ray, worldRay);
            f.profile = profile;
            f.headTracked = tracked;
            if (!valid) f.validity = "invalid";
            return f;
        }

        public static Frame Eeg(Frame header, int schema, string modality, int classId,
            double confidence, int epoch)
        {
            var f = Vector(header, "eeg", "probability", "decoder", Confidence, new[] { confidence });
            f.classId = classId;
            f.epoch = epoch;
            f.profile = modality;
            if (schema != 1) f.validity = "invalid";
            return f;
        }

        // Only decoded receive-side feedback, no targets, bus handles or write path.
        public static Frame Feedback(Frame header, string device, string unit, double[] measured,
            string kind, bool isReceive, bool independent)
        {
            var f = Vector(header, device, unit, device == "rh5" ? "rh5-absolute" : "anatomical",
                device == "rh5" ? Joints : Fingers, measured);
            f.layer = "execution";
            f.profile = kind;
            if (!independent || !isReceive || (kind != "FIXTURE" && kind != "MEASURED" && kind != "CANDIDATE"))
                f.validity = "invalid";
            return f;
        }

        public static Frame Grasp(Frame header, string transition, int objectId, bool hasOwner)
        {
            var f = header.Copy();
            f.device = "virtualHand";
            f.layer = "grasp";
            f.profile = transition;
            f.objectId = objectId;
            f.hasOwner = hasOwner;
            f.units = "event";
            return f;
        }

        private static string CheckVector(Frame f, string unit, string basis, string[] names)
        {
            if (f.units != unit) return "wrong_units";
            if (f.space != basis || f.channels == null || !names.SequenceEqual(f.channels)) return "bad_channels";
            if (f.values == null || f.values.Length != names.Length || !f.values.All(Wire.Finite))
                return "bad_vector";
            return "";
        }

        internal static string Check(Frame f, Frame prior)
        {
            if (f.device != "gaze" && f.headTracked.HasValue ||
                f.device != "eeg" && f.classId.HasValue ||
                (f.device != "glove" || f.layer != "input") && f.mirrored.HasValue)
                return "bad_layer";
            if (f.mode != "readOnly" || f.command != null || f.task.HasValue) return "read_only";
            if (f.profile != null && !Wire.Token(f.profile)) return "bad_profile";
            if (f.source != "history" && f.source != "simulated" && f.source != "live") return "bad_source";
            if ((f.nature != "measured" && f.nature != "estimated" && f.nature != "preset") ||
                (f.source == "simulated" && f.nature == "measured")) return "bad_nature";
            if (!Wire.Token(f.rawClock) || !f.rawTime.HasValue || !Wire.Finite(f.rawTime.Value) ||
                f.rawTime < 0 || (f.rawUnit != "s" && f.rawUnit != "ms" && f.rawUnit != "us") ||
                f.rawSeq < 0 || f.epoch < 0 ||
                (f.rawReceived is double received && (!Wire.Finite(received) || received < 0))) return "bad_origin";
            if (prior != null)
            {
                if (prior.source != f.source || prior.rawClock != f.rawClock || prior.rawUnit != f.rawUnit ||
                    prior.deviceVersion != f.deviceVersion || prior.epoch != f.epoch || prior.nature != f.nature ||
                    prior.rawSeq.HasValue != f.rawSeq.HasValue ||
                    (f.device != "virtualHand" && prior.profile != f.profile)) return "restart_required";
                if (f.rawTime < prior.rawTime || (f.rawSeq.HasValue ? f.rawSeq <= prior.rawSeq : f.rawTime == prior.rawTime))
                    return "bad_origin_order";
            }
            if (f.device == "virtualHand")
            {
                if (f.layer != "grasp" || f.units != "event" || !(f.objectId > 0) || !f.hasOwner.HasValue ||
                    !Events.Contains(f.profile) || f.values != null || f.channels != null || f.space != null ||
                    (f.hasOwner.Value ? !IsHand(f.hand) : f.hand != "none")) return "bad_grasp";
                return "";
            }
            if (f.hasOwner.HasValue || f.objectId.HasValue) return "bad_layer";
            if (f.device == "gaze")
            {
                if (f.layer != "input" || f.hand != "none" || !f.headTracked.HasValue ||
                    (f.profile != "OpenXREye" && f.profile != "HeadDirection" && f.profile != "SimulatedMouse") ||
                    (f.profile == "SimulatedMouse" && (f.source == "live" || f.nature != "preset")) ||
                    (f.profile == "HeadDirection" && (!f.headTracked.Value || f.nature == "measured")))
                    return "bad_gaze";
                var err = CheckVector(f, "m,m,m,1,1,1", "unity-world", Ray);
                if (err != "") return err;
                return Math.Abs(f.values.Skip(3).Sum(x => x*x) - 1) > .01 ? "bad_direction" : "";
            }
            if (f.device == "eeg")
            {
                if (f.layer != "input" || (f.hand != "none" && !IsHand(f.hand)) ||
                    !new[] { "MI","ME","MA","AO" }.Contains(f.profile) ||
                    !(f.classId >= 0) || !f.epoch.HasValue || f.nature == "measured") return "bad_eeg";
                var err = CheckVector(f, "probability", "decoder", Confidence);
                if (err != "") return err;
                return f.values[0] < 0 || f.values[0] > 1 ? "out_of_range" : "";
            }
            if (!IsHand(f.hand)) return "bad_hand";
            if (f.layer == "execution")
            {
                if (f.profile != "MEASURED" && f.profile != "FIXTURE" && f.profile != "CANDIDATE")
                    return "bad_feedback";
                if ((f.profile == "MEASURED") != (f.nature == "measured") ||
                    (f.profile == "FIXTURE" && f.source == "live")) return "bad_nature";
            }
            if (f.device == "glove")
            {
                if (f.layer != "execution" && (f.layer != "input" || !f.epoch.HasValue ||
                    !f.mirrored.HasValue)) return "bad_glove";
                var err = CheckVector(f, f.layer == "input" ? "normalized" : "bend01", "anatomical", Fingers);
                if (err != "") return err;
                return f.values.Any(x => x < 0 || x > 1) ? "out_of_range" : "";
            }
            if (f.device != "rh5" || f.layer != "execution") return "unknown_device";
            string error = CheckVector(f, "deg", "rh5-absolute", Joints);
            if (error != "") return error;
            for (int i = 0; i < Joints.Length; i++)
                if (f.values[i] < Min[i] || f.values[i] > Max[i]) return "out_of_range";
            return "";
        }
    }
}
