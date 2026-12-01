using System;
using System.Collections.Generic;
using System.Linq;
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

        public HandRigDriver leftDriver;
        public HandRigDriver rightDriver;

        private readonly float[] _flexion = new float[2 * FlexionChannelCount];
        private readonly float[] _baseline = new float[20];

        private readonly Dictionary<HandSide, Dictionary<int, Transform>> _boundBones =
            new Dictionary<HandSide, Dictionary<int, Transform>>();
        private readonly Dictionary<HandSide, Dictionary<int, string>> _boundPaths =
            new Dictionary<HandSide, Dictionary<int, string>>();
        private readonly Dictionary<HandSide, Dictionary<int, List<string>>> _coupled =
            new Dictionary<HandSide, Dictionary<int, List<string>>>();
        private readonly Dictionary<HandSide, Dictionary<Transform, Quaternion>> _restRotations =
            new Dictionary<HandSide, Dictionary<Transform, Quaternion>>();

        public bool IsBound => _boundBones.ContainsKey(HandSide.Left) &&
                               _boundBones.ContainsKey(HandSide.Right);

        private HandRigDriver Driver(HandSide side)
        {
            return side == HandSide.Left ? leftDriver : rightDriver;
        }

        /// <summary>
        /// Guards every public entry point: only the two explicitly declared
        /// sides are accepted. Anything else (including an out-of-range cast
        /// like (HandSide)7) is typed-refused instead of aliasing the right
        /// driver or indexing outside the two-hand storage.
        /// </summary>
        private static void ValidateSide(HandSide side)
        {
            if (side != HandSide.Left && side != HandSide.Right)
                throw new ArgumentOutOfRangeException(nameof(side), (int)side,
                    "side must be exactly HandSide.Left or HandSide.Right");
        }

        private float Flex(HandSide side, int channel)
        {
            return _flexion[(int)side * FlexionChannelCount + channel];
        }

        private void SetFlex(HandSide side, int channel, float value)
        {
            _flexion[(int)side * FlexionChannelCount + channel] = value;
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

            CaptureBaseline(driver);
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

        private void CaptureBaseline(HandRigDriver driver)
        {
            for (int i = 0; i < 20; i++) _baseline[i] = 0f;
            // Non-flexion channels sit at the neutral center for the baseline pose.
            _baseline[3] = NeutralSpread;
            _baseline[7] = NeutralSpread;
            _baseline[11] = NeutralSpread;
            _baseline[15] = NeutralSpread;
            _baseline[19] = NeutralSpread;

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

            for (int channel = 0; channel < FlexionChannelCount; channel++)
            {
                float[] controls = (float[])_baseline.Clone();
                controls[FlexionControlIndices[channel]] = 1f;
                driver.SetControls(controls);

                Transform best = null;
                float bestAngle = 0f;
                var moved = new List<Transform>();
                foreach (Transform t in WalkBones(driver))
                {
                    float angle = Quaternion.Angle(rest[t], t.localRotation);
                    if (angle > 2f)
                    {
                        moved.Add(t);
                        if (angle > bestAngle)
                        {
                            bestAngle = angle;
                            best = t;
                        }
                    }
                }

                if (best == null)
                    throw new InvalidOperationException(
                        $"[HandJointLab] control index {FlexionControlIndices[channel]} on '{driver.name}' " +
                        "moved no native bone by more than 2 degrees; the accepted mapping appears broken.");

                bones[channel] = best;
                // Root-relative unique paths, not bare names, so the coupled
                // list stays unambiguous when bones share a display name.
                paths[channel] = BonePath(driver.transform, best);
                coupled[channel] = moved.Select(t => BonePath(driver.transform, t)).ToList();
                driver.SetControls((float[])_baseline.Clone());
            }

            _boundBones[side] = bones;
            _boundPaths[side] = paths;
            _coupled[side] = coupled;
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
        /// Bone paths that moved more than 2 degrees while this channel was
        /// calibrated, i.e. the driven bone plus any anatomically coupled
        /// neighbors reported (never silently dropped).
        /// </summary>
        public IReadOnlyList<string> GetCoupledPaths(HandSide side, int channel)
        {
            ValidateSide(side);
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
            foreach (HandSide listed in sides) ValidateSide(listed);
            foreach (HandSide side in sides)
            {
                for (int c = 0; c < FlexionChannelCount; c++) SetFlex(side, c, 0f);
                if (_boundBones.ContainsKey(side)) ApplySide(side);
            }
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

        /// <summary>Peak observed during a sweep: sampled per step, not from the reset end state.</summary>
        public struct SweepResult
        {
            /// <summary>Path of the driven bone at peak excursion.</summary>
            public string BonePath;
            /// <summary>Largest baseline-relative angle in degrees seen across the sweep.</summary>
            public float PeakDeg;
            /// <summary>The applied command pattern.</summary>
            public float[] Values;
        }

        /// <summary>
        /// Sweep with per-step sampling: every step is applied and read
        /// immediately, so acceptance can compare the sampled peak instead of
        /// the reset end state (Astra fix). Ends back at rest like
        /// <see cref="SweepOneFinger"/>.
        /// </summary>
        public SweepResult SweepWithPeakSampling(HandSide side, int channel)
        {
            ValidateSide(side);
            float[] pattern = { 0f, 0.25f, 0.5f, 0.75f, 1f, 0.75f, 0.5f, 0.25f, 0f };
            var result = new SweepResult { PeakDeg = 0f, Values = (float[])pattern.Clone() };
            foreach (float value in pattern)
            {
                if (!SetFlexionControl(side, channel, value))
                    throw new InvalidOperationException(
                        $"[HandJointLab] sweep step {value} on {side} channel {channel} was refused");
                DrivenJointReading reading = ReadDrivenJoint(side, channel);
                if (reading.Valid && reading.DeltaDeg > result.PeakDeg)
                {
                    result.PeakDeg = reading.DeltaDeg;
                    result.BonePath = reading.BonePath;
                }
            }
            return result;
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
            var bones = _boundBones[side];
            (bones[channelA], bones[channelB]) = (bones[channelB], bones[channelA]);
            var paths = _boundPaths[side];
            (paths[channelA], paths[channelB]) = (paths[channelB], paths[channelA]);
        }

        private void ApplySide(HandSide side)
        {
            HandRigDriver driver = Driver(side);
            if (driver == null) return;

            float[] controls = (float[])_baseline.Clone();
            for (int c = 0; c < FlexionChannelCount; c++)
                controls[FlexionControlIndices[c]] = Mathf.Clamp01(Flex(side, c));
            driver.SetControls(controls);
        }
    }
}
