using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// GLM-H17-125: read-only evaluator that proves ACTUAL spatial contact
    /// between the Elena thumb tip and each of the four other fingertip
    /// transforms. This is software geometry observation only — it is not
    /// a force measurement and never a verified-patient-activity claim.
    /// Missing or wrong-side tip transforms are refused conservatively.
    /// </summary>
    public class ThumbOppositionContactLab : MonoBehaviour
    {
        /// <summary>The four opposition targets in ThumbOppositionSequence order.</summary>
        public enum FingerTarget { Index = 0, Middle = 1, Ring = 2, Pinky = 3 }

        public const float DefaultThresholdMeters = 0.02f;
        public const float DefaultDwellSeconds = 0.25f;

        [Tooltip("Left Elena hand instance root (Hand_L).")]
        public GameObject leftHand;
        [Tooltip("Right Elena hand instance root (Hand_R).")]
        public GameObject rightHand;

        /// <summary>
        /// Thumb-tip to fingertip center distance considered contact.
        /// GLM-H17-125 r2 (review hour1915): non-finite or non-positive
        /// values are refused at the SETTER — a NaN threshold would make
        /// the `distance > threshold` check false forever and let the
        /// dwell accumulate into a false contact.
        /// </summary>
        public float contactThresholdMeters
        {
            get => _contactThresholdMeters;
            set
            {
                if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
                    throw new ArgumentException(
                        "contactThresholdMeters must be finite and > 0, got " +
                        value);
                _contactThresholdMeters = value;
            }
        }
        float _contactThresholdMeters = DefaultThresholdMeters;

        /// <summary>Seconds the distance must stay within threshold.
        /// GLM-H17-125 r3 (review hour1945): zero/negative/non-finite
        /// values are refused at the SETTER — a negative dwell would make
        /// the very first in-proximity tick a completed contact.</summary>
        public float dwellSeconds
        {
            get => _dwellSeconds;
            set
            {
                if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
                    throw new ArgumentException(
                        "dwellSeconds must be finite and > 0, got " + value);
                _dwellSeconds = value;
            }
        }
        float _dwellSeconds = DefaultDwellSeconds;

        float _dwellElapsed;
        FingerTarget? _dwellTarget;
        // GLM-H17-125 r2 (review hour1915): dwell is bucketed by
        // (side, target) — alternating hands with the same target must
        // not share one accumulator.
        HandSide? _dwellSide;

        /// <summary>Last refusal, for the scene UI and tests. Empty = none.</summary>
        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>The last contact verdict (never persistent across
        /// target changes: switching target re-arms the dwell).</summary>
        public bool ContactMade { get; private set; }

        // ---- r5 (review hour2045): the SAVED SCENE itself must be
        // operable — a scene-level OnGUI selects side/target, Update runs
        // the continuous evaluation every frame, and the status label
        // shows the REAL evaluator state (no test-hardcoded text). The
        // tests may still drive the same public methods directly. ----

        [Tooltip("Side the scene-level operator surface drives.")]
        public HandSide SceneSide = HandSide.Right;
        [Tooltip("Finger target the scene-level operator surface drives.")]
        public FingerTarget SceneTarget = FingerTarget.Index;

        /// <summary>Continuous evaluation (Update): the saved scene runs
        /// the contact evaluation every frame without any test driver.</summary>
        void Update()
        {
            EvaluateContact(SceneSide, SceneTarget);
            UpdateStatusLabel();
        }

        /// <summary>Scene-level operator surface: side/target selection
        /// plus the live evaluator state — the saved scene's own
        /// controls, not test fixtures.</summary>
        void OnGUI()
        {
            GUILayout.BeginArea(new Rect(8f, 8f, 340f, 190f));
            GUILayout.Box("Thumb Opposition Contact Lab", GUILayout.Width(320f));
            GUILayout.Label("side:  " + SceneSide);
            GUILayout.Label("target: " + SceneTarget);
            if (GUILayout.Button("Switch side (L <-> R)", GUILayout.Width(320f)))
                SceneSide = SceneSide == HandSide.Left
                    ? HandSide.Right : HandSide.Left;
            if (GUILayout.Button("Next target finger", GUILayout.Width(320f)))
                SceneTarget = (FingerTarget)
                    (((int)SceneTarget + 1) % 4);
            GUILayout.Label("contact: " + (ContactMade ? "MADE" : "not yet"),
                GUILayout.Width(320f));
            GUILayout.Label(string.IsNullOrEmpty(LastRefusal)
                ? "state: within threshold, dwelling"
                : "state: " + LastRefusal, GUILayout.Width(320f));
            GUILayout.Label("software geometry only — not force, not " +
                "verified patient activity", GUILayout.Width(320f));
            GUILayout.EndArea();
        }

        /// <summary>r5: a scene-wired TextMesh (if any) mirrors the real
        /// evaluator state every frame. Wired by the builder; absent in
        /// minimal test setups.</summary>
        void UpdateStatusLabel()
        {
            if (_statusLabel == null)
                _statusLabel = GetComponentInChildren<TextMesh>(true);
            if (_statusLabel == null) return;
            // r6 (review hour2345): the LIVE tip distance is part of the
            // honest read-out — the operator sees how far the thumb is
            // from the target, not only the boolean verdict.
            string distanceText = "n/a";
            if (TryResolveTips(SceneSide, SceneTarget,
                out var th, out var fi))
            {
                float d = Vector3.Distance(th.position, fi.position);
                distanceText = d.ToString("F3") + " m";
            }
            _statusLabel.text = "side=" + SceneSide +
                " target=" + SceneTarget +
                " dist=" + distanceText +
                " contact=" + (ContactMade ? "MADE" : "none") +
                "\n" + (string.IsNullOrEmpty(LastRefusal)
                    ? "within threshold, dwelling"
                    : LastRefusal) +
                "\nMANUAL software geometry; not force, not patient activity";
        }

        TextMesh _statusLabel;

        static readonly string[] FingerStems =
            { "index", "middle", "ring", "pinky" };

        /// <summary>
        /// Resolves the thumb-tip transform of the given hand instance and
        /// the tip transform of the requested finger. Both Elena instances
        /// carry the artist-authored ".R" bone suffixes (the left hand has
        /// no hand.L_* bones — see ElenaWristAligner), so the same stem
        /// list is used for both sides; the SIDE distinction comes from
        /// which hand root is searched, never from the name suffix.
        /// </summary>
        // r6 test seam (InternalsVisibleTo PlayTests): marker-injected
        // tip sources for the isolated evaluator-semantics tests. The
        // production scene path never sets these.
        Dictionary<(HandSide, FingerTarget), (Transform thumb, Transform finger)> _probeTips;

        internal void SetProbeTips(HandSide side, FingerTarget target,
            Transform thumb, Transform finger)
        {
            _probeTips ??=
                new Dictionary<(HandSide, FingerTarget),
                    (Transform thumb, Transform finger)>();
            _probeTips[(side, target)] = (thumb, finger);
        }

        internal void ClearProbeTips() => _probeTips = null;

        public bool TryResolveTips(HandSide side, FingerTarget target,
            out Transform thumbTip, out Transform fingerTip)
        {
            thumbTip = null;
            fingerTip = null;
            if (target < FingerTarget.Index || target > FingerTarget.Pinky)
            {
                LastRefusal = "invalid-target " + (int)target;
                return false;
            }
            // r6 test seam (InternalsVisibleTo PlayTests): an injected
            // pair of marker transforms REPLACES the rig lookup — the
            // dwell/proximity semantics tests prove evaluator semantics
            // on markers they own, without teleporting rig transforms.
            if (_probeTips != null &&
                _probeTips.TryGetValue((side, target),
                    out var injected))
            {
                thumbTip = injected.thumb;
                fingerTip = injected.finger;
                LastRefusal = string.Empty;
                return true;
            }
            var root = side == HandSide.Left ? leftHand : rightHand;
            if (root == null)
            {
                LastRefusal = "hand-root-missing side=" + side;
                return false;
            }
            thumbTip = FindTip(root, "thumb");
            fingerTip = FindTip(root, FingerStems[(int)target]);
            if (thumbTip == null || fingerTip == null)
            {
                LastRefusal = "tip-transform-missing side=" + side +
                    " finger=" + target +
                    " thumb=" + (thumbTip != null) +
                    " finger=" + (fingerTip != null);
                return false;
            }
            LastRefusal = string.Empty;
            return true;
        }

        static Transform FindTip(GameObject root, string stem)
        {
            // r6 (review hour2345): resolve the MOVING CHAIN END, not a
            // name containing "_tip". On the Elena rig the node called
            // "thumb_tip.R_*" hangs DIRECTLY under _rootJoint (a skinned-
            // mesh node that never moves with the thumb chain), while the
            // posed chain ends at "thumb_03.R_*" / "<stem>_03.R_*" — the
            // same _01/_02/_03 convention HandRigDriver's native flexion
            // map animates. Preferring "_tip" names made every distance
            // read-out frozen regardless of the authorized pose.
            // "stem_03.R_*" (or "<stem>_tip" when a rig DOES pose it under
            // the chain) match, any instance suffix; "_end" frames excluded.
            Transform best = null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var n = t.name;
                if (n.Contains("_end")) continue; // authoring end-frame
                bool chainEnd =
                    MatchesChainEnd(n, stem + "_03") ||
                    (stem == "thumb"
                        ? MatchesChainEnd(n, "thumb_03")
                        : MatchesChainEnd(n, stem + "_03"));
                if (!chainEnd) continue;
                if (best == null || n.Length < best.name.Length) best = t;
            }
            if (best != null) return best;
            // legacy fallback: a posed "<stem>_tip" UNDER its stem chain
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var n = t.name;
                if (!n.ToLowerInvariant().Contains(stem + "_tip")) continue;
                if (n.Contains("_end") || n.Contains("_03")) continue;
                if (n.Contains(stem + "_01") || n.Contains(stem + "_02"))
                    continue;
                if (best == null || n.Length < best.name.Length) best = t;
            }
            return best;
        }

        static bool MatchesChainEnd(string name, string stem03)
        {
            // case-insensitive prefix+digits match ("thumb_03.R_010",
            // "index_03.R_019", ...), excluding "_end" frames
            var lower = name.ToLowerInvariant();
            var prefix = stem03.ToLowerInvariant() + ".";
            if (!lower.StartsWith(prefix)) return false;
            for (int i = prefix.Length; i < name.Length; i++)
                if (!char.IsDigit(name[i]) && name[i] != '_' &&
                    !char.IsLetter(name[i]))
                    return false;
            return true;
        }

        /// <summary>
        /// One evaluation tick: true only when the thumb-tip to fingertip
        /// distance stays within the threshold for the full dwell while
        /// the SAME (side, target) bucket is evaluated. Any target switch,
        /// side switch or threshold miss resets the dwell. Refusals reset
        /// ContactMade. An out-of-range enum value is a typed refusal
        /// (never an ArgumentOutOfRange crash inside the tick).
        /// </summary>
        public bool EvaluateContact(HandSide side, FingerTarget target)
        {
            // GLM-H17-125 r2 (review hour1915): FingerStems[(int)target]
            // with an unvalidated enum could throw/collide with another
            // array element — validate first, refuse with a reason.
            if (target < FingerTarget.Index || target > FingerTarget.Pinky)
            {
                ContactMade = false;
                _dwellElapsed = 0f;
                _dwellTarget = null;
                _dwellSide = null;
                LastRefusal = "invalid-target " + (int)target;
                return false;
            }
            if (side != HandSide.Left && side != HandSide.Right)
            {
                ContactMade = false;
                _dwellElapsed = 0f;
                _dwellTarget = null;
                _dwellSide = null;
                LastRefusal = "invalid-side " + side;
                return false;
            }
            if (float.IsNaN(contactThresholdMeters) ||
                float.IsInfinity(contactThresholdMeters) ||
                contactThresholdMeters <= 0f)
            {
                ContactMade = false;
                _dwellElapsed = 0f;
                _dwellTarget = null;
                _dwellSide = null;
                LastRefusal = "invalid-threshold " + contactThresholdMeters;
                return false;
            }
            if (float.IsNaN(dwellSeconds) || float.IsInfinity(dwellSeconds) ||
                dwellSeconds <= 0f)
            {
                ContactMade = false;
                _dwellElapsed = 0f;
                _dwellTarget = null;
                _dwellSide = null;
                LastRefusal = "invalid-dwell " + dwellSeconds;
                return false;
            }
            if (!TryResolveTips(side, target, out var thumbTip,
                    out var fingerTip))
            {
                ContactMade = false;
                _dwellElapsed = 0f;
                _dwellTarget = null;
                _dwellSide = null;
                return false;
            }
            float distance = Vector3.Distance(
                thumbTip.position, fingerTip.position);
            // GLM-H17-125 r3 (review hour1945): a NaN/Inf tip transform
            // makes Vector3.Distance non-finite; `distance > threshold`
            // would be FALSE for NaN and let the dwell accumulate. Any
            // non-finite distance is a typed refusal.
            if (float.IsNaN(distance) || float.IsInfinity(distance))
            {
                ContactMade = false;
                _dwellElapsed = 0f;
                _dwellTarget = null;
                _dwellSide = null;
                LastRefusal = "non-finite-distance " + distance;
                return false;
            }
            if (distance > contactThresholdMeters)
            {
                ContactMade = false;
                _dwellElapsed = 0f;
                _dwellTarget = null;
                _dwellSide = null;
                LastRefusal = "distance=" + distance.ToString("0.0000") +
                    "m > threshold=" + contactThresholdMeters + "m";
                return false;
            }
            // dwell bucket = (side, target): the same target on the OTHER
            // hand is a different contact event and starts its own dwell
            if (_dwellTarget != target || _dwellSide != side)
                _dwellElapsed = 0f;
            _dwellTarget = target;
            _dwellSide = side;
            _dwellElapsed += Time.deltaTime;
            if (_dwellElapsed >= dwellSeconds)
            {
                ContactMade = true;
                LastRefusal = string.Empty;
                return true;
            }
            ContactMade = false;
            LastRefusal = "dwell " + _dwellElapsed.ToString("0.00") + "/" +
                dwellSeconds + "s";
            return false;
        }
    }
}
