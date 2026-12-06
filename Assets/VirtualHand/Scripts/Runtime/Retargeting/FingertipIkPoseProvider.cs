// Task-owned H05-102: constrained multi-fingertip IK as a pure control
// proposal provider. Ported from the accepted DS-H05-022 Python reference
// (damped least squares, geometric reach certificate, three distinct
// refusal reasons) onto the REAL Elena prefab chains. No Transform
// writes, no second hand controller: the output is a 20-control
// proposal in the HandRigDriver finger-major channel order with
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
        /// <summary>The target provably cannot exist: farther from the chain
        /// root than the fixed-length sum. Never inferred from a solver.</summary>
        public const string UnreachableTarget = "UNREACHABLE_TARGET";
        /// <summary>The solver stopped improving; says nothing about the target.</summary>
        public const string StalledNoConvergence = "STALLED_NO_CONVERGENCE";
        /// <summary>The iteration budget ran out while still improving.</summary>
        public const string IterationLimit = "ITERATION_LIMIT";
    }

    /// <summary>One fingertip target: which digit, and where (chain-root local, metres).</summary>
    public struct FingertipIkTarget
    {
        /// <summary>0=thumb, 1=index, 2=middle, 3=ring, 4=little.</summary>
        public int Digit;
        /// <summary>Target in the provider's bind frame (the chain root's
        /// local frame at construction), metres.</summary>
        public Vector3 Position;
    }

    /// <summary>Per-tip outcome of one solve.</summary>
    public sealed class FingertipIkTipResult
    {
        public int Digit;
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
        sealed class NativeRigCalibration
        {
            public Vector3[] EndOffsetRootOpen;
            public Vector3[] BasePivotRootOpen;
            public Vector3[] BaseAxisRootOpen;
            public int[] BaseControlChannel;
            public float[] BaseMaxRad;
            public float[] BaseControlOpen;
            public float[] BaseControlClosed;
            public Vector3 PalmPivotRootOpen;
            public Vector3 PalmAxisRootOpen;
            public float PalmFlexAngleRad;
            public float[] OpenControls;
        }

        public const string DataContract = "neuralife.virtual-hand.joint-frame/1.0.0";

        const float DefaultDamping = 1e-2f;
        const float DefaultToleranceM = 1e-4f;
        const float DefaultReachMarginM = 1e-6f;
        const int DefaultMaxIterations = 200;
        const int MaxTargets = 5;

        // ---- geometry frozen at construction ---------------------------
        // DOF table, deterministic digit-major order (0=thumb..4=little),
        // chain root→tip. Each solved chain bone contributes:
        //   - flexion DOF about the native profile axis (legacy mode uses
        //     the original chain-frame forward axis)
        //   - a spread DOF about the chain-frame z axis on the FIRST
        //     solved bone of non-thumb chains
        readonly int[] _dofDigit;
        readonly int[] _dofChainIndex;   // chain bone index (0 = chain root)
        readonly int[] _dofAxis;         // 0 = flexion, 2 = spread
        readonly float[] _minRad, _maxRad;
        readonly Vector3[] _dofFlexAxisRootOpen;
        readonly int[] _dofControlChannel;
        readonly float[] _controlOpen, _controlClosed;
        readonly bool _nativeProfileControlSpace;
        readonly bool _coupleSameControlDofs;
        readonly NativeRigCalibration _nativeCalibration;

        // Per-chain fixed geometry (frozen prefab bind localPositions).
        readonly Vector3[][] _chainLocalPos; // per chain: bind localPositions
        readonly int[] _tipIndex;            // chain index of the tip bone

        readonly float[] _chainReachM;       // sum of |offsets|, per chain
        readonly int _dofCount;
        readonly float _toleranceM;
        readonly int _maxIterations;
        readonly float _damping;
        readonly float _reachMarginM;
        readonly string _side;

        FingertipIkPoseProvider(
            Vector3[][] chainLocalPos, int[] tipIndex, float[] chainReachM,
            int[] dofDigit, int[] dofChainIndex, int[] dofAxis,
            FingertipIkRom rom, Vector3[] dofFlexAxisRootOpen,
            int[] dofControlChannel, float[] controlOpen, float[] controlClosed,
            bool nativeProfileControlSpace, NativeRigCalibration nativeCalibration,
            string side,
            float toleranceM, int maxIterations, float damping, float reachMarginM)
        {
            _chainLocalPos = chainLocalPos;
            _tipIndex = tipIndex;
            _chainReachM = chainReachM;
            _dofDigit = dofDigit;
            _dofChainIndex = dofChainIndex;
            _dofAxis = dofAxis;
            _minRad = rom.MinRad;
            _maxRad = rom.MaxRad;
            _dofFlexAxisRootOpen = dofFlexAxisRootOpen;
            _dofControlChannel = dofControlChannel;
            _controlOpen = controlOpen;
            _controlClosed = controlClosed;
            _nativeProfileControlSpace = nativeProfileControlSpace;
            _coupleSameControlDofs = nativeProfileControlSpace;
            _nativeCalibration = nativeCalibration;
            _dofCount = dofDigit.Length;
            _side = side;
            _toleranceM = toleranceM;
            _maxIterations = maxIterations;
            _damping = damping;
            _reachMarginM = reachMarginM;
        }

        public string Side => _side;
        public int DofCount => _dofCount;
        public bool UsesNativeProfileControlSpace => _nativeProfileControlSpace;

        /// <summary>hour17 r2: bind-pose position of a chain's tip bone in
        /// the SAME rig-root frame the solver and targets use (frozen at
        /// construction; the provider is transform-free; tests derive
        /// reachable target neighbourhoods from it).</summary>
        Vector3[] _tipBindWorld = new Vector3[5];

        public Vector3 TipBindPosition(int digit) => _tipBindWorld[digit];

        /// <summary>Current calibrated distal-bone origin in solver space.</summary>
        public Vector3 PredictedTipPositionRoot(
            int digit, float[] currentControls20)
        {
            if (digit < 0 || digit > 4)
                throw new ArgumentOutOfRangeException(nameof(digit));
            if (!_nativeProfileControlSpace)
                return _tipBindWorld[digit];
            var prm = ParametersForDigit(digit, currentControls20);
            var solved = DofsForDigit(digit);
            var controls = ControlsForParameters(currentControls20, prm, solved);
            var positions = AllocPositions();
            ForwardKinematics(prm, positions, new Vector3[5], controls);
            return positions[digit][_tipIndex[digit]];
        }

        /// <summary>Predicted root-frame position of a bone in a digit chain.</summary>
        public Vector3 PredictedChainBonePositionRoot(
            int digit, int chainIndex, float[] currentControls20)
        {
            if (digit < 0 || digit > 4)
                throw new ArgumentOutOfRangeException(nameof(digit));
            if (chainIndex < 0 || chainIndex >= _chainLocalPos[digit].Length)
                throw new ArgumentOutOfRangeException(nameof(chainIndex));
            var prm = ParametersForDigit(digit, currentControls20);
            var solved = DofsForDigit(digit);
            var controls = ControlsForParameters(currentControls20, prm, solved);
            var positions = AllocPositions();
            ForwardKinematics(prm, positions, null, controls);
            return positions[digit][chainIndex];
        }

        /// <summary>Current calibrated terminal marker in solver space.</summary>
        public Vector3 PredictedEndpointPositionRoot(
            int digit, float[] currentControls20)
        {
            if (digit < 0 || digit > 4)
                throw new ArgumentOutOfRangeException(nameof(digit));
            if (!_nativeProfileControlSpace)
                return _tipBindWorld[digit];
            var prm = ParametersForDigit(digit, currentControls20);
            var solved = DofsForDigit(digit);
            var controls = ControlsForParameters(currentControls20, prm, solved);
            var endpoints = new Vector3[5];
            ForwardKinematics(prm, AllocPositions(), endpoints, controls);
            return endpoints[digit];
        }

        /// <summary>
        /// Predicted distal-bone origin after blending the selected digit's
        /// current flex channels toward their native fist values.
        /// </summary>
        public Vector3 PredictedFlexTipPositionRoot(
            int digit, float[] currentControls20, float closureBlend)
        {
            var controls = ControlsAtFlexBlend(
                digit, currentControls20, closureBlend);
            return PredictedTipPositionRoot(digit, controls);
        }

        /// <summary>Predicted terminal marker after a forward flexion blend.</summary>
        public Vector3 PredictedFlexEndpointPositionRoot(
            int digit, float[] currentControls20, float closureBlend)
        {
            var controls = ControlsAtFlexBlend(
                digit, currentControls20, closureBlend);
            return PredictedEndpointPositionRoot(digit, controls);
        }

        float[] ControlsAtFlexBlend(
            int digit, float[] currentControls20, float closureBlend)
        {
            if (digit < 0 || digit > 4)
                throw new ArgumentOutOfRangeException(nameof(digit));
            if (!_nativeProfileControlSpace) return currentControls20;
            if (!IsFinite(closureBlend) || closureBlend < 0f || closureBlend > 1f)
                throw new ArgumentOutOfRangeException(nameof(closureBlend));
            if (currentControls20 != null && currentControls20.Length != 20)
                throw new ArgumentException(
                    "currentControls20 must contain exactly 20 values",
                    nameof(currentControls20));

            var controls = currentControls20 != null
                ? (float[])currentControls20.Clone()
                : (float[])_nativeCalibration.OpenControls.Clone();
            var visitedChannels = new HashSet<int>();
            for (int dof = 0; dof < _dofCount; dof++)
            {
                if (_dofDigit[dof] != digit) continue;
                int channel = ChannelOf(dof);
                if (!visitedChannels.Add(channel)) continue;
                float start = currentControls20 == null
                    ? _controlOpen[dof] : controls[channel];
                if (!IsFinite(start))
                    throw new ArgumentException(
                        "currentControls20 values must all be finite",
                        nameof(currentControls20));
                controls[channel] = Mathf.Lerp(
                    start, _controlClosed[dof], closureBlend);
            }
            return controls;
        }

        /// <summary>
        /// Returns the current fingertip-origin direction of positive flexion
        /// in the solver frame. Native mode derives it from the calibrated
        /// Jacobian; legacy mode preserves the H05-102 -Y convention.
        /// </summary>
        public Vector3 CurlDirectionRoot(int digit, float[] currentControls20)
        {
            if (digit < 0 || digit > 4)
                throw new ArgumentOutOfRangeException(nameof(digit));
            if (!_nativeProfileControlSpace) return Vector3.down;
            var prm = ParametersForDigit(digit, currentControls20);
            var solved = DofsForDigit(digit);
            var controls = ControlsForParameters(currentControls20, prm, solved);
            var positions = AllocPositions();
            var endpoints = new Vector3[5];
            ForwardKinematics(prm, positions, endpoints, controls);
            var target = new FingertipIkTarget
            {
                Digit = digit,
                Position = endpoints[digit],
            };
            float[][] jacobian = BuildJacobian(
                positions, endpoints, new[] { target }, prm, controls, solved);
            Vector3 direction = Vector3.zero;
            Vector3 largestColumn = Vector3.zero;
            for (int dof = 0; dof < _dofCount; dof++)
            {
                if (_dofDigit[dof] != digit) continue;
                Vector3 column = new Vector3(
                    jacobian[dof][0], jacobian[dof][1], jacobian[dof][2]);
                direction += column;
                if (column.sqrMagnitude > largestColumn.sqrMagnitude)
                    largestColumn = column;
            }
            if (direction.sqrMagnitude < 1e-10f) direction = largestColumn;
            return direction.sqrMagnitude > 1e-10f
                ? direction.normalized
                : Vector3.zero;
        }

        HashSet<int> DofsForDigit(int digit)
        {
            var solved = new HashSet<int>();
            for (int dof = 0; dof < _dofCount; dof++)
                if (_dofDigit[dof] == digit) solved.Add(dof);
            return solved;
        }

        float[] ParametersForDigit(int digit, float[] currentControls20)
        {
            if (currentControls20 != null && currentControls20.Length != 20)
                throw new ArgumentException(
                    "currentControls20 must contain exactly 20 values",
                    nameof(currentControls20));
            var prm = new float[_dofCount];
            for (int dof = 0; dof < _dofCount; dof++)
            {
                prm[dof] = _minRad[dof];
                if (_dofDigit[dof] != digit || currentControls20 == null) continue;
                float control = currentControls20[ChannelOf(dof)];
                if (!IsFinite(control))
                    throw new ArgumentException(
                        "currentControls20 values must all be finite",
                        nameof(currentControls20));
                float span = _maxRad[dof] - _minRad[dof];
                prm[dof] = _minRad[dof] +
                    ControlToNormalized(dof, control) * span;
            }
            Project(prm);
            return prm;
        }


        // hour17 r2: parity-export accessors (the Python oracle replays
        // the same FK from the same frozen geometry + controls).
        public Vector3[][] ExportChainLocalPositionsForParity() =>
            (Vector3[][])_chainLocalPos.Clone();
        public int[] ExportDofDigitForParity() => (int[])_dofDigit.Clone();
        public int[] ExportDofChainIndexForParity() => (int[])_dofChainIndex.Clone();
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

        /// <summary>
        /// Builds the provider from the REAL prefab transforms + profile
        /// paths. Chains: thumb_01..03, index/middle/ring/pinky_01..03.
        /// The chain root (bone _01) anchors; solved bones are _02, _03.
        /// Bind localPositions freeze the fixed segment lengths.
        /// </summary>
        public static FingertipIkPoseProvider BuildFromProfile(
            ElenaNativeRigProfile profile, Transform rigRoot, string side,
            FingertipIkRom rom, float toleranceM = DefaultToleranceM,
            int maxIterations = DefaultMaxIterations,
            float damping = DefaultDamping,
            float reachMarginM = DefaultReachMarginM,
            bool useNativeProfileControlSpace = false,
            Transform solverFrameOverride = null)
        {
            if (profile == null || profile.bones == null || profile.bones.Length == 0)
                throw new ArgumentException("profile must declare bones", nameof(profile));
            if (rigRoot == null)
                throw new ArgumentException("rigRoot is required", nameof(rigRoot));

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
            Transform coordinateFrame = solverFrameOverride != null
                ? solverFrameOverride : resolved;

            string[] fingers = { "thumb", "index", "middle", "ring", "pinky" };
            var chainLocalPos = new Vector3[5][];
            var tipIndex = new int[5];
            var chainReachM = new float[5];
            var boneIndexes = new int[5][];

            for (int digit = 0; digit < 5; digit++)
            {
                boneIndexes[digit] = CollectChain(profile, fingers[digit]);
                if (boneIndexes[digit].Length < 3)
                    throw new ArgumentException(
                        $"no full {fingers[digit]} chain (_01/_02/_03) in the profile",
                        nameof(profile));
                chainLocalPos[digit] = new Vector3[boneIndexes[digit].Length];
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
                        coordinateFrame.InverseTransformPoint(bone.position);
                }
                tipIndex[digit] = boneIndexes[digit].Length - 1;
                float reach = 0f;
                for (int k = 1; k < boneIndexes[digit].Length; k++)
                    reach += Vector3.Distance(
                        chainLocalPos[digit][k], chainLocalPos[digit][k - 1]);
                chainReachM[digit] = reach;
            }
            // hour17 r2: the tip positions in the RIG-ROOT frame (the FK
            // and target frame) are read from the frozen chain geometry.
            var tipBindWorld = new Vector3[5];
            for (int digit = 0; digit < 5; digit++)
                tipBindWorld[digit] =
                    chainLocalPos[digit][chainLocalPos[digit].Length - 1];

            // DOF table: each chain segment is rotated by its parent
            // (_01/_02); native mode adds the terminal _03 rotation for its
            // marker offset. No separate spread DOF: at the straight rest
            // pose a spread column is degenerate (axis y × r ∥ x), so
            // off-plane targets use bent restart poses instead.
            var dofDigit = new List<int>();
            var dofChainIndex = new List<int>();
            var dofAxis = new List<int>();
            for (int digit = 0; digit < 5; digit++)
            {
                int chainLen = chainLocalPos[digit].Length;
                for (int k = 1; k < chainLen; k++)
                {
                    dofDigit.Add(digit);
                    dofChainIndex.Add(k);
                    dofAxis.Add(0);
                }
            }
            if (useNativeProfileControlSpace)
            {
                // The terminal _03 bone does not move its own origin, but
                // its native flex channel rotates the fingertip end marker.
                // Give that distal rotation an explicit endpoint DOF.
                for (int digit = 0; digit < 5; digit++)
                {
                    dofDigit.Add(digit);
                    dofChainIndex.Add(chainLocalPos[digit].Length);
                    dofAxis.Add(0);
                }
            }

            var dofFlexAxisRootOpen = new Vector3[dofDigit.Count];
            var dofControlChannel = new int[dofDigit.Count];
            var controlOpen = new float[dofDigit.Count];
            var controlClosed = new float[dofDigit.Count];
            NativeRigCalibration nativeCalibration = null;
            if (useNativeProfileControlSpace)
            {
                if (rom != null)
                    throw new ArgumentException(
                        "native profile control space derives its ROM from the profile; pass null",
                        nameof(rom));
                if (profile.openControls == null || profile.openControls.Length != 20 ||
                    profile.fistControls == null || profile.fistControls.Length != 20)
                    throw new ArgumentException(
                        "native profile control space requires 20 open and fist controls",
                        nameof(profile));

                nativeCalibration = new NativeRigCalibration
                {
                    EndOffsetRootOpen = new Vector3[5],
                    BasePivotRootOpen = new Vector3[5],
                    BaseAxisRootOpen = new Vector3[5],
                    BaseControlChannel = new int[5],
                    BaseMaxRad = new float[5],
                    BaseControlOpen = new float[5],
                    BaseControlClosed = new float[5],
                    OpenControls = (float[])profile.openControls.Clone(),
                };
                for (int digit = 0; digit < 5; digit++)
                {
                    string endName = fingers[digit] + "_03.R_end";
                    var endBone = FindNativeBone(profile, endName)
                        ?? throw new ArgumentException(
                            $"native profile is missing terminal marker {endName}",
                            nameof(profile));
                    Transform endTransform = FindByLeaf(resolved, Leaf(endBone.path))
                        ?? throw new ArgumentException(
                            $"prefab is missing terminal marker {endBone.path}",
                            nameof(profile));
                    nativeCalibration.EndOffsetRootOpen[digit] =
                        coordinateFrame.InverseTransformPoint(endTransform.position) -
                        tipBindWorld[digit];
                    chainReachM[digit] +=
                        nativeCalibration.EndOffsetRootOpen[digit].magnitude;

                    string baseName = digit == 0
                        ? "thumb_base" : fingers[digit] + "_base";
                    var baseBone = FindNativeBone(profile, baseName)
                        ?? throw new ArgumentException(
                            $"native profile is missing base joint {baseName}",
                            nameof(profile));
                    ResolveNativeRotationInRoot(
                        baseBone, resolved, coordinateFrame,
                        out nativeCalibration.BaseAxisRootOpen[digit],
                        out float baseAngleRad);
                    Transform baseTransform = FindByLeaf(resolved, Leaf(baseBone.path));
                    nativeCalibration.BasePivotRootOpen[digit] =
                        coordinateFrame.InverseTransformPoint(baseTransform.position);
                    int baseControl =
                        HandRigDriver.NativeFlexControlForName(baseBone.name);
                    if (baseControl < 0 || baseControl >= 20)
                        throw new ArgumentException(
                            $"native profile has no base control for {baseBone.name}",
                            nameof(profile));
                    float baseOpen = profile.openControls[baseControl];
                    float baseClosed = profile.fistControls[baseControl];
                    if (!IsFinite(baseOpen) || !IsFinite(baseClosed) ||
                        baseOpen < 0f || baseOpen > 1f ||
                        baseClosed < 0f || baseClosed > 1f ||
                        Mathf.Abs(baseClosed - baseOpen) < 1e-6f)
                        throw new ArgumentException(
                            $"native base channel {baseControl} has an invalid open/fist range",
                            nameof(profile));
                    float baseControlDelta = baseClosed - baseOpen;
                    if (baseControlDelta < 0f)
                    {
                        nativeCalibration.BaseAxisRootOpen[digit] =
                            -nativeCalibration.BaseAxisRootOpen[digit];
                        baseControlDelta = -baseControlDelta;
                    }
                    nativeCalibration.BaseControlChannel[digit] = baseControl;
                    nativeCalibration.BaseControlOpen[digit] = baseOpen;
                    nativeCalibration.BaseControlClosed[digit] = baseClosed;
                    nativeCalibration.BaseMaxRad[digit] =
                        baseAngleRad * baseControlDelta;
                }

                ElenaNativeRigProfile.NativeBone palmBone = null;
                foreach (var candidate in profile.bones)
                    if (candidate != null &&
                        HandRigDriver.NativeFlexControlForName(candidate.name) == -2)
                    {
                        palmBone = candidate;
                        break;
                    }
                if (palmBone == null)
                    throw new ArgumentException(
                        "native profile has no shared palm-closure joint",
                        nameof(profile));
                ResolveNativeRotationInRoot(
                    palmBone, resolved, coordinateFrame,
                    out nativeCalibration.PalmAxisRootOpen,
                    out nativeCalibration.PalmFlexAngleRad);
                Transform palmTransform = FindByLeaf(resolved, Leaf(palmBone.path));
                nativeCalibration.PalmPivotRootOpen =
                    coordinateFrame.InverseTransformPoint(palmTransform.position);

                // MCP flex also moves each finger root through the base and
                // shared palm joints. Keep that motion inside the geometric
                // reach bound before certifying a target unreachable.
                for (int digit = 0; digit < 5; digit++)
                {
                    Vector3 chainRoot = chainLocalPos[digit][0];
                    float baseRadius = Vector3.Distance(
                        chainRoot, nativeCalibration.BasePivotRootOpen[digit]);
                    float palmRadius = Vector3.Distance(
                        chainRoot, nativeCalibration.PalmPivotRootOpen);
                    if (digit == 0)
                    {
                        // The thumb base is not parented to hand.R.001.
                        chainReachM[digit] += 2f * baseRadius;
                    }
                    else
                    {
                        // Base movement is at most 2*baseRadius. Palm
                        // movement is at most 2*(palmRadius + 2*baseRadius).
                        chainReachM[digit] += 6f * baseRadius + 2f * palmRadius;
                    }
                }

                rom = new FingertipIkRom
                {
                    MinRad = new float[dofDigit.Count],
                    MaxRad = new float[dofDigit.Count],
                };
                for (int dof = 0; dof < dofDigit.Count; dof++)
                {
                    int digit = dofDigit[dof];
                    int chainIndex = dofChainIndex[dof];
                    int jointProfileIndex = boneIndexes[digit][chainIndex - 1];
                    var nativeBone = profile.bones[jointProfileIndex];
                    int control = HandRigDriver.NativeFlexControlForName(nativeBone.name);
                    if (control < 0 || control >= 20)
                        throw new ArgumentException(
                            $"native profile has no flex control for {nativeBone.name}",
                            nameof(profile));

                    float open = profile.openControls[control];
                    float closed = profile.fistControls[control];
                    if (!IsFinite(open) || !IsFinite(closed) ||
                        open < 0f || open > 1f || closed < 0f || closed > 1f ||
                        Mathf.Abs(closed - open) < 1e-6f)
                        throw new ArgumentException(
                            $"native flex channel {control} has an invalid open/fist range",
                            nameof(profile));

                    ResolveNativeRotationInRoot(
                        nativeBone, resolved, coordinateFrame,
                        out Vector3 axisRootOpen, out float angleRad);

                    dofFlexAxisRootOpen[dof] = axisRootOpen;
                    dofControlChannel[dof] = control;
                    controlOpen[dof] = open;
                    controlClosed[dof] = closed;
                    rom.MinRad[dof] = 0f;
                    float controlDelta = closed - open;
                    if (controlDelta < 0f)
                    {
                        dofFlexAxisRootOpen[dof] = -dofFlexAxisRootOpen[dof];
                        controlDelta = -controlDelta;
                    }
                    rom.MaxRad[dof] = angleRad * controlDelta;
                    if (!IsFinite(rom.MaxRad[dof]) || rom.MaxRad[dof] <= 1e-6f)
                        throw new ArgumentException(
                            $"native profile has no usable flex range for {nativeBone.name}",
                            nameof(profile));
                }
            }
            else
            {
                // Preserve the original solver space for standalone consumers
                // and H05-102 parity fixtures.
                for (int dof = 0; dof < dofDigit.Count; dof++)
                {
                    dofFlexAxisRootOpen[dof] = Vector3.forward;
                    dofControlChannel[dof] = DefaultChannelOf(
                        dofDigit[dof], dofChainIndex[dof], dofAxis[dof]);
                    controlOpen[dof] = 0f;
                    controlClosed[dof] = 1f;
                }
                // ROM: null = a symmetric ±90° envelope over the full DOF table;
                // a caller-supplied table must cover every DOF exactly.
                if (rom == null)
                    rom = FingertipIkRom.Symmetric(dofDigit.Count, Mathf.PI / 2f);
            }
            if (rom.MinRad.Length < dofDigit.Count || rom.MaxRad.Length < dofDigit.Count)
                throw new ArgumentException(
                    $"the ROM table must declare at least {dofDigit.Count} DOFs "
                    + $"(got min={rom.MinRad.Length}, max={rom.MaxRad.Length})",
                    nameof(rom));

            var provider = new FingertipIkPoseProvider(
                chainLocalPos, tipIndex, chainReachM,
                dofDigit.ToArray(), dofChainIndex.ToArray(), dofAxis.ToArray(),
                rom, dofFlexAxisRootOpen, dofControlChannel, controlOpen,
                controlClosed, useNativeProfileControlSpace,
                nativeCalibration, side, toleranceM, maxIterations,
                damping, reachMarginM);
            provider._rigRoot = coordinateFrame;
            provider._tipBindWorld = tipBindWorld; // hour17 r2: frozen tip world positions
            return provider;
        }

        internal Transform _rigRoot;

        /// <summary>
        /// r12: the frame the solver and targets actually live in (the
        /// resolved common ancestor, which may differ from the rigRoot
        /// argument when the caller hands in the skeleton root itself).
        /// World-facing callers (the target lab) convert through this.
        /// </summary>
        public Transform SolverFrame => _rigRoot;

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

        static ElenaNativeRigProfile.NativeBone FindNativeBone(
            ElenaNativeRigProfile profile, string semanticName)
        {
            foreach (var bone in profile.bones)
                if (bone != null &&
                    (ElenaNativeRigProfile.MatchesBone(bone.name, semanticName) ||
                     ElenaNativeRigProfile.MatchesBone(Leaf(bone.path), semanticName)))
                    return bone;
            return null;
        }

        static void ResolveNativeRotationInRoot(
            ElenaNativeRigProfile.NativeBone nativeBone, Transform searchRoot,
            Transform coordinateFrame,
            out Vector3 axisRootOpen, out float angleRad)
        {
            Quaternion delta = Quaternion.Inverse(nativeBone.openLocal) *
                               nativeBone.closedLocal;
            if (Quaternion.Dot(delta, Quaternion.identity) < 0f)
                delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
            delta = delta.normalized;
            delta.ToAngleAxis(out float angleDeg, out Vector3 localAxis);
            if (!IsFinite(angleDeg) || !IsFinite(localAxis) ||
                localAxis.sqrMagnitude < 1e-8f)
                throw new ArgumentException(
                    $"native profile has an invalid flex rotation for {nativeBone.name}");

            Transform joint = FindByLeaf(searchRoot, Leaf(nativeBone.path))
                ?? throw new ArgumentException(
                    $"prefab is missing native flex joint {nativeBone.path}");
            if (joint.parent == null)
                throw new ArgumentException(
                    $"native flex joint has no parent frame: {nativeBone.path}");
            Vector3 axisInParentOpen = nativeBone.openLocal * localAxis;
            Matrix4x4 parentToSolver = coordinateFrame.worldToLocalMatrix *
                                       joint.parent.localToWorldMatrix;
            float determinant = parentToSolver.determinant;
            if (!IsFinite(determinant) || Mathf.Abs(determinant) < 1e-10f)
                throw new ArgumentException(
                    $"native flex joint has a singular solver-frame transform: {nativeBone.name}");
            // A rotation axis is an axial vector. Under a scaled or reflected
            // hierarchy its solver-frame direction is det(A) * A^-T * axis,
            // not TransformDirection's scale-free polar-vector mapping.
            Vector3 axialTransform = parentToSolver.inverse.transpose
                .MultiplyVector(axisInParentOpen) * Mathf.Sign(determinant);
            axisRootOpen = axialTransform.normalized;
            if (!IsFinite(axisRootOpen) || axisRootOpen.sqrMagnitude < 1e-8f)
                throw new ArgumentException(
                    $"native profile has an invalid root-frame flex axis for {nativeBone.name}");
            angleRad = angleDeg * Mathf.Deg2Rad;
        }

        // ---- forward kinematics (bind-frame, fixed lengths) -------------

        /// <summary>
        /// Chain-frame positions of every chain bone under the DOF
        /// parameters. Bone lengths are FIXED: each child offset is the
        /// cached bind offset rotated by the accumulated chain rotation,
        /// never scaled. Native mode also applies the terminal _03 DOF to
        /// the end-marker offset after the last bone origin.
        /// </summary>
        float[] ControlsForParameters(
            float[] currentControls20, float[] prm, HashSet<int> solvedDofs)
        {
            if (!_nativeProfileControlSpace) return currentControls20;
            var controls = currentControls20 != null
                ? (float[])currentControls20.Clone()
                : (float[])_nativeCalibration.OpenControls.Clone();
            for (int dof = 0; dof < _dofCount; dof++)
            {
                if (solvedDofs != null && !solvedDofs.Contains(dof)) continue;
                float span = _maxRad[dof] - _minRad[dof];
                float normalized = span > 1e-9f
                    ? Mathf.Clamp01((prm[dof] - _minRad[dof]) / span)
                    : 0f;
                controls[ChannelOf(dof)] = Mathf.Lerp(
                    _controlOpen[dof], _controlClosed[dof], normalized);
            }
            return controls;
        }

        float NativePalmWeight(float[] controls)
        {
            if (!_nativeProfileControlSpace || controls == null) return 0f;
            return (Mathf.Clamp01(controls[4]) + Mathf.Clamp01(controls[8]) +
                    Mathf.Clamp01(controls[12]) + Mathf.Clamp01(controls[16])) * 0.25f;
        }

        float NativeBaseWeight(int digit, float[] controls)
        {
            if (!_nativeProfileControlSpace || controls == null) return 0f;
            int channel = _nativeCalibration.BaseControlChannel[digit];
            float span = _nativeCalibration.BaseControlClosed[digit] -
                         _nativeCalibration.BaseControlOpen[digit];
            return Mathf.Abs(span) < 1e-6f ? 0f : Mathf.Clamp01(
                (controls[channel] - _nativeCalibration.BaseControlOpen[digit]) / span);
        }

        void ForwardKinematics(
            float[] prm, Vector3[][] outPositions, Vector3[] outEndpoints,
            float[] controls)
        {
            Quaternion palm = Quaternion.identity;
            if (_nativeProfileControlSpace)
                palm = Quaternion.AngleAxis(
                    _nativeCalibration.PalmFlexAngleRad * NativePalmWeight(controls) *
                    Mathf.Rad2Deg,
                    _nativeCalibration.PalmAxisRootOpen);
            for (int digit = 0; digit < 5; digit++)
            {
                Vector3[] pos = outPositions[digit];
                Quaternion acc = Quaternion.identity;
                if (_nativeProfileControlSpace)
                {
                    Quaternion digitPalm = digit == 0
                        ? Quaternion.identity : palm;
                    Vector3 pivot = _nativeCalibration.BasePivotRootOpen[digit];
                    Quaternion baseRotation = Quaternion.AngleAxis(
                        _nativeCalibration.BaseMaxRad[digit] *
                        NativeBaseWeight(digit, controls) * Mathf.Rad2Deg,
                        _nativeCalibration.BaseAxisRootOpen[digit]);
                    Vector3 baseRoot = pivot +
                        baseRotation * (_chainLocalPos[digit][0] - pivot);
                    pos[0] = _nativeCalibration.PalmPivotRootOpen +
                        digitPalm * (baseRoot - _nativeCalibration.PalmPivotRootOpen);
                    acc = digitPalm * baseRotation;
                }
                else
                {
                    pos[0] = _chainLocalPos[digit][0];
                }
                // Each segment rotates around its own parent joint. Native
                // axes are stored in the open rig-root frame; postmultiplying
                // each delta carries descendant axes through their ancestors.
                for (int k = 1; k < pos.Length; k++)
                {
                    if (k == 1)
                        acc = Quaternion.AngleAxis(SpreadDeg(prm, digit), Vector3.up) * acc;
                    int flexDof = IndexOfDof(digit, k, 0);
                    if (flexDof >= 0)
                        acc = acc * Quaternion.AngleAxis(
                            prm[flexDof] * Mathf.Rad2Deg,
                            _dofFlexAxisRootOpen[flexDof]);
                    Vector3 offset = _chainLocalPos[digit][k] - _chainLocalPos[digit][k - 1];
                    pos[k] = pos[k - 1] + acc * offset;
                }
                if (outEndpoints != null)
                {
                    Quaternion endpointRotation = acc;
                    int terminalDof = IndexOfDof(digit, pos.Length, 0);
                    if (terminalDof >= 0)
                        endpointRotation = endpointRotation * Quaternion.AngleAxis(
                            prm[terminalDof] * Mathf.Rad2Deg,
                            _dofFlexAxisRootOpen[terminalDof]);
                    outEndpoints[digit] = pos[_tipIndex[digit]] +
                        endpointRotation * (_nativeCalibration != null
                            ? _nativeCalibration.EndOffsetRootOpen[digit]
                            : Vector3.zero);
                }
            }
        }

        int IndexOfDof(int digit, int chainIndex, int axis)
        {
            for (int i = 0; i < _dofCount; i++)
                if (_dofDigit[i] == digit && _dofChainIndex[i] == chainIndex &&
                    _dofAxis[i] == axis)
                    return i;
            return -1;
        }

        float SpreadDeg(float[] prm, int digit)
        {
            for (int i = 0; i < _dofCount; i++)
                if (_dofDigit[i] == digit && _dofAxis[i] == 2)
                    return prm[i] * Mathf.Rad2Deg;
            return 0f;
        }

        void Project(float[] prm)
        {
            for (int i = 0; i < _dofCount; i++)
            {
                if (prm[i] < _minRad[i]) prm[i] = _minRad[i];
                if (prm[i] > _maxRad[i]) prm[i] = _maxRad[i];
            }
            if (!_coupleSameControlDofs) return;
            for (int representative = 0; representative < _dofCount; representative++)
            {
                if (!IsRepresentativeDof(representative)) continue;
                float span = _maxRad[representative] - _minRad[representative];
                float normalized = span > 1e-9f
                    ? Mathf.Clamp01((prm[representative] - _minRad[representative]) / span)
                    : 0f;
                int channel = _dofControlChannel[representative];
                for (int member = representative + 1; member < _dofCount; member++)
                {
                    if (_dofControlChannel[member] != channel) continue;
                    float memberSpan = _maxRad[member] - _minRad[member];
                    prm[member] = _minRad[member] + normalized * memberSpan;
                }
            }
        }

        bool IsRepresentativeDof(int dof)
        {
            if (!_coupleSameControlDofs) return true;
            for (int prior = 0; prior < dof; prior++)
                if (_dofControlChannel[prior] == _dofControlChannel[dof])
                    return false;
            return true;
        }

        float ControlToNormalized(int dof, float control)
        {
            float span = _controlClosed[dof] - _controlOpen[dof];
            return Mathf.Abs(span) < 1e-6f
                ? 0f
                : Mathf.Clamp01((control - _controlOpen[dof]) / span);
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
            return SolveTargets(targets, currentControls20, null);
        }

        /// <summary>
        /// Solves targets using currentControls20 for pass-through output and,
        /// when supplied, a prior accepted proposal as a warm start.
        /// </summary>
        public FingertipIkResult SolveTargets(
            IList<FingertipIkTarget> targets, float[] currentControls20,
            float[] initialGuessControls20)
        {
            if (targets == null || targets.Count == 0)
                throw new ArgumentException("at least one target is required");
            if (targets.Count > MaxTargets)
                throw new ArgumentException($"at most {MaxTargets} targets", nameof(targets));
            var seen = new HashSet<int>();
            foreach (var t in targets)
            {
                if (t.Digit < 0 || t.Digit > 4)
                    throw new ArgumentException("digit must be 0..4", nameof(targets));
                if (!seen.Add(t.Digit))
                    throw new ArgumentException("duplicate digit target", nameof(targets));
                if (!IsFinite(t.Position))
                    throw new ArgumentException("target position must be finite", nameof(targets));
            }
            if (currentControls20 != null && currentControls20.Length != 20)
                throw new ArgumentException("currentControls20 must be 20 long", nameof(currentControls20));
            if (initialGuessControls20 != null && initialGuessControls20.Length != 20)
                throw new ArgumentException(
                    "initialGuessControls20 must be 20 long",
                    nameof(initialGuessControls20));
            // hour17 r2: the CURRENT pose is the solve baseline, not a formality.
            // (a) every value must be finite - a NaN/Inf input channel would
            // silently poison the proposal; (b) all 20 channels are PRESERVED:
            // the solver overwrites only the channels its target-owned DOFs map
            // to; fingers, DIP and spread channels outside the solved DOF set
            // pass through untouched (single-finger target must not erase the
            // rest of the hand pose).
            if (currentControls20 != null)
            {
                foreach (var c in currentControls20)
                    if (float.IsNaN(c) || float.IsInfinity(c))
                        throw new ArgumentException(
                            "currentControls20 values must all be finite", nameof(currentControls20));
            }
            if (initialGuessControls20 != null)
            {
                foreach (var c in initialGuessControls20)
                    if (float.IsNaN(c) || float.IsInfinity(c))
                        throw new ArgumentException(
                            "initialGuessControls20 values must all be finite",
                            nameof(initialGuessControls20));
            }

            var prm = new float[_dofCount]; // rest start, deterministic
            Project(prm);

            // hour17 r2: seed the solve from the CURRENT pose when given,
            // so the proposal is a minimal delta from where the hand is
            // (and untouched channels keep their current values).
            var solvedChannels = new HashSet<int>();
            foreach (var t in targets)
                for (int c = 0; c < _dofCount; c++)
                    if (_dofDigit[c] == t.Digit)
                        solvedChannels.Add(c);
            float[] seedControls = initialGuessControls20 ?? currentControls20;
            if (seedControls != null)
            {
                for (int dof = 0; dof < _dofCount; dof++)
                {
                    if (!solvedChannels.Contains(dof)) continue;
                    // current channels are 0..1 normalised; the DOF table
                    // is radians - de-normalise into the ROM window.
                    float span = _maxRad[dof] - _minRad[dof];
                    float normalized = _nativeProfileControlSpace
                        ? ControlToNormalized(dof, seedControls[ChannelOf(dof)])
                        : Mathf.Clamp01(seedControls[ChannelOf(dof)]);
                    prm[dof] = _minRad[dof] +
                        normalized * span;
                }
                Project(prm);
            }

            var positions = AllocPositions();
            var endpoints = new Vector3[5];
            var result = new FingertipIkResult();
            var tips = new FingertipIkTipResult[targets.Count];

            float[] poseControls = ControlsForParameters(
                currentControls20, prm, solvedChannels);
            ForwardKinematics(prm, positions, endpoints, poseControls);
            float bestResidual = MaxResidual(endpoints, targets);
            float[] best = (float[])prm.Clone();

            bool anyCertified = false;
            foreach (var t in targets)
            {
                float dist = Vector3.Distance(t.Position, _chainLocalPos[t.Digit][0]);
                if (dist > _chainReachM[t.Digit] + _reachMarginM)
                {
                    anyCertified = true;
                    break;
                }
            }

            if (!anyCertified)
            {
                // Deterministic restart set. Native mode seeds the current
                // pose plus coordinated flexions for every targeted digit;
                // a larger multi-target pull can need both joints bent
                // before local DLS has a useful gradient. Legacy mode keeps
                // the accepted H05-102 restart pattern unchanged.
                var starts = new List<float[]>();
                if (_nativeProfileControlSpace)
                {
                    starts.Add((float[])prm.Clone());
                    starts.Add(new float[_dofCount]);
                    foreach (float flexFraction in new[] { 0.25f, 0.5f, 0.75f })
                    {
                        var coordinated = new float[_dofCount];
                        for (int c = 0; c < _dofCount; c++)
                            if (solvedChannels.Contains(c))
                                coordinated[c] = Mathf.Lerp(
                                    _minRad[c], _maxRad[c], flexFraction);
                        starts.Add(coordinated);
                    }
                    var proximalBias = new float[_dofCount];
                    var distalBias = new float[_dofCount];
                    for (int c = 0; c < _dofCount; c++)
                    {
                        if (!solvedChannels.Contains(c)) continue;
                        float proximal = _dofChainIndex[c] == 1 ? 0.6f : 0.3f;
                        float distal = _dofChainIndex[c] == 1 ? 0.3f : 0.6f;
                        proximalBias[c] = Mathf.Lerp(
                            _minRad[c], _maxRad[c], proximal);
                        distalBias[c] = Mathf.Lerp(
                            _minRad[c], _maxRad[c], distal);
                    }
                    starts.Add(proximalBias);
                    starts.Add(distalBias);
                }
                else
                {
                    starts.Add(new float[_dofCount]); // zeros
                    starts.Add(new float[_dofCount]); // +flex middle
                    starts.Add(new float[_dofCount]); // -flex middle
                    starts.Add(new float[_dofCount]); // alternating
                    if (_dofCount > 2) starts[1][2] = 0.6f; // index b1 bent +
                    if (_dofCount > 3) starts[2][3] = 0.6f; // index b2 bent +
                    for (int c = 0; c < _dofCount; c++)
                        starts[3][c] = (c % 2 == 0) ? 0.4f : -0.4f;
                }
                foreach (var st in starts) Project(st);

                foreach (var start in starts)
                {
                    var outcome = RunDls(
                        start, targets, currentControls20, solvedChannels);
                    if (outcome.residual <= _toleranceM)
                    {
                        best = outcome.prm;
                        bestResidual = outcome.residual;
                        result.IterationsUsed = outcome.iterations;
                        break;
                    }
                    if (outcome.residual < bestResidual)
                    {
                        bestResidual = outcome.residual;
                        best = outcome.prm;
                        result.IterationsUsed = outcome.iterations;
                    }
                }
            }

            // ---- final measurement on the BEST pose ----------------------
            poseControls = ControlsForParameters(
                currentControls20, best, solvedChannels);
            ForwardKinematics(best, positions, endpoints, poseControls);

            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                float dist = Vector3.Distance(t.Position, _chainLocalPos[t.Digit][0]);
                bool certified = dist > _chainReachM[t.Digit] + _reachMarginM;
                var tipResult = new FingertipIkTipResult
                {
                    Digit = t.Digit,
                    AchievedPosition = endpoints[t.Digit],
                    ResidualM = Vector3.Distance(
                        endpoints[t.Digit], t.Position),
                };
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
            if (currentControls20 != null)
            {
                for (int i = 0; i < 20; i++)
                    result._controls[i] = Mathf.Clamp01(currentControls20[i]);
            }
            for (int c = 0; c < _dofCount; c++)
                if (solvedChannels.Contains(c))
                    MapDofToControls(result._controls, c, best[c]);
            return result;
        }

        /// <summary>hour17 r2: the 20-channel slot a DOF maps to (the
        /// exact inverse of MapDofToControls). thumb block = CMC flexion,
        /// MCP flexion, IP flexion, opposition; other blocks = MCP, PIP,
        /// DIP, spread.</summary>
        internal int ChannelOf(int dof)
        {
            return _dofControlChannel[dof];
        }

        /// <summary>One full DLS run from a given start. Monotone: only
        /// improving steps advance the iterate; a spent model bumps the
        /// Levenberg-Marquardt damping and retries the same pose.</summary>
        (float[] prm, float residual, int iterations) RunDls(
            float[] start, IList<FingertipIkTarget> targets,
            float[] currentControls20, HashSet<int> solvedChannels)
        {
            var prm = (float[])start.Clone();
            Project(prm);
            var positions = AllocPositions();
            var endpoints = new Vector3[5];
            float[] poseControls = ControlsForParameters(
                currentControls20, prm, solvedChannels);
            ForwardKinematics(prm, positions, endpoints, poseControls);
            float bestResidual = MaxResidual(endpoints, targets);
            float[] best = (float[])prm.Clone();
            float damping = _damping;
            int iterations = 0;

            for (int iter = 0; iter < _maxIterations; iter++)
            {
                iterations = iter + 1;
                poseControls = ControlsForParameters(
                    currentControls20, prm, solvedChannels);
                ForwardKinematics(prm, positions, endpoints, poseControls);
                float[][] columns = BuildJacobian(
                    positions, endpoints, targets, prm,
                    poseControls, solvedChannels);

                int m = targets.Count * 3;
                var residual = new float[m];
                int w = 0;
                foreach (var t in targets)
                {
                    Vector3 err = endpoints[t.Digit] - t.Position;
                    residual[w++] = err.x; residual[w++] = err.y; residual[w++] = err.z;
                }

                // damped normal equations: (J J^T + lam^2 I) y = e, dq = J^T y
                float lambda2 = damping * damping;
                var gram = new float[m * m];
                for (int c = 0; c < _dofCount; c++)
                    for (int a = 0; a < m; a++)
                    {
                        float jA = columns[c][a];
                        if (jA == 0f) continue;
                        for (int b = 0; b < m; b++)
                            gram[a * m + b] += jA * columns[c][b];
                    }
                for (int d = 0; d < m; d++) gram[d * m + d] += lambda2;

                float[] y = SolveSymmetric(gram, residual, m);
                if (y == null) break;

                var candidate = (float[])prm.Clone();
                for (int c = 0; c < _dofCount; c++)
                {
                    if (!solvedChannels.Contains(c)) continue;
                    if (_coupleSameControlDofs && !IsRepresentativeDof(c))
                        continue;
                    float dq = 0f;
                    for (int a = 0; a < m; a++) dq += columns[c][a] * y[a];
                    candidate[c] = prm[c] - dq;
                }
                Project(candidate);

                poseControls = ControlsForParameters(
                    currentControls20, candidate, solvedChannels);
                ForwardKinematics(candidate, positions, endpoints, poseControls);
                float trial = MaxResidual(endpoints, targets);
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
                best = (float[])candidate.Clone();
                prm = candidate;

                if (bestResidual <= _toleranceM) break;
            }
            return (best, bestResidual, iterations);
        }

        float MaxResidual(Vector3[] endpoints, IList<FingertipIkTarget> targets)
        {
            float max = 0f;
            foreach (var t in targets)
            {
                float d = Vector3.Distance(endpoints[t.Digit], t.Position);
                if (d > max) max = d;
            }
            return max;
        }

        float[][] BuildJacobian(
            Vector3[][] positions, Vector3[] endpoints,
            IList<FingertipIkTarget> targets, float[] prm,
            float[] controls, HashSet<int> solvedChannels)
        {
            int m = targets.Count * 3;
            var columns = new float[_dofCount][];
            var currentAxes = new Vector3[_dofCount];
            Quaternion palm = Quaternion.identity;
            if (_nativeProfileControlSpace)
                palm = Quaternion.AngleAxis(
                    _nativeCalibration.PalmFlexAngleRad * NativePalmWeight(controls) *
                    Mathf.Rad2Deg,
                    _nativeCalibration.PalmAxisRootOpen);
            for (int digit = 0; digit < 5; digit++)
            {
                Quaternion digitPalm = digit == 0
                    ? Quaternion.identity : palm;
                Quaternion acc = digitPalm;
                if (_nativeProfileControlSpace)
                {
                    Quaternion baseRotation = Quaternion.AngleAxis(
                        _nativeCalibration.BaseMaxRad[digit] *
                        NativeBaseWeight(digit, controls) * Mathf.Rad2Deg,
                        _nativeCalibration.BaseAxisRootOpen[digit]);
                    acc = digitPalm * baseRotation;
                }
                for (int k = 1; k < _chainLocalPos[digit].Length; k++)
                {
                    int dof = IndexOfDof(digit, k, 0);
                    if (dof < 0) continue;
                    currentAxes[dof] = acc * _dofFlexAxisRootOpen[dof];
                    acc = acc * Quaternion.AngleAxis(
                        prm[dof] * Mathf.Rad2Deg,
                        _dofFlexAxisRootOpen[dof]);
                }
                int terminalDof = IndexOfDof(
                    digit, _chainLocalPos[digit].Length, 0);
                if (terminalDof >= 0)
                    currentAxes[terminalDof] =
                        acc * _dofFlexAxisRootOpen[terminalDof];
            }
            for (int c = 0; c < _dofCount; c++)
            {
                columns[c] = new float[m];
                if (!solvedChannels.Contains(c)) continue;
                if (_coupleSameControlDofs && !IsRepresentativeDof(c))
                    continue;
                int digit = _dofDigit[c];
                int channel = _dofControlChannel[c];
                var derivatives = new Vector3[targets.Count];
                float representativeSpan = _maxRad[c] - _minRad[c];
                for (int member = 0; member < _dofCount; member++)
                {
                    if (member != c &&
                        (!_coupleSameControlDofs ||
                         _dofControlChannel[member] != _dofControlChannel[c]))
                        continue;
                    if (_dofDigit[member] != digit) continue;

                    int chainIndex = _dofChainIndex[member];
                    Vector3 pivot = positions[digit][chainIndex - 1];
                    Vector3 r = endpoints[digit] - pivot;
                    Vector3 axis = _dofAxis[member] == 2
                        ? Vector3.up : currentAxes[member];
                    Vector3 memberDerivative = Vector3.Cross(axis, r);
                    if (_coupleSameControlDofs && member != c &&
                        representativeSpan > 1e-9f)
                        memberDerivative *=
                            (_maxRad[member] - _minRad[member]) / representativeSpan;
                    for (int t = 0; t < targets.Count; t++)
                        if (targets[t].Digit == digit)
                            derivatives[t] += memberDerivative;
                }

                if (_nativeProfileControlSpace)
                {
                    // The native base bone shares the MCP flex channel with
                    // the first chain joint, so that channel moves the chain
                    // root and also rotates the first segment.
                    if (_nativeCalibration.BaseControlChannel[digit] == channel &&
                        representativeSpan > 1e-9f)
                    {
                        Quaternion digitPalm = digit == 0
                            ? Quaternion.identity : palm;
                        Vector3 basePivot = _nativeCalibration.PalmPivotRootOpen +
                            digitPalm * (_nativeCalibration.BasePivotRootOpen[digit] -
                                         _nativeCalibration.PalmPivotRootOpen);
                        Vector3 baseAxis = digitPalm *
                            _nativeCalibration.BaseAxisRootOpen[digit];
                        Vector3 baseDerivative = Vector3.Cross(
                            baseAxis, endpoints[digit] - basePivot) *
                            (_nativeCalibration.BaseMaxRad[digit] /
                             representativeSpan);
                        for (int t = 0; t < targets.Count; t++)
                            if (targets[t].Digit == digit)
                                derivatives[t] += baseDerivative;
                    }

                    // hand.R.001 follows the mean of the four MCP controls.
                    // Each targeted MCP therefore moves every target chain
                    // through the shared palm transform.
                    if (channel == 4 || channel == 8 ||
                        channel == 12 || channel == 16)
                    {
                        float controlDelta = _controlClosed[c] - _controlOpen[c];
                        float palmWeightDerivative = representativeSpan > 1e-9f
                            ? controlDelta / (4f * representativeSpan)
                            : 0f;
                        Vector3 palmDerivativeAxis =
                            _nativeCalibration.PalmAxisRootOpen;
                        for (int t = 0; t < targets.Count; t++)
                        {
                            if (targets[t].Digit == 0) continue;
                            Vector3 palmDerivative = Vector3.Cross(
                                palmDerivativeAxis,
                                endpoints[targets[t].Digit] -
                                _nativeCalibration.PalmPivotRootOpen) *
                                (_nativeCalibration.PalmFlexAngleRad *
                                 palmWeightDerivative);
                            derivatives[t] += palmDerivative;
                        }
                    }
                }

                for (int t = 0; t < targets.Count; t++)
                {
                    Vector3 derivative = derivatives[t];
                    columns[c][t * 3 + 0] = derivative.x;
                    columns[c][t * 3 + 1] = derivative.y;
                    columns[c][t * 3 + 2] = derivative.z;
                }
            }
            return columns;
        }

        static float[] SolveSymmetric(float[] a, float[] b, int n)
        {
            // Gaussian elimination with partial pivoting; null on singular.
            var m = new float[n, n + 1];
            for (int r = 0; r < n; r++)
            {
                for (int c = 0; c < n; c++) m[r, c] = a[r * n + c];
                m[r, n] = b[r];
            }
            float scale = 0f;
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                    scale = Math.Max(scale, Math.Abs(m[r, c]));
            for (int col = 0; col < n; col++)
            {
                int piv = col;
                for (int r = col + 1; r < n; r++)
                    if (Math.Abs(m[r, col]) > Math.Abs(m[piv, col])) piv = r;
                // relative singularity threshold: an absolute floor survives
                // one iteration and explodes the next on an ill-conditioned
                // Gram matrix (observed: y ~ 5e2 then rank loss)
                if (Math.Abs(m[piv, col]) < scale * 1e-9f) return null;
                if (piv != col)
                    for (int c = 0; c <= n; c++)
                        (m[col, c], m[piv, c]) = (m[piv, c], m[col, c]);
                for (int r = 0; r < n; r++)
                {
                    if (r == col) continue;
                    float f = m[r, col] / m[col, col];
                    for (int c = col; c <= n; c++) m[r, c] -= f * m[piv, c];
                }
            }
            var x = new float[n];
            for (int r = 0; r < n; r++) x[r] = m[r, n] / m[r, r];
            return x;
        }

        /// <summary>
        /// Maps one DOF onto the 20-channel finger-major control vector:
        /// thumb block = CMC flexion, MCP flexion, IP flexion, opposition;
        /// other blocks = MCP, PIP, DIP, spread. The flexion DOF of chain
        /// bone k maps to the (k-1)-th flexion channel of the digit block;
        /// the spread DOF maps to the block's spread channel.
        /// </summary>
        void MapDofToControls(float[] controls, int dof, float valueRad)
        {
            int digit = _dofDigit[dof];
            int chainIndex = _dofChainIndex[dof];
            int axis = _dofAxis[dof];
            float span = _maxRad[dof] - _minRad[dof];
            float norm = span > 1e-9f ? (valueRad - _minRad[dof]) / span : 0f;
            if (norm < 0f) norm = 0f;
            if (norm > 1f) norm = 1f;

            if (_nativeProfileControlSpace)
            {
                controls[ChannelOf(dof)] =
                    Mathf.Lerp(_controlOpen[dof], _controlClosed[dof], norm);
                return;
            }

            int blockBase = digit * 4;
            if (axis == 2)
            {
                controls[blockBase + 3] = norm; // spread channel
                return;
            }
            int slot = chainIndex - 1; // _02 -> slot 0 (MCP), _03 -> slot 1 (PIP)
            if (slot < 0) slot = 0;
            if (slot > 2) slot = 2;
            controls[blockBase + slot] = norm;
        }

        static int DefaultChannelOf(int digit, int chainIndex, int axis)
        {
            int blockBase = digit * 4;
            if (axis == 2) return blockBase + 3;
            int slot = chainIndex - 1;
            if (slot < 0) slot = 0;
            if (slot > 2) slot = 2;
            return blockBase + slot;
        }

        static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y)
            && !float.IsInfinity(v.z);

        Vector3[][] AllocPositions()
        {
            var p = new Vector3[5][];
            for (int d = 0; d < 5; d++)
                p[d] = new Vector3[_chainLocalPos[d].Length];
            return p;
        }
    }
}
