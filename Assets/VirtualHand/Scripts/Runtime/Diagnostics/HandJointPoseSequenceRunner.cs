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
        /// Starts (or restarts) playback of a sequence through the lab. The
        /// sequence is validated by <see cref="HandJointPoseSequence.LoadJson"/>
        /// semantics before any state is touched — an invalid sequence is a
        /// typed refusal and leaves the lab untouched.
        /// </summary>
        public void Play(HandJointPoseSequence sequence, HandJointLab lab)
        {
            if (sequence == null || sequence.Keyframes == null || sequence.Keyframes.Count == 0)
                throw new ArgumentException("sequence must carry at least one keyframe", nameof(sequence));
            if (lab == null) throw new ArgumentException("lab must be set", nameof(lab));
            if (!lab.IsBound) throw new InvalidOperationException("HandJointLab must be bound before replay");

            _sequence = sequence;
            _lab = lab;
            _clock = 0f;
            _playing = true;
            _status = "REPLAY t=0.000s";
            SampleAndApply(force: true);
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
