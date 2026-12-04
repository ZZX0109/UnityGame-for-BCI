// GLM-H05-101 (P0, LONG-TERM-V112-101): skeleton-based joint rotation
// retargeting with a declared bind pose and per-joint local-axis
// compensation — the smallest complete software-only slice.
//
// Core identity: for a joint j with source bind-local rotation B_src(j)
// and source local rotation L_src(j), the source's pose DELTA relative
// to the bind pose is D(j) = L_src(j) * conj(B_src(j)) (parent-rotated
// deltas compose down the chain). The target bind-local B_tgt(j) is
// known, so the target local rotation that reproduces the same pose
// delta is L_tgt(j) = D(j) * B_tgt(j), and the optional per-joint
// LOCAL-AXIS compensation A(j) (a declared non-unit-frame correction,
// e.g. a bone-axis convention mismatch between skeletons) composes as
// L_tgt(j) = D(j) * A(j) * B_tgt(j) — applied in the TARGET's local
// frame BEFORE the bind rotation, so it re-expresses the delta in the
// target bone's axis convention without changing the world pose.
//
// Data contract: neuralife.virtual-hand.joint-frame/1.0.0 identity
// semantics. Quaternions must be unit (within 1e-4); every record is
// finite or refused WITHOUT touching prior state. Provenance stays
// distinct: "retarget" (pose recomputed from a source delta) vs
// "bind" (the declared bind pose applied). Deterministic, no hardware.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.H05
{
    /// <summary>Provenance labels for the retarget surface (distinct).</summary>
    public static class GLMH05101Provenance
    {
        /// <summary>Local rotation recomputed from a source pose delta.</summary>
        public const string Retarget = "retarget";
        /// <summary>Local rotation set from the declared bind pose table.</summary>
        public const string Bind = "bind";
    }

    public sealed class GLMH05101Runtime
    {
        public const string DataContract = "neuralife.virtual-hand.joint-frame/1.0.0";
        const float UnitTolerance = 1e-4f;

        /// <summary>
        /// Joint ids of this skeleton (declared at construction); a
        /// DEFENSIVE COPY is served so callers cannot reshape the rig.
        /// </summary>
        public int[] JointIds => (int[])_jointIds.Clone();
        readonly int[] _jointIds;

        /// <summary>Parent joint index per joint index (-1 = none/root), declared.</summary>
        readonly int[] _parentIndex;

        // Bind pose: local rotations at the declared reference pose.
        readonly Quaternion[] _bindLocal;

        // Local-axis compensation per joint (identity = no compensation).
        readonly Quaternion[] _axisCompensation;

        // Served target-local rotations (the retarget output).
        readonly Quaternion[] _local;

        string _provenance = GLMH05101Provenance.Bind;

        public GLMH05101Runtime(IReadOnlyList<(int jointId, int parentIndex)> skeleton)
        {
            if (skeleton == null || skeleton.Count == 0)
                throw new ArgumentException("the skeleton must declare at least one joint");
            _jointIds = new int[skeleton.Count];
            _parentIndex = new int[skeleton.Count];
            _bindLocal = new Quaternion[skeleton.Count];
            _axisCompensation = new Quaternion[skeleton.Count];
            _local = new Quaternion[skeleton.Count];
            for (int i = 0; i < skeleton.Count; i++)
            {
                (int jointId, int parentIndex) = skeleton[i];
                if (jointId <= 0)
                    throw new ArgumentException("joint ids must be positive (1-based)");
                if (parentIndex < -1 || parentIndex >= skeleton.Count)
                    throw new ArgumentException("parent index out of range (-1 = root)");
                if (parentIndex >= i)
                    throw new ArgumentException(
                        "parents must be declared BEFORE children (index order)");
                _jointIds[i] = jointId;
                _parentIndex[i] = parentIndex;
                _bindLocal[i] = Quaternion.identity;
                _axisCompensation[i] = Quaternion.identity;
                _local[i] = Quaternion.identity;
            }
            // r2 (review): duplicate ids would make IndexOf silently select
            // the FIRST match - duplicates are refused at construction.
            var seen = new HashSet<int>();
            foreach (int id in _jointIds)
                if (!seen.Add(id))
                    throw new ArgumentException(
                        $"duplicate joint id {id}: IndexOf could never disambiguate");
        }

        static Quaternion RequireUnit(Quaternion q, string name)
        {
            if (float.IsNaN(q.x) || float.IsNaN(q.y) || float.IsNaN(q.z) || float.IsNaN(q.w)
                || float.IsInfinity(q.x) || float.IsInfinity(q.y)
                || float.IsInfinity(q.z) || float.IsInfinity(q.w))
                throw new ArgumentException($"{name} must be finite", name);
            float lenSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (Math.Abs(lenSq - 1f) > 1e-5f)
                throw new ArgumentException($"{name} must be unit (within {UnitTolerance})", name);
            return q;
        }

        int IndexOf(int jointId)
        {
            for (int i = 0; i < JointIds.Length; i++)
                if (JointIds[i] == jointId) return i;
            throw new ArgumentException($"unknown joint id {jointId}", nameof(jointId));
        }

        /// <summary>
        /// Declares the bind pose (target-local reference rotations) and/or
        /// the per-joint local-axis compensation. Every quaternion is unit
        /// or refused; untouched joints keep identity. Marks provenance "bind".
        /// </summary>
        public void DeclareBindPose(int jointId, Quaternion bindLocal, Quaternion localAxisCompensation)
        {
            int i = IndexOf(jointId);
            RequireUnit(bindLocal, nameof(bindLocal));
            RequireUnit(localAxisCompensation, nameof(localAxisCompensation));
            _bindLocal[i] = bindLocal;
            _axisCompensation[i] = localAxisCompensation;
            _local[i] = bindLocal;
            _provenance = GLMH05101Provenance.Bind;
        }

        /// <summary>
        /// Retargets ONE joint from a source local rotation and the source
        /// bind-local rotation of that same joint:
        /// delta = L_src * conj(B_src); L_tgt = delta * A * B_tgt.
        /// Refusals (unknown id, non-unit, non-finite) leave all prior
        /// served state untouched.
        /// </summary>
        public void RetargetJoint(int jointId, Quaternion sourceLocal, Quaternion sourceBindLocal)
        {
            int i = IndexOf(jointId);
            RequireUnit(sourceLocal, nameof(sourceLocal));
            RequireUnit(sourceBindLocal, nameof(sourceBindLocal));
            Quaternion delta = sourceLocal * Quaternion.Inverse(sourceBindLocal);
            _local[i] = delta * _axisCompensation[i] * _bindLocal[i];
            _provenance = GLMH05101Provenance.Retarget;
        }

        /// <summary>Served local rotation of one joint (target skeleton frame).</summary>
        public Quaternion LocalRotation(int jointId)
        {
            int i = IndexOf(jointId);
            return _local[i];
        }

        /// <summary>Provenance of the last admitted write (distinct labels).</summary>
        public string Provenance => _provenance;

        /// <summary>
        /// The WORLD rotation of a joint under the served locals — the
        /// retargeting invariant check: with no axis compensation, matching
        /// deltas compose to the same world orientation down a chain.
        /// </summary>
        public Quaternion WorldRotation(int jointId)
        {
            int i = IndexOf(jointId);
            Quaternion world = _local[i];
            int p = _parentIndex[i];
            while (p != -1)
            {
                world = _local[p] * world;
                p = _parentIndex[p];
            }
            return world;
        }
    }
}
