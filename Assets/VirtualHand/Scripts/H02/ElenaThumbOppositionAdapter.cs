// GLM-H02-104: real Elena bilateral thumb-opposition adapter. Resolves
// the ACTUAL thumb chain (thumb_01/02/03) and the four fingertip
// transforms (index/middle/ring/pinky _03) from the accepted
// ElenaNativeRigProfile mapping on the real Elena L/R prefabs, then
// emits a BOUNDED 20-channel proposal through the existing input path
// (the same 20-channel contract the accepted H05-102 IK consumes). The
// synthetic GLMH02104Runtime reference stays untouched as historical
// code; no synthetic length is used as truth. A missing or unreachable
// bone is a TYPED UNSUPPORTED, never a fabricated pose.
//
// r5 scope note (v2 spec): the CMC joint has no dedicated DOF in the
// accepted contract — the adapter drives ONLY the channels that exist
// (finger curl/spread of the 20-channel layout) and never invents a CMC
// degree of freedom.
using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.H02;

namespace Neuralife.VirtualHand.H02
{
    /// <summary>Typed outcome for one side's proposal attempt.</summary>
    public enum ElenaOppositionOutcome
    {
        Ok = 0,
        UnsupportedProfileMissing = 1,
        UnsupportedBoneMissing = 2,
        NonFiniteTarget = 3,
        OutOfReach = 4,
        ChannelCannotReachTarget = 5,
    }

    /// <summary>
    /// A bounded 20-channel proposal for one hand plus its diagnostic
    /// residual (world metres between the driven thumb tip and its
    /// opposition target). Controls follow the accepted channel layout:
    /// finger-major [index,middle,ring,pinky] x [curl0,curl1,curl2,spread]
    /// + thumb block, normalized 0..1 (ROM-bounded).
    /// </summary>
    public sealed class ElenaOppositionProposal
    {
        public ElenaOppositionOutcome Outcome;
        public string Reason;
        public float[] Controls;          // 20 channels, finite, 0..1
        public float ThumbTargetResidualM; // post-drive residual (diagnostic)
        // r7: the solver's predicted post-sweep residual (the driver's own
        // alignment math applied to the live rig) — the test asserts the
        // routed drive matches this prediction.
        public float PredictedPostSweepResidualM;
        public List<string> ResolvedBones = new List<string>();
    }

    public sealed class ElenaThumbOppositionAdapter
    {
        readonly ElenaNativeRigProfile _profile;
        readonly Transform _rigRoot;
        readonly string _side;

        /// <summary>
        /// r10 (review r9): "Ok" demands GENUINE arrival — the predicted
        /// post-sweep thumb-tip residual must satisfy the project's
        /// 15 mm distal-pad contact-calibration tolerance. Approach-only
        /// targets are refused typed, never claimed as opposition.
        /// </summary>
        public const float ContactThresholdM = 0.015f;

        Transform _thumb01, _thumb02, _thumb03;
        readonly Transform[] _fingertips = new Transform[4];
        readonly string[] _fingerNames = { "index", "middle", "ring", "pinky" };
        readonly Dictionary<string, Transform> _leaves =
            new Dictionary<string, Transform>();

        public ElenaThumbOppositionAdapter(ElenaNativeRigProfile profile,
            Transform rigRoot, string side)
        {
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            _rigRoot = rigRoot != null
                ? rigRoot
                : throw new ArgumentNullException(nameof(rigRoot));
            if (side != "L" && side != "R")
                throw new ArgumentException("side must be L or R", nameof(side));
            _side = side;
        }

        /// <summary>
        /// Resolves the real transforms. Returns typed UNSUPPORTED when a
        /// required bone is absent from the profile or the prefab instance
        /// (asset evidence: the resolved-bones list records what WAS found).
        /// </summary>
        public ElenaOppositionProposal Resolve()
        {
            var proposal = new ElenaOppositionProposal();
            if (_profile.bones == null || _profile.bones.Length == 0)
            {
                proposal.Outcome = ElenaOppositionOutcome.UnsupportedProfileMissing;
                proposal.Reason = "profile declares no bones";
                return proposal;
            }

            // leaf-name lookup over the actual prefab instance (cached so
            // the r7 solver can resolve the opposition kinematics)
            _leaves.Clear();
            CollectLeaves(_rigRoot, _leaves);
            var leafToTransform = _leaves;

            Transform ResolveLeaf(string leaf)
            {
                if (leafToTransform.TryGetValue(leaf, out var t))
                {
                    proposal.ResolvedBones.Add(leaf);
                    return t;
                }
                return null;
            }

            // r5: per-side assets renumber the FBX suffix, and the LEFT
            // prefab instance is an R-GLB shell that still carries .R bone
            // names — so the lookup tries the declared side first, then the
            // opposite suffix, keeping the CHAIN names as the contract.
            string sideSuffix = "." + _side;
            string oppositeSuffix = _side == "R" ? ".L" : ".R";
            _thumb01 = ResolveByChain(leafToTransform, "thumb_01", sideSuffix,
                oppositeSuffix, proposal);
            _thumb02 = ResolveByChain(leafToTransform, "thumb_02", sideSuffix,
                oppositeSuffix, proposal);
            _thumb03 = ResolveByChain(leafToTransform, "thumb_03", sideSuffix,
                oppositeSuffix, proposal);
            for (int i = 0; i < 4; i++)
                _fingertips[i] = ResolveByChain(leafToTransform,
                    _fingerNames[i] + "_03", sideSuffix, oppositeSuffix, proposal);

            if (_thumb01 == null || _thumb02 == null || _thumb03 == null ||
                _fingertips[0] == null)
            {
                proposal.Outcome = ElenaOppositionOutcome.UnsupportedBoneMissing;
                proposal.Reason = "required thumb/fingertip chain bone absent from the real prefab";
                return proposal;
            }
            proposal.Outcome = ElenaOppositionOutcome.Ok;
            return proposal;
        }

