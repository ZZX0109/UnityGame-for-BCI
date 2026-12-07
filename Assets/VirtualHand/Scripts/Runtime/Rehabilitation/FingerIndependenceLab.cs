using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Rehabilitation
{
    /// <summary>
    /// GLM-H17-128: a user-operable per-finger spillover evaluator for the
    /// saved hand exercise. The user selects a TARGET finger and an
    /// independence goal; the lab drives that finger's channel from the
    /// actual baseline, then reads the REAL Elena bone response of the
    /// target and every non-target finger via HandJointLab.ReadDrivenJoint
    /// (baseline-relative local-bone degrees — command echo is not part of
    /// the metric). The report separates:
    ///   - target response (degrees the target finger's bone moved), and
    ///   - spillover (degrees a NON-target finger's bone moved),
    /// classified against the goal: Independent (spillover must stay in
    /// the noise band), NaturalCoupling (spillover is expected and
    /// reported, not a failure). Wrong-side motion, command echo and
    /// unavailable bones are never scored as target response.
    /// </summary>
    public sealed class FingerIndependenceLab : MonoBehaviour
    {
        /// <summary>Independence goal for one measurement window.</summary>
        public enum IndependenceGoal
        {
            Independent = 0,
            NaturalCoupling = 1,
        }

        [Tooltip("The accepted bilateral diagnostic lab (single control writer).")]
        public HandJointLab lab;

        /// <summary>Spillover degrees tolerated in the Independent goal
        /// (bone noise + solver residue). Configurable per exercise.</summary>
        public float spilloverToleranceDeg = 2f;

        /// <summary>Degrees the TARGET bone must move for the sample to
        /// count as a real response (below this the channel barely
        /// commanded anything).</summary>
        public float targetResponseFloorDeg = 5f;

        /// <summary>Which fingers a user may select (the four non-thumb
        /// fingers; the thumb convention is a separate exercise).</summary>
        static readonly string[] FingerNames = { "index", "middle", "ring", "little" };

        public IReadOnlyList<string> FingerNamesAvailable => FingerNames;

        /// <summary>Result of one completed measurement window.</summary>
        public sealed class SpilloverReport
        {
            public HandSide Side;
            public string TargetFinger;
            public IndependenceGoal Goal;
            public int TargetChannel;
            public float TargetResponseDeg;
            public float MaxSpilloverDeg;
            public string MaxSpilloverFinger;
            public bool GoalMet;
            public bool UsedWrongSideData;
        }

        /// <summary>Flexion channel triplets (MCP/PIP/DIP) per finger —
        /// 0..14 indices as taken by HandJointLab.ReadDrivenJoint /
        /// SetFlexionControl (control indices 4/5/6, 8/9/10, 12/13/14 and
        /// 16/17/18; the thumb block 0..2 and the spread channels are a
        /// separate exercise).</summary>
        static readonly Dictionary<string, int[]> FingerChannels =
            new Dictionary<string, int[]>(StringComparer.Ordinal)
            {
                { "index", new[] { 3, 4, 5 } },
                { "middle", new[] { 6, 7, 8 } },
                { "ring", new[] { 9, 10, 11 } },
                { "little", new[] { 12, 13, 14 } },
            };

        /// <summary>Last refusal, for the scene UI and tests. Empty = none.</summary>
        public string LastRefusal { get; private set; } = string.Empty;

        /// <summary>
        /// Runs one measurement window: sweeps the TARGET finger's
        /// channels through a curl while sampling every non-target
        /// finger's REAL bone response, then classifies the spillover
        /// against the goal. Returns null when the request cannot be
        /// measured (unknown finger, unbound lab, missing bones).
        /// </summary>
        public SpilloverReport EvaluateSpillover(HandSide side,
            string targetFinger, IndependenceGoal goal)
        {
            if (lab == null || !lab.IsBound)
            {
                LastRefusal = "lab-not-bound";
                return null;
            }
            if (string.IsNullOrWhiteSpace(targetFinger) ||
                !FingerChannels.TryGetValue(
                    targetFinger.Trim().ToLowerInvariant(),
                    out var targetChannels))
            {
                LastRefusal = "unknown-finger " + targetFinger;
                return null;
            }
            if (side != HandSide.Left && side != HandSide.Right)
            {
                LastRefusal = "invalid-side " + side;
                return null;
            }

            // the OPPOSITE hand's bones must NOT move while we measure —
            // any opposite-hand motion is recorded and disqualifies the
            // sample from being target response (never scored)
            var opposite = side == HandSide.Left ? HandSide.Right : HandSide.Left;
            var oppositeBefore = SnapshotFingerResponse(opposite, targetChannels);

            lab.ResetControls(side);
            var targetBefore = SnapshotFingerResponse(side, targetChannels);
            var nonTargetsBefore = SnapshotAllNonTargets(side, targetFinger);

            // sweep: full curl of the target finger only
            foreach (int channel in targetChannels)
                lab.SetFlexionControl(side, channel, 1f);
            var targetAfter = SnapshotFingerResponse(side, targetChannels);
            var nonTargetsAfter = SnapshotAllNonTargets(side, targetFinger);
            lab.ResetControls(side);

            float targetResponse = Mathf.Max(
                Mathf.Abs(targetAfter.minDeg - targetBefore.minDeg),
                Mathf.Abs(targetAfter.maxDeg - targetBefore.maxDeg));
            float maxSpillover = 0f;
            string maxSpilloverFinger = string.Empty;
            foreach (var kv in nonTargetsAfter)
            {
                float delta = Mathf.Abs(
                    nonTargetsBefore[kv.Key].maxDeg - kv.Value.maxDeg);
                if (delta > maxSpillover)
                {
                    maxSpillover = delta;
                    maxSpilloverFinger = kv.Key;
                }
            }

            // the OPPOSITE hand must not have moved at all during the
            // window: a mirrored or second-writer echo is not target data
            var oppositeAfter = SnapshotFingerResponse(opposite, targetChannels);
            bool oppositeMoved =
                Mathf.Abs(oppositeBefore.minDeg - oppositeAfter.minDeg) > 0.01f ||
                Mathf.Abs(oppositeBefore.maxDeg - oppositeAfter.maxDeg) > 0.01f;
            if (oppositeMoved)
            {
                LastRefusal = "opposite-hand-moved-during-window";
                return null;
            }

            bool goalMet = goal == IndependenceGoal.NaturalCoupling ||
                           maxSpillover <= spilloverToleranceDeg;
            if (targetResponse < targetResponseFloorDeg)
            {
                LastRefusal = "target-response-below-floor " +
                    targetResponse.ToString("0.000", System.Globalization
                        .CultureInfo.InvariantCulture) + " deg";
                return null;
            }

            LastRefusal = string.Empty;
            return new SpilloverReport
            {
                Side = side,
                TargetFinger = targetFinger,
                Goal = goal,
                TargetChannel = targetChannels[0],
                TargetResponseDeg = targetResponse,
                MaxSpilloverDeg = maxSpillover,
                MaxSpilloverFinger = maxSpilloverFinger,
                GoalMet = goalMet,
                UsedWrongSideData = false,
            };

            Dictionary<string, (float minDeg, float maxDeg)>
                SnapshotAllNonTargets(HandSide s, string excludeFinger)
            {
                var d = new Dictionary<string, (float minDeg, float maxDeg)>();
                foreach (var kv in FingerChannels)
                {
                    if (kv.Key == excludeFinger) continue;
                    d[kv.Key] = SnapshotFingerResponse(s, kv.Value);
                }
                return d;
            }

            (float minDeg, float maxDeg)
                SnapshotFingerResponse(HandSide s, int[] channels)
            {
                float min = float.MaxValue;
                float max = float.MinValue;
                foreach (int channel in channels)
                {
                    var reading = lab.ReadDrivenJoint(s, channel);
                    if (!reading.Valid) continue;
                    float deg = reading.DeltaDeg;
                    if (deg < min) min = deg;
                    if (deg > max) max = deg;
                }
                if (min == float.MaxValue) min = 0f;
                if (max == float.MinValue) max = 0f;
                return (min, max);
            }
        }
    }
}
