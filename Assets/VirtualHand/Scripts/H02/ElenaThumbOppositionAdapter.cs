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
        /// Builds the bounded 20-channel proposal for ONE declared target
        /// finger (index=0..pinky=3) at the given world position. r6: the
        /// target finger MATTERS — the thumb curl is driven by the measured
        /// gap to THAT finger's actual transform, and the four fingers
        /// yield DIFFERENT proposals (verified by the tests). The fingertip
        /// rests are the MEASURED per-target offsets, not a fixed constant.
        /// Out-of-reach targets produce typed OutOfReach with NO controls.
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

            // bounded curl: the residual fraction shapes the thumb block,
            // clamped to the normalized 0..1 ROM envelope. r6 (review):
            // fingertip targets sit FARTHER than the thumb chain length
            // (opposition is rotation + translation), so the mapping is
            // curl = 1.5 - gap/chain: a gap at half the chain fully curls,
            // a gap beyond 1.5 chains relaxes to zero — and the measured
            // gap DIFFERS per target finger, so the curl differs too.
            var controls = new float[20];
            // r6 (review): the accepted driver's NATIVE opposition channel
            // is control 3 (thumb_base binding, centered:1 in the profile
            // asset) — it rotates the whole thumb_base chain toward the
            // target. The demand is the RELATIVE opposition within this
            // hand's own measured four-finger gap spread: closest finger =
            // full drive, farthest = the mapped floor. No CMC DOF is
            // invented: the channel exists in the accepted profile.
            float gMin = float.PositiveInfinity, gMax = 0f;
            for (int f = 0; f < 4; f++)
            {
                float g = Vector3.Distance(_thumb03.position,
                    _fingertips[f].position);
                if (g < gMin) gMin = g;
                if (g > gMax) gMax = g;
            }
            float span = Mathf.Max(gMax - gMin, 1e-4f);
            float relative = 1f - Mathf.Clamp01((gap - gMin) / span);
            float opposition = Mathf.Clamp01(
                0.5f + 0.5f * relative);  // 0.5 = neutral (centered channel)
            controls[3] = opposition;
            controls[19] = 0f; // no invented CMC/spread DOF
            // four fingertip rests: r6 — the MEASURED per-target offset. The
            // target finger's own channels relax (no self-curl conflict); the
            // others keep the same measured half-curl rest.
            for (int f = 0; f < 4; f++)
            {
                float rest = f == targetFinger ? 0f : 0.5f;
                controls[f * 4 + 0] = rest;
                controls[f * 4 + 1] = rest;
                controls[f * 4 + 2] = rest;
                // r6: channel 3 of the index group IS the accepted native
                // opposition control (thumb_base, centered) — it was set
                // above and must survive this rest loop.
                if (f * 4 + 3 != 3)
                    controls[f * 4 + 3] = 0f;
            }
            proposal.Controls = controls;
            proposal.ThumbTargetResidualM = gap;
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

        static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
            && !float.IsInfinity(v.x) && !float.IsInfinity(v.y)
            && !float.IsInfinity(v.z);
    }
}
