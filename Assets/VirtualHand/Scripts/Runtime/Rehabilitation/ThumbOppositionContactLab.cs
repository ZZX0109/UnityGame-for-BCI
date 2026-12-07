using System;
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

        [Tooltip("Thumb-tip to fingertip center distance considered contact.")]
        public float contactThresholdMeters = DefaultThresholdMeters;

        /// <summary>Seconds the distance must stay within threshold.</summary>
        public float dwellSeconds = DefaultDwellSeconds;

        float _dwellElapsed;
        FingerTarget? _dwellTarget;

        /// <summary>Last refusal, for the scene UI and tests. Empty = none.</summary>
        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>The last contact verdict (never persistent across
        /// target changes: switching target re-arms the dwell).</summary>
        public bool ContactMade { get; private set; }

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
        public bool TryResolveTips(HandSide side, FingerTarget target,
            out Transform thumbTip, out Transform fingerTip)
        {
            thumbTip = null;
            fingerTip = null;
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
            // exact "stem_tip.R_*" prefix match, any instance suffix
            Transform best = null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var n = t.name;
                if (!n.ToLowerInvariant().Contains(stem + "_tip")) continue;
                if (n.Contains("_end")) continue; // authoring end-frame
                if (best == null || n.Length < best.name.Length) best = t;
            }
            return best;
        }

        /// <summary>
        /// One evaluation tick: true only when the thumb-tip to fingertip
        /// distance stays within the threshold for the full dwell while
        /// the SAME target is evaluated. Any target switch or threshold
        /// miss resets the dwell. Refusals reset ContactMade.
        /// </summary>
        public bool EvaluateContact(HandSide side, FingerTarget target)
        {
            if (!TryResolveTips(side, target, out var thumbTip,
                    out var fingerTip))
            {
                ContactMade = false;
                _dwellElapsed = 0f;
                _dwellTarget = null;
                return false;
            }
            float distance = Vector3.Distance(
                thumbTip.position, fingerTip.position);
            if (distance > contactThresholdMeters)
            {
                ContactMade = false;
                _dwellElapsed = 0f;
                _dwellTarget = null;
                LastRefusal = "distance=" + distance.ToString("0.0000") +
                    "m > threshold=" + contactThresholdMeters + "m";
                return false;
            }
            if (_dwellTarget != target) _dwellElapsed = 0f;
            _dwellTarget = target;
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