        static Transform ResolveByChain(
            Dictionary<string, Transform> leaves, string chain,
            string sideSuffix, string oppositeSuffix,
            ElenaOppositionProposal proposal)
        {
            foreach (var suffix in new[] { sideSuffix, oppositeSuffix })
            {
                foreach (var kv in leaves)
                {
                    if (kv.Key.StartsWith(chain + suffix, StringComparison.Ordinal))
                    {
                        proposal.ResolvedBones.Add(kv.Key);
                        return kv.Value;
                    }
                }
            }
            return null;
        }

        static void CollectLeaves(Transform root,
            Dictionary<string, Transform> into)
        {
            into[root.name] = root;
            for (int i = 0; i < root.childCount; i++)
                CollectLeaves(root.GetChild(i), into);
        }

        /// <summary>
        /// Builds the bounded 20-channel proposal for ONE declared target
        /// finger (index=0..pinky=3) at the given world position. r6: the
        /// target finger by mirroring the driver's own alignment math and
        /// predicting the post-sweep residual. A target the single-DOF
        /// channel cannot improve is refused typed
        /// (ChannelCannotReachTarget) — never driven away from. An
        /// out-of-reach target produces typed OutOfReach with NO controls.
        /// </summary>
        public ElenaOppositionProposal BuildOppositionProposal(
            int targetFinger, Vector3 targetPosition)
        {
            var proposal = Resolve();
            if (proposal.Outcome != ElenaOppositionOutcome.Ok)
                return proposal;
            if (targetFinger < 0 || targetFinger > 3)
                throw new ArgumentException("target finger must be 0..3",
                    nameof(targetFinger));
            if (!IsFinite(targetPosition))
            {
                proposal.Outcome = ElenaOppositionOutcome.NonFiniteTarget;
                proposal.Reason = "target position must be finite";
                return proposal;
            }

            // reach check against the REAL chain length (no synthetic truth)
            float chainM = Vector3.Distance(_thumb01.position, _thumb02.position)
                + Vector3.Distance(_thumb02.position, _thumb03.position);
            float gap = Vector3.Distance(_thumb03.position, targetPosition);
            if (gap > chainM * 3f)
            {
                proposal.Outcome = ElenaOppositionOutcome.OutOfReach;
                proposal.Reason = "target beyond 3x the measured thumb chain length " +
                    "(opposition is rotation+translation: a straight-line gap up to " +
                    "3x the chain stays a valid bounded-curl request)";
                return proposal;
            }

            // r7 (review): a TARGET SOLVER, not a gap-relative heuristic.
            // The accepted driver's native opposition channel has ONE degree
            // of freedom: it rotates the thumb_base chain so the thumb
            // endpoint aligns with the INDEX endpoint (the driver's own
            // FromToRotation math at strength 1). The adapter mirrors that
            // exact math to PREDICT the post-sweep thumb-tip position and
            // proposes ONLY when the prediction improves the measured
            // residual to THIS target — otherwise it refuses typed.
            var thumbBase = FindKinematic("thumb_base", false);
            var thumbEnd = FindKinematic("thumb_03", true);
            var indexEnd = FindKinematic("index_03", true);
            if (thumbBase == null || thumbBase.parent == null ||
                thumbEnd == null || indexEnd == null)
            {
                proposal.Outcome = ElenaOppositionOutcome.UnsupportedBoneMissing;
                proposal.Reason = "opposition-solver kinematics (thumb_base " +
                    "chain / endpoint markers) absent from the real prefab";
                return proposal;
            }

            Transform basis = thumbBase.parent;
            Vector3 pivot = thumbBase.localPosition;
            Vector3 Local(Vector3 world) =>
                basis.InverseTransformPoint(world) - pivot;
            Vector3 thumbVector = Local(thumbEnd.position);
            Vector3 indexVector = Local(indexEnd.position);
            if (thumbVector.sqrMagnitude < 1e-8f ||
                indexVector.sqrMagnitude < 1e-8f)
            {
                proposal.Outcome = ElenaOppositionOutcome.UnsupportedBoneMissing;
                proposal.Reason = "degenerate opposition basis vectors";
                return proposal;
            }

            Quaternion align = Quaternion.FromToRotation(
                thumbVector, indexVector);
            Vector3 predictedLocal = pivot + align * Local(_thumb03.position);
            float predictedResidual = Vector3.Distance(
                basis.TransformPoint(predictedLocal), targetPosition);

            // r9 (review r8): "Ok" must mean the thumb GENUINELY ARRIVES at
            // the target's neighbourhood, not a slight approach. The
            // channel's own reach reference is the index endpoint (the
            // sweep's exact anchor): after the sweep the thumb tip sits at
            // the index endpoint by construction, so the best achievable
            // residual to ANY target is the index-endpoint-to-target
            // distance.
            // r10 (review r9): the r9 gate was RELATIVE to that floor (15%
            // of index-to-target) and let far targets through as "Ok" with
            // 0.09 m measured gaps — approach, not opposition. Ok now
            // requires the predicted post-sweep residual to satisfy an
            // ABSOLUTE measured contact threshold: 15 mm (0.015 m), the
            // project's contact-calibration tolerance for distal-pad
            // contact. Anything coarser is the typed refusal — four-target
            // opposition is NOT claimed from approach alone.
            if (predictedResidual > ContactThresholdM)
            {
                proposal.Outcome = ElenaOppositionOutcome.ChannelCannotReachTarget;
                // r10: the refusal carries the quantified overshoot — the
                // review's evidence ledger reads these numbers directly.
                proposal.PredictedPostSweepResidualM = predictedResidual;
                proposal.Reason = "the native opposition channel's single DOF " +
                    "aligns the thumb to the index endpoint; the predicted " +
                    "post-sweep residual (" + predictedResidual.ToString("F4") +
                    "m) exceeds the 0.015 m measured contact threshold for " +
                    "target finger " + targetFinger + " (" +
                    _fingerNames[targetFinger] + ") — approach-only, " +
                    "not opposition; index-to-target floor was " +
                    Vector3.Distance(indexEnd.position, targetPosition)
                    .ToString("F4") + "m";
                return proposal;
            }

            // the ONE honest proposal for this pose: the full measured
            // sweep on the native opposition channel (centered 1.0), all
            // curls at rest, the remaining spreads NEUTRAL (0.5 — a 0
            // would command full negative splay and move the fingertip
            // targets during the drive). No CMC DOF is invented (19 stays
            // 0): the channel exists in the accepted profile and no other.
            var controls = new float[20];
            controls[3] = 1f;
            for (int f = 0; f < 4; f++)
            {
                int spread = f * 4 + 3;
                if (spread != 3) controls[spread] = 0.5f;
            }
            proposal.Controls = controls;
            proposal.ThumbTargetResidualM = gap;
            proposal.PredictedPostSweepResidualM = predictedResidual;
            return proposal;
        }

