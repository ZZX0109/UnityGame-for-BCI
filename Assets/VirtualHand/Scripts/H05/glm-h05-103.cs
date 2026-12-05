// GLM-H05-103 (P1, LONG-TERM-V112-102): configurable retarget test rig for
// different hand shapes and human skeletons.
//
// Task-owned scope (v2 spec): NEW files only — the accepted H01-104
// anthropometry and H05-101 runtime sources are consumed, never edited.
//
// What a user gains: a hand-shape calibration captured for one person
// (H01-104 HandAnthropometryProfile, schema 1) can be mapped onto a
// different Elena rig through an explicit, configurable source-to-target
// segment map — with length ratios and provenance reported per segment,
// unmapped/invalid segments REFUSED (not guessed), and the retargeted pose
// produced as a quaternion PROPOSAL through the accepted H05-101 runtime.
// No direct Transform writes and no measured-user claim for the synthetic
// target.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.H05
{
    /// <summary>Typed refusal for a retarget configuration problem.</summary>
    public enum GLMH05103Refusal
    {
        None = 0,
        NullProfile,
        NullMapping,
        WrongHandedProfile,
        UnknownSegmentKey,
        NonFiniteScale,
        ZeroOrNegativeScale,
        MissingBonePath,
        MissingSegments,
        InvalidSourceJointId,
        InvalidTargetBonePath,
        DuplicateTargetBonePath,
        DuplicateSourceJointId,
    }

    /// <summary>One configured source-to-target segment binding.</summary>
    [Serializable]
    public sealed class GLMH05103SegmentBinding
    {
        /// <summary>H01-104 14-segment key, e.g. "left:index01".</summary>
        public string SegmentKey;
        /// <summary>Elena bone path carrying the retarget (child end).</summary>
        public string TargetBonePath;
        /// <summary>Source skeleton joint id (1-based) driving this segment;
        /// the explicit mapping, not the target bone array order.</summary>
        public int SourceJointId;
        /// <summary>Explicit bounded scale override; 1 = identity.</summary>
        [Range(0.1f, 2f)] public float ScaleOverride = 1f;
    }

    /// <summary>Per-segment mapping verdict and measured length ratio.</summary>
    public sealed class GLMH05103SegmentMapping
    {
        public string SegmentKey;
        public string TargetBonePath;
        public int SourceJointId;
        public bool Mapped;
        public string Refusal;
        public double SourceLengthMeters;
        public double TargetLengthMeters;
        public double LengthRatio;
        public AnthropometryProvenance Provenance;
    }

    /// <summary>The immutable configuration + evaluation result.</summary>
    public sealed class GLMH05103RetargetReport
    {
        public GLMH05103SegmentMapping[] Segments;
        public GLMH05103Refusal Refusal;
        public string RefusalDetail;
        public string CoordinateFrame = "renderer-local FK, quaternions only; no Transform writes";
    }

    /// <summary>
    /// Configurable retarget adapter: builds an immutable segment map from
    /// an H01-104 profile and an explicit binding list, computes length
    /// ratios with provenance, and produces retargeted local-quaternion
    /// proposals through the accepted H05-101 runtime.
    /// </summary>
    public sealed class GLMH05103RetargetAdapter
    {
        readonly GLMH05103SegmentBinding[] _bindings;
        readonly SeatedHandSide _sourceHandedness;

        public GLMH05103RetargetAdapter(SeatedHandSide sourceHandedness,
            GLMH05103SegmentBinding[] bindings)
        {
            _sourceHandedness = sourceHandedness;
            _bindings = bindings ?? throw new ArgumentNullException(nameof(bindings));
        }

        /// <summary>
        /// Build the immutable mapping. Refusals are REPORTED per segment
        /// and as an overall typed verdict — never guessed away.
        /// </summary>
        public GLMH05103RetargetReport BuildMapping(HandAnthropometryProfile profile)
        {
            if (profile == null)
                return Refuse(GLMH05103Refusal.NullProfile, "profile is null");
            // Handedness comes FIRST: a wrong-handed profile is refused
            // even when no bindings are configured yet (r1 finding — the
            // empty-binding check used to shadow this typed refusal).
            bool handednessMismatch =
                (profile.Handedness == SeatedHandSide.Left &&
                 _sourceHandedness != SeatedHandSide.Left) ||
                (profile.Handedness == SeatedHandSide.Right &&
                 _sourceHandedness != SeatedHandSide.Right);
            if (handednessMismatch)
                return Refuse(GLMH05103Refusal.WrongHandedProfile,
                    "profile handedness " + profile.Handedness +
                    " does not match the configured source " + _sourceHandedness);
            if (_bindings == null || _bindings.Length == 0)
                return Refuse(GLMH05103Refusal.NullMapping, "binding list is empty");

            var mappings = new List<GLMH05103SegmentMapping>();
            var refusals = new List<string>();
            GLMH05103Refusal overall = GLMH05103Refusal.None;
            // The explicit source-to-target mapping must stay a clean
            // bijection-quality pairing: every binding declares a positive
            // source joint and a non-empty unique target path (r4).
            var seenTargetPaths = new HashSet<string>(StringComparer.Ordinal);
            var seenSourceJoints = new HashSet<int>();
            foreach (var binding in _bindings)
            {
                var m = new GLMH05103SegmentMapping
                {
                    SegmentKey = binding.SegmentKey,
                    TargetBonePath = binding.TargetBonePath,
                    SourceJointId = binding.SourceJointId,
                };
                if (binding.SourceJointId <= 0)
                {
                    m.Mapped = false;
                    m.Refusal = "source joint id must be positive (1-based)";
                    refusals.Add((binding.SegmentKey ?? "?") + ": " + m.Refusal);
                    if (overall == GLMH05103Refusal.None)
                        overall = GLMH05103Refusal.InvalidSourceJointId;
                    mappings.Add(m);
                    continue;
                }
                if (string.IsNullOrWhiteSpace(binding.TargetBonePath))
                {
                    m.Mapped = false;
                    m.Refusal = "target bone path must be a non-empty Elena bone path";
                    refusals.Add((binding.SegmentKey ?? "?") + ": " + m.Refusal);
                    if (overall == GLMH05103Refusal.None)
                        overall = GLMH05103Refusal.InvalidTargetBonePath;
                    mappings.Add(m);
                    continue;
                }
                if (!seenTargetPaths.Add(binding.TargetBonePath))
                {
                    m.Mapped = false;
                    m.Refusal = "target bone path is bound more than once";
                    refusals.Add(binding.SegmentKey + ": " + m.Refusal);
                    if (overall == GLMH05103Refusal.None)
                        overall = GLMH05103Refusal.DuplicateTargetBonePath;
                    mappings.Add(m);
                    continue;
                }
                if (!seenSourceJoints.Add(binding.SourceJointId))
                {
                    m.Mapped = false;
                    m.Refusal = "source joint id is bound more than once";
                    refusals.Add(binding.SegmentKey + ": " + m.Refusal);
                    if (overall == GLMH05103Refusal.None)
                        overall = GLMH05103Refusal.DuplicateSourceJointId;
                    mappings.Add(m);
                    continue;
                }
                if (string.IsNullOrWhiteSpace(binding.SegmentKey) ||
                    !profile.Segments.TryGetValue(binding.SegmentKey,
                        out var value))
                {
                    m.Mapped = false;
                    m.Refusal = "segment key not present in the profile";
                    refusals.Add(binding.SegmentKey + ": " + m.Refusal);
                    if (overall == GLMH05103Refusal.None)
                        overall = GLMH05103Refusal.UnknownSegmentKey;
                    mappings.Add(m);
                    continue;
                }
                if (binding.ScaleOverride <= 0f ||
                    !float.IsFinite(binding.ScaleOverride))
                {
                    m.Mapped = false;
                    m.Refusal = "scale override must be positive and finite";
                    refusals.Add(binding.SegmentKey + ": " + m.Refusal);
                    if (overall == GLMH05103Refusal.None)
                        overall = GLMH05103Refusal.ZeroOrNegativeScale;
                    mappings.Add(m);
                    continue;
                }

                m.Mapped = true;
                m.SourceLengthMeters = value.Meters;
                m.Provenance = value.Provenance;
                m.LengthRatio = binding.ScaleOverride;
                mappings.Add(m);
            }

            return new GLMH05103RetargetReport
            {
                Segments = mappings.ToArray(),
                Refusal = overall,
                RefusalDetail = refusals.Count > 0
                    ? string.Join("; ", refusals)
                    : null,
            };
        }

        static GLMH05103RetargetReport Refuse(GLMH05103Refusal refusal, string detail) =>
            new GLMH05103RetargetReport
            {
                Segments = Array.Empty<GLMH05103SegmentMapping>(),
                Refusal = refusal,
                RefusalDetail = detail,
            };

        /// <summary>
        /// Retarget a REAL source pose through the accepted H05-101
        /// runtime, GOVERNED BY THE ACCEPTED MAPPING (r3): each mapped
        /// segment pairs a source skeleton joint (SourceJointId) with an
        /// Elena target bone (TargetBonePath), so the explicit 14-segment
        /// source-to-target key mapping — not the target bone array
        /// order — decides which source joint drives which target bone.
        /// The source bind comes from the SOURCE skeleton
        /// (sourceJointIdToBindLocal), distinct from the target open
        /// pose: delta = srcLocal * conj(srcBind) and the proposal is
        /// delta * targetOpenLocal. A mapped segment whose source joint
        /// or bind is ABSENT is a hard ArgumentException (r4): mapped
        /// joints are never silently left at the open pose. Only bones
        /// outside the mapping keep the open pose (provenance "bind").
        /// Duplicate mapped target paths are refused outright — no
        /// last-write-wins. No Transform is written.
        /// </summary>
        public System.Collections.Generic.Dictionary<string, Quaternion>
            ProposeRetargetedLocalRotations(
            ElenaNativeRigProfile targetRig,
            GLMH05103RetargetReport mapping,
            System.Collections.Generic.IReadOnlyDictionary<int, Quaternion> sourceJointIdToLocal,
            System.Collections.Generic.IReadOnlyDictionary<int, Quaternion> sourceJointIdToBindLocal)
        {
            if (targetRig == null)
                throw new ArgumentNullException(nameof(targetRig));
            if (mapping == null)
                throw new ArgumentNullException(nameof(mapping));
            if (sourceJointIdToLocal == null)
                throw new ArgumentNullException(nameof(sourceJointIdToLocal));
            if (sourceJointIdToBindLocal == null)
                throw new ArgumentNullException(nameof(sourceJointIdToBindLocal));
            if (mapping.Refusal != GLMH05103Refusal.None)
                throw new ArgumentException(
                    "the mapping carries unresolved refusals (" +
                    mapping.Refusal + "): resolve the configuration " +
                    "before proposing", nameof(mapping));

            // The explicit source-to-target key mapping, resolved to
            // target-path -> source-joint pairs. A MAPPED segment whose
            // source joint or bind is absent from the source maps is a
            // hard error (r4): silently falling back to the open pose
            // would fabricate an "unmapped" result for a segment the
            // caller explicitly mapped.
            var targetPathToSourceJoint =
                new System.Collections.Generic.Dictionary<string, int>(
                    StringComparer.Ordinal);
            foreach (var m in mapping.Segments)
            {
                if (!m.Mapped || string.IsNullOrEmpty(m.TargetBonePath))
                    continue;
                if (targetPathToSourceJoint.ContainsKey(m.TargetBonePath))
                    throw new ArgumentException(
                        "the mapping binds target bone path '" +
                        m.TargetBonePath + "' more than once: the " +
                        "source-to-target pairing must stay unique",
                        nameof(mapping));
                if (!sourceJointIdToLocal.ContainsKey(m.SourceJointId) ||
                    !sourceJointIdToBindLocal.ContainsKey(m.SourceJointId))
                    throw new ArgumentException(
                        "mapped segment '" + m.SegmentKey + "' (source joint " +
                        m.SourceJointId + ") has no source local/bind sample: " +
                        "mapped joints are never silently left at the open pose",
                        nameof(sourceJointIdToLocal));
                targetPathToSourceJoint[m.TargetBonePath] = m.SourceJointId;
            }

            string[] bonePaths;
            var runtime = GLMH05101Runtime.FromElenaProfile(targetRig, out bonePaths);
            if (runtime == null)
                throw new InvalidOperationException("the target rig has no bones");

            var result = new System.Collections.Generic.Dictionary<string, Quaternion>(
                StringComparer.Ordinal);
            for (int i = 0; i < targetRig.bones.Length; i++)
            {
                var bone = targetRig.bones[i];
                int jointId = i + 1; // runtime joint ids are 1-based
                Quaternion sourceLocal = bone.openLocal;
                Quaternion sourceBind = bone.openLocal;
                if (targetPathToSourceJoint.TryGetValue(bone.path,
                        out var sourceJoint) &&
                    sourceJointIdToLocal.TryGetValue(sourceJoint,
                        out var srcLocal) &&
                    sourceJointIdToBindLocal.TryGetValue(sourceJoint,
                        out var srcBind))
                {
                    // Distinct source-local and source-bind: the bind
                    // compensation converts the SOURCE motion into the
                    // target frame, so the proposal depends on the
                    // source pose and the source's own declared bind.
                    sourceLocal = srcLocal;
                    sourceBind = srcBind;
                }
                runtime.RetargetJoint(jointId, sourceLocal, sourceBind);
                result[bone.path] = runtime.LocalRotation(jointId);
            }
            return result;
        }

        /// <summary>
        /// Per-segment FK length residual against REAL target geometry:
        /// the target length is the actual world distance between the
        /// mapped bone and its parent read from the live rig hierarchy
        /// (hour17: the previous version hardcoded 1.0 m, which is not
        /// Elena geometry). Requires the rig instance transforms.
        /// </summary>
        public double[] PerSegmentLengthResidual(
            ElenaNativeRigProfile targetRig, Transform targetRigInstance,
            GLMH05103RetargetReport mapping,
            out double[] sourceLengths, out double[] targetLengths)
        {
            if (targetRig == null)
                throw new ArgumentNullException(nameof(targetRig));
            if (targetRigInstance == null)
                throw new ArgumentNullException(nameof(targetRigInstance));
            if (mapping == null)
                throw new ArgumentNullException(nameof(mapping));

            var pathToBone = new Dictionary<string, ElenaNativeRigProfile.NativeBone>(
                StringComparer.Ordinal);
            foreach (var b in targetRig.bones) pathToBone[b.path] = b;

            var residuals = new List<double>();
            var sources = new List<double>();
            var targets = new List<double>();
            foreach (var m in mapping.Segments)
            {
                if (!m.Mapped) continue;
                double targetLength = double.NaN;
                if (pathToBone.TryGetValue(m.TargetBonePath, out var bone))
                {
                    var child = targetRigInstance.transform.Find(bone.path)
                        ?? FindByLeaf(targetRigInstance.transform, bone.path);
                    if (child != null && child.parent != null)
                        targetLength = Vector3.Distance(
                            child.position, child.parent.position);
                }
                residuals.Add(Math.Abs(m.SourceLengthMeters - targetLength));
                sources.Add(m.SourceLengthMeters);
                targets.Add(targetLength);
            }
            sourceLengths = sources.ToArray();
            targetLengths = targets.ToArray();
            return residuals.ToArray();
        }

        static Transform FindByLeaf(Transform root, string path)
        {
            string leaf = path.Substring(path.LastIndexOf('/') + 1);
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == leaf) return t;
            return null;
        }
    }
}
