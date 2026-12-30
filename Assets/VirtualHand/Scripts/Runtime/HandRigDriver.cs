using System;
using System.Linq;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Drives a skinned hand rig from 20 normalized [0,1] controls (finger-major:
    /// thumb,index,middle,ring,little; thumb block = CMC flexion, MCP flexion, IP flexion,
    /// opposition; other blocks = MCP, PIP, DIP, spread).
    /// Bones reset to imported local rest rotations before applying profile-local
    /// deltas, with explicit FBX basis and anatomical side conversion.
    /// Values are visual rig controls, not measured joint angles.
    /// </summary>
    public partial class HandRigDriver : MonoBehaviour
    {
        static readonly string[] NativeFingerNames = { "index", "middle", "ring", "pinky" };
        static readonly string[] ThumbChain = { "Thumb1", "Thumb2", "Thumb3" };
        static readonly string[][] Chains =
        {
            new[] { "Index1", "Index2", "Index3" },
            new[] { "Middle1", "Middle2", "Middle3" },
            new[] { "Ring1", "Ring2", "Ring3" },
            new[] { "Little1", "Little2", "Little3" },
        };

        [Tooltip("Optional calibration profile (Resources/Rig/hand_rig_profile.json). " +
                 "When present, per-channel bone/axis/scale/sign come from the same " +
                 "file the Blender build exports; the legacy max fields are ignored.")]
        public TextAsset profileJson;

        [Tooltip("Optional native-rig profile sampled from the imported Elena FF Open/Close clip. " +
                 "When assigned, the 20 controls drive sampled bone-local quaternion deltas.")]
        public ElenaNativeRigProfile nativeProfile;

        [Tooltip("Scales thumb opposition from the centered thumb control. The target is computed " +
                 "from the current thumb and index bone endpoints.")]
        [Range(0f, 1f)] public float nativeOppositionStrength = 1f;

        [Tooltip("Use a bind-pose opposition axis so unrelated index movement does not drag the thumb.")]
        public bool useFixedThumbOppositionReference;

        [Tooltip("Legacy fallback scales, used only when no profile is loaded.")]
        public float maxFlexionDeg = 90f;
        [Tooltip("Max spread degrees for the 4th control of each finger block.")]
        public float maxSpreadDeg = 10f;

        // ------------------------------------------------------------------
        // Inter-finger self-penetration detection (spec 3.2)
        //
        // The rig carries no per-bone skin radii, so a true penetration depth is not
        // computable here. What is computable — and what actually answers "are the
        // fingers overlapping" — is the shortest distance between adjacent fingers'
        // bone centrelines. That is reported as a conservative diagnostic, not as a
        // skin-accurate measurement, and it never silently rewrites the pose.
        // ------------------------------------------------------------------

        [Header("Self-intersection diagnostics")]
        [Tooltip("Measure adjacent-finger clearance after each pose update.")]
        public bool detectSelfIntersection = true;

        [Tooltip("Adjacent finger centrelines closer than this are reported as interpenetrating (metres).")]
        [Range(0.001f, 0.03f)] public float selfIntersectionThresholdMeters = 0.006f;

        /// <summary>Shortest centreline distance found between adjacent fingers, in metres.</summary>
        public float ClosestAdjacentFingerDistance { get; private set; } = float.PositiveInfinity;

        /// <summary>True when that distance fell below <see cref="selfIntersectionThresholdMeters"/>.</summary>
        public bool SelfIntersectionDetected { get; private set; }

        /// <summary>
        /// Measures the clearance between adjacent fingers and updates
        /// <see cref="ClosestAdjacentFingerDistance"/> / <see cref="SelfIntersectionDetected"/>.
        ///
        /// The proximal phalanx of each finger is excluded from the comparison: adjacent
        /// knuckles meet at the palm, so their centrelines are near zero apart in every
        /// pose and including them would make the diagnostic fire constantly. What is
        /// compared is the middle and distal phalanges, which are the parts that can
        /// genuinely cross when a pose over-curls.
        /// </summary>
        public void EvaluateSelfIntersection()
        {
            if (!detectSelfIntersection || _thumb[0] == null || _fingers[0] == null)
            {
                SelfIntersectionDetected = false;
                ClosestAdjacentFingerDistance = float.PositiveInfinity;
                return;
            }

            float closest = float.PositiveInfinity;

            // Thumb against the index finger: the pair that contacts first in a fist.
            closest = Mathf.Min(closest, ChainClearance(_thumb, _fingers[0]));

            for (int f = 0; f < 3; f++)
                closest = Mathf.Min(closest, ChainClearance(_fingers[f], _fingers[f + 1]));

            ClosestAdjacentFingerDistance = closest;
            SelfIntersectionDetected = closest < selfIntersectionThresholdMeters;
        }

        /// <summary>Shortest segment-to-segment distance between two phalanx chains.</summary>
        static float ChainClearance(Transform[] a, Transform[] b)
        {
            if (a == null || b == null)
                return float.PositiveInfinity;

            float best = float.PositiveInfinity;

            // Start at 1: skip the proximal segment, which shares the palm.
            for (int i = 1; i < a.Length - 1; i++)
            {
                if (!a[i] || !a[i + 1]) continue;
                for (int j = 1; j < b.Length - 1; j++)
                {
                    if (!b[j] || !b[j + 1]) continue;
                    float d = SegmentDistance(a[i].position, a[i + 1].position,
                                              b[j].position, b[j + 1].position);
                    if (d < best) best = d;
                }
            }

            return best;
        }

        /// <summary>Shortest distance between two line segments.</summary>
        internal static float SegmentDistance(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            Vector3 d1 = q1 - p1;
            Vector3 d2 = q2 - p2;
            Vector3 r = p1 - p2;
            float a = Vector3.Dot(d1, d1);
            float e = Vector3.Dot(d2, d2);
            float f = Vector3.Dot(d2, r);

            const float eps = 1e-10f;
            float s, t;

            if (a <= eps && e <= eps)
                return Vector3.Distance(p1, p2);

            if (a <= eps)
            {
                s = 0f;
                t = Mathf.Clamp01(f / e);
            }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= eps)
                {
                    t = 0f;
                    s = Mathf.Clamp01(-c / a);
                }
                else
                {
                    float b = Vector3.Dot(d1, d2);
                    float denom = a * e - b * b;
                    s = denom > eps ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }

            Vector3 c1 = p1 + d1 * s;
            Vector3 c2 = p2 + d2 * t;
            return Vector3.Distance(c1, c2);
        }

        HandRigProfile.Channel[] _profile;   // 20 calibrated channels (null = legacy path)

        // Native-clip path (Elena FF). Per-bone control maps are cached at bind
        // time; ApplyNative reuses them without allocating per frame.
        Transform[] _nativeTransforms;
        Quaternion[] _nativeOpen;
        Quaternion[] _nativeDelta;
        int[] _nativeFlexControl;
        int[] _nativeSpreadControl;
        Vector3[] _nativeSpreadAxisLocal;
        int _nativeThumbBaseIndex = -1;
        int _nativeOppositionControl = -1;
        Quaternion _nativeThumbOppositionReference = Quaternion.identity;
        bool _hasNativeThumbOppositionReference;
        Vector3 _openIndexInThumbBasis;
        Transform _nativeThumbEndpoint;
        Transform _thumbProximalEnd;
        internal bool PenOpposition { get; set; }
        Transform _nativeIndexEndpoint;

        Transform[] _thumb = new Transform[3];
        Transform[][] _fingers = new Transform[4][];
        Transform[] _allBones;
        float[] _current = new float[20];
        float[] _target = new float[20];

        [SerializeField] bool _isMirrored;
        public bool IsMirrored { get => _isMirrored; private set => _isMirrored = value; }

        void Awake()
        {
            // Length tuning first: the native path derives spread axes, thumb
            // clearance and contact spheres from the current bone positions.
            ApplyProportionsOnce();
            CacheBonesCore();
        }

        /// <summary>
        /// Applies the finger-length multipliers from
        /// Resources/Rig/ElenaFF/HandProportions once per hand instance.
        ///
        /// Runtime instead of build-time on purpose: bone localPosition is safe to
        /// edit because this driver only ever writes localRotation, and applying it
        /// on Awake means a tuned value shows up on the next Play instead of
        /// requiring a prefab rebuild.  Identity (all 1) leaves the hand untouched.
        /// </summary>
        static HandProportions _cachedProportions;
        static bool _proportionsLookupDone;
        bool _proportionsApplied;

        void ApplyProportionsOnce()
        {
            if (_proportionsApplied)
                return;
            _proportionsApplied = true;

            if (!_proportionsLookupDone)
            {
                _proportionsLookupDone = true;
                _cachedProportions = Resources.Load<HandProportions>("Rig/ElenaFF/HandProportions");
                if (_cachedProportions == null)
                    Debug.Log("[HandRigDriver] no HandProportions asset found under Resources/Rig/ElenaFF; " +
                              "using the model's authored finger lengths.");
            }

            if (_cachedProportions == null || _cachedProportions.IsIdentity)
                return;

            int changed = 0;
            foreach (var bone in GetComponentsInChildren<Transform>(true))
            {
                float scale = _cachedProportions.ScaleFor(bone.name);
                if (Mathf.Approximately(scale, 1f))
                    continue;

                bone.localPosition = bone.localPosition * scale;
                changed++;
            }

            Debug.Log("[HandRigDriver] HandProportions applied to " + changed + " bones on " + name + ".");
        }

        /// <summary>Find bones under this hand root (direct name or name.name.side suffix).</summary>
        public bool CacheBones() => !_controlWriter && CacheBonesCore();

        bool CacheBonesCore()
        {
            if (nativeProfile != null && CacheNativeBones())
            {
                // The native path returns early, but the per-finger chains are still
                // needed: the self-intersection diagnostic and thumb clearance both walk
                // them, and on this rig they must be resolved from the native landmarks
                // rather than the legacy FBX names.
                CacheFingerChains();
                return true;
            }

            CacheFingerChains();
            bool ok = _thumb[0] != null && _fingers[0][0] != null;
            if (!ok)
            {
                Debug.LogWarning($"[HandRigDriver] Missing finger bones under {name}. " +
                                 "Expected names like Index1/Index2/Index3 (optionally .R/.L suffix).");
                return false;
            }
            LoadProfile();
            CacheRest();
            return true;
        }

        /// <summary>Native landmark prefixes, one row per finger, proximal to distal.</summary>
        static readonly string[][] NativeChainLandmarks =
        {
            new[] { "index_01", "index_02", "index_03" },
            new[] { "middle_01", "middle_02", "middle_03" },
            new[] { "ring_01", "ring_02", "ring_03" },
            new[] { "pinky_01", "pinky_02", "pinky_03" }
        };

        static readonly string[] NativeThumbLandmarks = { "thumb_01", "thumb_02", "thumb_03" };

        /// <summary>
        /// Fills <see cref="_thumb"/> and <see cref="_fingers"/> on whichever rig layout
        /// is present: the legacy FBX names first, then the Elena native landmarks. Runs
        /// on both paths so downstream diagnostics never see a half-filled chain.
        /// </summary>
        void CacheFingerChains()
        {
            for (int i = 0; i < 3; i++)
                _thumb[i] = FindBone(ThumbChain[i]) ?? FindNativeBone(NativeThumbLandmarks[i]);

            for (int f = 0; f < 4; f++)
            {
                if (_fingers[f] == null)
                    _fingers[f] = new Transform[3];
                for (int j = 0; j < 3; j++)
                    _fingers[f][j] = FindBone(Chains[f][j]) ?? FindNativeBone(NativeChainLandmarks[f][j]);
            }
        }

        /// <summary>
        /// Resolves a native landmark by name. Searches the cached arrays first, then the
        /// hierarchy: on the native path <see cref="_allBones"/> is never filled (only the
        /// legacy fallback builds it), so relying on it alone left every chain empty.
        /// </summary>
        Transform FindNativeBone(string landmark)
        {
            if (_nativeTransforms != null)
                foreach (var t in _nativeTransforms)
                    if (t && ElenaNativeRigProfile.MatchesBone(t.name, landmark))
                        return t;

            if (_allBones != null)
                foreach (var t in _allBones)
                    if (t && ElenaNativeRigProfile.MatchesBone(t.name, landmark))
                        return t;

            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t && ElenaNativeRigProfile.MatchesBone(t.name, landmark))
                    return t;

            return null;
        }

        /// <summary>Bind the sampled native Elena bones without changing the 20-control contract.</summary>
        bool CacheNativeBones()
        {
            if (!nativeProfile.IsValid)
            {
                Debug.LogWarning("[HandRigDriver] native profile is incomplete; ignoring it.");
                return false;
            }
            bool hadNativePose = _nativeTransforms != null;
            var transforms = new System.Collections.Generic.List<Transform>();
            var open = new System.Collections.Generic.List<Quaternion>();
            var delta = new System.Collections.Generic.List<Quaternion>();
            var all = GetComponentsInChildren<Transform>(true);
            foreach (var bone in nativeProfile.bones)
            {
                Transform t = null;
                if (!string.IsNullOrEmpty(bone.path)) t = transform.Find(bone.path);
                if (t == null)
                    foreach (var candidate in all)
                        if (candidate.name == bone.name) { t = candidate; break; }
                if (t == null)
                {
                    Debug.LogWarning($"[HandRigDriver] native bone missing: {bone.path ?? bone.name}");
                    return false;
                }
                Quaternion d = Quaternion.Inverse(bone.openLocal) * bone.closedLocal;
                if (Quaternion.Dot(d, Quaternion.identity) < 0f)
                    d = new Quaternion(-d.x, -d.y, -d.z, -d.w);
                transforms.Add(t);
                open.Add(bone.openLocal);
                delta.Add(d.normalized);
            }
            _nativeTransforms = transforms.ToArray();
            probeChain = new int[_nativeTransforms.Length];
            _nativeOpen = open.ToArray();
            _nativeDelta = delta.ToArray();
            _nativeFlexControl = new int[_nativeTransforms.Length];
            _nativeSpreadControl = new int[_nativeTransforms.Length];
            _nativeSpreadAxisLocal = new Vector3[_nativeTransforms.Length];
            _nativeThumbBaseIndex = -1;
            _nativeOppositionControl = -1;
            for (int b = 0; b < _nativeTransforms.Length; b++)
            {
                string boneName = nativeProfile.bones[b].name;
                int control = NativeFlexControlForName(boneName);
                // Preserve any animated native bone not covered by the named
                // anatomy map. It follows overall flexion and reaches the exact
                // sampled clip pose when all curl controls are fully closed.
                if (control == -1 && Quaternion.Angle(Quaternion.identity, _nativeDelta[b]) > 0.01f)
                    control = -3;
                _nativeFlexControl[b] = control;
                _nativeSpreadControl[b] = -1;
                if (ElenaNativeRigProfile.MatchesBone(boneName, "thumb_base")) _nativeThumbBaseIndex = b;
            }

            _nativeOppositionControl = -1;
            for (int i = 0; i < nativeProfile.bindings.Length; i++)
            {
                var binding = nativeProfile.bindings[i];
                if (binding == null) return false;
                int found = -1;
                for (int b = 0; b < nativeProfile.bones.Length; b++)
                    if (nativeProfile.bones[b].path == binding.bonePath) { found = b; break; }
                if (found < 0)
                {
                    Debug.LogWarning("[HandRigDriver] native binding has unknown bone: " + binding.bonePath);
                    return false;
                }
                if (!binding.centered) continue;
                string boneName = nativeProfile.bones[found].name;
                if (ElenaNativeRigProfile.MatchesBone(boneName, "thumb_base"))
                {
                    _nativeOppositionControl = binding.control;
                    continue;
                }
                // Older generated profiles reference the metacarpal base.
                // Both profile versions apply lateral rotation at the MCP.
                int finger = binding.control / 4 - 1;
                if (finger < 0 || finger >= NativeFingerNames.Length || binding.control % 4 != 3) continue;
                string stem = NativeFingerNames[finger];
                if (!ElenaNativeRigProfile.MatchesBone(boneName, stem + "_base") &&
                    !ElenaNativeRigProfile.MatchesBone(boneName, stem + "_01")) continue;
                int mcp = FindNativeIndex(stem + "_01");
                if (mcp >= 0) _nativeSpreadControl[mcp] = binding.control;
            }

            _nativeThumbEndpoint = FindNativeSegmentTransform("thumb_03.R_end");
            _thumbProximalEnd = FindNativeSegmentTransform("thumb_02");
            _nativeIndexEndpoint = FindNativeSegmentTransform("index_03.R_end");
            // Spread axes must be measured from the authored open pose, including on rebind.
            for (int b = 0; b < _nativeTransforms.Length; b++)
                if (_nativeTransforms[b] != null) _nativeTransforms[b].localRotation = _nativeOpen[b];
            CacheNativeSpreadAxes();
            CacheThumbClearance();
            CacheManualClosure();
            CacheNativeThumbOppositionReference();
            if (_nativeThumbBaseIndex < 0 || _nativeThumbEndpoint == null || _nativeIndexEndpoint == null)
                Debug.LogWarning("[HandRigDriver] native thumb opposition endpoints are unavailable; " +
                                 "the centered thumb opposition control cannot align the pads.");

            _profileOpen = nativeProfile.openControls;
            _profileFist = nativeProfile.fistControls;
            _profilePinch = nativeProfile.pinchControls;
            if (!hadNativePose)
            {
                Array.Copy(_profileOpen, _current, 20);
                Array.Copy(_profileOpen, _target, 20);
            }
            ApplyNative(_current);
            Debug.Log("[HandRigDriver] native profile active (" + _nativeTransforms.Length + " bones, " +
                      nativeProfile.bindings.Length + " control bindings).");
            return true;
        }

        /// <summary>Load the shared calibration profile (Blender-exported JSON).</summary>
        public void LoadProfile()
        {
            if (profileJson != null &&
                HandRigProfile.TryParseText(profileJson.text, out var p))
            {
                _profile = p.Channels;
                _profileOpen = p.Open;
                _profileFist = p.Fist;
                _profilePinch = p.Pinch;
                Debug.Log($"[HandRigDriver] profile loaded ({_profile.Length} channels, " +
                          "Resources/Rig/hand_rig_profile.json).");
            }
            else
            {
                _profile = null; // legacy maxFlexionDeg path
            }
        }

        public bool HasNativeProfileBindings => _nativeTransforms != null;
        public bool HasProfile => _profile != null || _nativeTransforms != null;

        /// <summary>
        /// The 20 controls currently driving this hand, read-only.
        /// Gesture recognition and the guidance hand use this so they classify and
        /// blend what the hand is actually doing rather than a parallel copy that
        /// could drift out of step. Callers must not mutate the array.
        /// </summary>
        public float[] LastControls => _current;
        public float[] ProfileOpen => _profileOpen;
        public float[] ProfileFist => _profileFist;
        public float[] ProfilePinch => _profilePinch;
        float[] _profileOpen, _profileFist, _profilePinch;

        Transform FindBone(string name)
        {
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t.name == name || t.name.StartsWith(name + ".") || t.name.StartsWith(name + "_"))
                    return t;
            return null;
        }

        Quaternion[] _restLocalRot;  // bone-local rest rotation as imported (FBX axes preserved)

        void CacheRest()
        {
            var list = new System.Collections.Generic.List<Transform>();
            list.AddRange(_thumb);
            foreach (var c in _fingers) list.AddRange(c);
            _allBones = list.ToArray();
            _restLocalRot = new Quaternion[_allBones.Length];
            for (int i = 0; i < _allBones.Length; i++)
            {
                var t = _allBones[i];
                // bone-LOCAL rest rotation exactly as the FBX import provides it.
                // Blender authored pose angles in this same local space, so
                // writing localRotation directly reproduces the preview poses
                // regardless of any root/armature node rotation or task anchors.
                _restLocalRot[i] = t != null ? t.localRotation : Quaternion.identity;
            }
        }

        /// <summary>
        /// Anatomical side for the frozen mirrored rig: X curl keeps its sign;
        /// Y/Z controls need a separate left-side conversion before FBX conversion.
        /// </summary>
        public void SetMirrored(bool mirrored) => IsMirrored = mirrored;

        /// <summary>Returns true when all 20 values are finite and in [0,1].</summary>
        public static bool IsValidControlArray(float[] c)
        {
            if (c == null || c.Length != 20)
                return false;
            for (int i = 0; i < 20; i++)
            {
                float v = c[i];
                if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f || v > 1f)
                    return false;
            }
            return true;
        }

        HandInputRouter _controlWriter;
        internal bool RetryBlockedPad { get; set; }
        internal bool FreeWrapJoints { get; set; }
        internal bool SideGripWrap { get; set; }
        // A side-cue sequence is authored against the live index. Free wrist
        // approaches instead keep a stable, open index reference. Keep the
        // wrist sweep enabled in both modes, independently for each hand.
        bool calibratedSideGrip;
        bool FreeSideWrap => SideGripWrap && !calibratedSideGrip;

        // A change of reference must not displace a loaded pad. Check the
        // actual controls before accepting a new target, including after edits.
        internal bool CanStartCalibratedGrip => SideGripWrap && (calibratedSideGrip ||
            (!SlidingSurface && !loadedArch.HasValue && _nativeOppositionControl >= 0 &&
             _current[_nativeOppositionControl] == .5f &&
             (!wrapArch.HasValue || wrapArch.Value == MeanArch(_current))));

        internal bool BeginCalibratedSideGrip()
        {
            if (!CanStartCalibratedGrip) return false;
            if (calibratedSideGrip) return true;
            calibratedSideGrip = true;
            wrapArch = null;
            _blockedFingerGeometry = null;
            return true;
        }
        internal const float DesktopGraspPenetrationToleranceM = 0.00035f;
        internal ElenaSkinContactSampler GraspDeskSampler { get; set; }
        internal GraspGeometryTarget SlidingSurface { get; set; }

        internal bool GuardFreeRing { get; set; }
        internal bool GuardEdgeSpread { get; set; }
        internal float EdgeExtension { get; set; }
        internal bool WidePinch { get; set; }
        bool edgeGrip;
        float? loadedArch, wrapArch;

        // The native palm arch is normally the mean MCP flexion. With
        // several pads already loaded against a plane, letting an unloaded
        // digit bend that shared parent pushes the supporting skin through it.
        internal void SetEdgeGrip(bool enabled, bool loaded, bool penSupport = false)
        {
            float? arch = (enabled || WidePinch || penSupport) && loaded ? loadedArch ?? MeanArch(_current) : (float?)null;
            if (edgeGrip == enabled && loadedArch == arch) return;
            edgeGrip = enabled;
            loadedArch = arch;
            _blockedFingerGeometry = null;
        }

        static float MeanArch(float[] v) =>
            (Mathf.Clamp01(v[4]) + Mathf.Clamp01(v[8]) +
             Mathf.Clamp01(v[12]) + Mathf.Clamp01(v[16])) * .25f;

        // Calibrated from Elena's distal support plane. Attenuate only the
        // two longer chains, leaving all abduction and neutral inputs intact.
        void LimitEdgeFlexion(float[] v)
        {
            for (int i = 0; i < 3; ++i)
            {
                v[8 + i] *= Mathf.Lerp(.8371f, .860865f, EdgeExtension);
                v[12 + i] *= Mathf.Lerp(.76216f, .777706f, EdgeExtension);
            }
        }

        // A small residual from a blocked wrist command can be taken up by
        // individual pads. These are joint requests, never contact samples.
        readonly float[] padOffsets = new float[20];
        readonly float[] padTargets = new float[20];
        readonly float[] padStep = new float[20];
        bool hasPadOffsets;

        internal void ResetPadOffsets()
        {
            if (!hasPadOffsets) return;
            Array.Clear(padOffsets, 0, padOffsets.Length);
            hasPadOffsets = false;
            _blockedFingerGeometry = null;
        }

        internal void DistributeBlockedMotion(ElenaSkinContactSampler.SkinSample[] samples,
            int mask, Vector3 blocked, float standOff)
        {
            if (!SlidingSurface || !GraspDeskSampler || !samples[0].Valid) return;
            for (int i = 0; i < 5; i++)
            {
                if ((mask & (1 << i)) == 0 || !samples[i].Valid) continue;
                var sample = samples[i];
                var n = sample.Surface.SurfaceNormalWorld;
                float gap = sample.Surface.SignedDistanceM - standOff;
                if (gap <= .00001f || gap > .006f || !sample.Surface.GeometryValid) continue;
                float travel = Mathf.Min(.0008f, Mathf.Min(.85f * gap, -Vector3.Dot(n, blocked)));
                if (travel > 0f) AdjustPad(i, sample.HandSurfaceWorldM, -n * travel);
            }
        }

        internal void AdjustPad(int i, Vector3 point, Vector3 displacement)
        {
            if (!SlidingSurface || !GraspDeskSampler || !GraspDeskSampler.TryGetTipTransform(
                (Neuralife.VirtualHand.Interaction.FingerContactFinger)i, out var tip, out _)) return;
            if (!TryPlanPadMotion(i, tip, point, displacement, padStep)) return;
            for (int k = 4*i; k < 4*i+4; k++)
                padOffsets[k] = Mathf.Clamp(padOffsets[k] + padStep[k] - _current[k], -.055f, .055f);
            hasPadOffsets = true;
        }

        bool UsesCapArc => hasPadOffsets && SlidingSurface &&
            SlidingSurface.shape == GraspGeometryTarget.SurfaceShape.Cylinder;
        float priorArc, inputArc;
        float rollBudget;

        // Share a rolling command across loaded pads. Sum of squared
        // joint increments cannot increase. A stationary digit is excluded.
        internal static float SharedRollBudget(int mask, float[] previous, float[] requested)
        {
            float sum = 0;
            int count = 0;
            for (int i = 0; i < 5; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                float effort = 0;
                for (int j = 4*i; j < 4*i + 4; j++)
                {
                    float delta = requested[j] - previous[j];
                    effort += delta * delta;
                }
                if (effort < 1e-10f) continue;
                sum += effort;
                count++;
            }
            return count > 0 ? Mathf.Sqrt(sum / count) : 0f;
        }
        readonly float[] lastRollRequest = new float[20];
        int _rollingPads;
        internal int RollingPads
        {
            get => _rollingPads;
            set
            {
                if (_rollingPads == value) return;
                priorArc = inputArc = 0f;
                _rollingPads = value;
                _blockedFingerGeometry = null;
            }
        }
        (int Pose, int Surfaces)? _blockedFingerGeometry;
        float[] _blockedFingerControls;

        // The full tracked skin consumes the same authorized 26-joint observation
        // after both hands have routed. Never write a second pose over its bind frame.
        internal bool UsesTrackedJointSkin { get; set; }

        internal bool TryClaimControlWriter(HandInputRouter writer)
        {
            if (_controlWriter && _controlWriter != writer) return false;
            _controlWriter = writer;
            return true;
        }

        internal void ReleaseControlWriter(HandInputRouter writer)
        {
            if (_controlWriter == writer) { _controlWriter = null; ManualClosure = false; }
        }

        internal bool ApplyRoutedControls(HandInputRouter writer, float[] controls, bool manualClosure = false,
            GraspGeometryTarget opening = null)
        {
            if (!isActiveAndEnabled || !writer || _controlWriter != writer ||
                !IsValidControlArray(controls))
                return false;
            ManualClosure = manualClosure;
            if (UsesTrackedJointSkin)
            {
                Array.Copy(controls, _target, 20);
                Array.Copy(controls, _current, 20);
            }
            else if (!GraspDeskSampler)
                ApplyInstantControls(controls);
            else
                ApplyGraspConstrainedControls(opening ? UnloadPads(opening, controls) : controls);
            return true;
        }

        // Project an opening command onto the unilateral contact normals of
        // loaded pads. Only the normal component changes. The regular full
        // skin sweep below still checks the table, tools and the opposite hand.
        float[] UnloadPads(GraspGeometryTarget surface, float[] requested)
        {
            if (_nativeTransforms == null ||
                !GraspDeskSampler.TryReadBakedSkin(out var points, out var labels))
                return requested;
            // The contact normal may switch from the top to the side of
            // a rim as the finger opens. Re-evaluate the actual skinned pad
            // after each projected step, not just the initial closest point.
            float relief = GraspDeskSampler.OpeningClearanceM;
            const float proximity = .004f;
            Span<float> gap = stackalloc float[5];
            Span<int> closest = stackalloc int[5];
            Span<Vector3> normal = stackalloc Vector3[5];
            var local = surface.transform.worldToLocalMatrix;
            Array.Copy(requested, padTargets, 20);
            try
            {
                for (int pass = 0; pass < 4; pass++)
                {
                    var pose = pass == 0 ? _current : padStep;
                    if (pass > 0)
                    {
                        Array.Copy(padTargets, pose, 20);
                        ApplyNative(pose);
                        if (!GraspDeskSampler.TryReadBakedSkin(out points, out labels)) return requested;
                    }
                    gap.Fill(proximity);
                    bool near = false;
                    for (int i = 0; i < points.Count; i++)
                    {
                        int digit = labels[i];
                        if (digit >= 0 && surface.TryProjectLocal(local.MultiplyPoint3x4(points[i]),
                            out _, out var n, out float distance) && distance < gap[digit])
                        {
                            near = true;
                            gap[digit] = distance;
                            closest[digit] = i;
                            normal[digit] = n;
                        }
                    }
                    if (!near)
                    {
                        if (pass == 0) GraspDeskSampler.EndOpening();
                        break;
                    }
                    bool adjusted = false;
                    for (int digit = 0; digit < 5; digit++)
                    {
                        if (gap[digit] >= (pass == 0 ? proximity : relief - .00001f)) continue;
                        if (!GraspDeskSampler.TryGetTipTransform(
                            (Neuralife.VirtualHand.Interaction.FingerContactFinger)digit, out var tip, out _)) continue;
                        ProbePadJacobian(digit, tip, points[closest[digit]], pose);
                        Vector4 g = default, step = default;
                        int first = 4 * digit;
                        Vector3 direction = surface.transform.TransformDirection(normal[digit]);
                        for (int j = 0; j < 4; j++)
                        {
                            g[j] = Vector3.Dot(columns[j], direction);
                            step[j] = padTargets[first+j] - _current[first+j];
                        }
                        float remaining = relief - gap[digit];
                        if (pass == 0) remaining -= Vector4.Dot(g, step);
                        if (!(remaining > 0f && g.sqrMagnitude > 1e-9f)) continue;
                        Vector4 change = g * (remaining / g.sqrMagnitude);
                        // Bound total compliance, not just each iteration.
                        const float limit = .024f;
                        for (int j = 0; j < 4; j++)
                        {
                            float command = requested[first+j] - _current[first+j];
                            float amount = Mathf.Clamp(step[j] + change[j], Mathf.Min(-limit,command), Mathf.Max(limit,command));
                            padTargets[first+j] = Mathf.Clamp01(_current[first+j] + amount);
                        }
                        adjusted = true;
                    }
                    if (pass > 0 && !adjusted) break;
                }
                return padTargets;
            }
            finally { ApplyNative(_current); }
        }

        void ApplyGraspConstrainedControls(float[] requested)
        {
            if (RollingPads != 0 && UsesCapArc)
                rollBudget = SharedRollBudget(RollingPads, lastRollRequest, requested);
            if (RollingPads == 0 && SlidingSurface && hasPadOffsets)
                Array.Copy(requested, lastRollRequest, 20);
            if (WidePinch && SlidingSurface)
            {
                // Keep the pinch open enough for the remaining pads to
                // roll onto the sphere without disturbing the loaded thumb.
                Array.Copy(requested, padTargets, padTargets.Length);
                for (int k = 4; k < 7; k++) padTargets[k] *= .5f;
                requested = padTargets;
            }
            else if (edgeGrip && SlidingSurface)
            {
                Array.Copy(requested, padTargets, padTargets.Length);
                LimitEdgeFlexion(padTargets);
                requested = padTargets;
            }
            else if (hasPadOffsets && SlidingSurface && RollingPads == 0)
            {
                for (int i = 0; i < 20; i++)
                    padTargets[i] = Mathf.Clamp01(requested[i] + padOffsets[i]);
                requested = padTargets;
            }
            // Approaching the cap, the idle ring MCP may converge on a
            // loaded middle finger. Restrict only excess inward spread and
            // sweep the result through the same full-skin collision limits.
            if (GuardFreeRing && SlidingSurface && requested[11] + requested[15] < .4f)
            {
                if (requested != padTargets) Array.Copy(requested, padTargets, 20);
                padTargets[15] = .4f - requested[11];
                requested = padTargets;
            }
            var geometry = GraspDeskSampler.ReadDeskState();
            if (_blockedFingerGeometry == geometry && requested.SequenceEqual(_blockedFingerControls))
                return;
            _blockedFingerGeometry = null;

            // Sweep each digit independently so the first finger touching an
            // object does not stop the other fingers from closing around it.
            float clearance = GraspDeskSampler.FingerLimit();
            if (float.IsNegativeInfinity(clearance) || float.IsNaN(clearance))
                return;
            // An MCP drives both a finger and the shared palm arch. Resolve
            // the digits first so a loaded web does not lock all four MCPs.
            if (FreeSideWrap && !loadedArch.HasValue)
                wrapArch ??= MeanArch(_current);
            Array.Copy(_current, _target, _current.Length);
            for (int first = 0; first < _current.Length; first += 4)
            {
                float delta = 0f;
                for (int channel = first; channel < first + 4; channel++)
                    delta = Mathf.Max(delta, Mathf.Abs(requested[channel] - _current[channel]));
                if (delta <= 0.00001f)
                    continue;

                int samples = Mathf.CeilToInt(delta / 0.1f);
                float safe = 0f;
                for (int sample = 1; sample <= samples; sample++)
                {
                    float amount = (float)sample / samples;
                    if (TestGraspFinger(first, requested, amount, clearance))
                    {
                        safe = amount;
                        continue;
                    }
                    // A blocked grip may be re-evaluated each tick as the
                    // loaded body settles. If even the smallest step of this
                    // search hits a surface, never try to pass through it.
                    const int refinements = 6;
                    float minimumStep = amount / (1 << refinements);
                    if (sample == 1 && !TestGraspFinger(first, requested, minimumStep, clearance))
                        break;
                    float blocked = amount;
                    for (int iteration = 0; iteration < refinements; iteration++)
                    {
                        float middle = (safe + blocked) * 0.5f;
                        if ((sample == 1 && middle == minimumStep) ||
                            TestGraspFinger(first, requested, middle, clearance))
                            safe = middle;
                        else
                            blocked = middle;
                    }
                    break;
                }
                for (int channel = first; channel < first + 4; channel++)
                    _target[channel] = Mathf.Lerp(_current[channel], requested[channel], safe);
                bool rolling = (RollingPads & (1 << (first/4))) != 0;
                // At a die edge one hinge can stop before the other joints.
                // Sweep the remaining command without changing the contact floor.
                bool tripod = RetryBlockedPad && first < 12;
                bool closingWrap = FreeWrapJoints && first >= 4 && first < 16 &&
                    requested[first] > _current[first];
                // On the formal pouring desk, the web can reach the rim before
                // a distal pad. Let each unblocked channel use only the remaining
                // requested excursion, subject to the same full-skin sweep.
                if (safe < 1f && (FreeSideWrap || tripod || closingWrap || (hasPadOffsets && SlidingSurface && !rolling)))
                    MoveAlongFreeJoints(first, requested, clearance);
                else if (SlidingSurface && (safe < 1f || rolling))
                    SlideAtContact(first, requested, clearance, rolling);
                else if (safe < 1f && first < 8 && requested[first] > _current[first] &&
                         GraspDeskSampler.ReceivingBox())
                    MoveAlongFreeJoints(first, requested, clearance);
                else if (safe < 1f && GraspDeskSampler.GuardCylinderRelease &&
                         requested[first] < _current[first] && requested[first+1] < _current[first+1])
                    MoveAlongFreeJoints(first, requested, clearance);
                // Only an unloaded cylindrical approach can share the web
                // between thumb and index. No new controls during release.
                if (first == 4 && FreeSideWrap && requested[4] > _target[4] &&
                    requested[0] >= _current[0] && requested[1] >= _current[1] &&
                    requested[3] <= _target[3] && _target[3] < .5f &&
                    GraspDeskSampler.UnloadedDeskHand())
                    ShareWebClearance(requested, clearance);
            }
            if (RollingPads != 0)
            {
                Array.Copy(requested, lastRollRequest, 20);
                if (Mathf.Abs(inputArc) > 1e-9f) priorArc = inputArc;
                inputArc = 0;
            }
            bool moved = !_current.SequenceEqual(_target);
            if (wrapArch.HasValue && FreeSideWrap && !loadedArch.HasValue)
            {
                float prior = wrapArch.Value;
                float desiredArch = MeanArch(_target);
                if (prior != desiredArch)
                {
                    wrapArch = Mathf.MoveTowards(prior,desiredArch,.04f);
                    ApplyPose(_target);
                    if (GraspDeskSampler.FingerLimit(clearance) >= clearance)
                        moved = true;
                    else wrapArch = prior;
                }
            }
            Array.Copy(_target, _current, _current.Length);
            ApplyPose(_current);
            EvaluateSelfIntersection();
            // Reuse only a settled refusal. Partial progress can change what
            // the next digit is able to do on the following step.
            if (!moved)
            {
                _blockedFingerControls ??= new float[_current.Length];
                Array.Copy(requested, _blockedFingerControls, _current.Length);
                _blockedFingerGeometry = GraspDeskSampler.ReadDeskState();
            }
        }

        // One small coupled sweep. Return opposition toward neutral only
        // when that pose and the subsequent index MCP step both clear the skin.
        void ShareWebClearance(float[] requested, float clearance)
        {
            float thumb = _target[3], index = _target[4];
            float next = Mathf.Min(requested[4], _current[4] + .04f);
            if (next <= index) return;
            for (int k=0; k<5; ++k)
            {
                _target[3] = Mathf.Min(thumb + .0025f*(1<<k), .5f);
                _target[4] = index;
                ApplyPose(_target);
                if (!(GraspDeskSampler.FingerLimit(clearance) >= clearance)) break;
                _target[4] = next;
                ApplyPose(_target);
                if (GraspDeskSampler.FingerLimit(clearance) >= clearance) return;
                if (_target[3] == .5f) break;
            }
            _target[3] = thumb;
            _target[4] = index;
            ApplyPose(_target);
        }

        // A single blocked joint need not arrest the rest of the digit.
        // Sweep only the residual motion towards the requested joint values.
        void MoveAlongFreeJoints(int first, float[] requested, float clearance)
        {
            for (int k = first; k < first+4; k++)
            {
                float start = _target[k];
                int count = Mathf.CeilToInt(Mathf.Abs(requested[k]-start) / .04f);
                for (int i = 1; i <= count; i++)
                {
                    float previous = _target[k];
                    _target[k] = Mathf.Lerp(start, requested[k], (float)i/count);
                    ApplyPose(_target);
#if UNITY_EDITOR
                    float measured = GraspDeskSampler.FingerLimit(clearance);
                    if (measured >= clearance) continue;
                    if (FingerRefused != null)
                    {
                        var prior = FingerSlice(_target,first);
                        prior[k-first] = previous;
                        FingerRefused(first,k,(float)i/count,clearance,measured,prior,
                            FingerSlice(requested,first),FingerSlice(_target,first));
                    }
#else
                    if (GraspDeskSampler.FingerLimit(clearance) >= clearance) continue;
#endif
                    _target[k] = previous;
                    break;
                }
            }
        }

        // Project the residual joint command onto the digit's contact tangent.
        // The gradient comes from the actual skinned distal patch; the final
        // candidate still passes the full hand, table and object sweep.
        void SlideAtContact(int first, float[] requested, float clearance, bool rolling)
        {
            float Gap()
            {
                ApplyPose(_target);
                if (!GraspDeskSampler.TryReadBakedSkin(out var points, out var labels))
                    return float.NaN;
                float gap = float.PositiveInfinity;
                var m = SlidingSurface.transform.worldToLocalMatrix;
                for (int i = 0; i < points.Count; i++)
                    if (labels[i] == first/4 && SlidingSurface.TryProjectLocal(
                            m.MultiplyPoint3x4(points[i]),out _,out _,out float distance))
                        gap = Mathf.Min(gap, distance);
                return gap;
            }

            Vector4 safePose = default;
            for (int i = 0; i < 4; i++)
            {
                safePose[i] = _target[first+i];
                if (rolling) _target[first+i] = _current[first+i];
            }
            float gap = Gap();
            if (!float.IsFinite(gap) || gap > .001f)
            {
                for (int i = 0; i < 4; i++) _target[first+i] = safePose[i];
                return;
            }
            Vector4 basePose = default, remaining = default, gradient = default;
            Vector4 rollJacobian = default;
            Transform tip = null;
            Vector3 arc = default, origin = default;
            if (rolling && UsesCapArc && GraspDeskSampler.PalmReference)
            {
                var centre = Vector3.zero;
                int count = 0;
                for (int f = 0; f < 5; f++)
                {
                    if ((RollingPads & (1 << f)) == 0 || !GraspDeskSampler.TryGetTipTransform(
                        (Neuralife.VirtualHand.Interaction.FingerContactFinger)f, out var end, out _)) continue;
                    if (f == first / 4) tip = end;
                    centre += end.position;
                    count++;
                }
                if (tip && count >= 3)
                {
                    origin = tip.position;
                    arc = Vector3.Cross(GraspDeskSampler.PalmReference.right, origin - centre / count).normalized;
                }
                else tip = null;
            }
            for (int i = 0; i < 4; i++)
            {
                int k = first + i;
                float x = basePose[i] = _target[k];
                remaining[i] = requested[k] - (tip ? lastRollRequest[k] : x);
                if (i == 3 && (!rolling || (first != 0 && !tip) || (tip && x <= 0f && requested[k] <= 0f))) continue;
                float h = x < .999f ? .001f : -.001f;
                _target[k] = x + h;
                gradient[i] = (Gap() - gap) / h;
                if (tip) rollJacobian[i] = Vector3.Dot(tip.position - origin, arc) / h;
                _target[k] = x;
            }
            if (tip && remaining.sqrMagnitude >= 1e-10f)
                remaining = remaining.normalized * rollBudget;
            // Penalize corrections at the distal hinge. The proximal hinge
            // has the longer lever for accommodating pad pressure.
            var correction = new Vector4(gradient.x, .5f * gradient.y, .25f * gradient.z, gradient.w);
            float norm = Vector4.Dot(correction, gradient);
            if (!float.IsFinite(norm) || norm < 1e-9f)
            {
                for (int i = 0; i < 4; i++) _target[first+i] = safePose[i];
                return;
            }
            Vector4 step = remaining - correction * (Vector4.Dot(remaining,gradient)/norm);
            step *= Mathf.Min(1f,.025f/Mathf.Max(step.magnitude,1e-6f));
            float floor = SlidingSurface.FingerStopOffsetM - DesktopGraspPenetrationToleranceM;
            float release = floor + .00003f - gap;
            if (!rolling) release = Mathf.Max(0f,release);
            for (int pass = 0; pass < 3; pass++)
            {
                Vector4 candidate = step + correction * (release/norm);
                if (rolling)
                {
                    // Reserve normal motion before spending the remaining command
                    // budget along the tangent. Constrain to mechanically available axes.
                    var axis = gradient;
                    for (int k=0;k<4;k++)
                        if ((basePose[k] <= 0 && axis[k]*release < 0) ||
                            (basePose[k] >= 1 && axis[k]*release > 0)) axis[k]=0;
                    var normal = axis * (release/Mathf.Max(axis.sqrMagnitude,1e-9f));
                    var tangent = remaining - axis * (Vector4.Dot(axis, remaining)/Mathf.Max(axis.sqrMagnitude,1e-9f));
                    if (tip && rollJacobian.sqrMagnitude > 1e-9f)
                    {
                        // Bias the null-space step toward the commanded arc.
                        // Preserve the tangent budget and reject negative work below.
                        var roll = rollJacobian - axis * (Vector4.Dot(rollJacobian, axis) /
                            Mathf.Max(axis.sqrMagnitude, 1e-9f));
                        float work = Vector4.Dot(roll, tangent);
                        if (pass == 0) inputArc += work;
                        if (Mathf.Abs(work) > 1e-9f)
                        {
                            var direction = roll.normalized * Mathf.Sign(priorArc == 0f ? work : priorArc);
                            float alignment = Vector4.Dot(direction, tangent.normalized);
                            if (alignment < .15f)
                                direction += tangent.normalized * (.15f - alignment);
                            tangent = direction.normalized * remaining.magnitude;
                        }
                    }
                    float budget = Mathf.Min(.025f, remaining.magnitude);
                    normal *= Mathf.Min(1f,budget/Mathf.Max(normal.magnitude,1e-7f));
                    float free = Mathf.Sqrt(Mathf.Max(0f,budget*budget-normal.sqrMagnitude));
                    candidate = normal + tangent * (Mathf.Min(1f,free/Mathf.Max(tangent.magnitude,1e-7f))/(1<<pass));
                    if (Vector4.Dot(candidate,remaining) <= 0f)
                    {
                        // The moving surface can compress a stationary pad. Reject
                        // tangential work against the command but relieve pressure
                        // along the measured outward normal within the same budget.
                        if (gap >= floor || normal.sqrMagnitude < 1e-12f) break;
                        candidate = normal * ((floor-gap)/release);
                    }
                }
                if (candidate.magnitude > .03f || (!rolling && Vector4.Dot(candidate,remaining) <= 0f)) break;
                for (int i = 0; i < 4; i++)
                    _target[first+i] = Mathf.Clamp01(basePose[i]+candidate[i]);
                ApplyPose(_target);
                if (GraspDeskSampler.FingerLimit(clearance) >= clearance) return;
                step *= .5f;
            }
            for (int i = 0; i < 4; i++) _target[first+i] = rolling ? basePose[i] : safePose[i];
        }