        /// <summary>The resolved world transform of one fingertip (0..3).</summary>
        public Transform GetFingertipTransform(int targetFinger)
        {
            if (targetFinger < 0 || targetFinger > 3)
                throw new ArgumentException("target finger must be 0..3",
                    nameof(targetFinger));
            return _fingertips[targetFinger];
        }

        /// <summary>The resolved thumb tip (the moving end of the opposition).</summary>
        public Transform GetThumbTipTransform() => _thumb03;

        /// <summary>
        /// The thumb_base chain root the driver's native opposition channel
        /// rotates (the driven bone, exposed for response assertions).
        /// Requires Resolve() to have run (the leaf cache is warm).
        /// </summary>
        public Transform GetThumbBaseTransform() => FindKinematic("thumb_base", false);

        /// <summary>
        /// Leaf lookup with the side/opposite-suffix fallback, filtered on
        /// the driver's _end marker convention (thumb_03.R_end vs the
        /// thumb_03.R_010 chain bone).
        /// </summary>
        Transform FindKinematic(string chain, bool wantEndMarker)
        {
            foreach (var suffix in new[] { "." + _side, _side == "R" ? ".L" : ".R" })
                foreach (var kv in _leaves)
                    if (kv.Key.StartsWith(chain + suffix, StringComparison.Ordinal)
                        && kv.Key.Contains("_end") == wantEndMarker)
                        return kv.Value;
            return null;
        }

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y)
            && !float.IsInfinity(v.z);
    }
}
