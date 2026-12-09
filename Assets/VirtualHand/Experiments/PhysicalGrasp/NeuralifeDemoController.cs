using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand.Control.Synergy;
using Neuralife.VirtualHand.H05;
using Neuralife.VirtualHand.Experiments.ContactGrasp;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    /// <summary>
    /// R20 unified demonstration entry point. The scene hosts ONLY this
    /// controller; the production chain is loaded additively from the already
    /// authored PhysicalGraspLab scene, so no second Host / Router / Executor
    /// is ever created. Modes switch the way the SAME chain is driven; they
    /// never swap in a new implementation.
    ///
    /// Joint Control uses the authorized MANUAL ingress (grant -> framed
    /// submission -> production Router -> Composer -> single HandRigDriver
    /// write). It does NOT call HandRigDriver.SetControls or touch bones.
    /// Physical / In-Hand replay use the existing lab drivers. Keyboard
    /// Prototype uses the H12 positioned-contact ingress (software/manual
    /// only) and is explicitly not ten-finger typing.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NeuralifeDemoController : MonoBehaviour
    {
        public enum DemoMode
        {
            JointControl = 0,
            PhysicalGraspReplay = 1,
            InHandManipulationReplay = 2,
            KeyboardPrototype = 3,
            SynergyControl = 4,
            IkControl = 5,
            None = 6,
        }

        public enum DemoHand { Left = 0, Right = 1 }
        public enum SynergySourceMode { ManualCoefficients = 0, ModelPrediction = 1 }

        const string LabScenePath = "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";
        const string ManualSourceId = "r20.demo.manual";
        const string DefaultModelSourceId = "r20.demo.external-model";
        const string IkSourceId = "fingertip-ik";
        const string IkSolverVersion = "H05-102-38bc5f3+h02-endmarker-adapter-r1";
        const string SynergyBasisResourcePath = "Control/H15SyntheticBasis";
        const string IkRigProfileResourcePath = "Rig/ElenaFF/ElenaNativeRig_R";
        const float IkToleranceMeters = 1e-4f;
        const float IkReachMarginMeters = 1e-6f;
        const float IkUniformScaleRelativeTolerance = 1e-4f;
        const int IkRouteReadbackWaitFrames = 5;
        const int IkDigitCount = 5;
        const int IkEndpointCorrectionIterations = 5;

        [SerializeField] DemoMode _startMode = DemoMode.JointControl;

        public DemoMode CurrentMode { get; private set; } = DemoMode.None;
        public bool LabReady { get; private set; }
        /// <summary>Current human-readable state, also painted on the on-screen panel.</summary>
        public string Status => _status;
        public string KeyboardText => _ingress != null ? _ingress.Text : string.Empty;
        public AuthorizedHandInputGrant ManualGrant => _grant;
        public SynergySourceMode CurrentSynergySourceMode => _synergySourceMode;
        public string SynergyModelSourceId => _synergyModelSourceId;
        public int SynergyRank => _synergyBasis != null ? _synergyBasis.Rank : 0;
        public string SynergyBasisId => _synergyBasis != null ? _synergyBasisId : string.Empty;
        public bool SynergyBasisIsSynthetic => _synergyBasis != null && _synergyBasis.IsSynthetic;
        public HandSynergyDecodeResult LastSynergyResult(DemoHand hand) =>
            _lastSynergyResults[Slot(hand)];
        public FingertipIkResult LastIkResult(DemoHand hand) => _lastIkResults[Slot(hand)];
        public FingertipIkActualReadback LastIkActualReadback(DemoHand hand) =>
            _lastIkActualReadbacks[Slot(hand)];
        public string LastIkStatus(DemoHand hand) => _lastIkStatus[Slot(hand)];

        public sealed class FingertipIkActualTipReadback
        {
            public int Digit { get; internal set; }
            public Vector3 TargetM { get; internal set; }
            public Vector3 PredictedM { get; internal set; }
            public float PredictedResidualM { get; internal set; }
            public Vector3 ActualM { get; internal set; }
            public float ActualResidualM { get; internal set; }
            public bool HasActual { get; internal set; }
        }

        public sealed class FingertipIkActualReadback
        {
            public SeatedHandSide Side { get; internal set; }
            public string SourceId { get; internal set; }
            public long Epoch { get; internal set; }
            public long Sequence { get; internal set; }
            public int SubmittedFrame { get; internal set; }
            public long RoutedEpoch { get; internal set; }
            public long RoutedRevision { get; internal set; }
            public double CapturedAtS { get; internal set; }
            public bool ActualCaptured { get; internal set; }
            public string Refusal { get; internal set; }
            public FingertipIkActualTipReadback[] Tips { get; internal set; }
        }

        VirtualHandHost _host;
        PhysicalGraspLabDriver _physicalLab;
        InHandManipulationLabDriver _stage2;
        PhysicalGraspExecutor _executor;
        AuthorizedHandInputGrant _grant;
        long _epoch;
        long _ikEpoch;
        long _revision;
        int _keyboardStep;
        KeyboardContactIngress _ingress;
        KeyboardLabSceneDriver _keyboardDriver;
        GameObject _keyboardRoot;
        TextAsset _synergyBasisAsset;
        HandSynergyBasis _synergyBasis;
        string _synergyBasisId;
        HandSynergyDecoder _synergyDecoder;
        readonly float[][] _synergyCoefficients = { null, null };
        readonly float[][] _draftSynergyCoefficients = { null, null };
        readonly HandSynergyDecodeResult[] _lastSynergyResults = new HandSynergyDecodeResult[2];
        readonly long[] _lastModelSequences = new long[2];
        readonly FingertipIkPoseProvider[] _ikProviders = new FingertipIkPoseProvider[2];
        readonly HandRigDriver[] _ikDrivers = new HandRigDriver[2];
        readonly Transform[][] _ikActualTips = { new Transform[5], new Transform[5] };
        readonly float[] _ikMetersPerLocalUnit = new float[2];
        readonly List<FingertipIkTarget>[] _ikSolverTargetBuffers =
            { new List<FingertipIkTarget>(5), new List<FingertipIkTarget>(5) };
        readonly Vector3[][] _ikEndpointTargetsProviderLocal =
            { new Vector3[5], new Vector3[5] };
        readonly Vector3[][] _ikEndMarkerOffsetsProviderLocal =
            { new Vector3[5], new Vector3[5] };
        readonly Vector3[][] _ikEndpointBindPositionsMeters =
            { new Vector3[5], new Vector3[5] };
        readonly Transform[] _ikSolverRoots = new Transform[2];
        readonly float[] _ikSolverMetersPerLocalUnit = new float[2];
        readonly float[][] _ikBindControls = { new float[20], new float[20] };
        readonly bool[] _ikEndpointBindingsValid = new bool[2];
        readonly FingertipIkResult[] _lastIkResults = new FingertipIkResult[2];
        readonly FingertipIkActualReadback[] _lastIkActualReadbacks =
            new FingertipIkActualReadback[2];
        readonly long[] _lastIkSequences = new long[2];
        readonly string[] _lastIkStatus = { "no IK proposal", "no IK proposal" };
        readonly Vector3[][] _draftIkOffsets = { new Vector3[5], new Vector3[5] };
        readonly bool[][] _ikTargetEnabled = { new bool[5], new bool[5] };
        SynergySourceMode _synergySourceMode = SynergySourceMode.ManualCoefficients;
        string _synergyModelSourceId = DefaultModelSourceId;
        bool _ownsIntentSource;

        sealed class HandPoseState
        {
            public float[] Controls;
            public bool HasWrist;
            public Vector3 WristPosition;
            public Quaternion WristRotation;
        }

        readonly float[] _leftControls = OpenControls();
        readonly float[] _rightControls = OpenControls();
        // GLM-H06-110: wrist state is SIDE-SPECIFIC — R20's Host/Router
        // support independent wrist frames per hand, so sharing one target
        // between both hands silently mirrored a left-only wrist onto the
        // right (and vice versa).
        readonly Vector3[] _wristPositions = new Vector3[2];
        readonly Quaternion[] _wristRotations =
            { Quaternion.identity, Quaternion.identity };
        readonly bool[] _wristSetPerSide = new bool[2];
        // r5 (hour15-recheck): the sliders edit a DRAFT, never the accepted
        // cache — StreamHeldPose re-submits the cache every frame, so a
        // slider drag without Apply must not surface in the authorized path.
        // Only SubmitWrist's accept branch writes the cache.
        readonly Vector3[] _draftWristPositions = new Vector3[2];
        readonly Quaternion[] _draftWristRotations =
            { Quaternion.identity, Quaternion.identity };
        int _lastSubmitFrame = -1;
        int _heldFrames;
        bool _manualAuthorizedThisMode;
        string _status = "loading lab scene";

        static float[] OpenControls()
        {
            var values = new float[20];
            for (int i = 3; i < 20; i += 4)
                values[i] = 0.5f; // spread channels rest at 0.5 in the frozen rig contract
            return values;
        }

        static bool IsValidHand(DemoHand hand) =>
            hand == DemoHand.Left || hand == DemoHand.Right;

        static int Slot(DemoHand hand)
        {
            if (hand == DemoHand.Left) return 0;
            if (hand == DemoHand.Right) return 1;
            throw new ArgumentOutOfRangeException(nameof(hand));
        }

        static SeatedHandSide RouterSide(DemoHand hand)
        {
            if (hand == DemoHand.Left) return SeatedHandSide.Left;
            if (hand == DemoHand.Right) return SeatedHandSide.Right;
            throw new ArgumentOutOfRangeException(nameof(hand));
        }

        static bool IsHandControlMode(DemoMode mode) =>
            mode == DemoMode.JointControl || mode == DemoMode.SynergyControl ||
            mode == DemoMode.IkControl;

        bool IsInferenceControlMode => CurrentMode == DemoMode.IkControl ||
            (CurrentMode == DemoMode.SynergyControl &&
             _synergySourceMode == SynergySourceMode.ModelPrediction);

        bool IsManualControlMode => CurrentMode == DemoMode.JointControl ||
            (CurrentMode == DemoMode.SynergyControl &&
             _synergySourceMode == SynergySourceMode.ManualCoefficients);

        bool EnsureSynergyDecoder()
        {
            if (_synergyDecoder != null)
                return true;
            _synergyBasisAsset = Resources.Load<TextAsset>(SynergyBasisResourcePath);
            if (_synergyBasisAsset == null)
            {
                _status = "Synergy refused: frozen basis resource is missing";
                return false;
            }
            try
            {
                _synergyBasis = HandSynergyBasis.Load(_synergyBasisAsset);
                _synergyBasisId = LowDimensionalIntentFrame.ComputeBasisId(
                    _synergyBasis);
                _synergyDecoder = new HandSynergyDecoder(_synergyBasis);
                for (int slot = 0; slot < 2; slot++)
                {
                    var hand = slot == 0 ? DemoHand.Left : DemoHand.Right;
                    _synergyCoefficients[slot] = _synergyBasis.Encode(Controls(hand));
                    _draftSynergyCoefficients[slot] =
                        (float[])_synergyCoefficients[slot].Clone();
                }
                return true;
            }
            catch (Exception e)
            {
                _synergyBasis = null;
                _synergyBasisId = null;
                _synergyDecoder = null;
                _status = "Synergy refused: frozen basis invalid (" + e.Message + ")";
                return false;
            }
        }

        static FingertipIkRom CreateOpenFlexIkRom()
        {
            // H05's accepted default is symmetric [-90°, +90°], but Elena's
            // flex controls are normalized [0=open, 1=closed]. Reuse the
            // accepted 90° engineering envelope as [0°, +90°] so an open
            // control seeds zero flex instead of -90°. This is not a measured
            // anatomical ROM; actual routed readback remains authoritative.
            const int FlexDofsPerDigit = 2;
            var rom = new FingertipIkRom
            {
                MinRad = new float[IkDigitCount * FlexDofsPerDigit],
                MaxRad = new float[IkDigitCount * FlexDofsPerDigit],
            };
            float maxFlexRad = 90f * Mathf.Deg2Rad;
            for (int dof = 0; dof < rom.MaxRad.Length; dof++)
                rom.MaxRad[dof] = maxFlexRad;
            return rom;
        }

        bool EnsureIkProviders()
        {
            if (_ikProviders[0] != null && _ikProviders[1] != null &&
                _ikDrivers[0] && _ikDrivers[1])
            {
                if (TryGetUniformMetricScale(_ikDrivers[0].transform, out float leftScale) &&
                    TryGetUniformMetricScale(_ikDrivers[1].transform, out float rightScale) &&
                    TryGetUniformMetricScale(_ikSolverRoots[0], out float leftSolverScale) &&
                    TryGetUniformMetricScale(_ikSolverRoots[1], out float rightSolverScale) &&
                    Mathf.Abs(leftScale - _ikMetersPerLocalUnit[0]) <=
                        _ikMetersPerLocalUnit[0] * IkUniformScaleRelativeTolerance &&
                    Mathf.Abs(rightScale - _ikMetersPerLocalUnit[1]) <=
                        _ikMetersPerLocalUnit[1] * IkUniformScaleRelativeTolerance &&
                    Mathf.Abs(leftSolverScale - _ikSolverMetersPerLocalUnit[0]) <=
                        _ikSolverMetersPerLocalUnit[0] * IkUniformScaleRelativeTolerance &&
                    Mathf.Abs(rightSolverScale - _ikSolverMetersPerLocalUnit[1]) <=
                        _ikSolverMetersPerLocalUnit[1] * IkUniformScaleRelativeTolerance &&
                    _ikEndpointBindingsValid[0] && _ikEndpointBindingsValid[1])
                    return true;

                _status = "IK refused: Elena bind frame, metric scale, or endpoint mapping changed";
                return false;
            }
            var profile = Resources.Load<ElenaNativeRigProfile>(IkRigProfileResourcePath);
            if (profile == null)
            {
                _status = "IK refused: Elena native rig profile missing from Resources";
                return false;
            }
            HandRigDriver left = null, right = null;
            foreach (var driver in FindObjectsByType<HandRigDriver>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (driver.IsMirrored) left = driver;
                else right = driver;
            }
            if (left == null || right == null)
            {
                _status = "IK refused: production left/right Elena drivers are unavailable";
                return false;
            }
            if (!TryGetUniformMetricScale(left.transform, out float leftMetersPerLocalUnit) ||
                !TryGetUniformMetricScale(right.transform, out float rightMetersPerLocalUnit))
            {
                _status = "IK refused: Elena rig roots need finite, orthogonal, uniform scale";
                return false;
            }
            Transform leftSolverRoot = ResolveIkSolverRoot(profile, left.transform);
            Transform rightSolverRoot = ResolveIkSolverRoot(profile, right.transform);
            if (!TryGetUniformMetricScale(leftSolverRoot, out float leftSolverMetersPerLocalUnit) ||
                !TryGetUniformMetricScale(rightSolverRoot, out float rightSolverMetersPerLocalUnit))
            {
                _status = "IK refused: H05 solver roots need finite, orthogonal, uniform scale";
                return false;
            }
            if (!TryCacheActualIkTips(left, _ikActualTips[0]) ||
                !TryCacheActualIkTips(right, _ikActualTips[1]))
            {
                _status = "IK refused: Elena fingertip marker readback mapping is incomplete";
                return false;
            }
            try
            {
                // Both production hands use the same native Elena hierarchy;
                // the mirrored driver owns handedness at application time.
                // H05 freezes geometry in rig-root local units; convert its
                // metric tolerance and margin to those units here.
                _ikProviders[0] = FingertipIkPoseProvider.BuildFromProfile(
                    profile, left.transform, "L", CreateOpenFlexIkRom(),
                    toleranceM: IkToleranceMeters / leftSolverMetersPerLocalUnit,
                    reachMarginM: IkReachMarginMeters / leftSolverMetersPerLocalUnit);
                _ikProviders[1] = FingertipIkPoseProvider.BuildFromProfile(
                    profile, right.transform, "R", CreateOpenFlexIkRom(),
                    toleranceM: IkToleranceMeters / rightSolverMetersPerLocalUnit,
                    reachMarginM: IkReachMarginMeters / rightSolverMetersPerLocalUnit);
                _ikDrivers[0] = left;
                _ikDrivers[1] = right;
                _ikMetersPerLocalUnit[0] = leftMetersPerLocalUnit;
                _ikMetersPerLocalUnit[1] = rightMetersPerLocalUnit;
                _ikSolverRoots[0] = leftSolverRoot;
                _ikSolverRoots[1] = rightSolverRoot;
                _ikSolverMetersPerLocalUnit[0] = leftSolverMetersPerLocalUnit;
                _ikSolverMetersPerLocalUnit[1] = rightSolverMetersPerLocalUnit;
                bool leftBound = TryBindIkEndpointFrame(0, DemoHand.Left, left,
                    leftMetersPerLocalUnit, leftSolverMetersPerLocalUnit,
                    out string leftBindRefusal);
                bool rightBound = TryBindIkEndpointFrame(1, DemoHand.Right, right,
                    rightMetersPerLocalUnit, rightSolverMetersPerLocalUnit,
                    out string rightBindRefusal);
                if (!leftBound || !rightBound)
                {
                    _ikProviders[0] = _ikProviders[1] = null;
                    _ikDrivers[0] = _ikDrivers[1] = null;
                    _ikSolverRoots[0] = _ikSolverRoots[1] = null;
                    _ikEndpointBindingsValid[0] = _ikEndpointBindingsValid[1] = false;
                    _ikMetersPerLocalUnit[0] = _ikMetersPerLocalUnit[1] = 0f;
                    _ikSolverMetersPerLocalUnit[0] = _ikSolverMetersPerLocalUnit[1] = 0f;
                    _status = "IK refused: " +
                        (!string.IsNullOrEmpty(leftBindRefusal) ? leftBindRefusal : rightBindRefusal);
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                _ikProviders[0] = _ikProviders[1] = null;
                _ikDrivers[0] = _ikDrivers[1] = null;
                _ikSolverRoots[0] = _ikSolverRoots[1] = null;
                _ikEndpointBindingsValid[0] = _ikEndpointBindingsValid[1] = false;
                _ikMetersPerLocalUnit[0] = _ikMetersPerLocalUnit[1] = 0f;
                _ikSolverMetersPerLocalUnit[0] = _ikSolverMetersPerLocalUnit[1] = 0f;
                _status = "IK refused: Elena chain/profile mismatch (" + e.Message + ")";
                return false;
            }
        }

        static Transform ResolveIkSolverRoot(ElenaNativeRigProfile profile,
            Transform driverRoot)
        {
            Transform resolved = driverRoot;
            if (profile == null || profile.bones == null || profile.bones.Length == 0)
                return null;
            string firstPath = profile.bones[0].path ?? string.Empty;
            int slash = firstPath.LastIndexOf('/');
            string firstLeaf = slash < 0 ? firstPath : firstPath.Substring(slash + 1);
            if (string.Equals(firstLeaf, driverRoot.name, StringComparison.Ordinal))
                resolved = driverRoot.parent != null ? driverRoot.parent : driverRoot;
            return resolved;
        }

        static bool TryGetUniformMetricScale(Transform rigRoot,
            out float metersPerLocalUnit)
        {
            metersPerLocalUnit = 0f;
            if (!rigRoot)
                return false;

            Vector3 x = rigRoot.TransformVector(Vector3.right);
            Vector3 y = rigRoot.TransformVector(Vector3.up);
            Vector3 z = rigRoot.TransformVector(Vector3.forward);
            float sx = x.magnitude, sy = y.magnitude, sz = z.magnitude;
            if (!float.IsFinite(sx) || !float.IsFinite(sy) || !float.IsFinite(sz) ||
                sx <= 1e-8f || sy <= 1e-8f || sz <= 1e-8f)
                return false;

            float maximum = Mathf.Max(sx, Mathf.Max(sy, sz));
            if (Mathf.Max(Mathf.Abs(sx - sy),
                    Mathf.Max(Mathf.Abs(sx - sz), Mathf.Abs(sy - sz))) >
                maximum * IkUniformScaleRelativeTolerance)
                return false;

            Vector3 nx = x / sx, ny = y / sy, nz = z / sz;
            if (Mathf.Abs(Vector3.Dot(nx, ny)) > IkUniformScaleRelativeTolerance ||
                Mathf.Abs(Vector3.Dot(nx, nz)) > IkUniformScaleRelativeTolerance ||
                Mathf.Abs(Vector3.Dot(ny, nz)) > IkUniformScaleRelativeTolerance)
                return false;

            metersPerLocalUnit = (sx + sy + sz) / 3f;
            return float.IsFinite(metersPerLocalUnit) && metersPerLocalUnit > 0f;
        }

        static bool TryCacheActualIkTips(HandRigDriver driver,
            Transform[] destination)
        {
            if (!driver || destination == null ||
                destination.Length != IkDigitCount)
                return false;

            ElenaSkinContactSampler sampler =
                driver.GetComponent<ElenaSkinContactSampler>();
            if (!sampler)
                return false;

            FingerContactHand expectedHand = driver.IsMirrored
                ? FingerContactHand.Left : FingerContactHand.Right;
            if (sampler.handDriver != driver || sampler.hand != expectedHand ||
                !sampler.IsResolved)
            {
                sampler.hand = expectedHand;
                sampler.handDriver = driver;
                if (!sampler.TryResolve(out _))
                    return false;
            }

            for (int digit = 0; digit < IkDigitCount; digit++)
            {
                destination[digit] = null;
                if (!sampler.TryGetTipTransform((FingerContactFinger)digit,
                        out Transform endpoint, out _) ||
                    !endpoint || !endpoint.IsChildOf(driver.transform))
                    return false;
                destination[digit] = endpoint;
            }
            return true;
        }

        bool TryBindIkEndpointFrame(int slot, DemoHand hand,
            HandRigDriver driver, float metersPerLocalUnit,
            float solverMetersPerLocalUnit, out string refusal)
        {
            refusal = string.Empty;
            FingertipIkPoseProvider provider = _ikProviders[slot];
            Transform solverRoot = _ikSolverRoots[slot];
            if (!driver || !solverRoot || provider == null ||
                !TryGetUniformMetricScale(solverRoot, out float measuredSolverScale) ||
                Mathf.Abs(measuredSolverScale - solverMetersPerLocalUnit) >
                    solverMetersPerLocalUnit * IkUniformScaleRelativeTolerance)
            {
                refusal = "H05 and Elena endpoint frames do not share a stable uniform metric scale";
                return false;
            }

            float[] controls = Controls(hand);
            if (controls == null || controls.Length != 20)
            {
                refusal = "the 20-channel bind controls are unavailable";
                return false;
            }
            Array.Copy(controls, _ikBindControls[slot], 20);

            for (int digit = 0; digit < IkDigitCount; digit++)
            {
                Transform endpoint = _ikActualTips[slot][digit];
                Transform terminalBone = endpoint ? endpoint.parent : null;
                if (!endpoint || !terminalBone || !terminalBone.IsChildOf(driver.transform))
                {
                    refusal = "an Elena fingertip marker is missing its terminal bone";
                    return false;
                }

                Vector3 jointInSolverFrame = solverRoot.InverseTransformPoint(
                    terminalBone.position);
                Vector3 expectedJointInSolverFrame = provider.TipBindPosition(digit);
                if (Vector3.Distance(jointInSolverFrame, expectedJointInSolverFrame) >
                    Mathf.Max(1e-5f, IkToleranceMeters / solverMetersPerLocalUnit))
                {
                    refusal = "an Elena endpoint parent does not match the accepted H05 tip bone";
                    return false;
                }

                Vector3 endpointInSolverFrame = solverRoot.InverseTransformPoint(
                    endpoint.position);
                _ikEndMarkerOffsetsProviderLocal[slot][digit] =
                    endpointInSolverFrame - jointInSolverFrame;
                _ikEndpointBindPositionsMeters[slot][digit] =
                    driver.transform.InverseTransformPoint(endpoint.position) *
                    metersPerLocalUnit;
                if (!IsFiniteVector3(_ikEndMarkerOffsetsProviderLocal[slot][digit]) ||
                    !IsFiniteVector3(_ikEndpointBindPositionsMeters[slot][digit]))
                {
                    refusal = "an Elena endpoint bind position is non-finite";
                    return false;
                }
            }

            _ikEndpointBindingsValid[slot] = true;
            return true;
        }

        bool TryConvertMetricDriverTargetToSolverLocal(int slot,
            Vector3 targetMeters, out Vector3 targetProviderLocal)
        {
            targetProviderLocal = default;
            if (!IsFiniteVector3(targetMeters) ||
                !TryGetBoundIkMetricScale(slot, out float metersPerLocalUnit))
                return false;
            Transform driverRoot = _ikDrivers[slot].transform;
            Transform solverRoot = _ikSolverRoots[slot];
            Vector3 targetWorld = driverRoot.TransformPoint(targetMeters / metersPerLocalUnit);
            targetProviderLocal = solverRoot.InverseTransformPoint(targetWorld);
            return IsFiniteVector3(targetProviderLocal);
        }

        bool TryConvertSolverLocalToMetricDriverFrame(int slot,
            Vector3 positionProviderLocal, out Vector3 positionMeters)
        {
            positionMeters = default;
            if (!IsFiniteVector3(positionProviderLocal) ||
                !TryGetBoundIkMetricScale(slot, out float metersPerLocalUnit))
                return false;
            Transform solverRoot = _ikSolverRoots[slot];
            Transform driverRoot = _ikDrivers[slot].transform;
            Vector3 positionWorld = solverRoot.TransformPoint(positionProviderLocal);
            positionMeters = driverRoot.InverseTransformPoint(positionWorld) *
                metersPerLocalUnit;
            return IsFiniteVector3(positionMeters);
        }

        Vector3 PredictIkEndpointOffsetProviderLocal(int slot, int digit,
            float[] physicalControls)
        {
            int block = digit * 4;
            float deltaRadians = Mathf.PI *
                ((physicalControls[block] - _ikBindControls[slot][block]) +
                 (physicalControls[block + 1] - _ikBindControls[slot][block + 1]));
            return Quaternion.AngleAxis(deltaRadians * Mathf.Rad2Deg,
                Vector3.forward) * _ikEndMarkerOffsetsProviderLocal[slot][digit];
        }

        bool TryGetBoundIkMetricScale(int slot, out float metersPerLocalUnit)
        {
            metersPerLocalUnit = 0f;
            if (slot < 0 || slot >= _ikDrivers.Length || !_ikDrivers[slot] ||
                _ikProviders[slot] == null || !_ikEndpointBindingsValid[slot] ||
                _ikMetersPerLocalUnit[slot] <= 0f ||
                !TryGetUniformMetricScale(_ikDrivers[slot].transform,
                    out float currentScale) ||
                Mathf.Abs(currentScale - _ikMetersPerLocalUnit[slot]) >
                    _ikMetersPerLocalUnit[slot] * IkUniformScaleRelativeTolerance ||
                !TryGetUniformMetricScale(_ikSolverRoots[slot],
                    out float solverScale) ||
                Mathf.Abs(solverScale - _ikSolverMetersPerLocalUnit[slot]) >
                    _ikSolverMetersPerLocalUnit[slot] * IkUniformScaleRelativeTolerance)
                return false;
            metersPerLocalUnit = _ikMetersPerLocalUnit[slot];
            return true;
        }

        public Vector3 IkTargetBindPosition(DemoHand hand, int digit)
        {
            if (!IsValidHand(hand))
                throw new ArgumentOutOfRangeException(nameof(hand));
            if (digit < 0 || digit > 4)
                throw new ArgumentOutOfRangeException(nameof(digit));
            if (!EnsureIkProviders())
                throw new InvalidOperationException(_status);
            int slot = Slot(hand);
            if (!TryGetBoundIkMetricScale(slot, out _))
                throw new InvalidOperationException("IK rig-root metric scale is unavailable");
            return _ikEndpointBindPositionsMeters[slot][digit];
        }

        IEnumerator Start()
        {
            if (FindObjectOfType<PhysicalGraspLabDriver>(true) == null)
            {
                var load = SceneManager.LoadSceneAsync(LabScenePath, LoadSceneMode.Additive);
                if (load == null)
                {
                    _status = "lab scene load failed: " + LabScenePath;
                    yield break;
                }
                while (!load.isDone)
                    yield return null;
            }
            CacheChain();
            LabReady = _host != null && _physicalLab != null && _executor != null;
            if (!LabReady)
            {
                _status = "production chain missing (single Host/Router/Executor required)";
                Debug.LogWarning("[NeuralifeDemo] " + _status +
                                 " host=" + (_host != null) +
                                 " lab=" + (_physicalLab != null) +
                                 " executor=" + (_executor != null) +
                                 " loadedScenes=" + SceneManager.sceneCount);
                yield break;
            }
            ApplyDemoPresentation();
            // Freeze the real Elena chain geometry before any user-controlled
            // pose can alter the rig. The solver still writes only through
            // the Router's single production path.
            EnsureIkProviders();
            EnterMode(_startMode);
        }

        /// <summary>
        /// One-time demo-entry cleanup: silence legacy lab HUDs, hide
        /// world-space diagnostic text and display-only debug markers, and
        /// retire the additive lab camera so exactly one camera renders.
        /// Never destroys anything; lab scenes opened standalone keep their
        /// full diagnostics because this only runs from the DemoHub.
        /// </summary>
        void ApplyDemoPresentation()
        {
            if (_physicalLab != null)
                _physicalLab.showOnGui = false;
            if (_stage2 != null)
                HideStatusText(_stage2);
            HideStatusText(_physicalLab);
            var contactDriver = FindObjectOfType<ContactGraspLabDriver>(true);
            if (contactDriver != null)
                contactDriver.statusText.gameObject.SetActive(false);

            foreach (var name in new[] {
                "ContactGraspStatus", "PhysicalGraspStatus",   // giant center texts
                "FiveFingerContactVisualization",              // contact-normal lines
                "PhysicalPlacementGoals" })                    // placement-goal ghosts
            {
                // NB: ReusableContactTargets (the parents of the three live
                // PhysicalGraspBody instances) must stay active — deactivating
                // it detaches the colliders from physics (attachedRigidbody
                // resolves null on an inactive hierarchy) and fails lab reset.
                var go = GameObject.Find(name);
                if (go != null) go.SetActive(false);
            }

            var keep = Camera.main;
            if (keep == null) return;
            foreach (var cam in FindObjectsByType<Camera>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (cam != keep)
                    cam.enabled = false;
            }
        }

        static void HideStatusText(MonoBehaviour driver)
        {
            if (driver == null) return;
            var field = driver.GetType().GetField("statusText");
            if (field?.GetValue(driver) is TextMesh text)
                text.gameObject.SetActive(false);
        }

        /// <summary>Locate the already-authored production chain; never instantiate a second one.</summary>
        public bool CacheChain()
        {
            _host = FindObjectOfType<VirtualHandHost>(true);
            _physicalLab = FindObjectOfType<PhysicalGraspLabDriver>(true);
            _executor = FindObjectOfType<PhysicalGraspExecutor>(true);
            if (_host == null || _physicalLab == null || _executor == null)
                return false;
            _stage2 = FindObjectOfType<InHandManipulationLabDriver>(true);
            return true;
        }

        /// <summary>
        /// Frame the hub camera on the hands after the rig renders: close-up
        /// for JointControl/keyboard, wider for the replay environments.
        /// Camera-only: hand transforms are never touched by the demo layer.
        /// </summary>
        void FrameCameraOnHands(bool closeUp)
        {
            var cam = Camera.main;
            if (cam == null) return;
            var bounds = new Bounds(Vector3.zero, Vector3.zero);
            bool has = false;
            foreach (var rig in FindObjectsByType<HandRigDriver>(FindObjectsSortMode.None))
                foreach (var renderer in rig.GetComponentsInChildren<Renderer>(true))
                {
                    if (!has) { bounds = renderer.bounds; has = true; }
                    else bounds.Encapsulate(renderer.bounds);
                }
            if (!has) return;
            Vector3 center = bounds.center;
            float vHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float hHalf = vHalf * cam.aspect;
            float distance = Mathf.Max(bounds.extents.y / vHalf,
                                       bounds.extents.x / hHalf) * 1.2f + 0.3f;
            if (closeUp) distance *= 0.9f;
            cam.transform.position = center + new Vector3(0f, 0.05f, -distance);
            cam.transform.LookAt(center);
        }

        /// <summary>
        /// Switch mode. Clears previous grants, stops running replay, releases
        /// physics bindings/pending targets and resets both lab drivers before
        /// entering the new mode.
        /// </summary>
        public bool EnterMode(DemoMode mode)
        {
            if (!LabReady && !CacheChain())
                return false;
            if (!Enum.IsDefined(typeof(DemoMode), mode))
                return false;
            if (mode == DemoMode.SynergyControl && !EnsureSynergyDecoder())
                return false;
            if (mode == DemoMode.IkControl && !EnsureIkProviders())
                return false;
            bool preserveHandPose = IsHandControlMode(CurrentMode) &&
                (IsHandControlMode(mode) || mode == DemoMode.None);
            HandPoseState[] preservedPose = preserveHandPose
                ? CaptureHandPoseState() : null;
            CacheCapturedHandPose(preservedPose);
            // Mode-level input exclusivity (R20 output-ownership decision, A).
            // Ownership is claimed BEFORE the mode is entered, so a mode can
            // never run in a half-owned state where an authorized software
            // lane and a replay source both have a claim on the same rig.
            // Preflight before revoking the current producer so a foreign
            // tracked source refusal leaves the active mode intact.
            bool usesSoftwareHandRoute = mode == DemoMode.JointControl ||
                (mode == DemoMode.SynergyControl &&
                 _synergySourceMode == SynergySourceMode.ManualCoefficients);
            bool usesInferenceHandRoute = mode == DemoMode.IkControl ||
                (mode == DemoMode.SynergyControl &&
                 _synergySourceMode == SynergySourceMode.ModelPrediction);
            if ((usesSoftwareHandRoute || usesInferenceHandRoute) &&
                !ClaimTrackedRouteForManual())
                return false;
            if ((mode == DemoMode.PhysicalGraspReplay ||
                 mode == DemoMode.InHandManipulationReplay) &&
                !ClaimTrackedRouteForReplay())
                return false;
            ClearModeState(clearHandPose: !preserveHandPose);
            CurrentMode = mode;
            bool modeEntryAccepted = true;
            switch (mode)
            {
                case DemoMode.JointControl:
                    _physicalLab.externalExperimentControl = true;   // manual mode does not auto-physics
                    _physicalLab.autoRun = false;
                    if (AuthorizeManual())
                    {
                        bool restored = RestoreHandPoseState(preservedPose);
                        modeEntryAccepted = restored;
                        _status = restored
                            ? "Joint Control · authorized MANUAL (bilateral fingers + wrist)"
                            : "Joint Control · pose restore refused; previous accepted state retained";
                    }
                    else
                    {
                        modeEntryAccepted = false;
                        _status = "Joint Control · authorization refused";
                    }
                    break;

                case DemoMode.SynergyControl:
                    _physicalLab.externalExperimentControl = true;
                    _physicalLab.autoRun = false;
                    if (_synergySourceMode == SynergySourceMode.ManualCoefficients)
                    {
                        if (AuthorizeManual())
                        {
                            bool restored = RestoreHandPoseState(preservedPose);
                            modeEntryAccepted = restored;
                            _status = (restored ? "Synergy · MANUAL coefficients" :
                                "Synergy · MANUAL pose restore refused") +
                                (_synergyBasis.IsSynthetic
                                    ? " · SYNTHETIC basis (software only)"
                                    : " · frozen basis");
                        }
                        else
                        {
                            modeEntryAccepted = false;
                            _status = "Synergy · MANUAL authorization refused";
                        }
                    }
                    else
                    {
                        try
                        {
                            _host.ConfigureIntent(_synergyBasisAsset,
                                _synergyModelSourceId);
                            _ownsIntentSource = true;
                            Array.Clear(_lastModelSequences, 0, _lastModelSequences.Length);
                            bool wristRestored = AuthorizeManual() &&
                                RestoreWristStateOnly(preservedPose);
                            modeEntryAccepted = wristRestored;
                            _status = "Synergy · INFERENCE fingers + MANUAL wrist" +
                                (wristRestored ? " · bilateral pose held" : " · wrist restore refused") +
                                " · source=" + _synergyModelSourceId +
                                (_synergyBasis.IsSynthetic
                                    ? " · SYNTHETIC basis (software only)"
                                    : " · frozen basis");
                        }
                        catch (Exception e)
                        {
                            modeEntryAccepted = false;
                            _status = "Synergy · inference source refused (" + e.Message + ")";
                        }
                    }
                    break;

                case DemoMode.IkControl:
                    _physicalLab.externalExperimentControl = true;
                    _physicalLab.autoRun = false;
                    try
                    {
                        _ikEpoch = _ikEpoch == long.MaxValue ? 1 : _ikEpoch + 1;
                        _host.ConfigureDirectControlIntent(IkSourceId, IkSolverVersion);
                        _ownsIntentSource = true;
                        Array.Clear(_lastIkSequences, 0, _lastIkSequences.Length);
                        Array.Clear(_lastIkResults, 0, _lastIkResults.Length);
                        Array.Clear(_lastIkActualReadbacks, 0,
                            _lastIkActualReadbacks.Length);
                        bool wristRestored = AuthorizeManual() &&
                            RestoreWristStateOnly(preservedPose);
                        modeEntryAccepted = wristRestored;
                        _status = "Target IK · MANUAL fingertip targets → INFERENCE proposal" +
                            (wristRestored ? " · bilateral wrist held" : " · wrist restore refused") +
                            " · software solver only";
                    }
                    catch (Exception e)
                    {
                        modeEntryAccepted = false;
                        _status = "Target IK refused: " + e.Message;
                    }
                    break;

                case DemoMode.PhysicalGraspReplay:
                    _physicalLab.externalExperimentControl = false;
                    _physicalLab.autoRun = true;
                    _physicalLab.Initialize();
                    _physicalLab.SelectScenario(0);
                    _physicalLab.StartAutoDemo();
                    _status = "Physical Grasp Replay · REPLAY / UNITY physics";
                    break;

                case DemoMode.InHandManipulationReplay:
                    if (_stage2 == null)
                    {
                        // Add the production Stage2 driver to the SAME lab object:
                        // it reuses the single router / contact state machine / executor.
                        _stage2 = _physicalLab.gameObject.AddComponent<InHandManipulationLabDriver>();
                    }
                    _stage2.Initialize();
                    _stage2.autoRun = true;
                    _stage2.SelectScenario(0);
                    _stage2.StartAutoDemo();
                    _status = "In-Hand Manipulation Replay · REPLAY / UNITY physics";
                    break;

                case DemoMode.KeyboardPrototype:
                    EnsureKeyboard();
                    _status = "Keyboard Prototype · software/manual input";
                    break;

                case DemoMode.None:
                    _status = "No control mode active";
                    break;
            }
            if (!modeEntryAccepted)
            {
                string refusal = _status;
                CurrentMode = DemoMode.None;
                ClearModeState(clearHandPose: false);
                _status = string.IsNullOrWhiteSpace(refusal)
                    ? "Mode entry refused; no input source remains active"
                    : refusal;
                FrameCameraOnHands(true);
                return false;
            }
            FrameCameraOnHands(mode != DemoMode.PhysicalGraspReplay &&
                               mode != DemoMode.InHandManipulationReplay);
            return true;
        }

        void ClearModeState(bool clearHandPose = true)
        {
            if (_ownsIntentSource && _host != null)
            {
                _host.ConfigureIntent(null);
                _ownsIntentSource = false;
            }
            if (_grant != null && _host != null)
                _host.RevokeAuthorizedInput(_grant);
            _grant = null;
            _manualAuthorizedThisMode = false;
            _status = string.Empty;
            if (clearHandPose)
            {
                _wristSetPerSide[0] = false;
                _wristSetPerSide[1] = false;
                Array.Clear(_wristPositions, 0, _wristPositions.Length);
                _wristRotations[0] = _wristRotations[1] = Quaternion.identity;
                Array.Copy(OpenControls(), _leftControls, 20);
                Array.Copy(OpenControls(), _rightControls, 20);
                Array.Clear(_lastSynergyResults, 0, _lastSynergyResults.Length);
                Array.Clear(_lastModelSequences, 0, _lastModelSequences.Length);
                Array.Clear(_lastIkResults, 0, _lastIkResults.Length);
                Array.Clear(_lastIkActualReadbacks, 0,
                    _lastIkActualReadbacks.Length);
                Array.Clear(_lastIkSequences, 0, _lastIkSequences.Length);
                for (int slot = 0; slot < 2; slot++)
                    _lastIkStatus[slot] = "no IK proposal";
                if (_synergyBasis != null)
                {
                    var openLatent = _synergyBasis.Encode(OpenControls());
                    for (int slot = 0; slot < 2; slot++)
                    {
                        _synergyCoefficients[slot] = (float[])openLatent.Clone();
                        _draftSynergyCoefficients[slot] = (float[])openLatent.Clone();
                    }
                }
            }
            // Draft UI follows the accepted cache on hand-mode transitions;
            // a user must still press Apply to change it.
            for (int slot = 0; slot < 2; slot++)
            {
                _draftWristPositions[slot] = _wristPositions[slot];
                _draftWristRotations[slot] = _wristRotations[slot];
            }

            if (_physicalLab != null)
            {
                _physicalLab.StopAutoDemo();
                _physicalLab.ResetLab();
            }
            if (_stage2 != null)
            {
                _stage2.StopAutoDemo();
                _stage2.ResetLab();
            }
            if (_executor != null)
                _executor.ReleaseAll();       // no stale target survives a mode switch
            if (_keyboardRoot != null)
                _keyboardRoot.SetActive(false); // only EnsureKeyboard reactivates its source
            _keyboardStep = 0;
        }

        HandPoseState[] CaptureHandPoseState()
        {
            var captured = new HandPoseState[2];
            for (int slot = 0; slot < captured.Length; slot++)
            {
                var hand = slot == 0 ? DemoHand.Left : DemoHand.Right;
                var pose = new HandPoseState
                {
                    Controls = Controls(hand),
                    HasWrist = _wristSetPerSide[slot],
                    WristPosition = _wristPositions[slot],
                    WristRotation = _wristRotations[slot]
                };

                // Prefer the Host's last routed state over UI/cache state.
                // This keeps mode transitions tied to what the sole writer
                // actually accepted and applied, including model output.
                if (TryGetSnapshot(RouterSide(hand), out var snapshot) &&
                    snapshot.Active && snapshot.ComposedControls20 != null &&
                    snapshot.ComposedControls20.Length == 20 &&
                    snapshot.RoutedEpoch == snapshot.Epoch &&
                    snapshot.RoutedRevision == snapshot.Revision)
                {
                    pose.Controls = (float[])snapshot.ComposedControls20.Clone();
                    pose.HasWrist = snapshot.HasWrist;
                    pose.WristPosition = snapshot.WristPositionM;
                    pose.WristRotation = snapshot.WristRotationXyzw;
                }
                captured[slot] = pose;
            }
            return captured;
        }

        void CacheCapturedHandPose(HandPoseState[] captured)
        {
            if (captured == null)
                return;
            for (int slot = 0; slot < captured.Length; slot++)
            {
                var pose = captured[slot];
                if (pose == null || pose.Controls == null || pose.Controls.Length != 20)
                    continue;
                Array.Copy(pose.Controls,
                    slot == 0 ? _leftControls : _rightControls, 20);
                _wristSetPerSide[slot] = pose.HasWrist;
                _wristPositions[slot] = pose.HasWrist
                    ? pose.WristPosition : Vector3.zero;
                _wristRotations[slot] = pose.HasWrist
                    ? pose.WristRotation : Quaternion.identity;
                if (_synergyBasis != null)
                {
                    _synergyCoefficients[slot] = _synergyBasis.Encode(pose.Controls);
                    _draftSynergyCoefficients[slot] =
                        (float[])_synergyCoefficients[slot].Clone();
                }
            }
        }

        bool RestoreHandPoseState(HandPoseState[] captured)
        {
            if (captured == null)
                return true;
            bool accepted = true;
            for (int slot = 0; slot < captured.Length; slot++)
            {
                var pose = captured[slot];
                if (pose == null || pose.Controls == null || pose.Controls.Length != 20)
                {
                    accepted = false;
                    continue;
                }
                var hand = slot == 0 ? DemoHand.Left : DemoHand.Right;
                bool sideAccepted = SubmitManualPose(hand, pose.Controls,
                    pose.HasWrist, pose.WristPosition, pose.WristRotation);
                accepted &= sideAccepted;
                if (sideAccepted)
                {
                    _draftWristPositions[slot] = pose.HasWrist
                        ? pose.WristPosition : Vector3.zero;
                    _draftWristRotations[slot] = pose.HasWrist
                        ? pose.WristRotation : Quaternion.identity;
                    if (_synergyBasis != null)
                    {
                        _synergyCoefficients[slot] = _synergyBasis.Encode(pose.Controls);
                        _draftSynergyCoefficients[slot] =
                            (float[])_synergyCoefficients[slot].Clone();
                    }
                }
            }
            return accepted;
        }

        bool RestoreWristStateOnly(HandPoseState[] captured)
        {
            if (captured == null)
                return true;
            bool accepted = true;
            for (int slot = 0; slot < captured.Length; slot++)
            {
                var pose = captured[slot];
                var hand = slot == 0 ? DemoHand.Left : DemoHand.Right;
                if (pose != null && pose.HasWrist)
                    accepted &= SubmitManualWristOnly(hand,
                        pose.WristPosition, pose.WristRotation);
                else
                {
                    _wristSetPerSide[slot] = false;
                    _wristPositions[slot] = Vector3.zero;
                    _wristRotations[slot] = Quaternion.identity;
                }
            }
            return accepted;
        }

        /// <summary>
        /// A software MANUAL lane may only be granted once this lab's own replay
        /// source is detached from the Host and the Host provably holds no
        /// tracked source. Detaching is scoped to the source this lab created:
        /// a route owned by anything else — notably a trusted device — makes the
        /// claim fail instead of being cleared, because a presentation mode must
        /// never seize a live device route.
        /// </summary>
        bool ClaimTrackedRouteForManual()
        {
            if (_physicalLab == null || _host == null)
                return false;
            if (!_physicalLab.DeactivateOwnedReplaySource())
            {
                _status = "Joint Control refused: tracked route is not owned by this lab" +
                          " (a device or foreign source must be released first)";
                return false;
            }
            if (_host.AttachedTrackedSource != null)
            {
                _status = "Joint Control refused: a tracked source is still attached";
                return false;
            }
            return true;
        }

        /// <summary>
        /// Replay modes must own the tracked route they drive. Claiming it here
        /// makes ownership explicit instead of relying on the lab's internal
        /// reset order; the scenario reset that follows re-primes the source.
        /// </summary>
        bool ClaimTrackedRouteForReplay()
        {
            if (_physicalLab == null)
                return false;
            if (!_physicalLab.ActivateOwnedReplaySource())
            {
                _status = "replay refused: tracked route is owned by another source";
                return false;
            }
            return true;
        }

        bool AuthorizeManual()
        {
            _epoch++;
            _revision = 0;
            if (_host.TryAuthorizeSoftwareInput(AuthorizedHandInputSource.Manual,
                    ManualSourceId, out var grant, out var decision))
            {
                _grant = grant;
                _manualAuthorizedThisMode = true;
                return true;
            }
            _status = "authorization refused: " + decision.Refusal + " " + decision.Detail;
            return false;
        }

        /// <summary>
        /// Submit one frame through the single authorized ingress. Caller
        /// supplies the full 20-channel vector; the router/composer own the
        /// only rig write.
        /// </summary>
        public bool SubmitManual(DemoHand hand, float[] controls20)
        {
            if (!IsValidHand(hand)) return false;
            int slot = Slot(hand);
            return SubmitManualPose(hand, controls20, _wristSetPerSide[slot],
                _wristPositions[slot], _wristRotations[slot]);
        }

        bool SubmitManualPose(DemoHand hand, float[] controls20, bool hasWrist,
            Vector3 wristPositionM, Quaternion wristRotation)
        {
            if (!IsValidHand(hand) || !IsManualControlMode || _grant == null || controls20 == null ||
                controls20.Length != 20)
                return false;
            var side = RouterSide(hand);
            var controls = (float[])controls20.Clone();
            _revision++;
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, StampFor(_revision), controls,
                hasWrist: hasWrist, wristPositionM: wristPositionM,
                wristRotationXyzw: wristRotation);
            // A finger command carries that side's accepted wrist in the same
            // frame. The router treats hasWrist=false as a clear, so omitting
            // it here would silently erase a previously accepted wrist pose.
            bool accepted = _host.TrySubmitAuthorizedInput(_grant, in frame, out var decision)
                && decision.Accepted;
            if (!accepted)
            {
                _revision--;
                return false;
            }
            _lastSubmitFrame = Time.frameCount;
            Array.Copy(controls, hand == DemoHand.Left ? _leftControls : _rightControls, 20);
            _wristSetPerSide[Slot(hand)] = hasWrist;
            _wristPositions[Slot(hand)] = hasWrist ? wristPositionM : Vector3.zero;
            _wristRotations[Slot(hand)] = hasWrist ? wristRotation : Quaternion.identity;
            return true;
        }

        /// <summary>
        /// Wrist pose for the same authorized lane (metres, whole quaternion).
        /// GLM-H06-110: side-specific — a left wrist submit no longer
        /// overwrites the right hand's target.
        /// r4 (codex-review-20261204-ready-wave): commit-after-accept — the
        /// controller's cached wrist state is written ONLY after the host
        /// accepts the frame, so a refused submit (invalid quaternion,
        /// non-finite values, stale stamp) leaves the previously accepted
        /// both-side wrist poses and all 20 finger channels untouched and
        /// cannot poison the next frame.
        /// </summary>
        public bool SubmitWrist(DemoHand hand, Vector3 positionM, Quaternion rotation)
        {
            if (!IsValidHand(hand) || _grant == null)
                return false;
            if (IsInferenceControlMode)
                return SubmitManualWristOnly(hand, positionM, rotation);
            if (!IsManualControlMode)
                return false;
            int slot = hand == DemoHand.Left ? 0 : 1;
            var side = hand == DemoHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;
            // A wrist update must not touch the joint pose: the operator is
            // moving the hand, not resetting the fingers to open.
            var controls = (float[])(hand == DemoHand.Left ? _leftControls : _rightControls).Clone();
            _revision++;
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, StampFor(_revision), controls,
                hasWrist: true, wristPositionM: positionM, wristRotationXyzw: rotation);
            bool accepted = _host.TrySubmitAuthorizedInput(_grant, in frame, out var decision)
                && decision.Accepted;
            if (!accepted)
            {
                // Refused: roll the revision back so the next accepted submit
                // stays contiguous, and change nothing else.
                _revision--;
                return false;
            }
            _lastSubmitFrame = Time.frameCount;
            _wristPositions[slot] = positionM;
            _wristRotations[slot] = rotation;
            _wristSetPerSide[slot] = true;
            return true;
        }

        bool SubmitManualWristOnly(DemoHand hand, Vector3 positionM,
            Quaternion rotation)
        {
            if (!IsInferenceControlMode || _grant == null)
                return false;
            int slot = Slot(hand);
            var frame = new AuthorizedHandInputFrame(RouterSide(hand),
                AuthorizedHandInputSource.Manual, ManualSourceId, _epoch,
                ++_revision, StampFor(_revision), null,
                hasWrist: true, wristPositionM: positionM,
                wristRotationXyzw: rotation, hasControls: false);
            bool accepted = _host.TrySubmitAuthorizedInput(_grant, in frame,
                    out var decision) && decision.Accepted;
            if (!accepted)
            {
                _revision--;
                return false;
            }
            _wristPositions[slot] = positionM;
            _wristRotations[slot] = rotation;
            _wristSetPerSide[slot] = true;
            _draftWristPositions[slot] = positionM;
            _draftWristRotations[slot] = rotation;
            return true;
        }

        /// <summary>Switch the Synergy lane between manual coefficients and versioned model frames.</summary>
        public bool SetSynergySourceMode(SynergySourceMode sourceMode)
        {
            if (sourceMode != SynergySourceMode.ManualCoefficients &&
                sourceMode != SynergySourceMode.ModelPrediction)
                return false;
            if (!EnsureSynergyDecoder())
                return false;
            var previous = _synergySourceMode;
            if (previous == sourceMode)
                return true;
            _synergySourceMode = sourceMode;
            if (CurrentMode != DemoMode.SynergyControl ||
                EnterMode(DemoMode.SynergyControl))
                return true;
            // A failed source claim must not leave the controller claiming
            // the new mode while its previous producer has already been
            // revoked. Attempt to restore the prior producer through the same
            // mode-entry gate; the route remains fail-closed if that also fails.
            _synergySourceMode = previous;
            bool restored = EnterMode(DemoMode.SynergyControl);
            if (!restored)
                _status = "Synergy source switch refused; no source remains authorized";
            return false;
        }

        /// <summary>
        /// Bind the active model lane to one stable external producer ID.
        /// Each source identity has a retained provider watermark; the producer
        /// must submit a fresh, strictly newer epoch when its stream restarts.
        /// </summary>
        public bool SetSynergyModelSourceIdentity(string sourceId)
        {
            if (string.IsNullOrWhiteSpace(sourceId))
                return false;
            string next = sourceId.Trim();
            if (string.Equals(next, _synergyModelSourceId, StringComparison.Ordinal))
                return true;
            string previous = _synergyModelSourceId;
            _synergyModelSourceId = next;
            if (CurrentMode != DemoMode.SynergyControl ||
                _synergySourceMode != SynergySourceMode.ModelPrediction ||
                EnterMode(DemoMode.SynergyControl))
                return true;
            _synergyModelSourceId = previous;
            bool restored = EnterMode(DemoMode.SynergyControl);
            if (!restored)
                _status = "Synergy source identity refused; no source remains authorized";
            return false;
        }

        /// <summary>
        /// Decode user-entered latent coefficients, then submit the resulting
        /// 20 controls through the existing authorized MANUAL lane.
        /// </summary>
        public bool SubmitSynergyCoefficients(DemoHand hand, float[] coefficients)
        {
            if (!IsValidHand(hand) || CurrentMode != DemoMode.SynergyControl ||
                _synergySourceMode != SynergySourceMode.ManualCoefficients ||
                _grant == null || !EnsureSynergyDecoder())
                return false;
            HandSynergyDecodeResult decoded;
            try
            {
                decoded = _synergyDecoder.Decode(coefficients);
            }
            catch (Exception e)
            {
                _status = "Synergy coefficient frame refused: " + e.Message;
                return false;
            }
            if (!SubmitManual(hand, decoded.FinalOutput))
                return false;
            int slot = Slot(hand);
            _synergyCoefficients[slot] = (float[])coefficients.Clone();
            _draftSynergyCoefficients[slot] = (float[])coefficients.Clone();
            _lastSynergyResults[slot] = decoded;
            return true;
        }

        /// <summary>
        /// Submit one validated H15 model frame through the configured
        /// producer slot. The frame retains source/model/basis lineage.
        /// </summary>
        public bool SubmitModelPrediction(DemoHand hand,
            LowDimensionalIntentFrame frame, out HandSynergyDecodeResult result)
        {
            result = null;
            if (!IsValidHand(hand) || CurrentMode != DemoMode.SynergyControl ||
                _synergySourceMode != SynergySourceMode.ModelPrediction ||
                !_ownsIntentSource || _host == null || frame == null ||
                frame.Side != RouterSide(hand) ||
                !string.Equals(frame.SourceId, _synergyModelSourceId, StringComparison.Ordinal))
            {
                _status = "INFERENCE frame refused: mode, side, source or frame invalid";
                return false;
            }
            try
            {
                if (!_host.TrySubmitModelIntent(frame, out result, out var refusal) ||
                    result == null)
                {
                    _status = "INFERENCE frame refused: " + refusal;
                    result = null;
                    return false;
                }
                int slot = Slot(hand);
                Array.Copy(result.FinalOutput,
                    hand == DemoHand.Left ? _leftControls : _rightControls, 20);
                _lastModelSequences[slot] = frame.Sequence;
                _lastSynergyResults[slot] = result;
                return true;
            }
            catch (Exception e)
            {
                _status = "INFERENCE frame refused: " + e.Message;
                result = null;
                return false;
            }
        }

        /// <summary>
        /// Solve one side's target set with the accepted H05 provider, then
        /// submit only a fully reachable proposal to the Host's INFERENCE
        /// lane. MANUAL targets never become device measurements.
        /// </summary>
        public bool SubmitIkTargets(DemoHand hand, long sequence,
            double timestampS, IList<FingertipIkTarget> targets,
            out FingertipIkResult result)
        {
            result = null;
            if (!IsValidHand(hand))
            {
                _status = "IK proposal refused: unknown hand side";
                return false;
            }
            int slot = Slot(hand);
            if (CurrentMode != DemoMode.IkControl || !_ownsIntentSource ||
                _host == null || _ikProviders[slot] == null ||
                sequence <= _lastIkSequences[slot])
            {
                _lastIkStatus[slot] = "IK proposal refused: mode, solver, or sequence invalid";
                return false;
            }
            if (targets == null || targets.Count == 0 || targets.Count > IkDigitCount)
            {
                _lastIkStatus[slot] = "IK proposal refused: target count must be 1..5";
                return false;
            }
            if (!TryGetBoundIkMetricScale(slot, out float metersPerLocalUnit))
            {
                _lastIkStatus[slot] = "IK proposal refused: rig-root metric scale changed";
                return false;
            }

            List<FingertipIkTarget> solverTargets = _ikSolverTargetBuffers[slot];
            solverTargets.Clear();
            for (int i = 0; i < targets.Count; i++)
            {
                FingertipIkTarget target = targets[i];
                if (target.Digit < 0 || target.Digit >= IkDigitCount ||
                    !IsFiniteVector3(target.Position))
                {
                    _lastIkStatus[slot] = "IK proposal refused: invalid digit or non-finite metric target";
                    return false;
                }
                if (!TryConvertMetricDriverTargetToSolverLocal(slot,
                        target.Position, out Vector3 endpointTargetProviderLocal))
                {
                    _lastIkStatus[slot] = "IK proposal refused: endpoint target frame conversion failed";
                    return false;
                }
                _ikEndpointTargetsProviderLocal[slot][i] = endpointTargetProviderLocal;
            }

            float[] solverSeed = Controls(hand);
            for (int correction = 0; correction < IkEndpointCorrectionIterations;
                 correction++)
            {
                solverTargets.Clear();
                for (int i = 0; i < targets.Count; i++)
                {
                    FingertipIkTarget requested = targets[i];
                    solverTargets.Add(new FingertipIkTarget
                    {
                        Digit = requested.Digit,
                        Position = _ikEndpointTargetsProviderLocal[slot][i] -
                            PredictIkEndpointOffsetProviderLocal(slot,
                                requested.Digit, solverSeed)
                    });
                }

                try
                {
                    result = _ikProviders[slot].SolveTargets(solverTargets,
                        solverSeed);
                }
                catch (Exception e)
                {
                    _lastIkStatus[slot] = "IK target set refused: " + e.Message;
                    return false;
                }
                if (result?.Tips == null || result.Tips.Length != targets.Count)
                {
                    _lastIkStatus[slot] = "IK proposal refused: solver target/result count mismatch";
                    result = null;
                    return false;
                }
                for (int i = 0; i < result.Tips.Length; i++)
                {
                    FingertipIkTipResult tip = result.Tips[i];
                    if (tip == null || tip.Digit != targets[i].Digit)
                    {
                        _lastIkStatus[slot] = "IK proposal refused: solver result order mismatch";
                        result = null;
                        return false;
                    }
                }

                float[] proposalControls = result.Controls;

                bool endpointsReached = true;
                for (int i = 0; i < result.Tips.Length; i++)
                {
                    FingertipIkTipResult tip = result.Tips[i];
                    Vector3 endpointInSolverFrame = tip.AchievedPosition +
                        PredictIkEndpointOffsetProviderLocal(slot, tip.Digit,
                            proposalControls);
                    if (!TryConvertSolverLocalToMetricDriverFrame(slot,
                            endpointInSolverFrame, out Vector3 predictedEndpointMeters))
                    {
                        _lastIkStatus[slot] = "IK proposal refused: predicted endpoint frame conversion failed";
                        return false;
                    }
                    tip.AchievedPosition = predictedEndpointMeters;
                    tip.ResidualM = Vector3.Distance(targets[i].Position,
                        predictedEndpointMeters);
                    tip.Reached = tip.ResidualM <= IkToleranceMeters;
                    tip.Refusal = tip.Reached ? null :
                        (tip.Refusal ?? FingertipIkRefusal.StalledNoConvergence);
                    if (!tip.Reached)
                        endpointsReached = false;
                }
                result.AllReached = endpointsReached;
                result.ContainsUnreachable = false;
                foreach (FingertipIkTipResult tip in result.Tips)
                    if (tip.Refusal == FingertipIkRefusal.UnreachableTarget)
                        result.ContainsUnreachable = true;

                if (endpointsReached)
                    break;
                if (correction + 1 < IkEndpointCorrectionIterations)
                    solverSeed = proposalControls;
            }
            if (!result.AllReached)
            {
                string detail = string.Empty;
                foreach (var tip in result.Tips)
                    if (!tip.Reached)
                        detail += (detail.Length == 0 ? "" : "; ") +
                            "digit " + tip.Digit + " " + tip.Refusal +
                            " residual=" + tip.ResidualM.ToString("F5") + "m";
                _lastIkStatus[slot] = "IK proposal refused: " + detail;
                return false;
            }

            var proposal = new DirectControlProposalFrame(RouterSide(hand),
                IkSourceId, IkSolverVersion, _ikEpoch, sequence, timestampS,
                result.Controls);
            if (!_host.TrySubmitControlProposal(proposal, out var refusal))
            {
                _lastIkStatus[slot] = "IK proposal refused: " + refusal;
                return false;
            }

            var readback = new FingertipIkActualReadback
            {
                Side = RouterSide(hand),
                SourceId = IkSourceId,
                Epoch = _ikEpoch,
                Sequence = sequence,
                SubmittedFrame = Time.frameCount,
                Tips = new FingertipIkActualTipReadback[targets.Count]
            };
            for (int i = 0; i < targets.Count; i++)
            {
                FingertipIkTipResult predicted = result.Tips[i];
                readback.Tips[i] = new FingertipIkActualTipReadback
                {
                    Digit = predicted.Digit,
                    TargetM = targets[i].Position,
                    PredictedM = predicted.AchievedPosition,
                    PredictedResidualM = predicted.ResidualM
                };
            }

            _lastIkSequences[slot] = sequence;
            _lastIkResults[slot] = result;
            _lastIkActualReadbacks[slot] = readback;
            Array.Copy(result.Controls,
                hand == DemoHand.Left ? _leftControls : _rightControls, 20);
            _lastIkStatus[slot] = "INFERENCE accepted seq=" + sequence +
                " predicted residual=" + MaxIkResidual(result).ToString("F5") +
                "m; waiting for routed Elena readback";
            return true;
        }

        void CaptureRoutedIkActualReadbacks()
        {
            if (CurrentMode != DemoMode.IkControl || !_ownsIntentSource || _host == null)
                return;

            for (int slot = 0; slot < _lastIkActualReadbacks.Length; slot++)
            {
                FingertipIkActualReadback readback = _lastIkActualReadbacks[slot];
                if (readback == null || readback.ActualCaptured ||
                    !string.IsNullOrEmpty(readback.Refusal))
                    continue;

                int waitedFrames = Time.frameCount - readback.SubmittedFrame;
                if (waitedFrames <= 0)
                    continue;
                if (waitedFrames > IkRouteReadbackWaitFrames)
                {
                    readback.Refusal = "ROUTED_REVISION_NOT_OBSERVED";
                    _lastIkStatus[slot] = "IK actual readback unavailable: " + readback.Refusal;
                    continue;
                }

                if (!TryGetSnapshot(readback.Side, out var snapshot) ||
                    !snapshot.Active || snapshot.Source != AuthorizedHandInputSource.Inference ||
                    !string.Equals(snapshot.ProducerSourceId, readback.SourceId,
                        StringComparison.Ordinal) ||
                    snapshot.Epoch != readback.Epoch || snapshot.Revision != readback.Sequence ||
                    snapshot.RoutedEpoch != readback.Epoch ||
                    snapshot.RoutedRevision != readback.Sequence)
                    continue;

                HandRigDriver driver = _ikDrivers[slot];
                if (!driver || !TryGetBoundIkMetricScale(slot, out float metersPerLocalUnit))
                {
                    readback.Refusal = "ELENA_DRIVER_OR_METRIC_SCALE_UNAVAILABLE";
                    _lastIkStatus[slot] = "IK actual readback unavailable: " + readback.Refusal;
                    continue;
                }
                if (!ControlsMatch20(snapshot.ComposedControls20, driver.LastControls))
                    continue;

                bool complete = true;
                for (int i = 0; i < readback.Tips.Length; i++)
                {
                    FingertipIkActualTipReadback tip = readback.Tips[i];
                    Transform actualTip = _ikActualTips[slot][tip.Digit];
                    if (!actualTip)
                    {
                        complete = false;
                        break;
                    }
                    Vector3 rootLocalUnits = driver.transform.InverseTransformPoint(
                        actualTip.position);
                    tip.ActualM = rootLocalUnits * metersPerLocalUnit;
                    tip.ActualResidualM = Vector3.Distance(tip.TargetM, tip.ActualM);
                    tip.HasActual = true;
                }
                if (!complete)
                    continue;

                readback.RoutedEpoch = snapshot.RoutedEpoch;
                readback.RoutedRevision = snapshot.RoutedRevision;
                readback.CapturedAtS = Time.realtimeSinceStartupAsDouble;
                readback.ActualCaptured = true;
                _lastIkStatus[slot] = "INFERENCE routed seq=" + readback.Sequence +
                    " · predicted max=" + MaxIkResidual(_lastIkResults[slot]).ToString("F5") +
                    "m · actual max=" + MaxActualIkResidual(readback).ToString("F5") + "m";
            }
        }

        static bool ControlsMatch20(float[] expected, float[] actual)
        {
            if (expected == null || actual == null || expected.Length != 20 ||
                actual.Length != 20)
                return false;
            for (int i = 0; i < 20; i++)
                if (Mathf.Abs(expected[i] - actual[i]) > 1e-5f)
                    return false;
            return true;
        }

        static bool IsFiniteVector3(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        static float MaxActualIkResidual(FingertipIkActualReadback readback)
        {
            float max = 0f;
            if (readback?.Tips == null) return max;
            foreach (var tip in readback.Tips)
                if (tip != null && tip.HasActual && tip.ActualResidualM > max)
                    max = tip.ActualResidualM;
            return max;
        }

        static float MaxIkResidual(FingertipIkResult result)
        {
            float max = 0f;
            if (result?.Tips == null) return max;
            foreach (var tip in result.Tips)
                if (tip != null && tip.ResidualM > max)
                    max = tip.ResidualM;
            return max;
        }

        /// <summary>Diagnostics only: how many frames the held pose streamed.</summary>
        public int HeldFrames => _heldFrames;
        public long LaneEpoch => _epoch;

        public float[] Controls(DemoHand hand) =>
            (float[])(Slot(hand) == 0 ? _leftControls : _rightControls).Clone();

        /// <summary>
        /// An authorized software lane is an input SOURCE, not a one-shot
        /// command: the router drops a lane whose last frame goes stale, so a
        /// slider the operator released would snap back to the open pose. Keep
        /// streaming the current pose while the lane is held, exactly like a
        /// device streaming at frame rate. Still the same single ingress.
        /// </summary>
        void Update()
        {
            CaptureRoutedIkActualReadbacks();
            if (!IsManualControlMode || _host == null)
                return;
            if (_grant == null)
                return;   // EnterMode owns re-authorization; no per-frame retry.
            // One frame per tick. An explicit SubmitManual/SubmitWrist already
            // spoke for this frame; adding a second frame with the same
            // timestamp would be refused as non-monotonic.
            if (_lastSubmitFrame == Time.frameCount)
                return;
            _lastSubmitFrame = Time.frameCount;
            _heldFrames++;
            StreamHeldPose(SeatedHandSide.Left, _leftControls);
            StreamHeldPose(SeatedHandSide.Right, _rightControls);
        }

        // Two frames can land in the same Unity tick (the held-pose stream and
        // an explicit operator submit share Time.unscaledTime), and the lane
        // demands a strictly increasing timestamp. Fold the monotonic revision
        // into sub-millisecond space instead of dropping one of the two frames.
        static double StampFor(long revision) => Time.unscaledTime + revision * 1e-6;

        /// <summary>Folds a 0..360 Euler readback to 0..360 for slider round-trips.</summary>
        static float NormalizeAngle(float degrees)
        {
            float value = degrees % 360f;
            if (value < 0f) value += 360f;
            return value;
        }

        void StreamHeldPose(SeatedHandSide side, float[] controls)
        {
            _revision++;
            // GLM-H06-110: the held stream now carries the SIDE-SPECIFIC
            // wrist (finger frames no longer omit wrist state when one was
            // submitted for that side).
            int slot = side == SeatedHandSide.Left ? 0 : 1;
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, StampFor(_revision),
                (float[])controls.Clone(), hasWrist: _wristSetPerSide[slot],
                wristPositionM: _wristPositions[slot],
                wristRotationXyzw: _wristRotations[slot]);
            if (_host.TrySubmitAuthorizedInput(_grant, in frame, out var decision) ||
                decision.Accepted)
                return;
            // A capability that was revoked or refused outright is spent; stop
            // streaming it. A lane preempted by a tracked source recovers on
            // its own once that source stops publishing, so it is left alone:
            // bumping the epoch here would spin every frame while the preempting
            // source is live.
            if (decision.Refusal == AuthorizedHandInputRefusal.GrantRevoked ||
                decision.Refusal == AuthorizedHandInputRefusal.Unauthorized ||
                decision.Refusal == AuthorizedHandInputRefusal.HostDisabled)
                _grant = null;
        }

        public bool TryGetSnapshot(SeatedHandSide side, out AuthorizedHandInputSnapshot snapshot)
        {
            snapshot = default;
            return _host != null && _host.TryGetAuthorizedInputSnapshot(side, out snapshot);
        }

        public bool EnterReplayScenario(int index)
        {
            if (CurrentMode == DemoMode.PhysicalGraspReplay && _physicalLab != null)
            {
                _physicalLab.SelectScenario(index);
                return true;
            }
            if (CurrentMode == DemoMode.InHandManipulationReplay && _stage2 != null)
            {
                _stage2.SelectScenario(index);
                return true;
            }
            return false;
        }

        // --------------------------------------------------- keyboard mode ---

        void EnsureKeyboard()
        {
            if (_keyboardRoot == null)
            {
                _keyboardRoot = new GameObject("R20_KeyboardPrototype");
                var board = new GameObject("Board");
                board.transform.SetParent(_keyboardRoot.transform, false);
                board.transform.localPosition = new Vector3(0f, 1.1f, 1.2f);
                board.transform.localScale = Vector3.one;
                if (Camera.main != null)
                    board.transform.LookAt(Camera.main.transform.position);
                board.AddComponent<KeyboardBoardMeshBuilder>();
                _ingress = board.AddComponent<KeyboardContactIngress>();
                _ingress.board = board.transform;
                var driver = new GameObject("SoftwareProbeDriver");
                driver.transform.SetParent(_keyboardRoot.transform, false);
                _keyboardDriver = driver.AddComponent<KeyboardLabSceneDriver>();
                _keyboardDriver.board = board.transform;
                _keyboardDriver.ingress = _ingress;
            }
            _keyboardRoot.SetActive(true);
            _ingress.ResetSession();
            _keyboardDriver.ResetSession();
            var plan = new KeyboardLabSceneDriver.ProbeStep["NEURALIFE".Length];
            for (int i = 0; i < plan.Length; i++)
            {
                plan[i] = new KeyboardLabSceneDriver.ProbeStep
                {
                    Key = "NEURALIFE"[i],
                    Finger = KeyboardLab.FingerFor("NEURALIFE"[i]),
                };
            }
            _keyboardDriver.plan = plan;
        }

        /// <summary>One positioned, episode-identified probe through the keyboard ingress.</summary>
        public bool StepKeyboard()
        {
            if (CurrentMode != DemoMode.KeyboardPrototype || _keyboardDriver == null)
                return false;
            bool ok = _keyboardDriver.ExecuteNextStep();
            if (ok) _keyboardStep++;
            return ok;
        }

        public int KeyboardStepsExecuted => _keyboardStep;

        // --------------------------------------------------------- UI panel ---

        void OnGUI()
        {
            GUI.skin = GUI.skin ?? GUI.skin;
            GUILayout.BeginArea(new Rect(8f, 8f, 430f, Screen.height - 16f));
            GUILayout.BeginVertical("box");
            GUILayout.Label("Neuralife R20 · Unified Technical Demo", GUI.skin.box);
            GUILayout.Label("Mode: " + CurrentMode + (LabReady ? "" : " [lab not loaded]"));
            GUILayout.Label("Input lane: " + LaneForMode());
            GUILayout.Label(_status);

            GUILayout.BeginHorizontal();
            foreach (DemoMode mode in Enum.GetValues(typeof(DemoMode)))
                if (GUILayout.Button(mode.ToString()))
                    EnterMode(mode);
            GUILayout.EndHorizontal();

            if (CurrentMode == DemoMode.JointControl)
                DrawJointPanel();
            else if (CurrentMode == DemoMode.SynergyControl)
                DrawSynergyPanel();
            else if (CurrentMode == DemoMode.IkControl)
                DrawIkPanel();
            else if (CurrentMode == DemoMode.PhysicalGraspReplay ||
                     CurrentMode == DemoMode.InHandManipulationReplay)
                DrawReplayPanel();
            else if (CurrentMode == DemoMode.KeyboardPrototype)
                DrawKeyboardPanel();

            DrawStatePanel();
            GUILayout.EndVertical();
            GUILayout.EndArea();
        }

        void DrawJointPanel()
        {
            GUILayout.Label("MANUAL grant: " + (_grant != null ? "active" : "none") +
                            " · epoch " + _epoch + " · revision " + _revision);
            foreach (DemoHand hand in new[] { DemoHand.Left, DemoHand.Right })
            {
                var controls = Controls(hand);
                GUILayout.Label(hand + " channels (0..19, 0..1):");
                for (int i = 0; i < 20; i++)
                    controls[i] = GUILayout.HorizontalSlider(controls[i], 0f, 1f, GUILayout.Width(300f));
                if (GUILayout.Button("Apply " + hand + " 20 channels"))
                    SubmitManual(hand, controls);

                // GLM-H06-110: per-side wrist editing (was one shared set of
                // sliders feeding both hands). Rework adds the three rotation
                // axes and a neutral reset per side.
                // r5 (hour15-recheck): sliders edit the DRAFT; the label and
                // the held stream reflect the ACCEPTED cache, which only
                // SubmitWrist's accept branch writes.
                int slot = hand == DemoHand.Left ? 0 : 1;
                GUILayout.Label(hand + " wrist (m, side-specific" +
                                (_wristSetPerSide[slot] ? ", set)" : ", unset)"));
                _draftWristPositions[slot] = new Vector3(
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].x, -0.2f, 0.2f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].y, -0.2f, 0.2f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(_draftWristPositions[slot].z, -0.2f, 0.2f, GUILayout.Width(200f)));
                Vector3 euler = _draftWristRotations[slot].eulerAngles;
                _draftWristRotations[slot] = Quaternion.Euler(
                    GUILayout.HorizontalSlider(NormalizeAngle(euler.x), 0f, 360f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(NormalizeAngle(euler.y), 0f, 360f, GUILayout.Width(200f)),
                    GUILayout.HorizontalSlider(NormalizeAngle(euler.z), 0f, 360f, GUILayout.Width(200f)));
                if (GUILayout.Button("Apply " + hand + " wrist pose"))
                    SubmitWrist(hand, _draftWristPositions[slot], _draftWristRotations[slot]);
                if (GUILayout.Button("Reset " + hand + " wrist to neutral"))
                {
                    // r3 (hour11 review): a wrist reset must clear ONLY the
                    // wrist channels - the fingers keep their current
                    // values (SubmitWrist re-uses the CURRENT finger
                    // controls on the same authorized frame).
                    // r5: the draft moves to neutral and the submit decides;
                    // the accepted cache changes only if the host accepts.
                    _draftWristPositions[slot] = Vector3.zero;
                    _draftWristRotations[slot] = Quaternion.identity;
                    SubmitWrist(hand, Vector3.zero, Quaternion.identity);
                }
            }
            if (GUILayout.Button("Natural / open pose"))
            {
                SubmitManual(DemoHand.Left, OpenControls());
                SubmitManual(DemoHand.Right, OpenControls());
            }
            if (GUILayout.Button("Save pose (memory)"))
                SavePose();
            if (_savedPose && GUILayout.Button("Restore saved pose"))
                RestorePose();
        }

        void DrawSynergyPanel()
        {
            if (!EnsureSynergyDecoder())
            {
                GUILayout.Label(_status);
                return;
            }
            GUILayout.Label("Frozen basis · rank " + _synergyBasis.Rank + " / 20 · " +
                (_synergyBasis.IsSynthetic
                    ? "SYNTHETIC BASIS · software movement only"
                    : "research basis · provenance recorded"));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Manual coefficients"))
                SetSynergySourceMode(SynergySourceMode.ManualCoefficients);
            if (GUILayout.Button("External model prediction"))
                SetSynergySourceMode(SynergySourceMode.ModelPrediction);
            GUILayout.EndHorizontal();

            if (_synergySourceMode == SynergySourceMode.ManualCoefficients)
            {
                GUILayout.Label("Source: MANUAL · decoded controls still use the authorized Host lane");
                GUILayout.Label("Manual grant: " + (_grant != null ? "active" : "none") +
                    " · epoch " + _epoch + " · revision " + _revision);
                foreach (DemoHand hand in new[] { DemoHand.Left, DemoHand.Right })
                {
                    int slot = Slot(hand);
                    var draft = _draftSynergyCoefficients[slot];
                    if (draft == null || draft.Length != _synergyBasis.Rank)
                    {
                        draft = _synergyBasis.Encode(Controls(hand));
                        _draftSynergyCoefficients[slot] = draft;
                    }
                    GUILayout.Label(hand + " latent draft (normalized components):");
                    for (int i = 0; i < draft.Length; i++)
                    {
                        GUILayout.Label("component " + i + " = " + draft[i].ToString("F3"));
                        draft[i] = GUILayout.HorizontalSlider(draft[i], -1f, 1f,
                            GUILayout.Width(300f));
                    }
                    if (GUILayout.Button("Apply " + hand + " synergy"))
                        SubmitSynergyCoefficients(hand, (float[])draft.Clone());
                    if (_lastSynergyResults[slot] != null)
                        GUILayout.Label("Last decode: " +
                            (_lastSynergyResults[slot].IsSyntheticBasis
                                ? "SYNTHETIC / " : "FROZEN / ") +
                            "20 bounded controls · MANUAL source");
                }
            }
            else
            {
                GUILayout.Label("Source: INFERENCE · awaiting coefficients from " +
                    _synergyModelSourceId + ".");
                GUILayout.Label("This scene does not fabricate predictions or claim a device source.");
                GUILayout.Label("Bind a stable producer with SetSynergyModelSourceIdentity(id), then submit timestamped frames.");
                for (int slot = 0; slot < _lastSynergyResults.Length; slot++)
                {
                    var result = _lastSynergyResults[slot];
                    if (result != null)
                        GUILayout.Label((slot == 0 ? "L" : "R") + " inference seq=" +
                            _lastModelSequences[slot] + " authority=" + result.Authority.ToString("F2") +
                            " · assistance kept separate");
                }
            }
        }

        void DrawIkPanel()
        {
            if (!EnsureIkProviders())
            {
                GUILayout.Label(_status);
                return;
            }
            GUILayout.Label("MANUAL fingertip targets · metres in each Elena rig-root bind frame");
            GUILayout.Label("Solver output is INFERENCE; unreachable or stale proposals are refused.");
            GUILayout.Label("H05 IK solves two flex channels per target; it does not solve DIP, spread/abduction, thumb opposition, or palm arch.");
            string[] digits = { "Thumb", "Index", "Middle", "Ring", "Little" };
            foreach (DemoHand hand in new[] { DemoHand.Left, DemoHand.Right })
            {
                int slot = Slot(hand);
                GUILayout.Label(hand + " · H05 DOF count " + _ikProviders[slot].DofCount);
                for (int digit = 0; digit < digits.Length; digit++)
                {
                    _ikTargetEnabled[slot][digit] = GUILayout.Toggle(
                        _ikTargetEnabled[slot][digit], digits[digit] + " target");
                    Vector3 offset = _draftIkOffsets[slot][digit];
                    GUILayout.Label("bind-frame offset x/y/z (m): " +
                        offset.x.ToString("F3") + " / " + offset.y.ToString("F3") +
                        " / " + offset.z.ToString("F3"));
                    _draftIkOffsets[slot][digit] = new Vector3(
                        GUILayout.HorizontalSlider(offset.x, -0.05f, 0.05f, GUILayout.Width(240f)),
                        GUILayout.HorizontalSlider(offset.y, -0.05f, 0.05f, GUILayout.Width(240f)),
                        GUILayout.HorizontalSlider(offset.z, -0.05f, 0.05f, GUILayout.Width(240f)));
                }
                if (GUILayout.Button("Solve and submit " + hand + " targets"))
                {
                    var targets = new List<FingertipIkTarget>();
                    for (int digit = 0; digit < digits.Length; digit++)
                        if (_ikTargetEnabled[slot][digit])
                            targets.Add(new FingertipIkTarget
                            {
                                Digit = digit,
                                Position = IkTargetBindPosition(hand, digit) +
                                           _draftIkOffsets[slot][digit]
                            });
                    if (targets.Count == 0)
                        _lastIkStatus[slot] = "IK proposal refused: select at least one target";
                    else
                        SubmitIkTargets(hand, _lastIkSequences[slot] + 1,
                            Time.realtimeSinceStartupAsDouble, targets, out _);
                }
                GUILayout.Label(_lastIkStatus[slot]);
                FingertipIkActualReadback readback = _lastIkActualReadbacks[slot];
                if (readback == null)
                    continue;
                if (!readback.ActualCaptured)
                {
                    GUILayout.Label(string.IsNullOrEmpty(readback.Refusal)
                        ? "Actual Elena fingertip end-marker readback: waiting for matching routed revision"
                        : "Actual Elena fingertip end-marker readback unavailable: " + readback.Refusal);
                    continue;
                }
                foreach (FingertipIkActualTipReadback tip in readback.Tips)
                {
                    GUILayout.Label(digits[tip.Digit] + " T=" + tip.TargetM.ToString("F3") +
                        "m P=" + tip.PredictedM.ToString("F3") + "m A=" +
                        tip.ActualM.ToString("F3") + "m · err P/A=" +
                        tip.PredictedResidualM.ToString("F4") + "/" +
                        tip.ActualResidualM.ToString("F4") + "m");
                }
            }
        }

        void DrawReplayPanel()
        {
            if (GUILayout.Button("Next scenario"))
                EnterReplayScenario((CurrentMode == DemoMode.PhysicalGraspReplay
                    ? (int)_physicalLab.SelectedScenario
                    : (int)_stage2.SelectedScenario) + 1);
            if (CurrentMode == DemoMode.PhysicalGraspReplay)
                GUILayout.Label("Selected: " + _physicalLab.SelectedScenario);
            else if (_stage2 != null)
                GUILayout.Label("Selected: " + _stage2.SelectedScenario);
            if (GUILayout.Button("Restart replay"))
            {
                if (CurrentMode == DemoMode.PhysicalGraspReplay) _physicalLab.StartAutoDemo();
                else if (_stage2 != null) _stage2.StartAutoDemo();
            }
        }

        void DrawKeyboardPanel()
        {
            GUILayout.Label("Keyboard Prototype · software/manual input");
            GUILayout.Label("Text: " + KeyboardText);
            if (GUILayout.Button("Type next letter (NEURALIFE)"))
                StepKeyboard();
            GUILayout.Label("Probe steps: " + KeyboardStepsExecuted);
        }

        void DrawStatePanel()
        {
            GUILayout.Label("--- state ---");
            TryGetSnapshot(SeatedHandSide.Left, out var left);
            TryGetSnapshot(SeatedHandSide.Right, out var right);
            GUILayout.Label("L: " + LaneText(left) + "   R: " + LaneText(right));
            int ownerId = -1;
            FingerContactHand ownerHand = FingerContactHand.Left;
            if (_host != null)
                for (int id = 0; id < 8; id++)
                    if (_host.GraspCoordinator.TryGetOwner(id, out ownerHand))
                    {
                        ownerId = id;
                        break;
                    }
            GUILayout.Label("Object owner: " + (ownerId < 0 ? "none" : ownerHand + " / object " + ownerId));
            GUILayout.Label("Binding generation: " + (_executor != null ? _executor.ActiveBindingCount : 0));
            GUILayout.Label("Physics step: " + (_executor != null ? _executor.LastPhysicsStepSequence : 0));
            GUILayout.Label("Pending target: " + (_executor != null && _executor.HasPendingRelativeTarget));
            GUILayout.Label("Target commits: " + (_executor != null ? _executor.LastAcceptedCommandSequence : 0));
            GUILayout.Label("Joints: hand 40 / physics " +
                            UnityEngine.Object.FindObjectsByType<ConfigurableJoint>(FindObjectsSortMode.None).Length);
            GUILayout.Label("Keyboard text: " + KeyboardText);
        }

        string LaneForMode()
        {
            switch (CurrentMode)
            {
                case DemoMode.None: return "none (no input source)";
                case DemoMode.JointControl: return "MANUAL (authorized software)";
                case DemoMode.SynergyControl:
                    return _synergySourceMode == SynergySourceMode.ManualCoefficients
                        ? "MANUAL (Synergy coefficients → decoder)"
                        : "INFERENCE fingers + MANUAL wrist";
                case DemoMode.IkControl:
                    return "MANUAL targets → INFERENCE H05 solver + MANUAL wrist";
                case DemoMode.KeyboardPrototype: return "MANUAL / software probe (keyboard)";
                default: return "REPLAY (software) + UNITY_SIMULATION physics";
            }
        }

        static string LaneText(AuthorizedHandInputSnapshot s) =>
            s.Active ? s.Source + " ep=" + s.Epoch + " rev=" + s.Revision + " refusals=" + s.LastRefusal
                     : "inactive";

        // -------------------------------------------------- save/restore UI ---

        public bool SavePose()
        {
            _savedLeft = Controls(DemoHand.Left);
            _savedRight = Controls(DemoHand.Right);
            // GLM-H06-110: include the side-specific wrist in the snapshot.
            for (int slot = 0; slot < 2; slot++)
            {
                _savedWristPositions[slot] = _wristPositions[slot];
                _savedWristRotations[slot] = _wristRotations[slot];
                _savedWristSetPerSide[slot] = _wristSetPerSide[slot];
            }
            _savedPose = true;
            return true;
        }

        public bool RestorePose()
        {
            if (!_savedPose || _savedLeft == null || _savedRight == null)
                return false;
            // r5 (hour15-recheck): no cache prewrites — every per-side
            // submit changes the accepted caches only when it succeeds
            // (inside SubmitManual / SubmitWrist / RestoreWristFor).
            bool fingers = SubmitManual(DemoHand.Left, _savedLeft) &
                           SubmitManual(DemoHand.Right, _savedRight);
            bool leftOk = RestoreWristFor(DemoHand.Left);
            bool rightOk = RestoreWristFor(DemoHand.Right);
            return fingers && leftOk && rightOk;
        }

        /// <summary>
        /// Restores one side's wrist semantics exactly: a side whose snapshot
        /// had no wrist submits an explicit no-wrist finger frame so any
        /// earlier wrist target in the authorized path is cleared, instead of
        /// silently keeping a stale pose.
        /// </summary>
        bool RestoreWristFor(DemoHand hand)
        {
            int slot = hand == DemoHand.Left ? 0 : 1;
            if (_savedWristSetPerSide[slot])
                return SubmitWrist(hand, _savedWristPositions[slot],
                    _savedWristRotations[slot]);
            // r3 (hour11 review): a side whose snapshot had NO wrist clears
            // the wrist target on the SAME authorized frame that carries the
            // RESTORED finger values - OpenControls() here overwrote the
            // just-restored 20 finger channels with an open pose.
            // r5: on success the controller's own wrist cache is cleared too,
            // so the next held-stream frame cannot resurrect the cleared
            // target; on refusal the cache keeps the last accepted pose.
            bool ok = SubmitManualPreservingFingers(hand);
            if (ok)
            {
                _wristSetPerSide[slot] = false;
                _wristPositions[slot] = Vector3.zero;
                _wristRotations[slot] = Quaternion.identity;
            }
            return ok;
        }

        /// <summary>
        /// r3 (hour11 review): submits the CURRENT restored finger controls
        /// with hasWrist=false, so any earlier wrist target in the
        /// authorized path is cleared without touching the fingers.
        /// </summary>
        bool SubmitManualPreservingFingers(DemoHand hand)
        {
            if (!IsManualControlMode || _grant == null)
                return false;
            var side = hand == DemoHand.Left ? SeatedHandSide.Left : SeatedHandSide.Right;
            var controls = (float[])(hand == DemoHand.Left ? _leftControls : _rightControls).Clone();
            _revision++;
            var frame = new AuthorizedHandInputFrame(side, AuthorizedHandInputSource.Manual,
                ManualSourceId, _epoch, _revision, StampFor(_revision), controls,
                hasWrist: false);
            // r5: commit-after-accept, matching SubmitWrist/SubmitManual.
            bool accepted = _host.TrySubmitAuthorizedInput(_grant, in frame, out var decision)
                && decision.Accepted;
            if (!accepted)
            {
                _revision--;
                return false;
            }
            _lastSubmitFrame = Time.frameCount;
            return true;
        }
}
}