#if UNITY_EDITOR
        // Values only. The observer receives no control buffers and cannot return a decision.
        internal Action<int,int,float,float,float,Vector4,Vector4,Vector4> FingerRefused;
        internal Vector2 ProbeArch => new Vector2(loadedArch ?? wrapArch ?? MeanArch(_current), loadedArch ?? wrapArch ?? MeanArch(_target));
        static Vector4 FingerSlice(float[] v, int f) => new Vector4(v[f],v[f+1],v[f+2],v[f+3]);
#endif
        bool TestGraspFinger(int first, float[] requested, float amount, float minimumClearance)
        {
            for (int channel = first; channel < first + 4; channel++)
                _target[channel] = Mathf.Lerp(_current[channel], requested[channel], amount);
            ApplyPose(_target);
#if UNITY_EDITOR
            float measured = GraspDeskSampler.FingerLimit(minimumClearance);
            bool accepted = measured >= minimumClearance;
            if (!accepted)
                FingerRefused?.Invoke(first, -1, amount, minimumClearance, measured, FingerSlice(_current,first),
                    FingerSlice(requested,first), FingerSlice(_target,first));
            return accepted;
#else
            return GraspDeskSampler.FingerLimit(minimumClearance) >= minimumClearance;
#endif
        }

        internal bool SmoothRoutedControls(HandInputRouter writer, float[] controls, float smooth, float dt)
        {
            if (!isActiveAndEnabled || !writer || _controlWriter != writer ||
                !IsValidControlArray(controls))
                return false;
            ManualClosure = false;
            ApplySmoothControls(controls, smooth, dt);
            return true;
        }

        /// <summary>Apply 20 controls instantly on a rig without an exclusive router.</summary>
        public void SetControls(float[] c)
        {
            if (_controlWriter) return;
            if (c == null || c.Length != 20)
            {
                Debug.LogWarning("[HandRigDriver] SetControls expects 20 values; ignoring frame.");
                return;
            }
            if (!IsValidControlArray(c))
            {
                // Spec 3.2: an invalid frame is REJECTED, not sanitised and applied.
                // Sanitising would let a single NaN/Infinity burst overwrite the last
                // trusted pose with a zeroed hand. The caller's array is left untouched
                // so the provider can still inspect what it sent.
                Debug.LogWarning("[HandRigDriver] SetControls rejected a frame containing NaN/Infinity " +
                                 "or out-of-range values; the last trusted pose is preserved.");
                return;
            }
            ApplyInstantControls(c);
        }

        void ApplyInstantControls(float[] c)
        {
            Array.Copy(c, _target, 20);
            Array.Copy(c, _current, 20);
            Apply(_current);
        }

        /// <summary>Smooth-approach toward the 20-control target. Call once per frame.</summary>
        public void UpdateControls(float[] target, float smooth, float dt)
        {
            if (_controlWriter) return;
            if (target == null || target.Length != 20)
                return;
            if (!IsValidControlArray(target))
            {
                // Same rejection rule as SetControls: never let a bad frame move the hand.
                Debug.LogWarning("[HandRigDriver] UpdateControls rejected a frame containing NaN/Infinity " +
                                 "or out-of-range values; the last trusted pose is preserved.");
                return;
            }
            ApplySmoothControls(target, smooth, dt);
        }

        void ApplySmoothControls(float[] target, float smooth, float dt)
        {
            Array.Copy(target, _target, 20);
            float k = 1f - Mathf.Exp(-Mathf.Max(0f, dt) / Mathf.Max(0.016f, smooth));
            if (float.IsNaN(k) || float.IsInfinity(k)) k = 1f;
            for (int i = 0; i < 20; i++)
                _current[i] = Mathf.Lerp(_current[i], _target[i], k);
            Apply(_current);
        }

        void ResetToRest()
        {
            for (int i = 0; i < _allBones.Length; i++)
                if (_allBones[i] != null) _allBones[i].localRotation = _restLocalRot[i];
        }


        void Apply(float[] v)
        {
            ApplyPose(v);
            // Diagnostics run after every pose path, so the reported clearance always
            // describes the pose that is actually on the bones.
            EvaluateSelfIntersection();
        }

        void ApplyPose(float[] v)
        {
            if (_nativeTransforms != null)
            {
                ApplyNative(v);
                return;
            }
            if (_allBones == null || _thumb[0] == null) return;
            ResetToRest();

            if (_profile != null)
            {
                // Profile path — bone-local, matching the Blender preview exactly:
                // each pose bone gets rotation_euler[axis] += radians(deg), with
                // Blender XYZ euler composition R_local = Rz * Ry * Rx.
                // Flexion compounds down each chain automatically through the
                // transform hierarchy (children are local to their posed parent).
                for (int i = 0; i < _allBones.Length; i++)
                {
                    Transform t = _allBones[i];
                    if (t == null) continue;
                    t.localRotation = _restLocalRot[i] * ProfileDelta(i, v);
                }
                return;
            }

            // legacy fallback: local-space bone-local-X approximation with hard-coded scales
            for (int i = 0; i < _allBones.Length; i++)
            {
                Transform t = _allBones[i];
                if (t == null) continue;
                t.localRotation = _restLocalRot[i] * BoneDelta(i, v, IsMirrored ? -1f : 1f);
            }
        }

        // The authored clip ends in a loose grasp. Only manual free-hand input
        // uses the additional MCP/PIP/DIP excursion, in Elena local degrees.
        internal bool ManualClosure { get; private set; }
        Quaternion[] _closureDelta;
        // Local MCP axes fitted on both mirrored Elena skins. A pure PIP
        // hinge at the MCP folds the webbing into the palm. The distal
        // adjustments below are relative to the closed clip, not absolute.
        static readonly Vector3[] ClosureAxis = {
            new Vector3(-.220996f, .615681f, -.756372f),
            new Vector3(.055621f, .099344f, -.993497f),
            new Vector3(.199709f, .111693f, -.973468f),
            new Vector3(-.079309f, -.218839f, -.972533f)
        };
        static readonly Vector3[] ExtraFlexion = {
            new Vector3(19.847f, 22.3f, -2.4f), new Vector3(21, 4, 0),
            new Vector3(18.4065f, 32.1f, 4.5f), new Vector3(36.4096f, 53.8f, -8.5f)
        };

        // MCP-local rotation vectors in degrees, fitted to the shared
        // web and distal surfaces of the closed Elena mesh. Apply only
        // in late flexion, once the adjacent proximal pads have cleared.
        static Quaternion LocalTurn(Vector3 degrees) =>
            Quaternion.AngleAxis(degrees.magnitude, degrees.normalized);
        static readonly Quaternion[] LateClosure = {
            Quaternion.identity, LocalTurn(new Vector3(0f, 4f, -2f)),
            LocalTurn(Vector3.right), LocalTurn(new Vector3(6f, -11f, 3f))
        };

        void CacheManualClosure()
        {
            _closureDelta = new Quaternion[_nativeTransforms.Length];
            for (int i = 0; i < _closureDelta.Length; i++) _closureDelta[i] = Quaternion.identity;
            if (nativeProfile.modelName != "Elena FF Rigged hand") return;
            for (int f = 0; f < 4; f++)
            {
                string stem = NativeFingerNames[f];
                int m = FindNativeIndex(stem + "_01"), p = FindNativeIndex(stem + "_02"),
                    d = FindNativeIndex(stem + "_03");
                if (m < 0 || p < 0 || d < 0) continue;
                _nativeDelta[p].ToAngleAxis(out _, out var hinge);
                _nativeDelta[d].ToAngleAxis(out _, out var distal);
                var extra = ExtraFlexion[f];
                _closureDelta[m] = Quaternion.AngleAxis(extra.x, ClosureAxis[f]);
                _closureDelta[p] = Quaternion.AngleAxis(extra.y, hinge);
                _closureDelta[d] = Quaternion.AngleAxis(extra.z, distal);
            }
        }

        int[] probeChain;

        void ApplyNative(float[] v) => ApplyNativeBones(v, -1);

        void ApplyNativeBones(float[] v, int chainLength)
        {
            int count = chainLength < 0 ? _nativeTransforms.Length : chainLength;
            for (int slot = 0; slot < count; slot++)
            {
                int i = chainLength < 0 ? slot : probeChain[slot];
                var t = _nativeTransforms[i];
                if (t == null) continue;

                float weight = NativeFlexWeight(_nativeFlexControl[i], v);
                Quaternion rotation = _nativeOpen[i];

                int spreadControl = _nativeSpreadControl[i];
                Vector3 spreadAxis = _nativeSpreadAxisLocal[i];
                if (spreadControl >= 0 && spreadAxis.sqrMagnitude > 1e-8f)
                {
                    float centeredSpread = (Mathf.Clamp01(v[spreadControl]) - 0.5f) * 2f;
                    rotation *= Quaternion.AngleAxis(centeredSpread * maxSpreadDeg, spreadAxis);
                }
                // Spread turns the plane of flexion around the open-palm normal.
                if (Mathf.Abs(weight) >= 1e-5f)
                    rotation *= Quaternion.SlerpUnclamped(Quaternion.identity, _nativeDelta[i], weight);
                // Keep the two inner pads apart when both spread inputs
                // converge. These MCP-local axes are the normal of the
                // calibrated support plane in the loaded Elena pose.
                if (GuardEdgeSpread && (spreadControl == 11 || spreadControl == 15))
                {
                    float inward = Mathf.Clamp01(1f - v[11] - v[15]);
                    Vector3 axis = spreadControl == 11
                        ? new Vector3(.91790f, -.17703f, -.35514f)
                        : new Vector3(-.93545f, .26171f, .23756f);
                    rotation *= Quaternion.AngleAxis(3f * inward, axis);
                }
                int control = _nativeFlexControl[i];
                if (ManualClosure && control >= 4 && _closureDelta[i].w < 1f)
                {
                    int first = control & ~3;
                    float curl = Mathf.Min(v[first], Mathf.Min(v[first+1], v[first+2]));
                    float blend = Mathf.SmoothStep(0f, 1f, (curl - .35f) / .5f);
                    rotation *= Quaternion.SlerpUnclamped(Quaternion.identity, _closureDelta[i], blend);
                    // The ring and little MCP share weighted web vertices.
                    // Separate their local planes by up to 1.5 degrees each
                    // at mid-closure, with no offset at either endpoint.
                    if (control == 12 || control == 16)
                    {
                        float tilt = (control == 12 ? 6f : -6f) * blend * (1f - blend);
                        rotation *= Quaternion.AngleAxis(tilt, Vector3.right);
                    }
                    if (control >= 8 && (control & 3) == 0 && curl > .65f)
                    {
                        float late = Mathf.SmoothStep(0f, 1f, (curl - .65f) / .35f);
                        rotation *= Quaternion.SlerpUnclamped(Quaternion.identity,
                            LateClosure[(control >> 2) - 1], late);
                    }
                }
                t.localRotation = rotation;
            }
            if (chainLength >= 0) return;
            ApplyNativeThumbOpposition(v);
            if (PenOpposition && _nativeThumbBaseIndex >= 0 && _thumbProximalEnd && v[3] > .7f)
            {
                // Swivel the opposed thumb around its proximal chain to
                // clear the index web, keeping the distal pad pose intact.
                var root = _nativeTransforms[_nativeThumbBaseIndex];
                var axis = _thumbProximalEnd.position - root.position;
                var distal = _thumbProximalEnd.rotation;
                float angle = Mathf.SmoothStep(0f, 26f, (v[3] - .7f) / .24f);
                if (GraspDeskSampler && GraspDeskSampler.hand == Neuralife.VirtualHand.Interaction.FingerContactHand.Left)
                    angle = -angle;
                root.rotation = Quaternion.AngleAxis(angle, axis) * root.rotation;
                _thumbProximalEnd.rotation = distal;
            }
            if (ManualClosure) ResolveThumbContact(-1f, true);
        }

        // Project a small user-requested displacement of one material point onto
        // the four controls of its digit. Sample the actual native hierarchy and
        // restore it before returning. The router still owns all pose writes.
        readonly float[] probeControls=new float[20];
        readonly Vector3[] columns=new Vector3[4];
        public bool TryPlanPadMotion(int digit,Transform tip,Vector3 point,Vector3 delta,float[] result)
            => TryPlanPadMotion(digit,tip,point,delta,result,0f,1f);

        public bool TryPlanPadMotion(int digit,Transform tip,Vector3 point,Vector3 delta,float[] result,
            float minSpread,float maxSpread)
        {
            if(_nativeTransforms==null || !tip || !tip.IsChildOf(transform) || digit<0 || digit>=5 ||
                result==null || result.Length!=20 || !(delta.sqrMagnitude>0 && delta.sqrMagnitude<=.000025f))
                return false;
            ProbePadJacobian(digit,tip,point,_current);
            int first=digit*4;
            Array.Copy(_current, first, result, first, 4);
            return SolvePadMotion(first,delta,result,minSpread,maxSpread);
        }

        void ProbePadJacobian(int digit, Transform tip, Vector3 point, float[] pose)
        {
            int first=digit*4;
            var anchor=tip.InverseTransformPoint(point);
            // A non-thumb point only depends on its ancestors, including
            // shared arch bones. Thumb opposition and clearance read other
            // fingers, so always evaluate the complete rig for that chain.
            int chainLength = -1;
            if (digit != 0 && _nativeThumbBaseIndex >= 0 &&
                !tip.IsChildOf(_nativeTransforms[_nativeThumbBaseIndex]))
            {
                chainLength = 0;
                for (int i = 0; i < _nativeTransforms.Length; i++)
                    if (_nativeTransforms[i] && tip.IsChildOf(_nativeTransforms[i]))
                        probeChain[chainLength++] = i;
            }
            Array.Copy(pose,probeControls,20);
            try
            {
                for(int i=0;i<4;i++)
                {
                    int k=first+i;
                    float epsilon=pose[k]>.998f?-.002f:.002f;
                    probeControls[k]+=epsilon;
                    ApplyNativeBones(probeControls, chainLength);
                    columns[i]=(tip.TransformPoint(anchor)-point)/epsilon;
                    probeControls[k]=pose[k];
                }
            }
            finally { ApplyNative(pose); }
        }

        bool SolvePadMotion(int first, Vector3 delta, float[] result, float minSpread, float maxSpread)
        {
            var error=delta;
            // Bounded coordinate descent on the damped local Jacobian. Saturating
            // one channel leaves the residual available to the remaining joints.
            const float lambda=.000025f, maxStep=.024f;
            for(int n=0;n<14;n++)
            for(int i=0;i<4;i++)
            {
                int k=first+i;
                var col=columns[i];
                float x=result[k]-_current[k];
                float change=(Vector3.Dot(error,col)-lambda*x)/(col.sqrMagnitude+lambda);
                float next=Mathf.Clamp01(_current[k]+Mathf.Clamp(x+change,-maxStep,maxStep));
                // The leading pad may stop. The following pad can yield
                // by at most one step, even if the controls start crossed.
                if (i==3) next=Mathf.Clamp(next,Mathf.Min(_current[k],minSpread),
                    Mathf.Max(_current[k]-maxStep,maxSpread));
                error-=col*(next-result[k]);
                result[k]=next;
            }
            return error.sqrMagnitude<delta.sqrMagnitude;
        }

        float NativeFlexWeight(int control, float[] v)
        {
            if (control >= 0) return Mathf.Clamp01(v[control]);
            if (control == -2)
                return loadedArch ?? wrapArch ?? MeanArch(v);
            if (control == -3)
            {
                float sum = Mathf.Clamp01(v[0]) + Mathf.Clamp01(v[1]) + Mathf.Clamp01(v[2]);
                for (int o = 4; o <= 16; o += 4)
                    sum += Mathf.Clamp01(v[o]) + Mathf.Clamp01(v[o + 1]) + Mathf.Clamp01(v[o + 2]);
                return sum / 15f;
            }
            return 0f;
        }

        void ApplyNativeThumbOpposition(float[] v)
        {
            if (_nativeOppositionControl < 0 || _nativeThumbBaseIndex < 0 ||
                _nativeThumbEndpoint == null || _nativeIndexEndpoint == null) return;

            float centered = (Mathf.Clamp01(v[_nativeOppositionControl]) - 0.5f) * 2f;
            float amount = Mathf.Clamp01(Mathf.Abs(centered) * nativeOppositionStrength);
            if (amount < 1e-5f) return;

            var thumbBase = _nativeTransforms[_nativeThumbBaseIndex];
            if (useFixedThumbOppositionReference && _hasNativeThumbOppositionReference)
            {
                Quaternion direction = centered < 0f
                    ? Quaternion.Inverse(_nativeThumbOppositionReference)
                    : _nativeThumbOppositionReference;
                thumbBase.localRotation = Quaternion.Slerp(Quaternion.identity, direction, amount) *
                                          thumbBase.localRotation;
                return;
            }

            var basis = thumbBase.parent;
            Vector3 pivot = thumbBase.localPosition;
            Vector3 thumbVector = basis.InverseTransformPoint(_nativeThumbEndpoint.position) - pivot;
            // In a cylindrical wrap the index moves independently around the
            // object. Keep the index reference stable while still evaluating
            // the live thumb chain, including its CMC/MCP/IP controls.
            Vector3 indexVector = (FreeSideWrap && _hasNativeThumbOppositionReference
                ? _openIndexInThumbBasis : basis.InverseTransformPoint(_nativeIndexEndpoint.position)) - pivot;
            if (thumbVector.sqrMagnitude < 1e-8f || indexVector.sqrMagnitude < 1e-8f) return;

            // Rotate the native thumb chain toward the currently posed index endpoint.
            // The inverse correction gives a continuous outward motion below neutral.
            Quaternion align = Quaternion.FromToRotation(thumbVector, indexVector);
            if (centered < 0f) align = Quaternion.Inverse(align);
            thumbBase.localRotation = Quaternion.Slerp(Quaternion.identity, align, amount) * thumbBase.localRotation;
        }

        void CacheNativeThumbOppositionReference()
        {
            _nativeThumbOppositionReference = Quaternion.identity;
            _hasNativeThumbOppositionReference = false;
            if (_nativeThumbBaseIndex < 0 || _nativeThumbEndpoint == null || _nativeIndexEndpoint == null)
                return;

            Transform thumbBase = _nativeTransforms[_nativeThumbBaseIndex];
            Transform basis = thumbBase != null ? thumbBase.parent : null;
            if (basis == null) return;

            Vector3 pivot = thumbBase.localPosition;
            Vector3 thumbVector = basis.InverseTransformPoint(_nativeThumbEndpoint.position) - pivot;
            Vector3 indexVector = basis.InverseTransformPoint(_nativeIndexEndpoint.position) - pivot;
            if (thumbVector.sqrMagnitude < 1e-8f || indexVector.sqrMagnitude < 1e-8f)
                return;

            _openIndexInThumbBasis = indexVector + pivot;
            _nativeThumbOppositionReference = Quaternion.FromToRotation(thumbVector, indexVector);
            _hasNativeThumbOppositionReference =
                Quaternion.Dot(_nativeThumbOppositionReference, _nativeThumbOppositionReference) > 1e-10f;
        }

        void CacheNativeSpreadAxes()
        {
            string[] mcpParts = { "index_01", "middle_01", "ring_01", "pinky_01" };
            string[] endParts = { "index_03.R_end", "middle_03.R_end", "ring_03.R_end", "pinky_03.R_end" };
            var mcps = new Transform[4];
            var ends = new Transform[4];
            for (int f = 0; f < 4; f++)
            {
                mcps[f] = FindNativeSegmentTransform(mcpParts[f]);
                ends[f] = FindNativeSegmentTransform(endParts[f]);
            }
            var wrist = FindNativeSegmentTransform("hand.R_02");
            if (wrist == null || mcps.Any(b => b == null) || ends.Any(e => e == null))
            {
                Debug.LogWarning("[HandRigDriver] native spread MCP/end transforms are unavailable.");
                return;
            }

            Vector3 Local(Transform t) => transform.InverseTransformPoint(t.position);
            Vector3 palmLongitudinal = Local(mcps[1]) - Local(wrist);
            Vector3 palmLateral = Local(mcps[3]) - Local(mcps[0]);
            Vector3 palmNormal = Vector3.Cross(palmLongitudinal, palmLateral);
            if (palmNormal.sqrMagnitude < 1e-8f) return;
            palmNormal.Normalize();

            for (int f = 0; f < 4; f++)
            {
                Vector3 reference;
                if (f == 0) reference = Local(ends[1]);
                else if (f == 1) reference = (Local(ends[0]) + Local(ends[2])) * 0.5f;
                else if (f == 2) reference = (Local(ends[1]) + Local(ends[3])) * 0.5f;
                else reference = Local(ends[2]);

                Vector3 awayFromNeighbor = Local(ends[f]) - reference;
                Vector3 positiveMotion = Vector3.Cross(palmNormal, Local(ends[f]) - Local(mcps[f]));
                float sign = Vector3.Dot(positiveMotion, awayFromNeighbor) < 0f ? -1f : 1f;
                int index = FindNativeIndex(mcpParts[f]);
                if (index >= 0 && mcps[f].parent != null)
                    _nativeSpreadAxisLocal[index] = mcps[f].worldToLocalMatrix.MultiplyVector(
                        transform.localToWorldMatrix.MultiplyVector(palmNormal * sign)).normalized;
            }
        }

        int FindNativeIndex(string semanticSegment)
        {
            for (int i = 0; i < _nativeTransforms.Length; i++)
                if (_nativeTransforms[i] != null && ElenaNativeRigProfile.MatchesBone(_nativeTransforms[i].name, semanticSegment))
                    return i;
            return -1;
        }

        Transform FindNativeSegmentTransform(string segment)
        {
            int index = FindNativeIndex(segment);
            return index < 0 ? null : _nativeTransforms[index];
        }

        static int NativeFlexControlForName(string name)
        {
            int id = name.IndexOf(".R_", StringComparison.Ordinal);
            if (id >= 0) name = name.Substring(0, id);
            if (NativeNameHas(name, "hand.R.001")) return -2; // artist-authored palm closure
            if (NativeNameHas(name, "thumb"))
            {
                if (NativeNameHas(name, "thumb_base") || name.EndsWith("_Ctrl", StringComparison.OrdinalIgnoreCase)) return 0;
                if (NativeNameHas(name, "thumb_tip") || NativeNameHas(name, "_03")) return 2;
                if (NativeNameHas(name, "_01") || NativeNameHas(name, "_02")) return 1;
                return -1;
            }

            int finger = NativeNameHas(name, "index") ? 0 :
                         NativeNameHas(name, "middle") ? 1 :
                         NativeNameHas(name, "ring") ? 2 :
                         NativeNameHas(name, "pinky") ? 3 : -1;
            if (finger < 0) return -1;
            int firstControl = (finger + 1) * 4;
            if (NativeNameHas(name, "_base") || name.EndsWith("_Ctrl", StringComparison.OrdinalIgnoreCase) ||
                NativeNameHas(name, "_01")) return firstControl;
            if (NativeNameHas(name, "_02")) return firstControl + 1;
            if (NativeNameHas(name, "_03") || NativeNameHas(name, "_tip")) return firstControl + 2;
            return -1;
        }

        static bool NativeNameHas(string name, string part) =>
            !string.IsNullOrEmpty(name) && name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Legacy fallback: approximate flexion about the bone-local X axis.</summary>
        Quaternion BoneDelta(int i, float[] v, float s)
        {
            Quaternion q = Quaternion.identity;
            if (i < 3)
            {
                q = AngleAround(Vector3.right, Mathf.Clamp01(v[i]) * MaxFlex(i) * s) * q;
                if (i == 0) q = AngleAround(Vector3.forward, Mathf.Clamp01(v[3]) * 60f * s) * q;
                return q;
            }
            int f = (i - 3) / 3, j = (i - 3) % 3;
            if (f < 0 || f > 3) return q;
            int o = (f + 1) * 4;
            float maxF = j == 0 ? maxFlexionDeg : j == 1 ? maxFlexionDeg * 1.15f : maxFlexionDeg * 0.75f;
            q = AngleAround(Vector3.right, Mathf.Clamp01(v[o + j]) * maxF * s) * q;
            if (j == 1)
                q = AngleAround(Vector3.up, (Mathf.Clamp01(v[o + 3]) - 0.5f) * 2f * maxSpreadDeg * s) * q;
            return q;
        }

        static Quaternion AngleAround(Vector3 axis, float deg) =>
            Quaternion.AngleAxis(deg, axis.normalized);

        float MaxFlex(int i) => i == 2 ? maxFlexionDeg * 0.8f : maxFlexionDeg;

        Transform FindBoneForChannel(string bone)
        {
            foreach (var t in _allBones)
                if (t != null && (t.name == bone || t.name.StartsWith(bone + ".")))
                    return t;
            return null;
        }

        /// <summary>
        /// Profile-driven BONE-LOCAL euler delta with the FBX-import basis
        /// conversion. The imported Unity bone basis differs from the Blender
        /// one by the axis-angle transform (+,−,−) per bone (Codex run14
        /// correspondence: inverting the Blender-interpreted Y/Z angles makes
        /// multi-axis poses match open/inder30 exactly). The profile keeps its
        /// Blender anatomical semantics; here the Y/Z euler components are
        /// negated before composing in Blender XYZ order Rz*Ry*Rx.
        /// </summary>
        Quaternion ProfileDelta(int boneIdx, float[] v)
        {
            Vector3 e = Vector3.zero;
            bool any = false;
            for (int c = 0; c < _profile.Length; c++)
            {
                var ch = _profile[c];
                Transform t = FindBoneForChannel(ch.bone);
                if (t == null || t != _allBones[boneIdx]) continue;
                float deg = (v[c] - ch.rest) * ch.scale * ch.sign;
                Vector3 add = AxisEuler(ch.axis, deg);
                e.x += add.x; e.y += add.y; e.z += add.z;
                any = true;
            }
            if (!any) return Quaternion.identity;
            // FBX basis conversion: X angle keeps its sign, Y and Z negate.
            float sx = e.x;
            float anatomicalSide = IsMirrored ? -1f : 1f;
            float sy = -e.y * anatomicalSide;
            float sz = -e.z * anatomicalSide;
            // Composed in Blender XYZ order Rz(sz) * Ry(sy) * Rx(sx).
            Quaternion rx = Quaternion.Euler(sx, 0, 0);
            Quaternion ry = Quaternion.Euler(0, sy, 0);
            Quaternion rz = Quaternion.Euler(0, 0, sz);
            return rz * ry * rx;
        }

        static Vector3 AxisEuler(string axis, float deg)
        {
            switch (axis)
            {
                case "Y": return new Vector3(0, deg, 0);
                case "Z": return new Vector3(0, 0, deg);
                default: return new Vector3(deg, 0, 0);
            }
        }

        /// <summary>Neutral pose: smoothing state returns to each channel's rest
        /// (flex=0, twist/spread=0.5) so spread/opposition don't sweep from 0.</summary>
        public void ResetControls()
        {
            if (_controlWriter) return;
            if (_nativeTransforms != null)
            {
                for (int c = 0; c < 20; c++)
                {
                    float rest = nativeProfile.openControls != null &&
                                 nativeProfile.openControls.Length == 20
                        ? nativeProfile.openControls[c]
                        : (c % 4 == 3 ? 0.5f : 0f);
                    _current[c] = rest;
                    _target[c] = rest;
                }
                ApplyNative(_target);
                return;
            }
            for (int c = 0; c < 20; c++)
            {
                float rest = 0f;
                if (_profile != null) rest = _profile[c].rest;
                else if (c % 4 == 3) rest = 0.5f; // legacy: spread centered
                _current[c] = rest;
                _target[c] = rest;
            }
            if (_allBones != null) ResetToRest();
        }
    }
}
