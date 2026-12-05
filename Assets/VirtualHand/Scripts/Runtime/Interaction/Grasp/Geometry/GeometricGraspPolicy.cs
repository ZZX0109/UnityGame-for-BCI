// GLM-H09-110 r2: geometric grasp policy. The coordinator matches finger
// COMBINATION patterns (Pinch/Tripod/Power/FingerCage); a same-direction
// multi-finger touch can satisfy those rules without a real grasp. This
// policy adds the geometric gate and classifies SEVEN independently defined
// candidate grasp modes from contact points, normals and regions:
// TipPinch / PadPinch / LateralPinch / Hook / Cylindrical / Spherical /
// PalmSupport (spec v2 algorithm). Each mode has its own geometric
// predicate; positive and negative examples live in the test suite.
//
// Integrity gates before any classification: provenance/type/region enum
// ranges, finite points, normalized normals, positive globally-monotonic
// sequences, one hand per candidate (different hands/objects/episodes are
// never spliced), and episode activity (only debounce-confirmed Down/Held
// count; raw pre-debounce Contact, Up and Cancel are skipped). Legacy
// traces without region data abstain.
// The coordinator still owns grant/revoke state; this policy never grants
// object ownership. Task-owned files; the coordinator is untouched.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    using global::Neuralife.VirtualHand.Interaction;

    /// <summary>The seven candidate grasp modes (+ None) this policy can propose.</summary>
    public enum GraspCandidateMode
    {
        None = 0,
        /// <summary>Thumb tip/pad opposed against a finger TIP within pinch distance.</summary>
        TipPinch,
        /// <summary>Thumb pad opposed against a finger PAD within pinch distance.</summary>
        PadPinch,
        /// <summary>Thumb tip/pad opposed against a finger SIDE (key/lateral pinch).</summary>
        LateralPinch,
        /// <summary>Thumb + >=3 fingers with opposition and widely spread normals: wrapped around a volume.</summary>
        Spherical,
        /// <summary>Thumb + >=2 fingers opposed with roughly parallel wrap normals along one surface.</summary>
        Cylindrical,
        /// <summary>No thumb; >=2 fingers on phalanx regions with aligned support normals.</summary>
        Hook,
        /// <summary>Object carried on the palm plus at least one other contact; no opposition required.</summary>
        PalmSupport,
    }

    /// <summary>Typed refusal codes; None when the candidate is a grasp.</summary>
    public enum GraspRefusalCode
    {
        None = 0,
        /// <summary>No contacts at all (or none for the candidate object).</summary>
        EmptySet,
        /// <summary>Contacts from more than one hand were supplied — never spliced.</summary>
        MixedHands,
        /// <summary>Non-finite/degenerate geometry, non-normalized normals, broken sequence or enum payload.</summary>
        InvalidGeometry,
        /// <summary>Every episode ended (latest event is Up/Cancel): nothing touches.</summary>
        InactiveEpisode,
        /// <summary>Region data missing (legacy trace): the policy abstains.</summary>
        LegacyRegionUnknown,
        /// <summary>Fewer than 2 distinct active fingers.</summary>
        FewerThanTwoFingers,
        /// <summary>The explicit false-grasp case: same region, same direction, parallel fingers.</summary>
        SameDirectionParallelTouch,
        /// <summary>Geometrically valid but no candidate mode predicate matched.</summary>
        NoMatchedMode,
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
        /// <summary>All contacts on the SAME region of parallel non-thumb fingers —
        /// the same-direction multi-finger touch that satisfies combination
        /// rules without a grasp. Rejected unless a mode predicate matched.</summary>
        SameDirectionParallel,
    }

    /// <summary>One evaluated contact set and the geometric verdict.</summary>
    public sealed class GraspCandidate
    {
        public int ObjectId;
        /// <summary>Hand identity of the candidate; sets mixing hands are refused.</summary>
        public FingerContactHand Hand;
        /// <summary>The matched candidate mode; None when refused.</summary>
        public GraspCandidateMode CandidateMode;
        /// <summary>Active participating fingers (episodes not ended by Up/Cancel).</summary>
        public List<FingerContactFinger> Fingers = new List<FingerContactFinger>();
        /// <summary>Distinct participating regions of the active contacts.</summary>
        public List<FingerContactRegion> Regions = new List<FingerContactRegion>();
        /// <summary>Distinct provenance of the contacts (recorded, never merged away).</summary>
        public List<FingerContactTruthSource> TruthSources = new List<FingerContactTruthSource>();
        /// <summary>Measured thumb-vs-fingers opposition score, 0..1.</summary>
        public float OppositionScore;
        /// <summary>1 - average pairwise normal dot across non-thumb contacts, 0..~2.</summary>
        public float NormalSpread;
        /// <summary>Classified region pattern of the contact set.</summary>
        public GraspRegionPattern RegionPattern;
        /// <summary>True when one of the seven candidate mode predicates matched.</summary>
        public bool IsGrasp;
        /// <summary>Typed refusal when the set is rejected.</summary>
        public GraspRefusalCode RefusalCode;
        /// <summary>Honest human-readable refusal when the set is rejected.</summary>
        public string Refusal;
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
        /// <summary>Pinch-family contacts must be closer than full-opposition
        /// wraps: a pinch is a small-volume squeeze.</summary>
        public const float MaxPinchDistanceM = 0.15f;
        /// <summary>Minimum measured opposition score for a grasp.</summary>
        public const float MinOppositionScore = 0.5f;
        /// <summary>Minimum distinct fingers in a grasp candidate.</summary>
        public const int MinFingers = 2;
        /// <summary>Non-thumb fingers needed for a cylindrical wrap.</summary>
        public const int MinWrapFingers = 2;
        /// <summary>Non-thumb fingers needed for a spherical wrap.</summary>
        public const int MinSphericalFingers = 3;
        /// <summary>Normal spread (1 - avg pairwise dot) at which a wrap reads
        /// as around-a-volume instead of along-a-surface.</summary>
        public const float MinSphericalSpread = 0.45f;
        /// <summary>Average pairwise normal dot at which phalanx contacts read
        /// as one aligned hook support.</summary>
        public const float MinHookAlignmentDot = 0.60f;
        /// <summary>|normal| must be within this tolerance of 1 (contract: normalized).</summary>
        public const float NormalMagnitudeTolerance = 0.05f;

        /// <summary>
        /// Evaluates one contact set. Returns a candidate with IsGrasp=false
        /// and a typed refusal when geometry rejects the set.
        /// </summary>
        public static GraspCandidate EvaluateCandidate(GraspContactSet set)
        {
            if (set == null) throw new ArgumentNullException(nameof(set));
            var candidate = new GraspCandidate { ObjectId = set.ObjectId };
            if (set.Contacts == null || set.Contacts.Count == 0)
                return Refuse(candidate, GraspRefusalCode.EmptySet,
                    "empty contact set", GraspRegionPattern.None);

            // -- 1. Per-contact integrity before anything is interpreted ------
            foreach (var contact in set.Contacts)
            {
                if ((uint)contact.Hand > 1 || (uint)contact.Finger > 4 ||
                    (uint)contact.Type > 4 || (uint)contact.TruthSource > 2 ||
                    (uint)contact.Region > 7)
                    return Refuse(candidate, GraspRefusalCode.InvalidGeometry,
                        "contact carries an out-of-range hand/finger/type/truth/region payload",
                        GraspRegionPattern.None);
                if (!IsFinite(contact.Point) || !IsFinite(contact.Normal))
                    return Refuse(candidate, GraspRefusalCode.InvalidGeometry,
                        "contact point/normal is not finite (NaN/Infinity)",
                        GraspRegionPattern.None);
                float magnitude = contact.Normal.magnitude;
                if (Mathf.Abs(magnitude - 1f) > NormalMagnitudeTolerance)
                    return Refuse(candidate, GraspRefusalCode.InvalidGeometry,
                        "contact normal is not normalized (magnitude " +
                        magnitude.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + ")",
                        GraspRegionPattern.None);
                if (contact.Sequence == 0)
                    return Refuse(candidate, GraspRefusalCode.InvalidGeometry,
                        "contact sequence must be positive (globally monotonic contract)",
                        GraspRegionPattern.None);
            }
            var seenSequences = new HashSet<ulong>();
            foreach (var contact in set.Contacts)
                if (!seenSequences.Add(contact.Sequence))
                    return Refuse(candidate, GraspRefusalCode.InvalidGeometry,
                        "duplicate event sequence breaks the globally monotonic order",
                        GraspRegionPattern.None);

            // -- 2. Object filter and hand identity: hands are never spliced --
            var own = new List<FingerContactEvent>();
            foreach (var contact in set.Contacts)
                if (contact.ObjectId == set.ObjectId) own.Add(contact);
            if (own.Count == 0)
                return Refuse(candidate, GraspRefusalCode.EmptySet,
                    "no contacts for object " + set.ObjectId, GraspRegionPattern.None);

            var hands = new HashSet<FingerContactHand>();
            foreach (var contact in own) hands.Add(contact.Hand);
            if (hands.Count > 1)
                return Refuse(candidate, GraspRefusalCode.MixedHands,
                    "contacts from both hands must not be spliced into one candidate; " +
                    "evaluate each hand separately",
                    GraspRegionPattern.None);
            foreach (var hand in hands) candidate.Hand = hand;

            foreach (var contact in own)
                if (!candidate.TruthSources.Contains(contact.TruthSource))
                    candidate.TruthSources.Add(contact.TruthSource);

            // -- 3. Episode activity: latest event per (hand, finger) wins ----
            var latestByFinger = new Dictionary<FingerContactFinger, FingerContactEvent>();
            foreach (var contact in own)
            {
                if (!latestByFinger.TryGetValue(contact.Finger, out var prior) ||
                    contact.Sequence > prior.Sequence)
                    latestByFinger[contact.Finger] = contact;
            }
            var active = new List<FingerContactEvent>();
            foreach (var kv in latestByFinger)
            {
                // Only debounce-CONFIRMED episodes count: Contact is the raw
                // pre-debounce notice; Up/Cancel end an episode. Raw Contact,
                // Up and Cancel are skipped, never scored.
                if (kv.Value.Type == FingerContactEventType.Down ||
                    kv.Value.Type == FingerContactEventType.Held)
                    active.Add(kv.Value);
            }
            active.Sort((a, b) => ((int)a.Finger).CompareTo((int)b.Finger));

            foreach (var contact in active)
            {
                candidate.Fingers.Add(contact.Finger);
                if (!candidate.Regions.Contains(contact.Region))
                    candidate.Regions.Add(contact.Region);
            }

            if (active.Count == 0)
                return Refuse(candidate, GraspRefusalCode.InactiveEpisode,
                    "no active contact episodes: Up/Cancel end an episode and never count as touch",
                    GraspRegionPattern.None);
            if (active.Count < MinFingers)
                return Refuse(candidate, GraspRefusalCode.FewerThanTwoFingers,
                    "fewer than " + MinFingers + " distinct fingers touch the object",
                    GraspRegionPattern.None);

            // -- 4. Legacy traces without region data abstain honestly -------
            foreach (var contact in active)
                if (contact.Region == FingerContactRegion.Unknown)
                    return Refuse(candidate, GraspRefusalCode.LegacyRegionUnknown,
                        "contact region data missing (legacy trace): " +
                        "the policy abstains instead of confirming",
                        ClassifyRegionPattern(active));

            // -- 5. Recomputable geometric components -------------------------
            FingerContactEvent? thumb = null;
            var fingers = new List<FingerContactEvent>();
            foreach (var contact in active)
            {
                if (contact.Finger == FingerContactFinger.Thumb) thumb = contact;
                else fingers.Add(contact);
            }

            candidate.OppositionScore = thumb.HasValue
                ? ComputeOpposition(thumb.Value, fingers)
                : 0f;
            candidate.NormalSpread = ComputeNormalSpread(fingers);
            candidate.RegionPattern = ClassifyRegionPattern(active);

            // -- 6. The seven candidate modes, priority order ------------------
            GraspCandidateMode mode = GraspCandidateMode.None;
            if (MatchesTipPinch(thumb, fingers)) mode = GraspCandidateMode.TipPinch;
            else if (MatchesPadPinch(thumb, fingers)) mode = GraspCandidateMode.PadPinch;
            else if (MatchesLateralPinch(thumb, fingers)) mode = GraspCandidateMode.LateralPinch;
            else if (MatchesSpherical(thumb, fingers, candidate.NormalSpread)) mode = GraspCandidateMode.Spherical;
            else if (MatchesCylindrical(thumb, fingers, candidate.NormalSpread)) mode = GraspCandidateMode.Cylindrical;
            else if (MatchesHook(thumb, fingers)) mode = GraspCandidateMode.Hook;
            else if (MatchesPalmSupport(fingers)) mode = GraspCandidateMode.PalmSupport;

            if (mode != GraspCandidateMode.None)
            {
                candidate.CandidateMode = mode;
                candidate.IsGrasp = true;
                return candidate;
            }

            if (candidate.RegionPattern == GraspRegionPattern.SameDirectionParallel)
                return Refuse(candidate, GraspRefusalCode.SameDirectionParallelTouch,
                    "all contacts share one region on parallel fingers: " +
                    "a same-direction multi-finger touch, not a grasp",
                    candidate.RegionPattern);

            return Refuse(candidate, GraspRefusalCode.NoMatchedMode,
                "no candidate mode matched: opposition " +
                candidate.OppositionScore.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                ", normal spread " +
                candidate.NormalSpread.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                ", pattern " + candidate.RegionPattern,
                candidate.RegionPattern);
        }

        // ---- the seven mode predicates (each one is the mode's definition) --

        /// <summary>TipPinch: thumb tip/pad opposed against a finger TIP at
        /// pinch distance. Negative example: agreeing normals (a stroke).</summary>
        static bool MatchesTipPinch(FingerContactEvent? thumb, List<FingerContactEvent> fingers)
        {
            if (!thumb.HasValue) return false;
            if (thumb.Value.Region != FingerContactRegion.Tip &&
                thumb.Value.Region != FingerContactRegion.Pad) return false;
            foreach (var finger in fingers)
                if (finger.Region == FingerContactRegion.Tip &&
                    OpposedPair(thumb.Value, finger))
                    return true;
            return false;
        }

        /// <summary>PadPinch: thumb PAD opposed against a finger PAD. Requires
        /// the pad surface on both sides of the squeeze.</summary>
        static bool MatchesPadPinch(FingerContactEvent? thumb, List<FingerContactEvent> fingers)
        {
            if (!thumb.HasValue || thumb.Value.Region != FingerContactRegion.Pad) return false;
            foreach (var finger in fingers)
                if (finger.Region == FingerContactRegion.Pad &&
                    OpposedPair(thumb.Value, finger))
                    return true;
            return false;
        }

        /// <summary>LateralPinch: thumb tip/pad opposed against a finger SIDE
        /// (key pinch). The side contact must actively oppose the thumb.</summary>
        static bool MatchesLateralPinch(FingerContactEvent? thumb, List<FingerContactEvent> fingers)
        {
            if (!thumb.HasValue) return false;
            if (thumb.Value.Region != FingerContactRegion.Tip &&
                thumb.Value.Region != FingerContactRegion.Pad) return false;
            foreach (var finger in fingers)
                if (finger.Region == FingerContactRegion.Side &&
                    OpposedPair(thumb.Value, finger))
                    return true;
            return false;
        }

        /// <summary>Spherical: thumb + >=3 fingers, opposition present, normals
        /// spread widely around the volume. Negative: the coplanar wrap whose
        /// normals stay parallel — that is Cylindrical, not Spherical.</summary>
        static bool MatchesSpherical(FingerContactEvent? thumb, List<FingerContactEvent> fingers, float spread)
        {
            if (!thumb.HasValue || fingers.Count < MinSphericalFingers) return false;
            return spread >= MinSphericalSpread &&
                   CallerOppositionEnough(thumb, fingers);
        }

        /// <summary>Cylindrical: thumb + >=2 fingers opposed with roughly
        /// parallel wrap normals along one surface (handle/cylinder body).</summary>
        static bool MatchesCylindrical(FingerContactEvent? thumb, List<FingerContactEvent> fingers, float spread)
        {
            if (!thumb.HasValue || fingers.Count < MinWrapFingers) return false;
            if (spread >= MinSphericalSpread) return false;
            if (CallerOppositionEnough(thumb, fingers))
            {
                foreach (var finger in fingers)
                    if (IsWrapSurface(finger.Region)) return true;
            }
            return false;
        }

        /// <summary>Hook: NO active thumb; >=2 fingers on phalanx regions with
        /// aligned support normals (the object hangs from the flexed digits).
        /// Aligned TIP touches are NOT a hook — they stay the rejected
        /// same-direction parallel touch.</summary>
        static bool MatchesHook(FingerContactEvent? thumb, List<FingerContactEvent> fingers)
        {
            if (thumb.HasValue) return false;
            int phalanx = 0;
            foreach (var finger in fingers)
                if (IsPhalanx(finger.Region)) phalanx++;
            if (phalanx < 2) return false;
            return ComputeNormalSpread(fingers) <= 1f - MinHookAlignmentDot;
        }

        /// <summary>PalmSupport: the object rests on the palm plus at least
        /// one further active contact; no opposition required.</summary>
        static bool MatchesPalmSupport(List<FingerContactEvent> fingers)
        {
            foreach (var finger in fingers)
                if (finger.Region == FingerContactRegion.Palm)
                    return true; // palm + the other active fingers of the set
            return false;
        }

        /// <summary>Shared threshold helper: the candidate's own opposition
        /// (best pair) must clear the grasp threshold.</summary>
        static bool CallerOppositionEnough(FingerContactEvent? thumb, List<FingerContactEvent> fingers)
        {
            return thumb.HasValue && ComputeOpposition(thumb.Value, fingers) >= MinOppositionScore;
        }

        /// <summary>A pinch-family pair: opposed normals within pinch distance
        /// and at least the shared opposition threshold.</summary>
        static bool OpposedPair(FingerContactEvent thumb, FingerContactEvent finger)
        {
            float distance = Vector3.Distance(thumb.Point, finger.Point);
            if (distance > MaxPinchDistanceM) return false;
            return PairOppositionScore(thumb, finger) >= MinOppositionScore;
        }

        /// <summary>
        /// Thumb-vs-fingers spatial opposition: for the thumb contact, the
        /// best-aligned finger contact contributes its squeeze quality
        /// (normal opposition within distance bound). Score 0..1.
        /// </summary>
        public static float ComputeOpposition(
            FingerContactEvent thumb, List<FingerContactEvent> fingers)
        {
            float best = 0f;
            foreach (var finger in fingers)
                best = Mathf.Max(best, PairOppositionScore(thumb, finger));
            return best;
        }

        /// <summary>Squeeze quality of ONE thumb-finger pair: normal
        /// opposition (0.7) within the distance bound plus proximity (0.3).
        /// Pairs beyond the opposition distance bound score 0.</summary>
        public static float PairOppositionScore(FingerContactEvent thumb, FingerContactEvent finger)
        {
            float distance = Vector3.Distance(thumb.Point, finger.Point);
            if (distance > MaxOppositionDistanceM) return 0f;
            float dot = Vector3.Dot(thumb.Normal, finger.Normal);
            float alignment = Mathf.Clamp01(-dot);
            float proximity = 1f - Mathf.Clamp01(distance / MaxOppositionDistanceM);
            return alignment * 0.7f + proximity * 0.3f;
        }

        /// <summary>1 - average pairwise normal dot across non-thumb contacts
        /// (aligned support → ~0; normals spread around a volume → →1).
        /// Fewer than two contacts spread 0 by definition.</summary>
        public static float ComputeNormalSpread(List<FingerContactEvent> fingers)
        {
            if (fingers == null || fingers.Count < 2) return 0f;
            float total = 0f;
            int pairs = 0;
            for (int i = 0; i < fingers.Count; i++)
                for (int j = i + 1; j < fingers.Count; j++)
                {
                    total += Vector3.Dot(fingers[i].Normal, fingers[j].Normal);
                    pairs++;
                }
            return 1f - total / pairs;
        }

        /// <summary>
        /// Classifies the contact region pattern. Same-direction parallel
        /// touches (all contacts on ONE region across non-thumb fingers) are
        /// the explicit false-grasp case the coordinator's combination rules
        /// admit — unless a mode predicate (e.g. Hook on phalanges) matched.
        /// </summary>
        public static GraspRegionPattern ClassifyRegionPattern(
            List<FingerContactEvent> active)
        {
            if (active == null || active.Count == 0)
                return GraspRegionPattern.None;

            var regions = new HashSet<FingerContactRegion>();
            bool anyUnknown = false;
            bool hasThumb = false;
            foreach (var contact in active)
            {
                if (contact.Region == FingerContactRegion.Unknown) anyUnknown = true;
                regions.Add(contact.Region);
                if (contact.Finger == FingerContactFinger.Thumb) hasThumb = true;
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

            if (regions.Count == 1 && active.Count >= MinFingers && !hasThumb)
                return GraspRegionPattern.SameDirectionParallel;
            if (hasTip && !hasPhalanxOrPalm) return GraspRegionPattern.TipsOnly;
            if (hasTip && hasPhalanxOrPalm) return GraspRegionPattern.Mixed;
            if (hasPadOrSide || hasPhalanxOrPalm) return GraspRegionPattern.PadsAndSides;
            return GraspRegionPattern.None;
        }

        static bool IsPhalanx(FingerContactRegion region)
        {
            return region == FingerContactRegion.DistalPhalanx ||
                   region == FingerContactRegion.MiddlePhalanx ||
                   region == FingerContactRegion.ProximalPhalanx;
        }

        static bool IsWrapSurface(FingerContactRegion region)
        {
            return region == FingerContactRegion.Pad ||
                   region == FingerContactRegion.Side ||
                   region == FingerContactRegion.Palm ||
                   IsPhalanx(region);
        }

        static bool IsFinite(Vector3 v)
        {
            return !(float.IsNaN(v.x) || float.IsInfinity(v.x)) &&
                   !(float.IsNaN(v.y) || float.IsInfinity(v.y)) &&
                   !(float.IsNaN(v.z) || float.IsInfinity(v.z));
        }

        static GraspCandidate Refuse(GraspCandidate candidate, GraspRefusalCode code,
            string message, GraspRegionPattern pattern)
        {
            candidate.RefusalCode = code;
            candidate.Refusal = message;
            candidate.RegionPattern = pattern;
            return candidate;
        }
    }
}
