// Task-owned H05-102: constrained multi-fingertip IK as a pure control
// proposal provider. Ported from the accepted DS-H05-022 Python reference
// (damped least squares, geometric reach certificate, three distinct
// refusal reasons) onto the REAL Elena prefab chains. No Transform
// writes, no second hand controller: the output is a 20-control
// proposal in the HandRigDriver finger-major channel order, including
// modeled spread/opposition when native landmarks exist. It has
// source=INFERENCE provenance, never a measured user motion.
//
// Fixed bone lengths are frozen from the actual Elena prefab's bind
// localPositions at construction; every candidate pose is projected into
// the declared ROM each iteration; the reach certificate uses the SAME
// lengths the solver's FK uses (the DS-H05-022 lesson: a certificate
// about different geometry is a proof about the wrong hand).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.H05
{
    /// <summary>Machine-readable refusal codes, distinct per meaning.</summary>
    public static class FingertipIkRefusal
    {
        /// <summary>The target lies beyond the model's conservative fixed-length
        /// outer reach bound. Never inferred from solver convergence.</summary>
        public const string UnreachableTarget = "UNREACHABLE_TARGET";
        /// <summary>The solver stopped improving; says nothing about the target.</summary>
        public const string StalledNoConvergence = "STALLED_NO_CONVERGENCE";
        /// <summary>The iteration budget ran out while still improving.</summary>
        public const string IterationLimit = "ITERATION_LIMIT";
    }

    /// <summary>One fingertip target in the provider's rig-root rotation-aligned frame, metres.</summary>
    public struct FingertipIkTarget
    {
        /// <summary>0=thumb, 1=index, 2=middle, 3=ring, 4=little.</summary>
        public int Digit;
        /// <summary>Target relative to the rig-root origin in its rotation-aligned frame, metres.</summary>
        public Vector3 Position;
    }

    /// <summary>Per-tip outcome of one solve.</summary>
    public sealed class FingertipIkTipResult
    {
        public int Digit;
        /// <summary>Solver prediction relative to the rig-root origin, in its rotation-aligned frame, metres.</summary>
        public Vector3 AchievedPosition;
        /// <summary>Distance from achieved to target, metres.</summary>
        public float ResidualM;
        /// <summary>True when the residual is within tolerance.</summary>
        public bool Reached;
        /// <summary>UNREACHABLE_TARGET / STALLED_NO_CONVERGENCE /
        /// ITERATION_LIMIT, or null when reached.</summary>
        public string Refusal;
    }

    /// <summary>Outcome of one SolveTargets call.</summary>
    public sealed class FingertipIkResult
    {
        /// <summary>20 finite control values in the existing finger-major
        /// channel order (thumb block: CMC flexion, MCP flexion, IP flexion,
        /// opposition; other blocks: MCP, PIP, DIP, spread). Proposal only.</summary>
        public float[] Controls => (float[])_controls.Clone();
        internal float[] _controls = new float[20];

        public FingertipIkTipResult[] Tips = Array.Empty<FingertipIkTipResult>();
        public int IterationsUsed;
        public string Provenance = "INFERENCE";
        public bool AllReached;
        public bool ContainsUnreachable;
        /// <summary>True when the solver anchored thumb opposition to the live
        /// software rig's index endpoint Transform for this solve.</summary>
        public bool UsedLiveIndexEndpointReadback;
        /// <summary>True when live Elena tip-marker positions were used to
        /// anchor the predicted baseline for all available fingertip targets.</summary>
        public bool UsedLiveFingertipEndpointCalibration;
        /// <summary>Number of actual fingertip marker transforms sampled for
        /// this solve's baseline calibration.</summary>
        public int LiveFingertipEndpointReadbackCount;
        /// <summary>Thumb opposition axis in the provider rig-root frame.</summary>
        public Vector3 ThumbOppositionAxisRoot;
        /// <summary>Modeled opposition limit for this pose, radians.</summary>
        public float ThumbOppositionLimitRad;

        /// <summary>
        /// Prepares this result for a synchronous solve. The interactive lab
        /// reuses one result per hand while a target is dragged; callers of
        /// the public allocating API still receive independent snapshots.
        /// </summary>
        internal void PrepareForSolve(int tipCount)
        {
            if (_controls == null || _controls.Length != 20)
                _controls = new float[20];
            if (Tips == null || Tips.Length != tipCount)
            {
                Tips = new FingertipIkTipResult[tipCount];
                for (int i = 0; i < tipCount; i++)
                    Tips[i] = new FingertipIkTipResult();
            }
            else
            {
                for (int i = 0; i < tipCount; i++)
                    if (Tips[i] == null)
                        Tips[i] = new FingertipIkTipResult();
            }

            for (int i = 0; i < tipCount; i++)
            {
                Tips[i].Digit = 0;
                Tips[i].AchievedPosition = Vector3.zero;
                Tips[i].ResidualM = 0f;
                Tips[i].Reached = false;
                Tips[i].Refusal = null;
            }
            IterationsUsed = 0;
            Provenance = "INFERENCE";
            AllReached = false;
            ContainsUnreachable = false;
            UsedLiveIndexEndpointReadback = false;
            UsedLiveFingertipEndpointCalibration = false;
            LiveFingertipEndpointReadbackCount = 0;
            ThumbOppositionAxisRoot = Vector3.zero;
            ThumbOppositionLimitRad = 0f;
        }
    }

    /// <summary>
    /// Declared per-DOF range of motion, radians. Indexes follow the
    /// provider's deterministic DOF table (digit-major, chain root→tip).
    /// </summary>
    public sealed class FingertipIkRom
    {
        public float[] MinRad = Array.Empty<float>();
        public float[] MaxRad = Array.Empty<float>();

        public static FingertipIkRom Symmetric(int dofCount, float limitRad)
        {
            if (dofCount < 0) throw new ArgumentException("dofCount must be >= 0");
            if (limitRad < 0f || float.IsNaN(limitRad) || float.IsInfinity(limitRad))
                throw new ArgumentException("limitRad must be a finite non-negative value");
            var rom = new FingertipIkRom();
            rom.MinRad = new float[dofCount];
            rom.MaxRad = new float[dofCount];
            for (int i = 0; i < dofCount; i++)
            {
                rom.MinRad[i] = -limitRad;
                rom.MaxRad[i] = +limitRad;
            }
            return rom;
        }
    }

    /// <summary>
    /// Deterministic constrained multi-fingertip IK over the real Elena
    /// chains. Constructed from the prefab transforms (bind localPositions
    /// freeze the bone offsets) + profile (bone paths). The solver NEVER
    /// writes Transforms — it returns a control proposal only.
    /// </summary>
    public sealed class FingertipIkPoseProvider
    {
        public const string DataContract = "neuralife.virtual-hand.joint-frame/1.0.0";

        const float DefaultDamping = 1e-2f;
        const float DefaultToleranceM = 1e-4f;
        const float DefaultReachMarginM = 1e-6f;
        const int DefaultMaxIterations = 200;
        const int MaxTargets = 5;
        const float JacobianFiniteDifferenceStepRad = 1e-3f;

        // ---- geometry frozen at construction ---------------------------
        // DOF table, deterministic digit-major order (0=thumb..4=little),
        // chain root→tip. Native thumb flexion has one DOF per control
        // channel; the other fingers use one flexion DOF per followed link.
        // Spread/opposition DOFs are added when their authored landmarks exist.
        readonly int[] _dofDigit;
        readonly int[] _dofChainIndex;   // chain bone index (0 = chain root)
        readonly int[] _dofAxis;         // 0 = flexion; 2 = spread; 3 = thumb opposition
        readonly float[] _minRad, _maxRad;

        // Per-chain fixed geometry (frozen prefab bind positions). Native
        // thumb FK additionally evaluates its authored local pose quaternions.
        readonly Vector3[][] _chainLocalPos; // chain joints followed by the terminal tip point when present
        readonly int[] _tipIndex;            // index of the terminal point in the FK chain
        readonly Transform[] _tipTransforms;  // live authored endpoints, when available
        readonly bool _hasNativeThumbFlexionModel;
        readonly Matrix4x4 _thumbParentMatrixRoot;
        readonly Matrix4x4 _thumbParentMatrixRootInverse;
        readonly Vector3[] _thumbLocalPosition;
        readonly Vector3[] _thumbLocalScale;
        readonly Quaternion[] _thumbOpenLocalRotation;
        readonly Quaternion[] _thumbFlexDelta;
        readonly Vector3 _thumbEndpointLocalPosition;
        readonly Quaternion _thumbEndpointLocalRotation;
        readonly Vector3 _thumbEndpointLocalScale;
        readonly NativeFingerForwardModel[] _nativeFingerForwardModels;
        readonly float _maxSpreadDeg;
        readonly Vector3[] _spreadAxisRoot;   // palm-normal axes in the frozen rig-root frame
        readonly Vector3 _thumbBasePivotRoot;
        readonly Vector3 _thumbOppositionAxisRoot;
        readonly float _thumbOppositionLimitRad;
        readonly float _thumbOppositionStrength;
        readonly bool _useLiveIndexEndpointReadback;
        readonly bool _calibrateLiveFingertipEndpoints;
        readonly Vector3[] _liveFingertipEndpointOffsetsRoot = new Vector3[5];
        readonly bool[] _liveFingertipEndpointOffsetAvailable = new bool[5];

        readonly float[] _chainReachM;       // world-space chain length in metres
        readonly int _dofCount;
        readonly float _toleranceM;
        readonly int _maxIterations;
        readonly float _damping;
        readonly float _reachMarginM;
        readonly string _side;
        readonly float[] _defaultControls20;
        readonly SolveScratch _solveScratch;

        struct ThumbOppositionModel
        {
            public Vector3 AxisRoot;
            public Vector3 AxisParent; // native thumb_base parent's local frame
            public float ParameterCenterRad;
            public float CurrentLimitRad;
            // Converts the opposition parameter's ROM offset to the current
            // alignment angle. Rebuilt from the baseline pose per DLS state.
            public float AngleScale;
        }

        struct NativeThumbFlexionModel
        {
            public bool Valid;
            public Matrix4x4 ParentMatrixRoot;
            public Matrix4x4 ParentMatrixRootInverse;
            public Vector3[] BoneLocalPosition;
            public Vector3[] BoneLocalScale;
            public Quaternion[] OpenLocalRotation;
            public Quaternion[] FlexDelta;
            public Vector3 EndpointLocalPosition;
            public Quaternion EndpointLocalRotation;
            public Vector3 EndpointLocalScale;
            public float[] FlexRangeRadByControl;
        }

        struct NativeFingerForwardNode
        {
            public Vector3 LocalPosition;
            public Vector3 LocalScale;
            public Quaternion OpenLocalRotation;
            public Quaternion FlexDelta;
            public int FlexControl;
            public int SpreadControl;
            public Vector3 SpreadAxisLocal;
            public int ChainPointIndex;
        }

        sealed class NativeFingerForwardModel
        {
            public NativeFingerForwardNode[] Nodes;
            public float[] FlexRangeRadBySlot;
            public bool HasSpreadControl;
            public bool Valid;
        }

        sealed class SolveScratch
        {
            const int RestartCount = 4;
            const int MaxResidualCount = MaxTargets * 3;

            public readonly float[] SolveParameters;
            public readonly float[] SolveBestParameters;
            public readonly float[] UnopposedParameters;
            public readonly bool[] SolvedDofMask;
            public readonly bool[] IncludedTargets;
            public readonly float[][] StartParameters;
            public readonly Vector3[][] SolvePositions;

            public readonly float[] RunParameters;
            public readonly float[] RunBestParameters;
            public readonly float[] CandidateParameters;
            public readonly float[] ProbeParameters;
            public readonly Vector3[][] RunPositions;
            public readonly Vector3[][] ProbePositions;
            public readonly FingertipIkTarget[] LocalTargets =
                new FingertipIkTarget[MaxTargets];

            public readonly float[][] JacobianColumns;
            public readonly float[] Residual;
            public readonly float[] Gram;
            public readonly float[] Solution;
            public readonly float[,] AugmentedMatrix;
            public readonly float[] BaseControls20 = new float[20];
            public readonly float[] ForwardControls20 = new float[20];

            public SolveScratch(int dofCount, Vector3[][] chainLocalPositions)
            {
                SolveParameters = new float[dofCount];
                SolveBestParameters = new float[dofCount];
                UnopposedParameters = new float[dofCount];
                SolvedDofMask = new bool[dofCount];
                IncludedTargets = new bool[MaxTargets];

                StartParameters = new float[RestartCount][];
                for (int i = 0; i < StartParameters.Length; i++)
                    StartParameters[i] = new float[dofCount];
                SolvePositions = AllocatePositions(chainLocalPositions);

                RunParameters = new float[dofCount];
                RunBestParameters = new float[dofCount];
                CandidateParameters = new float[dofCount];
                ProbeParameters = new float[dofCount];
                RunPositions = AllocatePositions(chainLocalPositions);
                ProbePositions = AllocatePositions(chainLocalPositions);

                JacobianColumns = new float[dofCount][];
                for (int i = 0; i < JacobianColumns.Length; i++)
                    JacobianColumns[i] = new float[MaxResidualCount];
                Residual = new float[MaxResidualCount];
                Gram = new float[MaxResidualCount * MaxResidualCount];
                Solution = new float[MaxResidualCount];
                AugmentedMatrix = new float[MaxResidualCount, MaxResidualCount + 1];
            }

            static Vector3[][] AllocatePositions(Vector3[][] chainLocalPositions)
            {
                var positions = new Vector3[chainLocalPositions.Length][];
                for (int digit = 0; digit < chainLocalPositions.Length; digit++)
                    positions[digit] = new Vector3[chainLocalPositions[digit].Length];
                return positions;
            }
        }

        FingertipIkPoseProvider(
            Vector3[][] chainLocalPos, int[] tipIndex, float[] chainReachM,
            Transform[] tipTransforms, NativeThumbFlexionModel nativeThumbFlexion,
            NativeFingerForwardModel[] nativeFingerForwardModels,
            float maxSpreadDeg,
            Vector3[] spreadAxisRoot,
            Vector3 thumbBasePivotRoot, Vector3 thumbOppositionAxisRoot,
            float thumbOppositionLimitRad, float thumbOppositionStrength,
            bool useLiveIndexEndpointReadback,
            bool calibrateLiveFingertipEndpoints,
            int[] dofDigit, int[] dofChainIndex, int[] dofAxis,
            FingertipIkRom rom, string side, float[] defaultControls20,
            float toleranceM, int maxIterations, float damping, float reachMarginM)
        {
            _chainLocalPos = chainLocalPos;
            _tipIndex = tipIndex;
            _chainReachM = chainReachM;
            _tipTransforms = tipTransforms;
            _hasNativeThumbFlexionModel = nativeThumbFlexion.Valid;
            _thumbParentMatrixRoot = nativeThumbFlexion.ParentMatrixRoot;
            _thumbParentMatrixRootInverse = nativeThumbFlexion.ParentMatrixRootInverse;
            _thumbLocalPosition = nativeThumbFlexion.BoneLocalPosition;
            _thumbLocalScale = nativeThumbFlexion.BoneLocalScale;
            _thumbOpenLocalRotation = nativeThumbFlexion.OpenLocalRotation;
            _thumbFlexDelta = nativeThumbFlexion.FlexDelta;
            _thumbEndpointLocalPosition = nativeThumbFlexion.EndpointLocalPosition;
            _thumbEndpointLocalRotation = nativeThumbFlexion.EndpointLocalRotation;
            _thumbEndpointLocalScale = nativeThumbFlexion.EndpointLocalScale;
            _nativeFingerForwardModels = nativeFingerForwardModels;
            _maxSpreadDeg = maxSpreadDeg;
            _spreadAxisRoot = spreadAxisRoot;
            _thumbBasePivotRoot = thumbBasePivotRoot;
            _thumbOppositionAxisRoot = thumbOppositionAxisRoot;
            _thumbOppositionLimitRad = thumbOppositionLimitRad;
            _thumbOppositionStrength = thumbOppositionStrength;
            _useLiveIndexEndpointReadback = useLiveIndexEndpointReadback;
            _calibrateLiveFingertipEndpoints = calibrateLiveFingertipEndpoints;
            _dofDigit = dofDigit;
            _dofChainIndex = dofChainIndex;
            _dofAxis = dofAxis;
            _minRad = rom.MinRad;
            _maxRad = rom.MaxRad;
            _dofCount = dofDigit.Length;
            _side = side;
            _toleranceM = toleranceM;
            _maxIterations = maxIterations;
            _damping = damping;
            _reachMarginM = reachMarginM;
            _defaultControls20 = defaultControls20;
            _solveScratch = new SolveScratch(_dofCount, _chainLocalPos);
        }

        public string Side => _side;
        public int DofCount => _dofCount;

        /// <summary>Bind-pose tip position relative to the rig-root origin,
        /// in the solver frame's rotation-aligned metric coordinates.</summary>
        Vector3[] _tipBindFrameMeters = new Vector3[5];

        public Vector3 TipBindPosition(int digit) => _tipBindFrameMeters[digit];

        // hour17 r2: parity-export accessors (the Python oracle replays
        // the same FK from the same frozen geometry + controls).
        public Vector3[][] ExportChainLocalPositionsForParity() =>
            (Vector3[][])_chainLocalPos.Clone();
        public int[] ExportDofDigitForParity() => (int[])_dofDigit.Clone();
        public int[] ExportDofChainIndexForParity() => (int[])_dofChainIndex.Clone();
        public int[] ExportDofAxisForParity() => (int[])_dofAxis.Clone();
        /// <summary>Fixed root→tip reach per digit (0..4), metres.</summary>
        public float ChainReach(int digit) => _chainReachM[digit];

        static string Leaf(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash < 0 ? path : path.Substring(slash + 1);
        }

        static int[] CollectChain(ElenaNativeRigProfile profile, string finger)
        {
            var found = new List<int>();
            for (int i = 0; i < profile.bones.Length; i++)
            {
                string path = profile.bones[i].path ?? "";
                string leaf = Leaf(path);
                // the FBX "_end" markers are leaf caps, not chain bones
                if (leaf.Contains("_end")) continue;
                bool isChainBone = finger == "thumb"
                    ? leaf.StartsWith("thumb_0", StringComparison.Ordinal)
                    : leaf.StartsWith(finger + "_0", StringComparison.Ordinal);
                if (isChainBone) found.Add(i);
            }
            found.Sort((a, b) => string.CompareOrdinal(
                profile.bones[a].path, profile.bones[b].path));
            return found.ToArray();
        }

        static int[] CollectThumbChain(ElenaNativeRigProfile profile)
        {
            int[] flexionBones = CollectChain(profile, "thumb");
            int baseIndex = -1;
            for (int i = 0; i < profile.bones.Length; i++)
            {
                string leaf = Leaf(profile.bones[i].path ?? "");
                if (ElenaNativeRigProfile.MatchesBone(leaf, "thumb_base"))
                {
                    baseIndex = i;
                    break;
                }
            }
            if (baseIndex < 0) return flexionBones;

            var chain = new int[flexionBones.Length + 1];
            chain[0] = baseIndex;
            Array.Copy(flexionBones, 0, chain, 1, flexionBones.Length);
            return chain;
        }

        static ElenaNativeRigProfile.NativeBone FindNativeProfileBone(
            ElenaNativeRigProfile profile, Transform boneTransform)
        {
            if (profile == null || profile.bones == null || boneTransform == null)
                return null;
            for (int i = 0; i < profile.bones.Length; i++)
            {
                ElenaNativeRigProfile.NativeBone bone = profile.bones[i];
                if (bone == null) continue;
                string pathLeaf = Leaf(bone.path ?? "");
                if ((!string.IsNullOrEmpty(bone.name) &&
                     ElenaNativeRigProfile.MatchesBone(boneTransform.name, bone.name)) ||
                    ElenaNativeRigProfile.MatchesBone(boneTransform.name, pathLeaf))
                    return bone;
            }
            return null;
        }

        static bool TryBuildNativeThumbFlexionModel(
            ElenaNativeRigProfile profile, Transform rigRoot,
            out NativeThumbFlexionModel model)
        {
            model = default;
            Transform thumbBase = FindBySegment(rigRoot, "thumb_base");
            Transform thumb01 = FindBySegment(rigRoot, "thumb_01");
            Transform thumb02 = FindBySegment(rigRoot, "thumb_02");
            Transform thumb03 = FindBySegment(rigRoot, "thumb_03");
            Transform endpoint = FindBySegment(rigRoot, "thumb_03.R_end");
            if (thumbBase == null || thumb01 == null || thumb02 == null ||
                thumb03 == null || endpoint == null || thumbBase.parent == null ||
                thumb01.parent != thumbBase || thumb02.parent != thumb01 ||
                thumb03.parent != thumb02 || endpoint.parent != thumb03)
                return false;

            Transform[] bones = { thumbBase, thumb01, thumb02, thumb03 };
            var localPositions = new Vector3[bones.Length];
            var localScales = new Vector3[bones.Length];
            var openRotations = new Quaternion[bones.Length];
            var deltas = new Quaternion[bones.Length];
            var flexRangeRadByControl = new float[3];
            for (int i = 0; i < bones.Length; i++)
            {
                ElenaNativeRigProfile.NativeBone source =
                    FindNativeProfileBone(profile, bones[i]);
                if (source == null || !IsFinite(source.openLocal) ||
                    !IsFinite(source.closedLocal) ||
                    Quaternion.Dot(source.openLocal, source.openLocal) < 1e-8f ||
                    Quaternion.Dot(source.closedLocal, source.closedLocal) < 1e-8f)
                    return false;

                Quaternion open = source.openLocal.normalized;
                Quaternion closed = source.closedLocal.normalized;
                Quaternion delta = Quaternion.Inverse(open) * closed;
                if (Quaternion.Dot(delta, Quaternion.identity) < 0f)
                    delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
                localPositions[i] = bones[i].localPosition;
                localScales[i] = bones[i].localScale;
                openRotations[i] = open;
                deltas[i] = delta.normalized;
                int control = HandRigDriver.NativeFlexControlForName(
                    source.name ?? Leaf(source.path ?? string.Empty));
                if (control >= 0 && control < flexRangeRadByControl.Length)
                    flexRangeRadByControl[control] +=
                        Quaternion.Angle(Quaternion.identity, deltas[i]) * Mathf.Deg2Rad;
                if (!IsFinite(localPositions[i]) || !IsFinite(localScales[i]))
                    return false;
            }

            Matrix4x4 parentMatrixRoot =
                rigRoot.worldToLocalMatrix * thumbBase.parent.localToWorldMatrix;
            Matrix4x4 parentMatrixRootInverse = parentMatrixRoot.inverse;
            model = new NativeThumbFlexionModel
            {
                ParentMatrixRoot = parentMatrixRoot,
                ParentMatrixRootInverse = parentMatrixRootInverse,
                BoneLocalPosition = localPositions,
                BoneLocalScale = localScales,
                OpenLocalRotation = openRotations,
                FlexDelta = deltas,
                EndpointLocalPosition = endpoint.localPosition,
                EndpointLocalRotation = endpoint.localRotation,
                EndpointLocalScale = endpoint.localScale,
                FlexRangeRadByControl = flexRangeRadByControl,
            };
            bool valid = IsFinite(parentMatrixRoot) &&
                Mathf.Abs(parentMatrixRoot.determinant) > 1e-10f &&
                IsFinite(parentMatrixRootInverse) &&
                IsFinite(model.EndpointLocalPosition) &&
                IsFinite(model.EndpointLocalScale) &&
                IsFinite(model.EndpointLocalRotation);
            if (!valid)
            {
                model = default;
                return false;
            }
            model.Valid = true;
            return true;
        }

        /// <summary>
        /// Builds the provider from the REAL prefab transforms + profile
        /// paths. Native thumb chains include thumb_base, followed by
        /// thumb_01..03; other digits use index/middle/ring/pinky_01..03.
        /// When available, each *_03.R_end marker is appended as the true
        /// terminal point so the distal joint can move the measured tip.
        /// Bind positions freeze the fixed segment lengths.
        /// </summary>
        public static FingertipIkPoseProvider BuildFromProfile(
            ElenaNativeRigProfile profile, Transform rigRoot, string side,
            FingertipIkRom rom, float toleranceM = DefaultToleranceM,
            int maxIterations = DefaultMaxIterations,
            float damping = DefaultDamping,
            float reachMarginM = DefaultReachMarginM,
            float maxSpreadDeg = 10f,
            float thumbOppositionStrength = 1f,
            bool useLiveIndexEndpointReadback = false,
            bool calibrateLiveFingertipEndpoints = false)
        {
            if (profile == null || profile.bones == null || profile.bones.Length == 0)
                throw new ArgumentException("profile must declare bones", nameof(profile));
            if (rigRoot == null)
                throw new ArgumentException("rigRoot is required", nameof(rigRoot));
            if (float.IsNaN(maxSpreadDeg) || float.IsInfinity(maxSpreadDeg) || maxSpreadDeg < 0f)
                throw new ArgumentOutOfRangeException(nameof(maxSpreadDeg),
                    "maxSpreadDeg must be finite and non-negative");
            if (float.IsNaN(thumbOppositionStrength) ||
                float.IsInfinity(thumbOppositionStrength) || thumbOppositionStrength < 0f)
                throw new ArgumentOutOfRangeException(nameof(thumbOppositionStrength),
                    "thumbOppositionStrength must be finite and non-negative");

            // Resolve the actual rig root (the profile path may or may not
            // include the FBX armature prefix; match from the bottom).
            // All chain bones are resolved from ONE common ancestor — never
            // from inside a chain bone itself (a chain root resolved first
            // would make its own siblings invisible to the search).
            Transform resolved = rigRoot;
            if (Leaf(profile.bones[0].path ?? "") == rigRoot.name)
            {
                // the caller handed us the skeleton root itself: search from
                // its parent so every chain bone stays visible
                resolved = rigRoot.parent != null ? rigRoot.parent : rigRoot;
            }

            NativeThumbFlexionModel nativeThumbFlexion = default;
            TryBuildNativeThumbFlexionModel(profile, resolved, out nativeThumbFlexion);

            string[] fingers = { "thumb", "index", "middle", "ring", "pinky" };
            string[] endpointSegments =
            {
                "thumb_03.R_end", "index_03.R_end", "middle_03.R_end",
                "ring_03.R_end", "pinky_03.R_end",
            };
            var chainLocalPos = new Vector3[5][];
            var tipIndex = new int[5];
            var tipTransforms = new Transform[5];
            var chainReachM = new float[5];
            var boneIndexes = new int[5][];
            var hasEndpoint = new bool[5];

            for (int digit = 0; digit < 5; digit++)
            {
                boneIndexes[digit] = digit == 0 && nativeThumbFlexion.Valid
                    ? CollectThumbChain(profile)
                    : CollectChain(profile, fingers[digit]);
                if (boneIndexes[digit].Length < 3)
                    throw new ArgumentException(
                        $"no full {fingers[digit]} chain (_01/_02/_03) in the profile",
                        nameof(profile));
                Transform endpoint = FindBySegment(resolved, endpointSegments[digit]);
                tipTransforms[digit] = endpoint;
                int endpointCount = endpoint != null ? 1 : 0;
                hasEndpoint[digit] = endpoint != null;
                chainLocalPos[digit] =
                    new Vector3[boneIndexes[digit].Length + endpointCount];
                for (int k = 0; k < boneIndexes[digit].Length; k++)
                {
                    Transform bone = FindByLeaf(resolved, Leaf(profile.bones[boneIndexes[digit][k]].path))
                        ?? throw new ArgumentException(
                            $"prefab is missing the bone for {fingers[digit]} chain index {k}");
                    // SNAPSHOT IN THE RIG-ROOT FRAME: localPositions alone
                    // cannot yield segment lengths (each is relative to its
                    // own parent). InverseTransformPoint of the WORLD
                    // position into the rig-root frame gives one coherent
                    // frame where differences ARE the fixed segment vectors.
                    chainLocalPos[digit][k] =
                        resolved.InverseTransformPoint(bone.position);
                }
                if (endpoint != null)
                    chainLocalPos[digit][chainLocalPos[digit].Length - 1] =
                        resolved.InverseTransformPoint(endpoint.position);
                tipIndex[digit] = chainLocalPos[digit].Length - 1;
                float reach = 0f;
                for (int k = 1; k < chainLocalPos[digit].Length; k++)
                    reach += resolved.TransformVector(
                        chainLocalPos[digit][k] - chainLocalPos[digit][k - 1]).magnitude;
                chainReachM[digit] = reach;
            }
            // Freeze bind tip positions in the metric solver frame. FK stays
            // in root-local Unity units; the public target/result API uses SI.
            var tipBindFrameMeters = new Vector3[5];
            for (int digit = 0; digit < 5; digit++)
                tipBindFrameMeters[digit] = ToMetricFrameVector(
                    resolved,
                    chainLocalPos[digit][chainLocalPos[digit].Length - 1]);

            // Match HandRigDriver's native spread geometry: derive the palm
            // normal from the wrist→middle MCP and index→little MCP vectors,
            // then choose each finger's sign so positive spread moves away
            // from its neighbour. Without the authored wrist/end markers we
            // omit spread DOFs rather than inventing a coordinate axis.
            Vector3[] spreadAxisRoot = BuildSpreadAxes(resolved, chainLocalPos, hasEndpoint);
            var nativeFingerForwardModels = BuildNativeFingerForwardModels(
                profile, resolved, tipTransforms, tipIndex, spreadAxisRoot, maxSpreadDeg);
            if (nativeThumbFlexion.Valid)
            {
                for (int digit = 1; digit < 5; digit++)
                    if (nativeFingerForwardModels[digit] == null ||
                        !nativeFingerForwardModels[digit].Valid)
                        throw new ArgumentException(
                            "The native Elena profile must provide usable authored FK for " +
                            fingers[digit] + "; refusing a generic-axis fallback on a native rig.",
                            nameof(profile));
            }
            Vector3 thumbBasePivotRoot;
            Vector3 thumbOppositionAxisRoot;
            float thumbOppositionLimitRad;
            bool hasThumbOpposition = TryBuildThumbOpposition(
                resolved, out thumbBasePivotRoot, out thumbOppositionAxisRoot,
                out thumbOppositionLimitRad);
            if (nativeThumbFlexion.Valid &&
                !HasCenteredBoneBinding(profile, 3, "thumb_base"))
                hasThumbOpposition = false;
            thumbOppositionLimitRad *= Mathf.Clamp01(thumbOppositionStrength);
            if (thumbOppositionLimitRad <= 1e-6f)
            {
                hasThumbOpposition = false;
                thumbOppositionAxisRoot = Vector3.zero;
            }

            // Flexion DOFs follow the chain links. When an endpoint marker
            // was appended, its link is the distal _03 joint and maps to
            // the digit's third flexion channel. Four non-thumb fingers also
            // get a spread DOF on the _01 MCP when native palm geometry exists.
            var dofDigit = new List<int>();
            var dofChainIndex = new List<int>();
            var dofAxis = new List<int>();
            var defaultMinRad = new List<float>();
            var defaultMaxRad = new List<float>();
            float spreadLimitRad = maxSpreadDeg * Mathf.Deg2Rad;
            for (int digit = 0; digit < 5; digit++)
            {
                if (digit == 0 && hasThumbOpposition)
                {
                    dofDigit.Add(0);
                    dofChainIndex.Add(0); // external thumb_base pivot
                    dofAxis.Add(3);
                    defaultMinRad.Add(-thumbOppositionLimitRad);
                    defaultMaxRad.Add(+thumbOppositionLimitRad);
                }
                int chainLen = chainLocalPos[digit].Length;
                if (digit == 0 && nativeThumbFlexion.Valid)
                {
                    // One solver variable per native thumb flex control:
                    // CMC drives thumb_base, MCP drives both thumb_01 and
                    // thumb_02, and IP drives thumb_03. The exact profile
                    // FK applies each control to every bone it owns.
                    int[] thumbControlChainIndices = { 1, 2, 4 };
                    for (int i = 0; i < thumbControlChainIndices.Length; i++)
                    {
                        int k = thumbControlChainIndices[i];
                        if (k >= chainLen) continue;
                        int control = i;
                        float maxFlexRad = nativeThumbFlexion.FlexRangeRadByControl != null &&
                            control < nativeThumbFlexion.FlexRangeRadByControl.Length
                                ? nativeThumbFlexion.FlexRangeRadByControl[control]
                                : 0f;
                        if (maxFlexRad <= 1e-5f) continue;
                        dofDigit.Add(0);
                        dofChainIndex.Add(k);
                        dofAxis.Add(0);
                        defaultMinRad.Add(0f);
                        defaultMaxRad.Add(maxFlexRad);
                    }
                    continue;
                }
                for (int k = 1; k < chainLen; k++)
                {
                    NativeFingerForwardModel nativeModel =
                        digit > 0 && nativeFingerForwardModels != null
                            ? nativeFingerForwardModels[digit] : null;
                    int slot = Mathf.Clamp(k - 1, 0, 2);
                    float maxFlexRad = nativeModel != null && nativeModel.Valid
                        ? nativeModel.FlexRangeRadBySlot[slot]
                        : Mathf.PI / 2f;
                    if (nativeModel != null && nativeModel.Valid && maxFlexRad <= 1e-5f)
                        continue;
                    dofDigit.Add(digit);
                    dofChainIndex.Add(k);
                    dofAxis.Add(0);
                    defaultMinRad.Add(0f);
                    defaultMaxRad.Add(maxFlexRad);

                    if (digit > 0 && k == 1 && maxSpreadDeg > 0f &&
                        spreadAxisRoot[digit].sqrMagnitude > 1e-8f &&
                        (nativeModel == null || !nativeModel.Valid || nativeModel.HasSpreadControl))
                    {
                        dofDigit.Add(digit);
                        dofChainIndex.Add(k);
                        dofAxis.Add(2);
                        defaultMinRad.Add(-spreadLimitRad);
                        defaultMaxRad.Add(+spreadLimitRad);
                    }
                }
            }

            // A native profile's authored flexion angles scale each normalized
            // driver channel into a solver parameter range. Synthetic rigs
            // without valid profile rotations retain the 0..90 degree fallback.
            // Spread is centered at 0 degrees and maps to control 0.5.
            if (rom == null)
            {
                rom = new FingertipIkRom
                {
                    MinRad = new float[dofDigit.Count],
                    MaxRad = new float[dofDigit.Count],
                };
                for (int i = 0; i < dofDigit.Count; i++)
                {
                    rom.MinRad[i] = defaultMinRad[i];
                    rom.MaxRad[i] = defaultMaxRad[i];
                }
            }
            if (rom.MinRad == null || rom.MaxRad == null ||
                rom.MinRad.Length < dofDigit.Count || rom.MaxRad.Length < dofDigit.Count)
                throw new ArgumentException(
                    $"the ROM table must declare at least {dofDigit.Count} DOFs "
                    + $"(got min={rom.MinRad?.Length ?? 0}, max={rom.MaxRad?.Length ?? 0})",
                    nameof(rom));
            for (int i = 0; i < dofDigit.Count; i++)
                if (float.IsNaN(rom.MinRad[i]) || float.IsInfinity(rom.MinRad[i]) ||
                    float.IsNaN(rom.MaxRad[i]) || float.IsInfinity(rom.MaxRad[i]) ||
                    rom.MaxRad[i] < rom.MinRad[i])
                    throw new ArgumentException(
                        $"ROM DOF {i} must have finite min/max with max >= min",
                        nameof(rom));

            var provider = new FingertipIkPoseProvider(
                chainLocalPos, tipIndex, chainReachM, tipTransforms,
                nativeThumbFlexion, nativeFingerForwardModels, maxSpreadDeg,
                spreadAxisRoot,
                thumbBasePivotRoot, thumbOppositionAxisRoot,
                thumbOppositionLimitRad, Mathf.Clamp01(thumbOppositionStrength),
                useLiveIndexEndpointReadback, calibrateLiveFingertipEndpoints,
                dofDigit.ToArray(), dofChainIndex.ToArray(), dofAxis.ToArray(),
                rom, side, BuildDefaultControls(profile.openControls),
                toleranceM, maxIterations, damping, reachMarginM);
            provider._rigRoot = resolved;
            provider._tipBindFrameMeters = tipBindFrameMeters;
            return provider;
        }

        static Vector3[] BuildSpreadAxes(
            Transform rigRoot, Vector3[][] chainLocalPos, bool[] hasEndpoint)
        {
            var axes = new Vector3[5];
            Transform wrist = FindBySegment(rigRoot, "hand.R_02");
            if (wrist == null || hasEndpoint.Length < 5) return axes;
            for (int digit = 1; digit < 5; digit++)
                if (!hasEndpoint[digit]) return axes;

            Vector3 wristPos = rigRoot.InverseTransformPoint(wrist.position);
            Vector3 palmLongitudinal = chainLocalPos[2][0] - wristPos;
            Vector3 palmLateral = chainLocalPos[4][0] - chainLocalPos[1][0];
            Vector3 palmNormal = Vector3.Cross(palmLongitudinal, palmLateral);
            if (palmNormal.sqrMagnitude < 1e-8f) return axes;
            palmNormal.Normalize();

            for (int finger = 0; finger < 4; finger++)
            {
                int digit = finger + 1;
                Vector3 end = chainLocalPos[digit][chainLocalPos[digit].Length - 1];
                Vector3 reference;
                if (finger == 0) reference = chainLocalPos[2][chainLocalPos[2].Length - 1];
                else if (finger == 1)
                    reference = (chainLocalPos[1][chainLocalPos[1].Length - 1] +
                                 chainLocalPos[3][chainLocalPos[3].Length - 1]) * 0.5f;
                else if (finger == 2)
                    reference = (chainLocalPos[2][chainLocalPos[2].Length - 1] +
                                 chainLocalPos[4][chainLocalPos[4].Length - 1]) * 0.5f;
                else reference = chainLocalPos[3][chainLocalPos[3].Length - 1];

                Vector3 awayFromNeighbor = end - reference;
                Vector3 positiveMotion = Vector3.Cross(
                    palmNormal, end - chainLocalPos[digit][0]);
                float sign = Vector3.Dot(positiveMotion, awayFromNeighbor) < 0f
                    ? -1f : 1f;
                axes[digit] = palmNormal * sign;
            }
            return axes;
        }

        static NativeFingerForwardModel[] BuildNativeFingerForwardModels(
            ElenaNativeRigProfile profile, Transform rigRoot,
            Transform[] tipTransforms, int[] tipIndices,
            Vector3[] spreadAxisRoot, float maxSpreadDeg)
        {
            var models = new NativeFingerForwardModel[5];
            if (profile == null || rigRoot == null || tipTransforms == null ||
                tipIndices == null || spreadAxisRoot == null)
                return models;

            for (int digit = 1; digit < 5; digit++)
            {
                Transform endpoint = tipTransforms[digit] ?? FindBySegment(
                    rigRoot, new[] { "", "index", "middle", "ring", "pinky" }[digit] + "_03");
                models[digit] = TryBuildNativeFingerForwardModel(
                    profile, rigRoot, endpoint, digit, tipIndices[digit],
                    spreadAxisRoot[digit], maxSpreadDeg);
            }
            return models;
        }

        static NativeFingerForwardModel TryBuildNativeFingerForwardModel(
            ElenaNativeRigProfile profile, Transform rigRoot, Transform endpoint,
            int digit, int tipIndex, Vector3 spreadAxisRoot, float maxSpreadDeg)
        {
            if (profile == null || rigRoot == null || endpoint == null ||
                digit < 1 || digit > 4 || tipIndex < 2)
                return null;

            var path = new List<Transform>(8);
            Transform cursor = endpoint;
            while (cursor != null && cursor != rigRoot)
            {
                path.Add(cursor);
                cursor = cursor.parent;
            }
            if (cursor != rigRoot || path.Count == 0)
                return null;
            path.Reverse();

            string stem = digit == 1 ? "index" : digit == 2 ? "middle" :
                digit == 3 ? "ring" : "pinky";
            int spreadControl = maxSpreadDeg > 0f
                ? FindCenteredSpreadControl(profile, digit, stem) : -1;
            var nodes = new NativeFingerForwardNode[path.Count];
            var foundChainPoints = new bool[tipIndex + 1];
            var flexRangeRadBySlot = new float[3];
            Matrix4x4 parentOpenMatrix = Matrix4x4.identity;

            for (int i = 0; i < path.Count; i++)
            {
                Transform transform = path[i];
                ElenaNativeRigProfile.NativeBone source =
                    FindNativeProfileBone(profile, transform);
                Vector3 localPosition = transform.localPosition;
                Vector3 localScale = transform.localScale;
                Quaternion openLocal = transform.localRotation;
                Quaternion delta = Quaternion.identity;
                int flexControl = -1;

                if (source != null)
                {
                    if (!IsFinite(source.openLocal) || !IsFinite(source.closedLocal) ||
                        Quaternion.Dot(source.openLocal, source.openLocal) < 1e-8f ||
                        Quaternion.Dot(source.closedLocal, source.closedLocal) < 1e-8f)
                        return null;

                    openLocal = source.openLocal.normalized;
                    Quaternion closedLocal = source.closedLocal.normalized;
                    delta = Quaternion.Inverse(openLocal) * closedLocal;
                    if (Quaternion.Dot(delta, Quaternion.identity) < 0f)
                        delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
                    delta = delta.normalized;
                    flexControl = HandRigDriver.NativeFlexControlForName(
                        source.name ?? Leaf(source.path ?? string.Empty));
                    if (flexControl == -1 &&
                        Quaternion.Angle(Quaternion.identity, delta) > 0.01f)
                        flexControl = -3;
                }

                if (!IsFinite(localPosition) || !IsFinite(localScale) ||
                    !IsFinite(openLocal) || !IsFinite(delta))
                    return null;

                int chainPoint = NativeChainPointIndex(transform.name, digit, tipIndex);
                if (chainPoint >= 0)
                    foundChainPoints[chainPoint] = true;

                Matrix4x4 openMatrix = parentOpenMatrix *
                    Matrix4x4.TRS(localPosition, openLocal, localScale);
                int nodeSpreadControl = -1;
                Vector3 nodeSpreadAxis = Vector3.zero;
                if (spreadControl >= 0 && chainPoint == 0 &&
                    spreadAxisRoot.sqrMagnitude > 1e-8f)
                {
                    Vector3 axis = openMatrix.inverse.MultiplyVector(spreadAxisRoot).normalized;
                    if (IsFinite(axis) && axis.sqrMagnitude > 1e-8f)
                    {
                        nodeSpreadControl = spreadControl;
                        nodeSpreadAxis = axis;
                    }
                }

                nodes[i] = new NativeFingerForwardNode
                {
                    LocalPosition = localPosition,
                    LocalScale = localScale,
                    OpenLocalRotation = openLocal,
                    FlexDelta = delta,
                    FlexControl = flexControl,
                    SpreadControl = nodeSpreadControl,
                    SpreadAxisLocal = nodeSpreadAxis,
                    ChainPointIndex = chainPoint,
                };

                float angleRad = Quaternion.Angle(
                    Quaternion.identity, delta) * Mathf.Deg2Rad;
                for (int slot = 0; slot < 3; slot++)
                {
                    int control = digit * 4 + slot;
                    if (flexControl == control)
                        flexRangeRadBySlot[slot] += angleRad;
                    else if (flexControl == -2 && slot == 0)
                        flexRangeRadBySlot[slot] += angleRad * 0.25f;
                    else if (flexControl == -3)
                        flexRangeRadBySlot[slot] += angleRad / 15f;
                }

                parentOpenMatrix = openMatrix;
            }

            for (int i = 0; i < foundChainPoints.Length; i++)
                if (!foundChainPoints[i]) return null;
            for (int i = 0; i < flexRangeRadBySlot.Length; i++)
                if (!IsFinite(flexRangeRadBySlot[i]) ||
                    flexRangeRadBySlot[i] <= 1e-5f)
                    return null;

            bool hasSpread = false;
            for (int i = 0; i < nodes.Length; i++)
                hasSpread |= nodes[i].SpreadControl >= 0;
            return new NativeFingerForwardModel
            {
                Nodes = nodes,
                FlexRangeRadBySlot = flexRangeRadBySlot,
                HasSpreadControl = hasSpread,
                Valid = true,
            };
        }

        static int NativeChainPointIndex(string boneName, int digit, int tipIndex)
        {
            string stem = digit == 1 ? "index" : digit == 2 ? "middle" :
                digit == 3 ? "ring" : digit == 4 ? "pinky" : null;
            if (stem == null) return -1;
            if (ElenaNativeRigProfile.MatchesBone(boneName, stem + "_01")) return 0;
            if (ElenaNativeRigProfile.MatchesBone(boneName, stem + "_02")) return 1;
            if (ElenaNativeRigProfile.MatchesBone(boneName, stem + "_03")) return 2;
            if (tipIndex > 2 && ElenaNativeRigProfile.MatchesBone(
                    boneName, stem + "_03.R_end")) return tipIndex;
            return -1;
        }

        static int FindCenteredSpreadControl(
            ElenaNativeRigProfile profile, int digit, string stem)
        {
            if (profile == null || profile.bindings == null || profile.bones == null)
                return -1;
            int expectedControl = digit * 4 + 3;
            for (int i = 0; i < profile.bindings.Length; i++)
            {
                ElenaNativeRigProfile.ControlBinding binding = profile.bindings[i];
                if (binding == null || !binding.centered ||
                    binding.control != expectedControl)
                    continue;
                for (int b = 0; b < profile.bones.Length; b++)
                {
                    ElenaNativeRigProfile.NativeBone bone = profile.bones[b];
                    if (bone == null || bone.path != binding.bonePath) continue;
                    string leaf = Leaf(bone.path ?? "");
                    if (ElenaNativeRigProfile.MatchesBone(leaf, stem + "_base") ||
                        ElenaNativeRigProfile.MatchesBone(leaf, stem + "_01"))
                        return binding.control;
                }
            }
            return -1;
        }

        static bool HasCenteredBoneBinding(
            ElenaNativeRigProfile profile, int control, string semanticBone)
        {
            if (profile == null || profile.bindings == null || profile.bones == null)
                return false;
            for (int i = 0; i < profile.bindings.Length; i++)
            {
                ElenaNativeRigProfile.ControlBinding binding = profile.bindings[i];
                if (binding == null || !binding.centered || binding.control != control)
                    continue;
                for (int b = 0; b < profile.bones.Length; b++)
                {
                    ElenaNativeRigProfile.NativeBone bone = profile.bones[b];
                    if (bone != null && bone.path == binding.bonePath &&
                        ElenaNativeRigProfile.MatchesBone(
                            Leaf(bone.path ?? ""), semanticBone))
                        return true;
                }
            }
            return false;
        }

        static bool TryBuildThumbOpposition(
            Transform rigRoot, out Vector3 pivotRoot, out Vector3 axisRoot,
            out float angleRad)
        {
            pivotRoot = Vector3.zero;
            axisRoot = Vector3.zero;
            angleRad = 0f;
            Transform thumbBase = FindBySegment(rigRoot, "thumb_base");
            Transform thumbEndpoint = FindBySegment(rigRoot, "thumb_03.R_end");
            Transform indexEndpoint = FindBySegment(rigRoot, "index_03.R_end");
            if (thumbBase == null || thumbEndpoint == null || indexEndpoint == null)
                return false;

            pivotRoot = rigRoot.InverseTransformPoint(thumbBase.position);
            Transform basis = thumbBase.parent;
            if (basis == null) return false;
            Vector3 thumbVector = basis.InverseTransformPoint(thumbEndpoint.position) -
                thumbBase.localPosition;
            Vector3 indexVector = basis.InverseTransformPoint(indexEndpoint.position) -
                thumbBase.localPosition;
            if (thumbVector.sqrMagnitude < 1e-8f || indexVector.sqrMagnitude < 1e-8f)
                return false;

            Quaternion align = Quaternion.FromToRotation(thumbVector, indexVector);
            align.ToAngleAxis(out float angleDeg, out Vector3 axisBasis);
            if (axisBasis.sqrMagnitude < 1e-8f || angleDeg < 1e-3f ||
                float.IsNaN(angleDeg) || float.IsInfinity(angleDeg))
                return false;
            axisRoot = Quaternion.Inverse(rigRoot.rotation) * basis.rotation * axisBasis;
            axisRoot.Normalize();
            angleRad = angleDeg * Mathf.Deg2Rad;
            return true;
        }

        internal Transform _rigRoot;

        /// <summary>
        /// The resolved common ancestor for FK. FK geometry remains in this
        /// Transform's local Unity units; use the point converters below for
        /// the solver's rotation-aligned SI frame.
        /// </summary>
        public Transform SolverFrame => _rigRoot;

        /// <summary>Distance tolerance used to classify predicted or actual fingertip reach, metres.</summary>
        public float ToleranceM => _toleranceM;

        /// <summary>Converts a world position in metres to the solver frame:
        /// metres relative to the rig-root origin and aligned to its rotation.</summary>
        public Vector3 WorldToSolverFramePoint(Vector3 worldPositionM)
        {
            if (_rigRoot == null)
                throw new InvalidOperationException("the solver frame is not bound");
            return Quaternion.Inverse(_rigRoot.rotation) *
                (worldPositionM - _rigRoot.position);
        }

        /// <summary>Converts a solver-frame point in metres to a world position.</summary>
        public Vector3 SolverFramePointToWorld(Vector3 framePositionM)
        {
            if (_rigRoot == null)
                throw new InvalidOperationException("the solver frame is not bound");
            return _rigRoot.position + _rigRoot.rotation * framePositionM;
        }

        Vector3 SolverFramePointToRootLocal(Vector3 framePositionM)
        {
            return _rigRoot.InverseTransformVector(
                _rigRoot.rotation * framePositionM);
        }

        static Vector3 ToMetricFrameVector(Transform rigRoot, Vector3 rootLocalVector)
        {
            return Quaternion.Inverse(rigRoot.rotation) *
                rigRoot.TransformVector(rootLocalVector);
        }

        static Transform FindByLeaf(Transform root, string leaf)
        {
            if (root.name == leaf) return root;
            foreach (Transform child in root)
            {
                Transform hit = FindByLeaf(child, leaf);
                if (hit != null) return hit;
            }
            return null;
        }

        static Transform FindBySegment(Transform root, string segment)
        {
            if (root == null) return null;
            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
                if (transforms[i] != null &&
                    ElenaNativeRigProfile.MatchesBone(transforms[i].name, segment))
                    return transforms[i];
            return null;
        }

        // ---- forward kinematics (bind-frame, fixed lengths) -------------

        /// <summary>
        /// Chain-frame positions of every chain point under the DOF
        /// parameters. Valid native profiles use their authored local bone
        /// transforms and the driver's control map for all digits; synthetic
        /// or incomplete profiles use fixed bind offsets and accumulated
        /// rotations. The chain root is in rig-root coordinates.
        /// </summary>
        void ForwardKinematics(
            float[] prm, Vector3[][] outPositions, ThumbOppositionModel opposition,
            bool applyLiveEndpointOffsets = true)
        {
            float[] controls = _solveScratch.ForwardControls20;
            float[] baseControls = _solveScratch.BaseControls20;
            for (int control = 0; control < controls.Length; control++)
                controls[control] = Mathf.Clamp01(baseControls[control]);
            for (int dof = 0; dof < _dofCount; dof++)
                MapDofToControls(controls, dof, prm[dof]);

            for (int digit = 0; digit < 5; digit++)
            {
                Vector3[] pos = outPositions[digit];
                if (digit == 0 && _hasNativeThumbFlexionModel)
                {
                    ForwardNativeThumbFlexion(prm, pos, opposition);
                    if (applyLiveEndpointOffsets)
                        ApplyLiveFingertipEndpointOffset(digit, pos);
                    continue;
                }

                NativeFingerForwardModel nativeFinger =
                    digit > 0 && _nativeFingerForwardModels != null
                        ? _nativeFingerForwardModels[digit] : null;
                if (nativeFinger != null && nativeFinger.Valid)
                {
                    ForwardNativeFinger(controls, pos, nativeFinger);
                    if (applyLiveEndpointOffsets)
                        ApplyLiveFingertipEndpointOffset(digit, pos);
                    continue;
                }

                Quaternion acc = Quaternion.identity;
                if (digit == 0 && opposition.AxisRoot.sqrMagnitude > 1e-8f)
                {
                    acc = Quaternion.AngleAxis(
                        ThumbOppositionDeg(prm, opposition), opposition.AxisRoot);
                    pos[0] = _thumbBasePivotRoot +
                        acc * (_chainLocalPos[digit][0] - _thumbBasePivotRoot);
                }
                else
                {
                    pos[0] = _chainLocalPos[digit][0];
                }
                // standard chain FK: segment k rotates about ITS OWN parent
                // joint (pos[k-1]) by the accumulated world-axis rotation.
                // Premultiplied world-axis rotations keep the Jacobian
                // analytic: d(tip)/dθ_j = axis × (tip - pos[j-1]).
                for (int k = 1; k < pos.Length; k++)
                {
                    if (k == 1 && _spreadAxisRoot[digit].sqrMagnitude > 1e-8f)
                        acc = Quaternion.AngleAxis(
                            SpreadDeg(prm, digit), _spreadAxisRoot[digit]) * acc;
                    acc = Quaternion.AngleAxis(FlexDeg(prm, digit, k), Vector3.forward) * acc;
                    Vector3 offset = _chainLocalPos[digit][k] - _chainLocalPos[digit][k - 1];
                    pos[k] = pos[k - 1] + acc * offset;
                }
                if (applyLiveEndpointOffsets)
                    ApplyLiveFingertipEndpointOffset(digit, pos);
            }
        }

        void ForwardNativeFinger(
            float[] controls, Vector3[] positions,
            NativeFingerForwardModel model)
        {
            Matrix4x4 matrix = Matrix4x4.identity;
            for (int i = 0; i < model.Nodes.Length; i++)
            {
                NativeFingerForwardNode node = model.Nodes[i];
                float weight = HandRigDriver.NativeFlexWeight(
                    node.FlexControl, controls);
                Quaternion rotation = node.OpenLocalRotation;
                if (node.SpreadControl >= 0 &&
                    node.SpreadAxisLocal.sqrMagnitude > 1e-8f)
                {
                    float centeredSpread =
                        (Mathf.Clamp01(controls[node.SpreadControl]) - 0.5f) * 2f;
                    rotation *= Quaternion.AngleAxis(
                        centeredSpread * _maxSpreadDeg, node.SpreadAxisLocal);
                }
                if (Mathf.Abs(weight) >= 1e-5f)
                    rotation *= Quaternion.SlerpUnclamped(
                        Quaternion.identity, node.FlexDelta, weight);

                matrix = matrix * Matrix4x4.TRS(
                    node.LocalPosition, rotation, node.LocalScale);
                if (node.ChainPointIndex >= 0 &&
                    node.ChainPointIndex < positions.Length)
                    positions[node.ChainPointIndex] =
                        matrix.MultiplyPoint3x4(Vector3.zero);
            }
        }

        void ApplyLiveFingertipEndpointOffset(int digit, Vector3[] positions)
        {
            if (_liveFingertipEndpointOffsetAvailable[digit])
                positions[_tipIndex[digit]] += _liveFingertipEndpointOffsetsRoot[digit];
        }

        int CaptureLiveFingertipEndpointOffsets(
            float[] currentControls20, Vector3[][] baselinePositions)
        {
            if (!_calibrateLiveFingertipEndpoints || currentControls20 == null ||
                currentControls20.Length != 20 || _rigRoot == null ||
                _tipTransforms == null || baselinePositions == null)
                return 0;

            int readbackCount = 0;
            int digitCount = Math.Min(5, Math.Min(_tipTransforms.Length, baselinePositions.Length));
            for (int digit = 0; digit < digitCount; digit++)
            {
                Transform tip = _tipTransforms[digit];
                Vector3[] positions = baselinePositions[digit];
                if (tip == null || positions == null || positions.Length <= _tipIndex[digit])
                    continue;
                Vector3 actualRootPosition = _rigRoot.InverseTransformPoint(tip.position);
                if (!IsFinite(actualRootPosition))
                    continue;
                Vector3 offset = actualRootPosition - positions[_tipIndex[digit]];
                if (!IsFinite(offset))
                    continue;
                _liveFingertipEndpointOffsetsRoot[digit] = offset;
                _liveFingertipEndpointOffsetAvailable[digit] = true;
                readbackCount++;
            }
            return readbackCount;
        }

        void RefreshLiveFingertipEndpointOffset(int digit, Vector3[] baselinePositions)
        {
            if (!_liveFingertipEndpointOffsetAvailable[digit] ||
                _tipTransforms == null || digit >= _tipTransforms.Length ||
                _tipTransforms[digit] == null || baselinePositions == null ||
                baselinePositions.Length <= _tipIndex[digit])
                return;
            Vector3 actualRootPosition = _rigRoot.InverseTransformPoint(
                _tipTransforms[digit].position);
            if (!IsFinite(actualRootPosition))
                return;
            Vector3 offset = actualRootPosition - baselinePositions[_tipIndex[digit]];
            if (IsFinite(offset))
                _liveFingertipEndpointOffsetsRoot[digit] = offset;
        }

        void ForwardNativeThumbFlexion(
            float[] prm, Vector3[] positions, ThumbOppositionModel opposition)
        {
            Matrix4x4 boneMatrix = _thumbParentMatrixRoot;
            for (int bone = 0; bone < _thumbOpenLocalRotation.Length; bone++)
            {
                int chainIndex = bone == 0 ? 1 : bone == 3 ? 4 : 2;
                int dof = FindDofIndex(0, chainIndex, 0);
                float weight = 0f;
                if (dof >= 0)
                {
                    float span = _maxRad[dof] - _minRad[dof];
                    if (span > 1e-9f)
                        weight = Mathf.Clamp01((prm[dof] - _minRad[dof]) / span);
                }

                Quaternion oppositionRotation = Quaternion.identity;
                if (bone == 0 && opposition.AxisParent.sqrMagnitude > 1e-8f)
                {
                    oppositionRotation = Quaternion.AngleAxis(
                        ThumbOppositionDeg(prm, opposition), opposition.AxisParent);
                }

                Quaternion localRotation = oppositionRotation *
                    _thumbOpenLocalRotation[bone] * Quaternion.SlerpUnclamped(
                        Quaternion.identity, _thumbFlexDelta[bone], weight);
                boneMatrix = boneMatrix * Matrix4x4.TRS(
                    _thumbLocalPosition[bone], localRotation, _thumbLocalScale[bone]);
                positions[bone] = boneMatrix.MultiplyPoint3x4(Vector3.zero);
            }

            boneMatrix = boneMatrix * Matrix4x4.TRS(
                _thumbEndpointLocalPosition, _thumbEndpointLocalRotation,
                _thumbEndpointLocalScale);
            positions[_tipIndex[0]] = boneMatrix.MultiplyPoint3x4(Vector3.zero);
        }

        float FlexDeg(float[] prm, int digit, int chainIndex)
        {
            for (int i = 0; i < _dofCount; i++)
                if (_dofDigit[i] == digit && _dofChainIndex[i] == chainIndex && _dofAxis[i] == 0)
                    return prm[i] * Mathf.Rad2Deg;
            return 0f;
        }

        float SpreadDeg(float[] prm, int digit)
        {
            for (int i = 0; i < _dofCount; i++)
                if (_dofDigit[i] == digit && _dofAxis[i] == 2)
                    return prm[i] * Mathf.Rad2Deg;
            return 0f;
        }

        float ThumbOppositionDeg(float[] prm, ThumbOppositionModel opposition)
        {
            for (int i = 0; i < _dofCount; i++)
                if (_dofDigit[i] == 0 && _dofAxis[i] == 3)
                    return (prm[i] - opposition.ParameterCenterRad) *
                        opposition.AngleScale * Mathf.Rad2Deg;
            return 0f;
        }

        ThumbOppositionModel BuildThumbOppositionModel(
            float[] baselinePrm, float[] unopposedPrm,
            Vector3[][] scratchPositions, Vector3 indexEndpointOffsetRoot)
        {
            var model = new ThumbOppositionModel
            {
                AxisRoot = _thumbOppositionAxisRoot,
                AngleScale = 1f,
            };
            int oppositionDof = FindDofIndex(0, 0, 3);
            if (oppositionDof < 0 || _thumbOppositionLimitRad <= 1e-6f ||
                _thumbOppositionStrength <= 1e-6f)
                return model;
            float minRad = _minRad[oppositionDof];
            float maxRad = _maxRad[oppositionDof];
            float parameterHalfRangeRad = (maxRad - minRad) * 0.5f;
            model.ParameterCenterRad = (minRad + maxRad) * 0.5f;
            if (parameterHalfRangeRad <= 1e-8f)
            {
                model.AngleScale = 0f;
                return model;
            }

            // HandRigDriver resets the thumb base to the flexed, unopposed
            // pose before it measures the current index endpoint. Use that
            // same baseline: all 20 input channels are seeded before this FK.
            Array.Copy(baselinePrm, unopposedPrm, _dofCount);
            unopposedPrm[oppositionDof] = model.ParameterCenterRad;
            ForwardKinematics(unopposedPrm, scratchPositions, model,
                applyLiveEndpointOffsets: false);
            Vector3 thumbVector =
                scratchPositions[0][_tipIndex[0]] - _thumbBasePivotRoot;
            Vector3 indexVector =
                scratchPositions[1][_tipIndex[1]] + indexEndpointOffsetRoot -
                _thumbBasePivotRoot;
            if (thumbVector.sqrMagnitude < 1e-8f || indexVector.sqrMagnitude < 1e-8f)
            {
                model.AngleScale = 0f;
                return model;
            }

            Quaternion align = Quaternion.FromToRotation(thumbVector, indexVector);
            align.ToAngleAxis(out float angleDeg, out Vector3 axisRoot);
            if (axisRoot.sqrMagnitude < 1e-8f || angleDeg < 1e-3f ||
                float.IsNaN(angleDeg) || float.IsInfinity(angleDeg))
            {
                model.AngleScale = 0f;
                return model;
            }

            model.AxisRoot = axisRoot.normalized;
            float alignmentAngleDeg = angleDeg;
            if (_hasNativeThumbFlexionModel)
            {
                // HandRigDriver measures and applies opposition in the
                // thumb_base parent frame. Recover those vectors from the
                // provider frame so mirrored roots follow the same local axis.
                Vector3 thumbVectorParent =
                    _thumbParentMatrixRootInverse.MultiplyVector(thumbVector);
                Vector3 indexVectorParent =
                    _thumbParentMatrixRootInverse.MultiplyVector(indexVector);
                if (thumbVectorParent.sqrMagnitude < 1e-8f ||
                    indexVectorParent.sqrMagnitude < 1e-8f)
                {
                    model.AngleScale = 0f;
                    return model;
                }

                Quaternion parentAlign = Quaternion.FromToRotation(
                    thumbVectorParent, indexVectorParent);
                parentAlign.ToAngleAxis(
                    out alignmentAngleDeg, out Vector3 axisParent);
                if (axisParent.sqrMagnitude < 1e-8f ||
                    alignmentAngleDeg < 1e-3f ||
                    float.IsNaN(alignmentAngleDeg) ||
                    float.IsInfinity(alignmentAngleDeg))
                {
                    model.AngleScale = 0f;
                    return model;
                }
                model.AxisParent = axisParent.normalized;
            }

            float currentLimitRad = alignmentAngleDeg * Mathf.Deg2Rad * _thumbOppositionStrength;
            model.CurrentLimitRad = currentLimitRad;
            model.AngleScale = currentLimitRad / parameterHalfRangeRad;
            return model;
        }

        void Project(float[] prm)
        {
            for (int i = 0; i < _dofCount; i++)
            {
                if (prm[i] < _minRad[i]) prm[i] = _minRad[i];
                if (prm[i] > _maxRad[i]) prm[i] = _maxRad[i];
            }
        }

        // ---- public solve ------------------------------------------------

        /// <summary>
        /// Solves 1..5 fingertip targets. Deterministic: same inputs always
        /// produce the same result. Writes NO Transforms — the returned
        /// controls are a proposal with source=INFERENCE.
        /// </summary>
        public FingertipIkResult SolveTargets(
            IList<FingertipIkTarget> targets, float[] currentControls20)
        {
            lock (_solveScratch)
                return SolveTargetsWithScratch(targets, currentControls20, null);
        }

        /// <summary>
        /// Solves into a caller-owned result buffer. The result is overwritten
        /// synchronously and must not be retained as a historical snapshot.
        /// </summary>
        internal FingertipIkResult SolveTargetsInto(
            IList<FingertipIkTarget> targets, float[] currentControls20,
            FingertipIkResult resultBuffer)
        {
            if (resultBuffer == null)
                throw new ArgumentNullException(nameof(resultBuffer));
            lock (_solveScratch)
                return SolveTargetsWithScratch(
                    targets, currentControls20, resultBuffer);
        }

        FingertipIkResult SolveTargetsWithScratch(
            IList<FingertipIkTarget> targets, float[] currentControls20,
            FingertipIkResult result)
        {
            if (targets == null || targets.Count == 0)
                throw new ArgumentException("at least one target is required");
            int targetCount = targets.Count;
            if (targetCount > MaxTargets)
                throw new ArgumentException($"at most {MaxTargets} targets", nameof(targets));
            int seenDigits = 0;
            for (int targetIndex = 0; targetIndex < targetCount; targetIndex++)
            {
                var t = targets[targetIndex];
                if (t.Digit < 0 || t.Digit > 4)
                    throw new ArgumentException("digit must be 0..4", nameof(targets));
                int digitBit = 1 << t.Digit;
                if ((seenDigits & digitBit) != 0)
                    throw new ArgumentException("duplicate digit target", nameof(targets));
                seenDigits |= digitBit;
                if (!IsFinite(t.Position))
                    throw new ArgumentException("target position must be finite", nameof(targets));
            }
            if (currentControls20 != null && currentControls20.Length != 20)
                throw new ArgumentException("currentControls20 must be 20 long", nameof(currentControls20));
            // hour17 r2: the CURRENT pose is the solve baseline, not a formality.
            // (a) every value must be finite - a NaN/Inf input channel would
            // silently poison the proposal; (b) all 20 channels are PRESERVED:
            // the solver overwrites only the channels its target-owned DOFs map
            // to; fingers, DIP and spread channels outside the solved DOF set
            // pass through untouched (single-finger target must not erase the
            // rest of the hand pose).
            if (currentControls20 != null)
            {
                for (int i = 0; i < currentControls20.Length; i++)
                {
                    float c = currentControls20[i];
                    if (float.IsNaN(c) || float.IsInfinity(c))
                        throw new ArgumentException(
                            "currentControls20 values must all be finite", nameof(currentControls20));
                }
            }

            // Public points are SI metres in a root-rotation-aligned frame.
            // Convert once into the FK's root-local Unity units so all solver
            // geometry remains in its native frame without per-iteration allocs.
            SolveScratch scratch = _solveScratch;
            FingertipIkTarget[] solverTargets = scratch.LocalTargets;
            for (int targetIndex = 0; targetIndex < targetCount; targetIndex++)
            {
                var target = targets[targetIndex];
                target.Position = SolverFramePointToRootLocal(target.Position);
                solverTargets[targetIndex] = target;
            }

            if (result == null)
                result = new FingertipIkResult();
            result.PrepareForSolve(targetCount);

            float[] prm = scratch.SolveParameters;
            float[] seedControls = currentControls20 ?? _defaultControls20;
            Array.Copy(seedControls, scratch.BaseControls20, 20);
            for (int dof = 0; dof < _dofCount; dof++)
            {
                // Seed every modeled DOF so coupled thumb opposition sees the
                // current index endpoint. Only target-owned DOFs are allowed
                // to change during DLS and to overwrite the output channels.
                float span = _maxRad[dof] - _minRad[dof];
                prm[dof] = _minRad[dof] +
                    Mathf.Clamp01(seedControls[ChannelOf(dof)]) * span;
            }
            Project(prm);

            // hour17 r2: seed the solve from the CURRENT pose when given,
            // so the proposal is a minimal delta from where the hand is
            // (and untouched channels keep their current values).
            Array.Clear(scratch.SolvedDofMask, 0, scratch.SolvedDofMask.Length);
            int includedTargetCount = 0;
            for (int targetIndex = 0; targetIndex < targetCount; targetIndex++)
            {
                var t = solverTargets[targetIndex];
                bool includeTarget = !IsCertifiedUnreachable(t);
                scratch.IncludedTargets[targetIndex] = includeTarget;
                if (!includeTarget)
                    continue;

                includedTargetCount++;
                for (int c = 0; c < _dofCount; c++)
                    if (_dofDigit[c] == t.Digit)
                        scratch.SolvedDofMask[c] = true;
            }
            Vector3[][] positions = scratch.SolvePositions;
            float[] unopposedPrm = scratch.UnopposedParameters;
            Array.Clear(_liveFingertipEndpointOffsetsRoot, 0,
                _liveFingertipEndpointOffsetsRoot.Length);
            Array.Clear(_liveFingertipEndpointOffsetAvailable, 0,
                _liveFingertipEndpointOffsetAvailable.Length);
            Vector3 indexEndpointOffsetRoot = Vector3.zero;
            ThumbOppositionModel opposition =
                BuildThumbOppositionModel(
                    prm, unopposedPrm, positions, indexEndpointOffsetRoot);
            bool usedLiveIndexEndpointReadback = false;
            int liveEndpointReadbackCount = 0;
            if (_calibrateLiveFingertipEndpoints)
            {
                ForwardKinematics(prm, positions, opposition,
                    applyLiveEndpointOffsets: false);
                liveEndpointReadbackCount = CaptureLiveFingertipEndpointOffsets(
                    currentControls20, positions);
                if (liveEndpointReadbackCount > 0)
                {
                    if (_liveFingertipEndpointOffsetAvailable[1])
                        indexEndpointOffsetRoot = _liveFingertipEndpointOffsetsRoot[1];
                    opposition = BuildThumbOppositionModel(
                        prm, unopposedPrm, positions, indexEndpointOffsetRoot);
                    usedLiveIndexEndpointReadback =
                        FindDofIndex(0, 0, 3) >= 0 &&
                        _liveFingertipEndpointOffsetAvailable[1];
                    if (usedLiveIndexEndpointReadback &&
                        _liveFingertipEndpointOffsetAvailable[0])
                    {
                        ForwardKinematics(prm, positions, opposition,
                            applyLiveEndpointOffsets: false);
                        RefreshLiveFingertipEndpointOffset(0, positions[0]);
                    }
                }
            }
            if (!usedLiveIndexEndpointReadback &&
                FindDofIndex(0, 0, 3) >= 0 &&
                TryGetLiveIndexEndpointRoot(
                    currentControls20, out Vector3 liveIndexTipRoot))
            {
                ForwardKinematics(prm, positions, opposition);
                indexEndpointOffsetRoot =
                    liveIndexTipRoot - positions[1][_tipIndex[1]];
                if (IsFinite(indexEndpointOffsetRoot))
                {
                    opposition = BuildThumbOppositionModel(
                        prm, unopposedPrm, positions, indexEndpointOffsetRoot);
                    usedLiveIndexEndpointReadback = true;
                }
                else
                    indexEndpointOffsetRoot = Vector3.zero;
            }
            result.UsedLiveIndexEndpointReadback =
                usedLiveIndexEndpointReadback;
            result.UsedLiveFingertipEndpointCalibration =
                liveEndpointReadbackCount > 0;
            result.LiveFingertipEndpointReadbackCount =
                liveEndpointReadbackCount;
            FingertipIkTipResult[] tips = result.Tips;

            ForwardKinematics(prm, positions, opposition);
            float bestResidual = MaxResidual(
                positions, solverTargets, targetCount, scratch.IncludedTargets);
            float[] best = scratch.SolveBestParameters;
            Array.Copy(prm, best, _dofCount);

            if (includedTargetCount > 0 && bestResidual > _toleranceM)
            {
                // Deterministic restart set: keep the current pose first,
                // then seed each targeted chain joint and an alternating
                // target-owned pose. This avoids assuming fixed DOF indexes.
                float[][] starts = scratch.StartParameters;
                for (int startIndex = 0; startIndex < starts.Length; startIndex++)
                    Array.Copy(prm, starts[startIndex], _dofCount);
                for (int targetIndex = 0; targetIndex < targetCount; targetIndex++)
                {
                    if (!scratch.IncludedTargets[targetIndex])
                        continue;
                    var target = solverTargets[targetIndex];
                    int firstFlex = FindDofIndex(target.Digit, 1, 0);
                    int secondFlex = FindDofIndex(target.Digit, 2, 0);
                    if (firstFlex >= 0) starts[1][firstFlex] = 0.6f;
                    if (secondFlex >= 0) starts[2][secondFlex] = 0.6f;
                    for (int c = 0; c < _dofCount; c++)
                    {
                        if (_dofDigit[c] != target.Digit || _dofAxis[c] != 0)
                            continue;
                        float fraction = (target.Digit + c) % 2 == 0 ? 0.6f : 0.4f;
                        starts[3][c] = Mathf.Lerp(_minRad[c], _maxRad[c], fraction);
                    }
                }
                for (int startIndex = 0; startIndex < starts.Length; startIndex++)
                    Project(starts[startIndex]);

                for (int startIndex = 0; startIndex < starts.Length; startIndex++)
                {
                    RunDls(starts[startIndex], solverTargets, targetCount,
                           scratch.IncludedTargets,
                           scratch.SolvedDofMask,
                           unopposedPrm,
                           indexEndpointOffsetRoot, out float runResidual,
                           out int runIterations);
                    if (runResidual <= _toleranceM)
                    {
                        Array.Copy(scratch.RunBestParameters, best, _dofCount);
                        bestResidual = runResidual;
                        result.IterationsUsed = runIterations;
                        break;
                    }
                    if (runResidual < bestResidual)
                    {
                        bestResidual = runResidual;
                        Array.Copy(scratch.RunBestParameters, best, _dofCount);
                        result.IterationsUsed = runIterations;
                    }
                }
            }

            // ---- final measurement on the BEST pose ----------------------
            opposition = BuildThumbOppositionModel(
                best, unopposedPrm, positions, indexEndpointOffsetRoot);
            ForwardKinematics(best, positions, opposition);
            result.ThumbOppositionAxisRoot = opposition.AxisRoot;
            result.ThumbOppositionLimitRad = opposition.CurrentLimitRad;

            for (int i = 0; i < targetCount; i++)
            {
                var t = solverTargets[i];
                bool certified = !scratch.IncludedTargets[i];
                FingertipIkTipResult tipResult = tips[i];
                tipResult.Digit = t.Digit;
                Vector3 achievedRootLocal =
                    positions[t.Digit][_tipIndex[t.Digit]];
                tipResult.AchievedPosition = ToMetricFrameVector(achievedRootLocal);
                tipResult.ResidualM = ToMetricFrameVector(
                    achievedRootLocal - t.Position).magnitude;
                if (certified)
                {
                    tipResult.Refusal = FingertipIkRefusal.UnreachableTarget;
                    result.ContainsUnreachable = true;
                }
                else if (tipResult.ResidualM <= _toleranceM)
                {
                    tipResult.Reached = true;
                }
                else
                {
                    tipResult.Refusal = result.IterationsUsed >= _maxIterations
                        ? FingertipIkRefusal.IterationLimit
                        : FingertipIkRefusal.StalledNoConvergence;
                }
                tips[i] = tipResult;
            }
            result.Tips = tips;
            result.AllReached = true;
            foreach (var tp in tips)
                if (!tp.Reached) result.AllReached = false;

            // controls: start from the CURRENT 20 channels (pass-through
            // for everything the solve does not own) and overwrite only
            // the channels of target-owned DOFs (hour17 r2). hour18: an
            // out-of-range current channel is PROJECTED into [0,1], not
            // copied through - the v3 contract requires every output
            // control inside the ROM, and a value like 2.0 would break
            // the downstream composer.
            for (int i = 0; i < 20; i++)
                result._controls[i] = Mathf.Clamp01(seedControls[i]);
            for (int c = 0; c < _dofCount; c++)
                if (scratch.SolvedDofMask[c])
                    MapDofToControls(result._controls, c, best[c]);
            return result;
        }

        static float[] BuildDefaultControls(float[] profileOpenControls)
        {
            if (profileOpenControls != null && profileOpenControls.Length == 20)
                return (float[])profileOpenControls.Clone();

            var controls = new float[20];
            for (int i = 3; i < controls.Length; i += 4)
                controls[i] = 0.5f;
            return controls;
        }

        bool TryGetLiveIndexEndpointRoot(
            float[] currentControls20, out Vector3 indexTipRoot)
        {
            indexTipRoot = Vector3.zero;
            if (!_useLiveIndexEndpointReadback || currentControls20 == null ||
                currentControls20.Length != 20 || _rigRoot == null ||
                _tipTransforms == null || _tipTransforms.Length <= 1 ||
                _tipTransforms[1] == null)
                return false;

            Vector3 worldTip = _tipTransforms[1].position;
            if (!IsFinite(worldTip)) return false;
            indexTipRoot = _rigRoot.InverseTransformPoint(worldTip);
            return IsFinite(indexTipRoot);
        }

        /// <summary>hour17 r2: the 20-channel slot a DOF maps to (the
        /// exact inverse of MapDofToControls). thumb block = CMC flexion,
        /// MCP flexion, IP flexion, opposition; the native thumb MCP DOF
        /// controls both thumb_01 and thumb_02. Other blocks = MCP, PIP,
        /// DIP, spread.</summary>
        internal int ChannelOf(int dof)
        {
            int digit = _dofDigit[dof];
            int axis = _dofAxis[dof];
            int blockBase = digit * 4;
            if (axis == 2 || axis == 3) return blockBase + 3; // spread/opposition channel
            return blockBase + FlexSlotOfDof(dof);
        }

        int FlexSlotOfDof(int dof)
        {
            int chainIndex = _dofChainIndex[dof];
            if (_dofDigit[dof] == 0 && _hasNativeThumbFlexionModel)
            {
                if (chainIndex == 1) return 0; // CMC: thumb_base
                if (chainIndex == 2) return 1; // MCP: thumb_01 and thumb_02
                if (chainIndex == 4) return 2; // IP: thumb_03
            }

            int slot = chainIndex - 1;
            if (slot < 0) slot = 0;
            if (slot > 2) slot = 2;
            return slot;
        }

        /// <summary>One full DLS run from a given start. Monotone: only
        /// improving steps advance the iterate; a spent model bumps the
        /// Levenberg-Marquardt damping and retries the same pose.</summary>
        void RunDls(
            float[] start, IList<FingertipIkTarget> targets, int targetCount,
            bool[] includedTargets,
            bool[] solvedDofMask,
            float[] unopposedPrmScratch, Vector3 indexEndpointOffsetRoot,
            out float finalResidual, out int finalIterations)
        {
            SolveScratch scratch = _solveScratch;
            float[] prm = scratch.RunParameters;
            Array.Copy(start, prm, _dofCount);
            Project(prm);
            Vector3[][] positions = scratch.RunPositions;
            ThumbOppositionModel opposition =
                BuildThumbOppositionModel(
                    prm, unopposedPrmScratch, positions, indexEndpointOffsetRoot);
            ForwardKinematics(prm, positions, opposition);
            float bestResidual = MaxResidual(
                positions, targets, targetCount, includedTargets);
            float[] best = scratch.RunBestParameters;
            Array.Copy(prm, best, _dofCount);
            float damping = _damping;
            int iterations = 0;
            float[] probePrm = scratch.ProbeParameters;
            Vector3[][] probePositions = scratch.ProbePositions;

            for (int iter = 0; iter < _maxIterations; iter++)
            {
                iterations = iter + 1;
                ForwardKinematics(prm, positions, opposition);
                float[][] columns = scratch.JacobianColumns;
                BuildJacobian(
                    prm, positions, targets, targetCount, includedTargets, solvedDofMask,
                    opposition,
                    probePrm, probePositions, unopposedPrmScratch,
                    indexEndpointOffsetRoot, columns);

                int m = targetCount * 3;
                float[] residual = scratch.Residual;
                int w = 0;
                for (int targetIndex = 0; targetIndex < targetCount; targetIndex++)
                {
                    if (!includedTargets[targetIndex])
                    {
                        residual[w++] = 0f;
                        residual[w++] = 0f;
                        residual[w++] = 0f;
                        continue;
                    }
                    var t = targets[targetIndex];
                    Vector3 err = ToMetricFrameVector(
                        positions[t.Digit][_tipIndex[t.Digit]] - t.Position);
                    residual[w++] = err.x; residual[w++] = err.y; residual[w++] = err.z;
                }

                // damped normal equations: (J J^T + lam^2 I) y = e, dq = J^T y
                float lambda2 = damping * damping;
                float[] gram = scratch.Gram;
                Array.Clear(gram, 0, m * m);
                for (int c = 0; c < _dofCount; c++)
                    for (int a = 0; a < m; a++)
                    {
                        float jA = columns[c][a];
                        if (jA == 0f) continue;
                        for (int b = 0; b < m; b++)
                            gram[a * m + b] += jA * columns[c][b];
                    }
                for (int d = 0; d < m; d++) gram[d * m + d] += lambda2;

                float[] y = scratch.Solution;
                if (!SolveSymmetric(
                        gram, residual, m, scratch.AugmentedMatrix, y))
                    break;

                float[] candidate = scratch.CandidateParameters;
                Array.Copy(prm, candidate, _dofCount);
                for (int c = 0; c < _dofCount; c++)
                {
                    if (!solvedDofMask[c])
                        continue;
                    float dq = 0f;
                    for (int a = 0; a < m; a++) dq += columns[c][a] * y[a];
                    candidate[c] = prm[c] - dq;
                }
                Project(candidate);

                ThumbOppositionModel candidateOpposition =
                    BuildThumbOppositionModel(
                        candidate, unopposedPrmScratch, positions,
                        indexEndpointOffsetRoot);
                ForwardKinematics(candidate, positions, candidateOpposition);
                float trial = MaxResidual(
                    positions, targets, targetCount, includedTargets);
                if (trial >= bestResidual)
                {
                    // Levenberg-Marquardt: a spent model means too little
                    // damping was trustable near the fold — retry the same
                    // pose with a stiffer normal equation.
                    damping *= 5f;
                    continue;
                }
                damping = Math.Max(damping * 0.5f, _damping);
                bestResidual = trial;
                Array.Copy(candidate, best, _dofCount);
                Array.Copy(candidate, prm, _dofCount);
                opposition = candidateOpposition;

                if (bestResidual <= _toleranceM) break;
            }
            finalResidual = bestResidual;
            finalIterations = iterations;
        }

        float MaxResidual(Vector3[][] positions, IList<FingertipIkTarget> targets,
            int targetCount,
            bool[] includedTargets)
        {
            float max = 0f;
            for (int targetIndex = 0; targetIndex < targetCount; targetIndex++)
            {
                if (!includedTargets[targetIndex])
                    continue;
                var t = targets[targetIndex];
                float d = ToMetricFrameVector(
                    positions[t.Digit][_tipIndex[t.Digit]] - t.Position).magnitude;
                if (d > max) max = d;
            }
            return max;
        }

        bool IsCertifiedUnreachable(FingertipIkTarget target)
        {
            Vector3 origin = _chainLocalPos[target.Digit][0];
            float reach = _chainReachM[target.Digit];
            if (target.Digit == 0 && FindDofIndex(0, 0, 3) >= 0)
            {
                // Opposition rotates the thumb root around thumb_base. Use
                // the full root-to-pivot radius for a conservative outer
                // reach bound; this can admit a stalled target, never reject
                // one solely because the thumb base can move.
                origin = _thumbBasePivotRoot;
                reach += ToMetricFrameVector(
                    _chainLocalPos[0][0] - _thumbBasePivotRoot).magnitude;
            }
            return ToMetricFrameVector(target.Position - origin).magnitude >
                reach + _reachMarginM;
        }

        /// <summary>
        /// Converts an FK vector in rig-root local Unity units to the solver's
        /// rotation-aligned metric frame. The root's scale is applied before
        /// removing its rotation, so distances stay in metres with scaled rigs.
        /// </summary>
        Vector3 ToMetricFrameVector(Vector3 rootLocalVector) =>
            _rigRoot != null
                ? ToMetricFrameVector(_rigRoot, rootLocalVector)
                : rootLocalVector;

        int FindDofIndex(int digit, int chainIndex, int axis)
        {
            for (int i = 0; i < _dofCount; i++)
                if (_dofDigit[i] == digit &&
                    _dofChainIndex[i] == chainIndex && _dofAxis[i] == axis)
                    return i;
            return -1;
        }

        void BuildJacobian(
            float[] prm, Vector3[][] positions,
            IList<FingertipIkTarget> targets, int targetCount,
            bool[] includedTargets,
            bool[] solvedDofMask,
            ThumbOppositionModel opposition,
            float[] probePrm, Vector3[][] probePositions,
            float[] unopposedPrmScratch,
            Vector3 indexEndpointOffsetRoot, float[][] columns)
        {
            int m = targetCount * 3;
            bool hasThumbTarget = false;
            for (int t = 0; t < targetCount; t++)
                if (includedTargets[t] && targets[t].Digit == 0)
                {
                    hasThumbTarget = true;
                    break;
                }
            if (hasThumbTarget)
                Array.Copy(prm, probePrm, _dofCount);

            for (int c = 0; c < _dofCount; c++)
            {
                Array.Clear(columns[c], 0, m);
                if (!solvedDofMask[c])
                    continue;
                int digit = _dofDigit[c];
                int chainIndex = _dofChainIndex[c];
                NativeFingerForwardModel nativeFinger = digit > 0 &&
                    _nativeFingerForwardModels != null
                        ? _nativeFingerForwardModels[digit] : null;
                bool nativeFlexModel = (nativeFinger != null && nativeFinger.Valid) ||
                    (digit == 0 && _hasNativeThumbFlexionModel && _dofAxis[c] == 0);
                if (nativeFlexModel)
                {
                    FiniteDifferenceNativeColumn(
                        prm, c, targets, targetCount, includedTargets, opposition,
                        probePrm, probePositions,
                        unopposedPrmScratch, indexEndpointOffsetRoot,
                        hasThumbTarget, columns[c]);
                    continue;
                }

                // analytic: d(tip)/d(angle) = axis × (tip - pivot)
                Vector3 tip = positions[digit][_tipIndex[digit]];
                Vector3 pivot = _dofAxis[c] == 3
                    ? _thumbBasePivotRoot : positions[digit][chainIndex - 1];
                Vector3 r = tip - pivot;
                Vector3 axis = _dofAxis[c] == 2 ? _spreadAxisRoot[digit] :
                    _dofAxis[c] == 3 ? opposition.AxisRoot : Vector3.forward;
                Vector3 j = Vector3.Cross(axis, r);
                if (_dofAxis[c] == 3) j *= opposition.AngleScale;
                j = ToMetricFrameVector(j);
                Vector3 thumbJ = digit <= 1 && hasThumbTarget
                    ? FiniteDifferenceThumbTip(
                        prm, c, probePrm, probePositions,
                        unopposedPrmScratch, indexEndpointOffsetRoot)
                    : Vector3.zero;
                for (int t = 0; t < targetCount; t++)
                {
                    if (!includedTargets[t])
                        continue;
                    Vector3 targetJacobian;
                    if (targets[t].Digit == 0)
                    {
                        // Thumb motion depends on its flexion/opposition and
                        // on the current index endpoint used to rebuild the
                        // opposition axis. Differentiate the full FK result
                        // so both effects enter the same DLS step.
                        if (digit > 1) continue;
                        targetJacobian = thumbJ;
                    }
                    else
                    {
                        if (targets[t].Digit != digit) continue;
                        targetJacobian = j;
                    }
                    columns[c][t * 3 + 0] = targetJacobian.x;
                    columns[c][t * 3 + 1] = targetJacobian.y;
                    columns[c][t * 3 + 2] = targetJacobian.z;
                }
            }
        }

        void FiniteDifferenceNativeColumn(
            float[] prm, int dof, IList<FingertipIkTarget> targets, int targetCount,
            bool[] includedTargets,
            ThumbOppositionModel opposition,
            float[] probePrm, Vector3[][] probePositions,
            float[] unopposedPrmScratch, Vector3 indexEndpointOffsetRoot,
            bool hasThumbTarget, float[] column)
        {
            float span = _maxRad[dof] - _minRad[dof];
            float step = Mathf.Min(
                JacobianFiniteDifferenceStepRad, span * 0.25f);
            int columnLength = targetCount * 3;
            if (step <= 1e-8f)
            {
                Array.Clear(column, 0, columnLength);
                return;
            }

            float original = prm[dof];
            Array.Copy(prm, probePrm, _dofCount);
            probePrm[dof] = original + step;
            Project(probePrm);
            float plusParameter = probePrm[dof];
            ThumbOppositionModel plusOpposition = hasThumbTarget
                ? BuildThumbOppositionModel(
                    probePrm, unopposedPrmScratch, probePositions,
                    indexEndpointOffsetRoot)
                : opposition;
            ForwardKinematics(probePrm, probePositions, plusOpposition);
            for (int t = 0; t < targetCount; t++)
            {
                if (!includedTargets[t])
                    continue;
                Vector3 tip = ToMetricFrameVector(
                    probePositions[targets[t].Digit][_tipIndex[targets[t].Digit]]);
                int offset = t * 3;
                column[offset] = tip.x;
                column[offset + 1] = tip.y;
                column[offset + 2] = tip.z;
            }

            Array.Copy(prm, probePrm, _dofCount);
            probePrm[dof] = original - step;
            Project(probePrm);
            float minusParameter = probePrm[dof];
            ThumbOppositionModel minusOpposition = hasThumbTarget
                ? BuildThumbOppositionModel(
                    probePrm, unopposedPrmScratch, probePositions,
                    indexEndpointOffsetRoot)
                : opposition;
            ForwardKinematics(probePrm, probePositions, minusOpposition);

            float parameterDelta = plusParameter - minusParameter;
            if (Mathf.Abs(parameterDelta) <= 1e-9f)
            {
                Array.Clear(column, 0, columnLength);
                return;
            }
            for (int t = 0; t < targetCount; t++)
            {
                Vector3 minusTip = ToMetricFrameVector(
                    probePositions[targets[t].Digit][_tipIndex[targets[t].Digit]]);
                int offset = t * 3;
                column[offset] = (column[offset] - minusTip.x) / parameterDelta;
                column[offset + 1] = (column[offset + 1] - minusTip.y) / parameterDelta;
                column[offset + 2] = (column[offset + 2] - minusTip.z) / parameterDelta;
            }
        }

        Vector3 FiniteDifferenceThumbTip(
            float[] prm, int dof, float[] probePrm,
            Vector3[][] probePositions, float[] unopposedPrmScratch,
            Vector3 indexEndpointOffsetRoot)
        {
            float span = _maxRad[dof] - _minRad[dof];
            float step = Mathf.Min(
                JacobianFiniteDifferenceStepRad, span * 0.25f);
            if (step <= 1e-8f) return Vector3.zero;

            float original = prm[dof];
            probePrm[dof] = original + step;
            Project(probePrm);
            float plusParameter = probePrm[dof];
            ThumbOppositionModel plusModel =
                BuildThumbOppositionModel(
                    probePrm, unopposedPrmScratch, probePositions,
                    indexEndpointOffsetRoot);
            ForwardKinematics(probePrm, probePositions, plusModel);
            Vector3 plus = probePositions[0][_tipIndex[0]];

            probePrm[dof] = original - step;
            Project(probePrm);
            float minusParameter = probePrm[dof];
            ThumbOppositionModel minusModel =
                BuildThumbOppositionModel(
                    probePrm, unopposedPrmScratch, probePositions,
                    indexEndpointOffsetRoot);
            ForwardKinematics(probePrm, probePositions, minusModel);
            Vector3 minus = probePositions[0][_tipIndex[0]];

            probePrm[dof] = original;
            float parameterDelta = plusParameter - minusParameter;
            if (Mathf.Abs(parameterDelta) <= 1e-9f) return Vector3.zero;
            return ToMetricFrameVector(plus - minus) / parameterDelta;
        }

        internal static bool SolveSymmetric(
            float[] a, float[] b, int n, float[,] augmented, float[] solution)
        {
            // Gaussian elimination with partial pivoting; false on singular.
            if (n < 0 || a == null || b == null || augmented == null || solution == null ||
                a.Length < n * n || b.Length < n || solution.Length < n ||
                augmented.GetLength(0) < n || augmented.GetLength(1) < n + 1)
                return false;

            for (int r = 0; r < n; r++)
            {
                for (int c = 0; c < n; c++) augmented[r, c] = a[r * n + c];
                augmented[r, n] = b[r];
            }
            float scale = 0f;
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                    scale = Math.Max(scale, Math.Abs(augmented[r, c]));
            for (int col = 0; col < n; col++)
            {
                int piv = col;
                for (int r = col + 1; r < n; r++)
                    if (Math.Abs(augmented[r, col]) > Math.Abs(augmented[piv, col])) piv = r;
                // relative singularity threshold: an absolute floor survives
                // one iteration and explodes the next on an ill-conditioned
                // Gram matrix (observed: y ~ 5e2 then rank loss)
                if (Math.Abs(augmented[piv, col]) < scale * 1e-9f) return false;
                if (piv != col)
                    for (int c = 0; c <= n; c++)
                        (augmented[col, c], augmented[piv, c]) =
                            (augmented[piv, c], augmented[col, c]);
                for (int r = 0; r < n; r++)
                {
                    if (r == col) continue;
                    float f = augmented[r, col] / augmented[col, col];
                    // After a row swap, the selected pivot is at `col`.
                    for (int c = col; c <= n; c++)
                        augmented[r, c] -= f * augmented[col, c];
                }
            }
            for (int r = 0; r < n; r++)
                solution[r] = augmented[r, n] / augmented[r, r];
            return true;
        }

        /// <summary>
        /// Maps one DOF onto the 20-channel finger-major control vector:
        /// thumb block = CMC flexion, MCP flexion, IP flexion, opposition;
        /// other blocks = MCP, PIP, DIP, spread. Native thumb MCP flexion
        /// drives both thumb_01 and thumb_02; spread and opposition map to
        /// the block's fourth channel.
        /// </summary>
        void MapDofToControls(float[] controls, int dof, float valueRad)
        {
            int digit = _dofDigit[dof];
            int axis = _dofAxis[dof];
            float span = _maxRad[dof] - _minRad[dof];
            float norm = span > 1e-9f ? (valueRad - _minRad[dof]) / span : 0f;
            if (norm < 0f) norm = 0f;
            if (norm > 1f) norm = 1f;

            int blockBase = digit * 4;
            if (axis == 2 || axis == 3)
            {
                controls[blockBase + 3] = norm; // spread or thumb opposition
                return;
            }
            int slot = FlexSlotOfDof(dof);
            controls[blockBase + slot] = norm;
        }

        static bool IsFinite(float value) =>
            !float.IsNaN(value) && !float.IsInfinity(value);

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y)
            && !float.IsInfinity(v.z);

        static bool IsFinite(Quaternion q) =>
            !float.IsNaN(q.x) && !float.IsNaN(q.y) &&
            !float.IsNaN(q.z) && !float.IsNaN(q.w) &&
            !float.IsInfinity(q.x) && !float.IsInfinity(q.y) &&
            !float.IsInfinity(q.z) && !float.IsInfinity(q.w);

        static bool IsFinite(Matrix4x4 m) =>
            !float.IsNaN(m.m00) && !float.IsNaN(m.m01) &&
            !float.IsNaN(m.m02) && !float.IsNaN(m.m03) &&
            !float.IsNaN(m.m10) && !float.IsNaN(m.m11) &&
            !float.IsNaN(m.m12) && !float.IsNaN(m.m13) &&
            !float.IsNaN(m.m20) && !float.IsNaN(m.m21) &&
            !float.IsNaN(m.m22) && !float.IsNaN(m.m23) &&
            !float.IsNaN(m.m30) && !float.IsNaN(m.m31) &&
            !float.IsNaN(m.m32) && !float.IsNaN(m.m33) &&
            !float.IsInfinity(m.m00) && !float.IsInfinity(m.m01) &&
            !float.IsInfinity(m.m02) && !float.IsInfinity(m.m03) &&
            !float.IsInfinity(m.m10) && !float.IsInfinity(m.m11) &&
            !float.IsInfinity(m.m12) && !float.IsInfinity(m.m13) &&
            !float.IsInfinity(m.m20) && !float.IsInfinity(m.m21) &&
            !float.IsInfinity(m.m22) && !float.IsInfinity(m.m23) &&
            !float.IsInfinity(m.m30) && !float.IsInfinity(m.m31) &&
            !float.IsInfinity(m.m32) && !float.IsInfinity(m.m33);

    }
}
