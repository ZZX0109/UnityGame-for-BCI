using UnityEngine;

namespace Neuralife.G2
{
    // Necessary condition for returning a released RH5 hand to its original
    // wrist translation. A clear palm alone does not prove a feasible path.
    public readonly struct WrapReturnCheck
    {
        public readonly bool Known;
        public readonly int Pad;
        public readonly float GapM;
        public bool Blocked => Known && GapM < -ContactGeometry.Touch;
        public bool PalmClear => Known && GapM >= 0f;

        WrapReturnCheck(int pad, float gap)
        {
            Known = true;
            Pad = pad;
            GapM = gap;
        }

        public static WrapReturnCheck Measure(Row row)
        {
            if (row == null || row.setup == null || row.input == null ||
                row.target == null || !row.target.valid || row.motion == null ||
                row.feedback == null || !string.IsNullOrEmpty(row.boundary)) return default;
            var s = row.setup;
            var f = row.feedback;
            var m = row.motion;
            if (!ContactGeometry.Wrap(s) || !MotionFrame.Legal(s) || s.offline ||
                !float.IsFinite(s.wrapYaw) || !float.IsFinite(s.wrapOffset) ||
                !f.valid || f.source != "SIM" || !double.IsFinite(f.stamp) ||
                f.stamp != row.input.time || f.contacts == null || f.contacts.Length < 8 ||
                f.zones == null || f.zones.Length != 8 || !m.Valid(f, row.target, s) ||
                m.grip || m.dropped || m.velocity.sqrMagnitude > 1e-12f || !m.supported || m.state != "Released") return default;
            for (int i = 0; i < 8; i++)
            {
                var sample = f.contacts[i];
                if (f.zones[i] == null || !f.zones[i].valid || sample == null ||
                    sample.finger != i || !sample.valid || !Retarget.Finite(sample.center) ||
                    !float.IsFinite(sample.gap) || sample.radius != FK.Radius ||
                    sample.part != (i < 5 ? "pad" : "palm")) return default;
            }

            // For tilted setups the initial translation may be non-zero.
            // Derive the rest frame through the same initialization rule,
            // but use the measured landing position, never the requested goal.
            var restCenter = s.wrapYaw == 0f ? ContactGeometry.Center(s) : new Transport(s).Center;
            var center = restCenter + m.position;
            float closest = float.PositiveInfinity;
            int which = -1;
            for (int i = 5; i < 8; i++)
            {
                var pad = f.contacts[i];
                float gap = ContactGeometry.Distance(pad.center, s, center, pad.radius, out _, out _);
                if (!float.IsFinite(gap)) return default;
                if (gap < closest) { closest = gap; which = i; }
            }
            return new WrapReturnCheck(which, closest);
        }

        public string Caption()
        {
            if (!Known) return "回位预检需松开落稳和有效反馈";
            string label = Blocked ? "回位受阻" : PalmClear ? "终点掌垫净空" : "终点接触待查";
            return $"{label} · {Pad} 号 {GapM*1000:F2} mm";
        }
    }
}
