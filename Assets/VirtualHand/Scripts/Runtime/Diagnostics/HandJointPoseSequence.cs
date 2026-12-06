// Task-owned GLM-H02-108 r1: a user-authored BILATERAL pose sequence for the
// HandJointLab diagnostics scene. Forty ordered controls (20 per hand) per
// keyframe with monotonic timestamps and an explicit provenance source. The
// JSON contract is versioned (JsonUtility, the project's serialization
// convention); malformed input is REJECTED, never partially loaded. Playback
// is a piecewise bounded interpolation between keyframes — no new kinematics
// and no second rig driver (replay goes through the lab's existing ApplyPose
// path).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Diagnostics
{
    /// <summary>Provenance of a captured sequence (spec data_contract).</summary>
    public enum PoseSequenceSource
    {
        Manual = 0,
        Replay = 1,
        ModelPrediction = 2,
        Assistance = 3,
        FinalOutput = 4,
    }

    /// <summary>
    /// One bilateral keyframe: 20 controls per hand + a monotonic timestamp.
    /// </summary>
    [Serializable]
    public sealed class HandPoseKeyframe
    {
        /// <summary>Keyframe time in seconds (strictly increasing).</summary>
        public float t;
        /// <summary>20 controls, left hand, finite and within 0..1.</summary>
        public float[] left;
        /// <summary>20 controls, right hand, finite and within 0..1.</summary>
        public float[] right;
    }

    /// <summary>
    /// A versioned bilateral pose sequence with typed validation. A save/load
    /// round trip is byte-stable (JsonUtility fixed field order, invariant
    /// number formatting) and a failed load never mutates the target.
    /// </summary>
    [Serializable]
    public sealed class HandJointPoseSequence
    {
        public const int CurrentVersion = 1;
        public const int ControlsPerSide = 20;
        public const int ControlsPerKeyframe = ControlsPerSide * 2;

        /// <summary>JSON contract version (serialized).</summary>
        public int version = CurrentVersion;
        /// <summary>Provenance source name (serialized).</summary>
        public string source = PoseSequenceSource.Manual.ToString();
        /// <summary>The ordered keyframes (serialized).</summary>
        public List<HandPoseKeyframe> keyframes = new List<HandPoseKeyframe>();

        public int Version => version;
        public PoseSequenceSource Source =>
            Enum.TryParse(source, ignoreCase: true, out PoseSequenceSource parsed)
                ? parsed : PoseSequenceSource.Manual;
        public IReadOnlyList<HandPoseKeyframe> Keyframes => keyframes;

        /// <summary>Explicitly sets the provenance source of the sequence.</summary>
        public void SetSource(PoseSequenceSource value) => source = value.ToString();

        /// <summary>
        /// Appends a keyframe. The timestamp must be strictly greater than the
        /// last stored frame's timestamp (monotonic order); every control must
        /// be finite and within 0..1. Typed refusal, no partial mutation.
        /// </summary>
        public void AddKeyframe(float timeSeconds, float[] leftControls, float[] rightControls)
        {
            ValidateControls(leftControls, nameof(leftControls));
            ValidateControls(rightControls, nameof(rightControls));
            if (float.IsNaN(timeSeconds) || float.IsInfinity(timeSeconds) || timeSeconds < 0f)
                throw new ArgumentException("keyframe time must be a finite non-negative number of seconds", nameof(timeSeconds));
            if (keyframes.Count > 0 && timeSeconds <= keyframes[keyframes.Count - 1].t)
                throw new ArgumentException(
                    "keyframe timestamps must be strictly increasing (last was " +
                    keyframes[keyframes.Count - 1].t.ToString("F4", System.Globalization.CultureInfo.InvariantCulture) + "s)",
                    nameof(timeSeconds));

            var frame = new HandPoseKeyframe { t = timeSeconds };
            frame.left = (float[])leftControls.Clone();
            frame.right = (float[])rightControls.Clone();
            keyframes.Add(frame);
        }

        /// <summary>Removes every keyframe (the source label is kept).</summary>
        public void Clear() => keyframes.Clear();

        static void ValidateControls(float[] controls, string name)
        {
            if (controls == null || controls.Length != ControlsPerSide)
                throw new ArgumentException(name + " must carry exactly " + ControlsPerSide + " controls", name);
            for (int i = 0; i < controls.Length; i++)
            {
                if (float.IsNaN(controls[i]) || float.IsInfinity(controls[i]))
                    throw new ArgumentException(name + "[" + i + "] must be finite", name);
                if (controls[i] < 0f || controls[i] > 1f)
                    throw new ArgumentException(name + "[" + i + "] must be within the frozen 0..1 range", name);
            }
        }

        /// <summary>
        /// Serializes the sequence to deterministic versioned JSON (JsonUtility,
        /// the project's serialization convention).
        /// </summary>
        public string SaveJson() => JsonUtility.ToJson(this, prettyPrint: true);

        /// <summary>
        /// Parses versioned JSON (as produced by SaveJson). Unknown versions,
        /// missing side data, non-monotonic timestamps and out-of-range or
        /// non-finite controls are typed refusals — the returned sequence is
        /// null on any failure.
        /// </summary>
        /// <summary>
        /// r4 (review hour09): ONE provenance/version gate shared by
        /// LoadJson AND the in-memory Play path — a program-constructed
        /// sequence must pass the same contract JSON does. The source must
        /// be the EXPLICIT NAME of a whitelisted PoseSequenceSource value:
        /// Enum.TryParse accepts "2", "+2", " 2" and "MANUAL" spellings
        /// that never were written labels, so the check is a strict
        /// name round-trip instead.
        /// </summary>
        public static void ValidateProvenance(int version, string source,
            string context)
        {
            if (version != CurrentVersion)
                throw new ArgumentException(
                    "unknown sequence version " + version + " (expected " +
                    CurrentVersion + ")", context);
            if (string.IsNullOrEmpty(source) ||
                !Enum.TryParse(source, ignoreCase: false,
                    out PoseSequenceSource parsed) ||
                !string.Equals(parsed.ToString(), source,
                    StringComparison.Ordinal))
                throw new ArgumentException(
                    "provenance source must be an explicit whitelisted " +
                    "label (Manual/Replay/ModelPrediction/Assistance/" +
                    "FinalOutput), got '" + source + "'", context);
        }

        public static HandJointPoseSequence LoadJson(string json)
        {
            if (string.IsNullOrEmpty(json))
                throw new ArgumentException("json must be non-empty", nameof(json));

            var parsed = JsonUtility.FromJson<HandJointPoseSequence>(json);
            if (parsed == null)
                throw new ArgumentException("json must decode to a pose sequence", nameof(json));
            if (parsed.version != CurrentVersion)
                throw new ArgumentException(
                    "unknown sequence version " + parsed.version + " (expected " + CurrentVersion + ")",
                    nameof(json));
            ValidateProvenance(parsed.version, parsed.source, nameof(json));
            if (parsed.keyframes == null || parsed.keyframes.Count == 0)
                throw new ArgumentException("json must carry a non-empty keyframes array", nameof(json));

            float lastTime = -1f;
            for (int k = 0; k < parsed.keyframes.Count; k++)
            {
                var frame = parsed.keyframes[k];
                if (frame == null)
                    throw new ArgumentException("keyframe " + k + " must be an object", nameof(json));
                if (float.IsNaN(frame.t) || float.IsInfinity(frame.t) || frame.t < 0f)
                    throw new ArgumentException("keyframe " + k + " carries an invalid timestamp", nameof(json));
                if (frame.t <= lastTime)
                    throw new ArgumentException("keyframe " + k + " timestamps must be strictly increasing", nameof(json));
                lastTime = frame.t;
                ValidateControls(frame.left, "keyframe " + k + " left");
                ValidateControls(frame.right, "keyframe " + k + " right");
            }
            return parsed;
        }
    }
}
