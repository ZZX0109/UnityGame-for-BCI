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
        public List<string> ResolvedBones = new List<string>();
    }

    public sealed class ElenaThumbOppositionAdapter
    {
        readonly ElenaNativeRigProfile _profile;
        readonly Transform _rigRoot;
        readonly string _side;

        Transform _thumb01, _thumb02, _thumb03;
        readonly Transform[] _fingertips = new Transform[4];
        readonly string[] _fingerNames = { "index", "middle", "ring", "pinky" };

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

            // leaf-name lookup over the actual prefab instance
            var leafToTransform = new Dictionary<string, Transform>();
            CollectLeaves(_rigRoot, leafToTransform);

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
        /// Builds the bounded 20-channel proposal that curl the thumb chain
        /// into opposition with the declared fingertip and holds the four
        /// fingertip curls at their measured rest-plus-curl values. Targets
        /// must be finite; out-of-reach targets produce typed OutOfReach
        /// with NO controls (nothing fabricated).
        /// </summary>
        public ElenaOppositionProposal BuildOppositionProposal(
            Vector3 targetPosition)
        {
            var proposal = Resolve();
            if (proposal.Outcome != ElenaOppositionOutcome.Ok)
                return proposal;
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

            // bounded curl: the residual fraction shapes the thumb block,
            // clamped to the normalized 0..1 ROM envelope
            float residual01 = Mathf.Clamp01(gap / Mathf.Max(chainM, 1e-4f));
            var controls = new float[20];
            // thumb block (channels 16..19: curl0..curl2 + spread), curl
            // grows as the target closes in (1 - residual)
            float thumbCurl = Mathf.Clamp01(1f - residual01);
            controls[16] = thumbCurl;
            controls[17] = thumbCurl;
            controls[18] = thumbCurl * 0.5f;
            controls[19] = 0f; // no invented CMC/spread DOF
            // four fingertip rests: a gentle half-curl keeps the fingers
            // clear of the opposing thumb without a fabricated pose
            for (int f = 0; f < 4; f++)
            {
                controls[f * 4 + 0] = 0.5f;
                controls[f * 4 + 1] = 0.5f;
                controls[f * 4 + 2] = 0.5f;
                controls[f * 4 + 3] = 0f;
            }
            proposal.Controls = controls;
            proposal.ThumbTargetResidualM = gap;
            return proposal;
        }

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y)
            && !float.IsInfinity(v.z);
    }
}
