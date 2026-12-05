// GLM-H09-110: geometric grasp policy. The coordinator matches finger
// COMBINATION patterns (Pinch/Tripod/Power/FingerCage); a same-direction
// multi-finger touch can satisfy those rules without a real grasp, and the
// combination alone cannot tell WHERE the contacts land. This policy adds
// the geometric gate: thumb-vs-fingers spatial OPPOSITION and a CONTACT
// REGION pattern classification. Task-owned new files; the coordinator's
// matching and the accepted FingerContact contract are untouched.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    using global::Neuralife.VirtualHand.Interaction;
    /// <summary>One evaluated contact set and the geometric verdict.</summary>
    public sealed class GraspCandidate
    {
        public int ObjectId;
        /// <summary>Fingers of the contact set that carry a region.</summary>
        public List<FingerContactFinger> Fingers = new List<FingerContactFinger>();
        /// <summary>Measured thumb-vs-fingers opposition score, 0..1.</summary>
        public float OppositionScore;
        /// <summary>Classified region pattern of the contact set.</summary>
        public GraspRegionPattern RegionPattern;
        /// <summary>True when opposition and region pattern both admit a grasp.</summary>
        public bool IsGrasp;
        /// <summary>Honest refusal when the set is rejected.</summary>
        public string Refusal;
    }

    /// <summary>Where the contacts land on the fingers, from the episode region data.</summary>
    public enum GraspRegionPattern
    {
        None = 0,
        /// <summary>All contacts on the fingertips (classic pinch surfaces).</summary>
        TipsOnly,
        /// <summary>Contacts on pads/dorsal sides — wraps and cages.</summary>
        PadsAndSides,
        /// <summary>Contacts spanning tips AND phalanges/palm — full-hand power.</summary>
        Mixed,
        /// <summary>Region data missing (legacy traces): the policy abstains.</summary>
        Unknown,
        /// <summary>All contacts on the SAME region of parallel fingers — the
        /// same-direction multi-finger touch that satisfies combination rules
        /// without a grasp. Rejected.</summary>
        SameDirectionParallel,
    }

    /// <summary>The contact set under evaluation (one object, one frame).</summary>
    public sealed class GraspContactSet
    {
        public int ObjectId;
        public List<FingerContactEvent> Contacts = new List<FingerContactEvent>();
    }

    /// <summary>
    /// Stateless geometric gate for grasp candidates. Pure math on the
    /// accepted FingerContactEvent contract (Point/Normal/Region per contact);
    /// no coordinator state, no Transform writes, no provenance invention —
    /// the Region field decides, and legacy traces without one abstain.
    /// </summary>
    public static class GeometricGraspPolicy
    {
        /// <summary>Minimum dot-product alignment for an opposing contact pair
        /// (normals face roughly against each other, i.e. the object is
        /// squeezed, not stroked).</summary>
        public const float MinOppositionDot = -0.35f;
        /// <summary>Maximum distance (metres) between opposing contacts to
        /// count as squeezing the same object volume.</summary>
        public const float MaxOppositionDistanceM = 0.30f;
        /// <summary>Minimum measured opposition score for a grasp.</summary>
        public const float MinOppositionScore = 0.5f;
        /// <summary>Minimum distinct fingers in a grasp candidate.</summary>
        public const int MinFingers = 2;

        /// <summary>
        /// Evaluates one contact set. Returns a candidate with IsGrasp=false
        /// and an honest refusal when geometry rejects the set.
        /// </summary>
        public static GraspCandidate EvaluateCandidate(GraspContactSet set)
        {
            if (set == null) throw new ArgumentNullException(nameof(set));
            var candidate = new GraspCandidate { ObjectId = set.ObjectId };
            if (set.Contacts == null || set.Contacts.Count == 0)
            {
                candidate.Refusal = "empty contact set";
                candidate.RegionPattern = GraspRegionPattern.None;
                return candidate;
            }

            var byFinger = new Dictionary<FingerContactFinger, FingerContactEvent>();
            foreach (var contact in set.Contacts)
            {
                if (contact.ObjectId != set.ObjectId) continue;
                byFinger[contact.Finger] = contact; // latest per finger
                if (!candidate.Fingers.Contains(contact.Finger))
                    candidate.Fingers.Add(contact.Finger);
            }

            if (byFinger.Count < MinFingers)
            {
                candidate.Refusal = "fewer than " + MinFingers +
                    " distinct fingers touch the object";
                candidate.RegionPattern = ClassifyRegionPattern(byFinger);
                return candidate;
            }

            candidate.OppositionScore = ComputeOpposition(byFinger);
            candidate.RegionPattern = ClassifyRegionPattern(byFinger);

            if (candidate.OppositionScore < MinOppositionScore)
            {
                candidate.Refusal = "opposition score " +
                    candidate.OppositionScore.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                    " below the grasp threshold " +
                    MinOppositionScore.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                    " (same-direction touches do not squeeze)";
                return candidate;
            }

            if (candidate.RegionPattern == GraspRegionPattern.SameDirectionParallel)
            {
                candidate.Refusal = "all contacts share one region on parallel fingers: " +
                    "a same-direction multi-finger touch, not a grasp";
                return candidate;
            }

            if (candidate.RegionPattern == GraspRegionPattern.Unknown)
            {
                // Legacy traces without region data: the geometry abstains
                // honestly rather than confirming a grasp it cannot classify.
                candidate.Refusal = "contact region data missing (legacy trace): " +
                    "the policy abstains instead of confirming";
                return candidate;
            }

            candidate.IsGrasp = true;
            return candidate;
        }

        /// <summary>
        /// Thumb-vs-fingers spatial opposition: for every thumb contact, the
        /// best-aligned finger contact contributes its squeeze quality
        /// (normal opposition within distance bound). Score 0..1.
        /// </summary>
        public static float ComputeOpposition(
            Dictionary<FingerContactFinger, FingerContactEvent> byFinger)
        {
            if (byFinger == null || !byFinger.ContainsKey(FingerContactFinger.Thumb))
                return 0f;

            float best = 0f;
            var thumb = byFinger[FingerContactFinger.Thumb];
            foreach (var kv in byFinger)
            {
                if (kv.Key == FingerContactFinger.Thumb) continue;
                var finger = kv.Value;
                float distance = Vector3.Distance(thumb.Point, finger.Point);
                if (distance > MaxOppositionDistanceM) continue;

                // Normals oppose when their dot is negative; map to 0..1.
                float dot = Vector3.Dot(thumb.Normal, finger.Normal);
                float alignment = Mathf.Clamp01(-dot);
                float proximity = 1f - Mathf.Clamp01(distance / MaxOppositionDistanceM);
                best = Mathf.Max(best, alignment * 0.7f + proximity * 0.3f);
            }
            return best;
        }

        /// <summary>
        /// Classifies the contact region pattern. Same-direction parallel
        /// touches (all contacts on ONE region across non-thumb fingers,
        /// with the normals agreeing instead of opposing) are the explicit
        /// false-grasp case the coordinator's combination rules admit.
        /// </summary>
        public static GraspRegionPattern ClassifyRegionPattern(
            Dictionary<FingerContactFinger, FingerContactEvent> byFinger)
        {
            if (byFinger == null || byFinger.Count == 0)
                return GraspRegionPattern.None;

            var regions = new HashSet<FingerContactRegion>();
            bool anyUnknown = false;
            foreach (var kv in byFinger)
            {
                if (kv.Value.Region == FingerContactRegion.Unknown)
                    anyUnknown = true;
                regions.Add(kv.Value.Region);
            }
            if (anyUnknown) return GraspRegionPattern.Unknown;

            bool hasTip = regions.Contains(FingerContactRegion.Tip);
            bool hasPadOrSide = regions.Contains(FingerContactRegion.Pad) ||
                                regions.Contains(FingerContactRegion.Side);
            bool hasPhalanxOrPalm =
                regions.Contains(FingerContactRegion.DistalPhalanx) ||
                regions.Contains(FingerContactRegion.MiddlePhalanx) ||
                regions.Contains(FingerContactRegion.ProximalPhalanx) ||
                regions.Contains(FingerContactRegion.Palm);

            if (regions.Count == 1 && byFinger.Count >= MinFingers)
            {
                // One region across multiple fingers: same-direction touch
                // unless a thumb is squeezing against the fingers.
                if (!byFinger.ContainsKey(FingerContactFinger.Thumb))
                    return GraspRegionPattern.SameDirectionParallel;
            }
            if (hasTip && !hasPhalanxOrPalm) return GraspRegionPattern.TipsOnly;
            if (hasTip && hasPhalanxOrPalm) return GraspRegionPattern.Mixed;
            if (hasPadOrSide || hasPhalanxOrPalm) return GraspRegionPattern.PadsAndSides;
            return GraspRegionPattern.None;
        }
    }
}
