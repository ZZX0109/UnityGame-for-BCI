// Task-owned GLM-H02-108 r1: deterministic playback of a user-authored
// bilateral pose sequence through the HandJointLab's EXISTING authorized
// ApplyPose path. The runner is a pure interpolation clock: it never writes
// bones directly, never instantiates a second rig driver, and stops cleanly
// (holding the last valid frame) at the end of the sequence or on an external
// stop/reset. Source labels stay visible: MANUAL while capturing, REPLAY
// while driving.
using System;
using UnityEngine;

namespace Neuralife.VirtualHand.Diagnostics
{
    /// <summary>
    /// Drives a <see cref="HandJointPoseSequence"/> through one
    /// <see cref="HandJointLab"/>: piecewise linear interpolation between the
    /// keyframes' 20+20 controls, sampled at the lab's fixed update.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HandJointPoseSequenceRunner : MonoBehaviour
    {
        HandJointLab _lab;
        HandJointPoseSequence _sequence;
        float _clock;
        bool _playing;
        string _status = "idle";

        /// <summary>True between Play() and Stop()/sequence end.</summary>
        public bool IsPlaying => _playing;

        /// <summary>Current playback clock in seconds.</summary>
        public float ElapsedSeconds => _clock;

        /// <summary>The sequence being played (or null).</summary>
        public HandJointPoseSequence Sequence => _sequence;

        /// <summary>Human-readable last-event line for the lab UI.</summary>
        public string Status => _status;

        /// <summary>
        /// Starts (or restarts) playback of a sequence through the lab.
        /// r3 (review hour08): the runner validates the FULL sequence first
        /// (same rules LoadJson enforces: finite non-negative strictly
        /// increasing timestamps, exactly 20 finite 0..1 controls per side)
        /// and then plays a DEEP COPY — the mutable input can be modified
        /// afterwards without affecting playback, and a mid-replay exception
        /// can no longer leave one hand written and the other untouched.
        /// An invalid sequence is a typed refusal and leaves the lab
        /// untouched.
        /// </summary>
        public void Play(HandJointPoseSequence sequence, HandJointLab lab)
        {
            if (sequence == null || sequence.Keyframes == null || sequence.Keyframes.Count == 0)
                throw new ArgumentException("sequence must carry at least one keyframe", nameof(sequence));
            if (lab == null) throw new ArgumentException("lab must be set", nameof(lab));
            // r4 (review hour09): the LoadJson provenance/version contract
            // applies to IN-MEMORY sequences too — a program-constructed
            // sequence with an unknown version or a pseudo-source such as
            // "DEVICE" or "+2" must not bypass LoadJson's refusal by
            // calling Play directly.
            HandJointPoseSequence.ValidateProvenance(
                sequence.Version, sequence.source, nameof(sequence));
            // r3: sequence validation happens BEFORE the bind check so a
            // malicious sequence is refused on its own merits (and the lab is
            // untouched either way).
            ValidateSequence(sequence, nameof(sequence));
            if (!lab.IsBound) throw new InvalidOperationException("HandJointLab must be bound before replay");

            _sequence = Snapshot(sequence);
            _lab = lab;
            _clock = 0f;
            _playing = true;
            _status = "REPLAY t=0.000s";
            SampleAndApply(force: true);
        }

        /// <summary>
        /// r3: full LoadJson-equivalent validation of an in-memory sequence
        /// (a malicious caller can inject anything through the mutable
        /// properties; Play refuses before touching the lab).
        /// </summary>
        static void ValidateSequence(HandJointPoseSequence sequence, string name)
        {
            float lastTime = -1f;
            for (int k = 0; k < sequence.Keyframes.Count; k++)
            {
                var frame = sequence.Keyframes[k];
                if (frame == null)
                    throw new ArgumentException(
                        name + " keyframe " + k + " must be an object", name);
                if (float.IsNaN(frame.t) || float.IsInfinity(frame.t) || frame.t < 0f)
                    throw new ArgumentException(
                        name + " keyframe " + k + " carries an invalid timestamp", name);
                if (k > 0 && frame.t <= lastTime)
                    throw new ArgumentException(
                        name + " keyframe " + k + " timestamps must be strictly increasing", name);
                lastTime = frame.t;
                ValidateSide(frame.left, name + " keyframe " + k + " left");
                ValidateSide(frame.right, name + " keyframe " + k + " right");
            }
        }

        static void ValidateSide(float[] controls, string name)
        {
            if (controls == null || controls.Length != HandJointPoseSequence.ControlsPerSide)
                throw new ArgumentException(
                    name + " must carry exactly " +
                    HandJointPoseSequence.ControlsPerSide + " controls", name);
            for (int i = 0; i < controls.Length; i++)
            {
                if (float.IsNaN(controls[i]) || float.IsInfinity(controls[i]))
                    throw new ArgumentException(name + "[" + i + "] must be finite", name);
                if (controls[i] < 0f || controls[i] > 1f)
                    throw new ArgumentException(
                        name + "[" + i + "] must be within the frozen 0..1 range", name);
            }
        }

        /// <summary>r3: deep copy — later mutations of the input are inert.</summary>
        static HandJointPoseSequence Snapshot(HandJointPoseSequence sequence)
        {
            var copy = new HandJointPoseSequence
            {
                version = sequence.Version,
                source = sequence.source
            };
            foreach (var frame in sequence.Keyframes)
                copy.keyframes.Add(new HandPoseKeyframe
                {
                    t = frame.t,
                    left = (float[])frame.left.Clone(),
                    right = (float[])frame.right.Clone(),
                });
            return copy;
        }

        /// <summary>
        /// Records the lab's CURRENT bilateral pose as a new keyframe at the
        /// given time (the MANUAL capture path of the lab UI).
        /// </summary>
        public void CaptureCurrentPose(HandJointPoseSequence sequence, float timeSeconds, HandJointLab lab)
        {
            if (sequence == null) throw new ArgumentException("sequence must be set", nameof(sequence));
            if (lab == null) throw new ArgumentException("lab must be set", nameof(lab));
            var left = new float[HandJointPoseSequence.ControlsPerSide];
            var right = new float[HandJointPoseSequence.ControlsPerSide];
            for (int c = 0; c < HandJointPoseSequence.ControlsPerSide; c++)
            {
                left[c] = lab.GetControl(HandSide.Left, c);
                right[c] = lab.GetControl(HandSide.Right, c);
            }
            sequence.AddKeyframe(timeSeconds, left, right);
            _status = "MANUAL captured t=" + timeSeconds.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + "s";
        }

        /// <summary>Stops playback; the lab keeps the last applied frame.</summary>
        public void Stop()
        {
            if (_playing) _status = "stopped at t=" + _clock.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + "s";
            _playing = false;
        }

        /// <summary>
        /// Stops playback and clears the runner's binding (the lab's controls
        /// are only reset by the lab's own explicit reset path).
        /// </summary>
        public void Reset()
        {
            _playing = false;
            _sequence = null;
            _clock = 0f;
            _status = "idle";
        }

        /// <summary>
        /// Deterministic sample: the control vector at a given timestamp of
        /// the current sequence (used by tests and the fixed update alike).
        /// </summary>
        public void SampleAt(float timeSeconds, float[] intoLeft, float[] intoRight)
        {
            var frames = _sequence.Keyframes;
            if (frames.Count == 0)
                throw new InvalidOperationException("no sequence loaded");

            if (timeSeconds <= frames[0].t)
            {
                Copy(frames[0], intoLeft, intoRight);
                return;
            }
            var last = frames[frames.Count - 1];
            if (timeSeconds >= last.t)
            {
                Copy(last, intoLeft, intoRight);
                return;
            }

            int hi = 1;
            while (hi < frames.Count && frames[hi].t < timeSeconds) hi++;
            var a = frames[hi - 1];
            var b = frames[hi];
            float span = b.t - a.t;
            float phase = span > 1e-6f ? (timeSeconds - a.t) / span : 0f;
            Blend(a, b, phase, intoLeft, intoRight);
        }

        /// <summary>Out-parameter variant used by tests and tooling.</summary>
        public void SampleAt(float timeSeconds, out float[] intoLeft, out float[] intoRight)
        {
            intoLeft = new float[HandJointPoseSequence.ControlsPerSide];
            intoRight = new float[HandJointPoseSequence.ControlsPerSide];
            SampleAt(timeSeconds, intoLeft, intoRight);
        }

        static void Copy(HandPoseKeyframe frame, float[] intoLeft, float[] intoRight)
        {
            Array.Copy(frame.left, intoLeft, frame.left.Length);
            Array.Copy(frame.right, intoRight, frame.right.Length);
        }

        static void Blend(HandPoseKeyframe a, HandPoseKeyframe b, float phase,
            float[] intoLeft, float[] intoRight)
        {
            for (int i = 0; i < a.left.Length; i++)
            {
                intoLeft[i] = Mathf.LerpUnclamped(a.left[i], b.left[i], phase);
                intoRight[i] = Mathf.LerpUnclamped(a.right[i], b.right[i], phase);
            }
        }

        void Update()
        {
            if (!_playing || _sequence == null || _lab == null) return;
            _clock += Time.unscaledDeltaTime;
            var frames = _sequence.Keyframes;
            if (_clock >= frames[frames.Count - 1].t)
            {
                _clock = frames[frames.Count - 1].t;
                SampleAndApply(force: true);
                _playing = false;
                _status = "REPLAY complete at t=" + _clock.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + "s";
                return;
            }
            SampleAndApply(force: false);
        }

        void SampleAndApply(bool force)
        {
            var left = new float[HandJointPoseSequence.ControlsPerSide];
            var right = new float[HandJointPoseSequence.ControlsPerSide];
            SampleAt(_clock, left, right);
            // The ONE authorized lab path — no direct bone writes here.
            _lab.ApplyPose(HandSide.Left, left);
            _lab.ApplyPose(HandSide.Right, right);
            if (force)
                _status = "REPLAY t=" + _clock.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + "s";
        }
    }
}
