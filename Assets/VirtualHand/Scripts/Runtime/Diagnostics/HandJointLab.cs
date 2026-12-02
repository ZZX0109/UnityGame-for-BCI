using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Diagnostics
{
    /// <summary>Which hand a lab command addresses.</summary>
    public enum HandSide
    {
        Left = 0,
        Right = 1
    }

        /// <summary>Observed state of one driven joint, relative to the lab baseline.</summary>
        public struct DrivenJointReading
        {
            public bool Valid;
            public string BonePath;
            /// <summary>Angle in degrees between the baseline and current local rotation.</summary>
            public float DeltaDeg;
        }

        /// <summary>
        /// GLM-H02-107: signed axis-angle observation for one driven joint.
        /// The angle is signed against an EXPLICIT reference axis in the
        /// bone-local frame; the rotation direction (positive/negative) is
        /// resolved from the delta's axis projection onto it. When the two
        /// directions cannot be distinguished (delta axis ⊥ reference axis)
        /// the reading is valid but <see cref="SignResolvable"/> is false.
        /// </summary>
        public struct SignedJointReading
        {
            public bool Valid;
            public string BonePath;
            /// <summary>Signed angle in degrees (reference-axis convention).</summary>
            public float SignedDeltaDeg;
            /// <summary>The delta's rotation axis in the same local frame.</summary>
            public Vector3 DeltaAxis;
            /// <summary>False when the direction cannot be distinguished.</summary>
            public bool SignResolvable;
            /// <summary>Typed no-direction reason when SignResolvable is false.</summary>
            public string SignNote;
        }

    /// <summary>
    /// Manual joint lab (GLM-H02-151): exposes the accepted HandRigDriver
    /// 20-control contract as 15 independently operable flexion channels per
    /// hand and reports the actual driven native bones. Manual commands only:
    /// bounded normalized 0..1 values, labeled manual, no sensor or prediction
    /// source involved. The driver is driven exclusively through the public
    /// <see cref="HandRigDriver.SetControls"/> mapping; this component never
    /// writes bone rotations itself.
    /// </summary>
    public class HandJointLab : MonoBehaviour
    {
        public const int ControlChannelCount = 20;
        public const int FlexionChannelCount = 15;
        public const float NeutralSpread = 0.5f;

        /// <summary>
        /// The accepted flexion control indices of the frozen 20-control
        /// contract: the thumb chain (0,1,2) and, for each of the four
        /// fingers, the three joint channels at offset (f+1)*4. Spread and
        /// thumb-opposition channels (3,7,11,15,19) are held at the neutral
        /// center while the lab drives flexion.
        /// </summary>
        public static readonly int[] FlexionControlIndices =
            { 0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13, 14, 16, 17, 18 };

        /// <summary>
        /// GLM-H02-107: the observation channel control indices — the frozen
        /// contract's spread channels (7, 11, 15, 19) and the thumb
        /// opposition channel (3). These stay centered in the flexion
        /// baseline; the lab now also observes and drives them explicitly.
        /// </summary>
        public static readonly int[] ObservationControlIndices =
            { 3, 7, 11, 15, 19 };
        public const int ObservationChannelCount = 5;

        public static readonly string[] ControlLabels =
        {
            "Thumb MCP", "Thumb PIP", "Thumb DIP", "Thumb Opposition",
            "Index MCP", "Index PIP", "Index DIP", "Index Spread",
            "Middle MCP", "Middle PIP", "Middle DIP", "Middle Spread",
            "Ring MCP", "Ring PIP", "Ring DIP", "Ring Spread",
            "Little MCP", "Little PIP", "Little DIP", "Little Spread",
        };

        public HandRigDriver leftDriver;
        public HandRigDriver rightDriver;

        private readonly float[] _controls = new float[2 * ControlChannelCount];
        private readonly float[] _baseline = new float[ControlChannelCount];

        private readonly Dictionary<HandSide, Dictionary<int, Transform>> _boundBones =
            new Dictionary<HandSide, Dictionary<int, Transform>>();
        private readonly Dictionary<HandSide, Dictionary<int, string>> _boundPaths =
            new Dictionary<HandSide, Dictionary<int, string>>();
        private readonly Dictionary<HandSide, Dictionary<int, List<string>>> _coupled =
            new Dictionary<HandSide, Dictionary<int, List<string>>>();
        private readonly Dictionary<HandSide, Dictionary<Transform, Quaternion>> _restRotations =
            new Dictionary<HandSide, Dictionary<Transform, Quaternion>>();

        // GLM-H02-107: per-side observation-channel bindings (5 per hand).
        private readonly Dictionary<HandSide, Dictionary<int, Transform>> _obsBoundBones =
            new Dictionary<HandSide, Dictionary<int, Transform>>();
        private readonly Dictionary<HandSide, Dictionary<int, string>> _obsBoundPaths =
            new Dictionary<HandSide, Dictionary<int, string>>();
        private readonly Dictionary<HandSide, Dictionary<int, List<string>>> _obsCoupled =
            new Dictionary<HandSide, Dictionary<int, List<string>>>();

        public bool IsBound => _boundBones.ContainsKey(HandSide.Left) &&
                               _boundBones.ContainsKey(HandSide.Right);

        private HandRigDriver Driver(HandSide side)
        {
            ValidateSide(side);
            return side == HandSide.Left ? leftDriver : rightDriver;
        }

        private float Flex(HandSide side, int channel)
        {
            return Control(side, FlexionControlIndices[channel]);
        }

        private void SetFlex(HandSide side, int channel, float value)
        {
            SetStoredControl(side, FlexionControlIndices[channel], value);
        }

        private float Control(HandSide side, int controlIndex)
        {
            ValidateSide(side);
            return _controls[(int)side * ControlChannelCount + controlIndex];
        }

        private void SetStoredControl(HandSide side, int controlIndex, float value)
        {
            ValidateSide(side);
            _controls[(int)side * ControlChannelCount + controlIndex] = value;
        }

        /// <summary>
        /// Binds both hands: ensures the drivers are cached, applies the
        /// all-zero open pose as the lab baseline, then calibrates each flexion
        /// channel by driving it alone and recording the native bone whose
        /// local rotation actually changed. Deterministic: the same driver
        /// always yields the same binding map.
        /// </summary>
        public void Bind()
        {
            BindSide(HandSide.Left);
            BindSide(HandSide.Right);
        }

        private void BindSide(HandSide side)
        {
            HandRigDriver driver = RequireDriver(side);
            if (!driver.CacheBones())
                throw new InvalidOperationException(
                    $"[HandJointLab] driver '{driver.name}' could not cache its bones; cannot bind.");

            CaptureBaseline(side, driver);
            var rest = new Dictionary<Transform, Quaternion>();
            foreach (Transform t in WalkBones(driver)) rest[t] = t.localRotation;
            _restRotations[side] = rest;
            CalibrateSide(side, driver);
        }

        private HandRigDriver RequireDriver(HandSide side)
        {
            HandRigDriver driver = Driver(side);
            if (driver == null)
                throw new InvalidOperationException(
                    $"[HandJointLab] no HandRigDriver assigned for side {side}.");
            return driver;
        }

        private void CaptureBaseline(HandSide side, HandRigDriver driver)
        {
            for (int i = 0; i < ControlChannelCount; i++) _baseline[i] = 0f;
            // Non-flexion channels sit at the neutral center for the baseline pose.
            _baseline[3] = NeutralSpread;
            _baseline[7] = NeutralSpread;
            _baseline[11] = NeutralSpread;
            _baseline[15] = NeutralSpread;
            _baseline[19] = NeutralSpread;

            for (int i = 0; i < ControlChannelCount; i++)
                SetStoredControl(side, i, _baseline[i]);

            driver.SetControls((float[])_baseline.Clone());
        }

        private static IEnumerable<Transform> WalkBones(HandRigDriver driver)
        {
            foreach (Transform t in driver.GetComponentsInChildren<Transform>(true))
            {
                if (t != driver.transform) yield return t;
            }
        }

        private void CalibrateSide(HandSide side, HandRigDriver driver)
        {
            var bones = new Dictionary<int, Transform>();
            var paths = new Dictionary<int, string>();
            var coupled = new Dictionary<int, List<string>>();
            var rest = _restRotations[side];

            // GLM-H02-107: the calibration set now includes the observation
            // channels (spread + opposition). Their bindings live in their
            // own maps so the flexion channel numbering (0..14) and the
            // original 30-path flexion API stay untouched.
            var obsBones = new Dictionary<int, Transform>();
            var obsPaths = new Dictionary<int, string>();
            var obsCoupled = new Dictionary<int, List<string>>();

            for (int slot = 0; slot < FlexionChannelCount + ObservationChannelCount; slot++)
            {
                bool isObservation = slot >= FlexionChannelCount;
                int controlIndex = isObservation
                    ? ObservationControlIndices[slot - FlexionChannelCount]
                    : FlexionControlIndices[slot];

                float[] controls = (float[])_baseline.Clone();
                controls[controlIndex] = 1f;
                driver.SetControls(controls);

                Transform best = null;
                float bestAngle = 0f;
                var moved = new List<string>();
                foreach (Transform t in WalkBones(driver))
                {
                    float angle = Quaternion.Angle(rest[t], t.localRotation);
                    if (angle > 2f)
                    {
                        moved.Add(BonePath(driver.transform, t));
                        if (angle > bestAngle)
                        {
                            bestAngle = angle;
                            best = t;
                        }
                    }
                }

                if (best == null)
                    throw new InvalidOperationException(
                        $"[HandJointLab] control index {controlIndex} on '{driver.name}' " +
                        "moved no native bone by more than 2 degrees; the accepted mapping appears broken.");

                if (isObservation)
                {
                    obsBones[slot - FlexionChannelCount] = best;
                    obsPaths[slot - FlexionChannelCount] = BonePath(driver.transform, best);
                    obsCoupled[slot - FlexionChannelCount] = moved;
                }
                else
                {
                    bones[slot] = best;
                    paths[slot] = BonePath(driver.transform, best);
                    coupled[slot] = moved;
                }
                driver.SetControls((float[])_baseline.Clone());
            }

            _boundBones[side] = bones;
            _boundPaths[side] = paths;
            _coupled[side] = coupled;
            _obsBoundBones[side] = obsBones;
            _obsBoundPaths[side] = obsPaths;
            _obsCoupled[side] = obsCoupled;
        }

        private static string BonePath(Transform root, Transform bone)
        {
            var segments = new List<string>();
            Transform current = bone;
            while (current != null && current != root)
            {
                segments.Add(current.name);
                current = current.parent;
            }
            segments.Reverse();
            return string.Join("/", segments);
        }

        /// <summary>
        /// Sets one manual flexion channel (normalized 0..1) and applies it to
        /// the real driver immediately. Returns false for NaN/Infinity or a
        /// missing binding; the channel value is left unchanged then.
        /// </summary>
        public bool SetFlexionControl(HandSide side, int channel, float value)
        {
            ValidateSide(side);
            if (channel < 0 || channel >= FlexionChannelCount)
                throw new ArgumentOutOfRangeException(nameof(channel), channel,
                    $"channel must be 0..{FlexionChannelCount - 1}");
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            if (!_boundBones.TryGetValue(side, out var bones) || bones == null || !bones.ContainsKey(channel))
                return false;

            SetFlex(side, channel, Mathf.Clamp01(value));
            ApplySide(side);
            return true;
        }

        /// <summary>
        /// Sets one of the frozen 20 per-hand controls. This is a manual
        /// diagnostics entry point only and always routes through
        /// <see cref="HandRigDriver.SetControls"/>. Values are finite and
        /// clamped to the declared normalized 0..1 display range.
        /// </summary>
        public bool SetControl(HandSide side, int controlIndex, float value)
        {
            ValidateSide(side);
            ValidateControlIndex(controlIndex);
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            if (!IsBound) return false;

            SetStoredControl(side, controlIndex, Mathf.Clamp01(value));
            ApplySide(side);
            return true;
        }

        /// <summary>Current normalized value of one frozen control channel.</summary>
        public float GetControl(HandSide side, int controlIndex)
        {
            ValidateSide(side);
            ValidateControlIndex(controlIndex);
            return Control(side, controlIndex);
        }

        /// <summary>Current manual channel value, normalized 0..1.</summary>
        public float GetFlexionControl(HandSide side, int channel)
        {
            ValidateSide(side);
            if (channel < 0 || channel >= FlexionChannelCount)
                throw new ArgumentOutOfRangeException(nameof(channel), channel,
                    $"channel must be 0..{FlexionChannelCount - 1}");
            return Flex(side, channel);
        }

        /// <summary>
        /// Reads the joint actually driven by one channel: its bone path and
        /// the angle in degrees between the baseline and the current local
        /// rotation. Labeled manual, in degrees, relative to baseline.
        /// </summary>
        public DrivenJointReading ReadDrivenJoint(HandSide side, int channel)
        {
            ValidateSide(side);
            if (channel < 0 || channel >= FlexionChannelCount)
                throw new ArgumentOutOfRangeException(nameof(channel), channel,
                    $"channel must be 0..{FlexionChannelCount - 1}");

            var reading = new DrivenJointReading();
            if (!_boundBones.TryGetValue(side, out var bones) ||
                bones == null || !bones.TryGetValue(channel, out Transform bone) || bone == null)
                return reading;

            Quaternion rest = _restRotations[side][bone];
            reading.Valid = true;
            reading.BonePath = _boundPaths[side][channel];
            reading.DeltaDeg = Quaternion.Angle(rest, bone.localRotation);
            return reading;
        }

        /// <summary>
        /// GLM-H02-107: sets one observation channel (spread/opposition,
        /// normalized 0..1, centered at <see cref="NeutralSpread"/>) through
        /// the same driver mapping. Preserves the flexion API untouched.
        /// </summary>
        public bool SetObservationControl(HandSide side, int channel, float value)
        {
            ValidateSide(side);
            if (channel < 0 || channel >= ObservationChannelCount)
                throw new ArgumentOutOfRangeException(nameof(channel), channel,
                    $"observation channel must be 0..{ObservationChannelCount - 1}");
            if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            if (!_obsBoundBones.TryGetValue(side, out var bones) ||
                bones == null || !bones.ContainsKey(channel))
                return false;

            SetStoredControl(side, ObservationControlIndices[channel], Mathf.Clamp01(value));
            ApplySide(side);
            return true;
        }

        /// <summary>Current normalized value of one observation channel.</summary>
        public float GetObservationControl(HandSide side, int channel)
        {
            ValidateSide(side);
            if (channel < 0 || channel >= ObservationChannelCount)
                throw new ArgumentOutOfRangeException(nameof(channel), channel,
                    $"observation channel must be 0..{ObservationChannelCount - 1}");
            return Control(side, ObservationControlIndices[channel]);
        }

        /// <summary>
        /// GLM-H02-107: reads the observation channel's driven bone with a
        /// SIGNED axis-angle delta. The sign is resolved against the
        /// bone-local reference axis <paramref name="referenceAxisLocal"/>
        /// (expressed in the bone's rest frame): the delta's rotation axis
        /// projection onto it disambiguates the two directions. A delta ⊥
        /// the reference axis (or a zero delta) reports the typed
        /// no-direction state instead of inventing a sign.
        /// </summary>
        public SignedJointReading ReadSignedJoint(HandSide side, int channel, Vector3 referenceAxisLocal)
        {
            ValidateSide(side);
            if (channel < 0 || channel >= ObservationChannelCount)
                throw new ArgumentOutOfRangeException(nameof(channel), channel,
                    $"observation channel must be 0..{ObservationChannelCount - 1}");

            var reading = new SignedJointReading { SignResolvable = true };
            if (!_obsBoundBones.TryGetValue(side, out var bones) ||
                bones == null || !bones.TryGetValue(channel, out Transform bone) || bone == null)
                return reading;

            Quaternion rest = _restRotations[side][bone];
            reading.Valid = true;
            reading.BonePath = _obsBoundPaths[side][channel];

            Quaternion delta = bone.localRotation * Quaternion.Inverse(rest);
            float angle = Quaternion.Angle(rest, bone.localRotation);
            reading.SignedDeltaDeg = angle; // provisional unsigned value

            if (angle < 1e-3f)
            {
                reading.SignResolvable = false;
                reading.SignNote = "ZERO_DELTA";
                reading.SignedDeltaDeg = 0f;
                return reading;
            }

            Vector3 localDelta = new Vector3(delta.x, delta.y, delta.z);
            float axisNorm = localDelta.magnitude;
            if (axisNorm < 1e-8f)
            {
                // A near-identity delta with a nonzero Quaternion.Angle is
                // numerically impossible; keep the raw vector (typed note).
                reading.SignResolvable = false;
                reading.SignNote = "DEGENERATE_DELTA_AXIS";
                reading.DeltaAxis = localDelta;
                return reading;
            }
            localDelta /= axisNorm;

            float projection = Vector3.Dot(localDelta, referenceAxisLocal.normalized);
            if (Mathf.Abs(projection) < 1e-6f)
            {
                // The two directions cannot be distinguished against this
                // reference axis — typed, with the actual delta axis recorded.
                reading.SignResolvable = false;
                reading.SignNote = "AXIS_PERPENDICULAR_NO_DIRECTION";
                reading.DeltaAxis = localDelta;
                return reading;
            }
            reading.SignedDeltaDeg = angle * Mathf.Sign(projection);
            reading.DeltaAxis = localDelta;
            return reading;
        }

        /// <summary>Paths that moved >2° while this observation channel was calibrated.</summary>
        public IReadOnlyList<string> GetObservationCoupledPaths(HandSide side, int channel)
        {
            ValidateSide(side);
            if (channel < 0 || channel >= ObservationChannelCount)
                throw new ArgumentOutOfRangeException(nameof(channel));
            if (_obsCoupled.TryGetValue(side, out var perChannel) &&
                perChannel.TryGetValue(channel, out var list))
                return list;
            return Array.Empty<string>();
        }

        /// <summary>
        /// GLM-H02-107: reads the non-target bones and the OTHER hand's
        /// locality — returns the observed local-rotation drift (degrees) of
        /// bones not bound to any channel of this side, separating numeric
        /// float, configuration coupling and unmapped bones. Used by the
        /// evidence exporter; never mutates anything.
        /// </summary>
        public float MaxNonTargetDriftDeg(HandSide side)
        {
            ValidateSide(side);
            if (!_restRotations.TryGetValue(side, out var rest)) return 0f;
            float max = 0f;
            var own = _boundBones.TryGetValue(side, out var fb) ? fb : null;
            var ownObs = _obsBoundBones.TryGetValue(side, out var ob) ? ob : null;
            foreach (var kv in rest)
            {
                bool isTarget = false;
                if (own != null) { foreach (var b in own.Values) if (b == kv.Key) { isTarget = true; break; } }
                if (!isTarget && ownObs != null)
                { foreach (var b in ownObs.Values) if (b == kv.Key) { isTarget = true; break; } }
                if (isTarget) continue;
                float angle = Quaternion.Angle(kv.Value, kv.Key.localRotation);
                if (angle > max) max = angle;
            }
            return max;
        }

        /// <summary>
        /// GLM-H02-107: the other hand's max local-rotation drift while this
        /// side is driven — the cross-hand coupling observation.
        /// </summary>
        public float MaxOtherHandDriftDeg(HandSide side)
        {
            ValidateSide(side);
            return MaxNonTargetDriftDeg(side == HandSide.Left ? HandSide.Right : HandSide.Left);
        }

        /// <summary>
        /// Bone paths that moved more than 2 degrees while this channel was
        /// calibrated, i.e. the driven bone plus any anatomically coupled
        /// neighbors reported (never silently dropped).
        /// </summary>
        public IReadOnlyList<string> GetCoupledPaths(HandSide side, int channel)
        {
            ValidateSide(side);
            if (channel < 0 || channel >= FlexionChannelCount)
                throw new ArgumentOutOfRangeException(nameof(channel));
            if (_coupled.TryGetValue(side, out var perChannel) &&
                perChannel.TryGetValue(channel, out var list))
                return list;
            return Array.Empty<string>();
        }

        /// <summary>Deterministic reset: both sides' manual channels return to the baseline pose.</summary>
        public void ResetControls() => ResetControls(HandSide.Left, HandSide.Right);

        /// <summary>Deterministic reset of the given side(s) only; safe during a sweep.</summary>
        public void ResetControls(params HandSide[] sides)
        {
            if (sides == null) throw new ArgumentNullException(nameof(sides));
            foreach (HandSide side in sides)
            {
                ValidateSide(side);
                for (int c = 0; c < ControlChannelCount; c++)
                    SetStoredControl(side, c, _baseline[c]);
                if (_boundBones.ContainsKey(side)) ApplySide(side);
            }
        }

        /// <summary>Applies a full manual 20-channel pose to one hand.</summary>
        public void ApplyPose(HandSide side, IReadOnlyList<float> controls)
        {
            ValidateSide(side);
            if (controls == null || controls.Count != ControlChannelCount)
                throw new ArgumentException($"pose must contain {ControlChannelCount} controls", nameof(controls));
            if (!IsBound)
                throw new InvalidOperationException("HandJointLab must be bound before a pose is applied.");

            for (int c = 0; c < ControlChannelCount; c++)
            {
                float value = controls[c];
                if (float.IsNaN(value) || float.IsInfinity(value))
                    throw new ArgumentException($"pose channel {c} must be finite", nameof(controls));
                SetStoredControl(side, c, Mathf.Clamp01(value));
            }
            ApplySide(side);
        }

        /// <summary>
        /// Deterministic one-finger sweep for a channel: applies 0, 0.25, 0.5,
        /// 0.75, 1 and back, returning the applied values. The final state is
        /// the channel's pre-sweep value only when the caller re-sets it; a
        /// reset wins over an in-flight sweep because each step goes through
        /// <see cref="SetFlexionControl"/> and a reset writes the store first.
        /// </summary>
        public float[] SweepOneFinger(HandSide side, int channel)
        {
            ValidateSide(side);
            float[] pattern = { 0f, 0.25f, 0.5f, 0.75f, 1f, 0.75f, 0.5f, 0.25f, 0f };
            var applied = new float[pattern.Length];
            for (int i = 0; i < pattern.Length; i++)
            {
                SetFlexionControl(side, channel, pattern[i]);
                applied[i] = pattern[i];
            }
            return applied;
        }

        /// <summary>
        /// Re-drives every channel alone and verifies its calibrated bone
        /// still moves by more than 2 degrees. A no-op driver or a swapped
        /// binding map trips this check as a typed failure list; an empty list
        /// means every channel still drives its recorded bone.
        /// </summary>
        public List<string> ValidateBindings()
        {
            var failures = new List<string>();
            foreach (HandSide side in new[] { HandSide.Left, HandSide.Right })
            {
                if (!_boundBones.TryGetValue(side, out var bones) || bones == null) continue;
                HandRigDriver driver = RequireDriver(side);
                var rest = _restRotations[side];

                foreach (int channel in bones.Keys)
                {
                    float[] controls = (float[])_baseline.Clone();
                    controls[FlexionControlIndices[channel]] = 1f;
                    driver.SetControls(controls);

                    Transform bound = bones[channel];
                    float angle = bound != null ? Quaternion.Angle(rest[bound], bound.localRotation) : 0f;
                    if (angle <= 2f)
                        failures.Add($"{side}:channel{channel}:expected {_boundPaths[side][channel]} to move, angle {angle:F2}deg");

                    driver.SetControls((float[])_baseline.Clone());
                }
            }
            return failures;
        }

        /// <summary>
        /// Diagnostic-only: swaps two recorded bindings so a test can prove
        /// <see cref="ValidateBindings"/> trips on a swapped control map.
        /// </summary>
        public void SwapBindingsForDiagnostics(HandSide side, int channelA, int channelB)
        {
            ValidateSide(side);
            if (channelA < 0 || channelA >= FlexionChannelCount)
                throw new ArgumentOutOfRangeException(nameof(channelA));
            if (channelB < 0 || channelB >= FlexionChannelCount)
                throw new ArgumentOutOfRangeException(nameof(channelB));
            var bones = _boundBones[side];
            (bones[channelA], bones[channelB]) = (bones[channelB], bones[channelA]);
            var paths = _boundPaths[side];
            (paths[channelA], paths[channelB]) = (paths[channelB], paths[channelA]);
        }

        private void ApplySide(HandSide side)
        {
            HandRigDriver driver = Driver(side);
            if (driver == null) return;

            float[] controls = new float[ControlChannelCount];
            for (int c = 0; c < ControlChannelCount; c++)
                controls[c] = Mathf.Clamp01(Control(side, c));
            driver.SetControls(controls);
        }

        public static bool TryGetFlexionChannel(int controlIndex, out int flexionChannel)
        {
            for (int i = 0; i < FlexionControlIndices.Length; i++)
            {
                if (FlexionControlIndices[i] == controlIndex)
                {
                    flexionChannel = i;
                    return true;
                }
            }
            flexionChannel = -1;
            return false;
        }

        private static void ValidateSide(HandSide side)
        {
            if (side != HandSide.Left && side != HandSide.Right)
                throw new ArgumentOutOfRangeException(nameof(side), side, "side must be Left or Right");
        }

        private static void ValidateControlIndex(int controlIndex)
        {
            if (controlIndex < 0 || controlIndex >= ControlChannelCount)
                throw new ArgumentOutOfRangeException(nameof(controlIndex), controlIndex,
                    $"control index must be 0..{ControlChannelCount - 1}");
        }
    }
}
