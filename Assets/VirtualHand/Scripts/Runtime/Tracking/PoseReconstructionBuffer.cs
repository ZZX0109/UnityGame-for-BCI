using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H04-021: deterministic per-hand pose reconstruction buffer.
    /// Preserves the H18 provenance lattice (has_pose / valid / measured /
    /// provenance stay SEPARATE booleans/labels — loss never relabels data)
    /// across partial tracking loss: fresh samples are pushed with their
    /// declared provenance, and <c>Snapshot</c> replays the last valid pose
    /// for every joint with an EXPLICIT provenance label of where each value
    /// came from. Nothing is interpolated, extrapolated or fabricated: a
    /// joint without a previously valid sample stays has_pose=false.
    /// Segments (<c>ResetSegment</c>) model a declared source switch — the
    /// buffer keeps the last held poses readable but marks the next snapshot
    /// as a new segment, so consumers can restart their own state.
    /// </summary>
    public sealed class PoseReconstructionBuffer
    {
        /// <summary>Provenance of a replayed sample — never conflated with measured.</summary>
        public enum SampleOrigin
        {
            /// <summary>No sample has ever been valid for this joint in the segment.</summary>
            NeverValid = 0,

            /// <summary>Replayed from the last valid sample of the CURRENT segment.</summary>
            HeldCurrentSegment = 1,

            /// <summary>Replayed from the last valid sample of the PREVIOUS segment (across a declared switch).</summary>
            HeldPreviousSegment = 2,

            /// <summary>The sample came fresh in this push (not a replay).</summary>
            Fresh = 3,
        }

        /// <summary>One reconstructed joint: pose + the full provenance lattice.</summary>
        public struct ReconstructedJoint
        {
            public bool HasPose;
            public bool Valid;
            public bool Measured;
            /// <summary>The provenance label the SOURCE declared for this pose when it was pushed.</summary>
            public string Provenance;
            public SampleOrigin Origin;
            public Pose Pose;
            public double Timestamp;
            /// <summary>
            /// r4: epoch of the snapshot's side at Snapshot() time (frame-level,
            /// identical across all 26 joints of one snapshot). 0 until a push.
            /// </summary>
            public int FrameSegment;
            /// <summary>
            /// r4: sequence of the side's latest push at Snapshot() time —
            /// the SNAPSHOT's ingress identity, carried in the array itself.
            /// 0 until a push (admission legacy behaviour).
            /// </summary>
            public ulong FrameSequence;
        }

        /// <summary>One pushed sample for a joint.</summary>
        struct Sample
        {
            public Pose Pose;
            public double Timestamp;
            public bool Valid;
            public bool Measured;
            public string Provenance;
            public ulong Sequence;
        }

        const int JointCount = 26;

        // last valid (valid=true) sample per joint per side — the replay source
        readonly Sample[,] _lastValid = new Sample[2, JointCount];
        readonly bool[] _hasLastValid = new bool[2];
        // the freshest pushed sample per joint per side (valid or not)
        readonly Sample[,] _freshest = new Sample[2, JointCount];
        readonly bool[] _hasFreshest = new bool[2];

        int _segment;
        ulong _lastSequence;

        /// <summary>Current segment index (increments on every ResetSegment).</summary>
        public int Segment => _segment;

        /// <summary>
        /// SeatedHandSide is Unspecified=0/Left=1/Right=2 — map to a dense
        /// 0=Left/1=Right storage index; Unspecified is refused upstream by
        /// the null/length checks and here by a hard failure.
        /// </summary>
        static int SideIndex(SeatedHandSide side)
        {
            switch (side)
            {
                case SeatedHandSide.Left: return 0;
                case SeatedHandSide.Right: return 1;
                default:
                    throw new ArgumentException($"side must be Left or Right, got {side}", nameof(side));
            }
        }

        /// <summary>
        /// Push one side's samples (exactly 26, indexed by official id minus
        /// one). The event's sequence defines order; a stale or duplicate
        /// sequence is refused and the buffer is untouched. Samples with
        /// valid=true update the replay source for their joint; invalid
        /// samples only update what Snapshot reports as fresh.
        /// </summary>
        public bool Push(SeatedHandSide side, TrackedJointSample[] samples, double timestamp,
            string provenance, ulong sequence, bool measured)
        {
            if (samples == null || samples.Length != JointCount)
            {
                Debug.Log($"[PoseReconstructionBuffer] push refused: expected {JointCount} samples, got {(samples == null ? "null" : samples.Length.ToString())}");
                return false;
            }
            if (sequence <= _lastSequence && _lastSequence > 0)
            {
                Debug.Log($"[PoseReconstructionBuffer] push refused: stale sequence {sequence} (watermark {_lastSequence})");
                return false;
            }
            _lastSequence = sequence;

            int s = SideIndex(side);
            for (int i = 0; i < JointCount; i++)
            {
                var sample = new Sample
                {
                    Pose = samples[i].Pose,
                    Timestamp = timestamp,
                    Valid = samples[i].IsValid,
                    Measured = measured,
                    Provenance = provenance ?? string.Empty,
                    Sequence = sequence,
                };
                _freshest[s, i] = sample;
                _hasFreshest[s] = true;
                if (sample.Valid)
                {
                    _lastValid[s, i] = sample;   // the replay source: only valid samples qualify
                    _hasLastValid[s] = true;
                }
            }
            return true;
        }

        /// <summary>
        /// Reconstruct the side's pose view: for every joint, the last VALID
        /// sample of the current segment (falling back across a segment
        /// boundary), with has_pose/valid/measured/provenance preserved and
        /// the origin labelled. Deterministic: the same buffer state always
        /// yields the same snapshot.
        /// </summary>
        public ReconstructedJoint[] Snapshot(SeatedHandSide side)
        {
            int s = SideIndex(side);
            // r4: the SNAPSHOT carries its own ingress identity — the side's
            // latest push at Snapshot() time. A later push does not rewrite
            // earlier snapshot arrays, so identity is consumed from the
            // array content, not the buffer's current state.
            ulong frameSequence = _hasFreshest[s] ? _freshest[s, 0].Sequence : 0ul;
            int frameSegment = _segment;
            var result = new ReconstructedJoint[JointCount];
            for (int i = 0; i < JointCount; i++)
            {
                var r = new ReconstructedJoint
                {
                    FrameSegment = frameSegment,
                    FrameSequence = frameSequence,
                };
                if (_hasLastValid[s] && _lastValid[s, i].Sequence != 0)
                {
                    var src = _lastValid[s, i];
                    r.HasPose = true;
                    r.Valid = true;
                    r.Measured = src.Measured;
                    r.Provenance = src.Provenance;
                    r.Pose = src.Pose;
                    r.Timestamp = src.Timestamp;
                    // r3 review: a joint whose replay source IS this side's
                    // latest push (of the CURRENT segment) is FRESH, not
                    // held — without the distinction stale/predicted poses
                    // could drive engine-collision contact downstream. A
                    // cross-segment replay is NEVER fresh, even when it is
                    // still the newest push.
                    bool previousSegment = src.Sequence <= _segmentStartSequence && _segment > 0;
                    r.Origin = !previousSegment && _hasFreshest[s] && _freshest[s, i].Sequence == src.Sequence
                        ? SampleOrigin.Fresh
                        : previousSegment
                            ? SampleOrigin.HeldPreviousSegment
                            : SampleOrigin.HeldCurrentSegment;
                }
                else
                {
                    r.HasPose = false;
                    r.Valid = false;
                    r.Measured = false;
                    r.Provenance = string.Empty;
                    r.Origin = SampleOrigin.NeverValid;
                }
                result[i] = r;
            }
            return result;
        }

        ulong _segmentStartSequence;

        /// <summary>
        /// Declare a segment boundary (a declared source switch). Held poses
        /// remain readable (labelled HeldPreviousSegment) so consumers keep
        /// their last trusted state, but the segment index advances.
        /// </summary>
        public void ResetSegment()
        {
            _segment++;
            _segmentStartSequence = _lastSequence;
        }
    }
}
