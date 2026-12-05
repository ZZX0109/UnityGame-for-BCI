// GLM-H05-103: configurable retarget mapping tests. r2 (hour17 rework)
// semantics: (1) retarget proposals are a function of the SOURCE motion —
// an empty source map yields exactly the open pose and a driven map
// yields exactly the injected source local (bind == target-bind); (2)
// per-segment residuals read REAL target geometry from a live rig
// instance — no hardcoded lengths — on both hands with all 14 frozen
// segments. The r1 mapping/refusal contract is kept unchanged.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Tracking;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH05103RetargetTests
    {
        // The frozen H01-104 14-segment contract (profile keys) and the
        // matching real Elena rig leaf prefixes. The rig names the little
        // finger "pinky" — bridging that naming difference is exactly what
        // the explicit binding list is for.
        static readonly string[] ProfileKeys =
        {
            "thumb01", "thumb02",
            "index01", "index02", "index03",
            "middle01", "middle02", "middle03",
            "ring01", "ring02", "ring03",
            "little01", "little02", "little03",
        };
        static readonly string[] RigStems =
        {
            "thumb_01", "thumb_02",
            "index_01", "index_02", "index_03",
            "middle_01", "middle_02", "middle_03",
            "ring_01", "ring_02", "ring_03",
            "pinky_01", "pinky_02", "pinky_03",
        };

        static HandAnthropometryProfile BuildProfile(SeatedHandSide side,
            float scale = 1f)
        {
            var p = new HandAnthropometryProfile
            {
                Schema = 1,
                Handedness = side,
                HandLength = new AnthropometryValue(0.18f * scale,
                    AnthropometryProvenance.Measured),
                PalmWidth = new AnthropometryValue(0.08f * scale,
                    AnthropometryProvenance.Measured),
                FingerLengths = new AnthropometryValue[5],
                Segments = new Dictionary<string, AnthropometryValue>(),
                CapturedAtSeconds = 1.0,
            };
            string hand = side == SeatedHandSide.Left ? "left" : "right";
            foreach (var key in ProfileKeys)
            {
                p.Segments[hand + ":" + key] = new AnthropometryValue(
                    0.03f * scale, AnthropometryProvenance.Measured);
            }
            return p;
        }

        static string FindBonePath(ElenaNativeRigProfile rig, string leafPrefix)
        {
            foreach (var b in rig.bones)
            {
                string leaf = b.path.Substring(b.path.LastIndexOf('/') + 1);
                if (leaf.StartsWith(leafPrefix,
                        System.StringComparison.OrdinalIgnoreCase))
                    return b.path;
            }
            return null;
        }

        static GLMH05103SegmentBinding[] FourteenBindings(
            ElenaNativeRigProfile rig, string hand)
        {
            var bindings = new GLMH05103SegmentBinding[ProfileKeys.Length];
            for (int i = 0; i < ProfileKeys.Length; i++)
            {
                string path = FindBonePath(rig, RigStems[i]);
                Assert.That(path, Is.Not.Null,
                    "the rig must carry a bone for " + RigStems[i]);
                bindings[i] = new GLMH05103SegmentBinding
                {
                    SegmentKey = hand + ":" + ProfileKeys[i],
                    TargetBonePath = path,
                };
            }
            return bindings;
        }

        /// <summary>A left rig profile mirroring the real right asset: the
        /// same 69-bone tree under a "left/" root prefix (no left asset
        /// ships with the project; the tree topology is what matters).</summary>
        static ElenaNativeRigProfile BuildMirroredLeftRig(
            ElenaNativeRigProfile rightRig)
        {
            var left = ScriptableObject.CreateInstance<ElenaNativeRigProfile>();
            left.modelName = "H05-103 mirrored left test rig";
            left.bones = new ElenaNativeRigProfile.NativeBone[rightRig.bones.Length];
            for (int i = 0; i < rightRig.bones.Length; i++)
            {
                var src = rightRig.bones[i];
                left.bones[i] = new ElenaNativeRigProfile.NativeBone
                {
                    path = "left/" + src.path,
                    name = src.name,
                    openLocal = src.openLocal,
                    closedLocal = src.closedLocal,
                };
            }
            return left;
        }

        /// <summary>A live rig instance: the full transform chain for every
        /// bone path, each bone boneLengthM metres from its direct parent
        /// (identity rotations, so world distances are exact).</summary>
        static Transform BuildRigInstance(ElenaNativeRigProfile rig,
            string rootName, float boneLengthM)
        {
            var root = new GameObject(rootName);
            var byPath = new Dictionary<string, Transform>(System.StringComparer.Ordinal);
            for (int i = 0; i < rig.bones.Length; i++)
            {
                string path = rig.bones[i].path;
                int lastSlash = path.LastIndexOf('/');
                Transform parent = root.transform;
                if (lastSlash >= 0)
                {
                    string parentPath = path.Substring(0, lastSlash);
                    parent = byPath.TryGetValue(parentPath, out var found)
                        ? found : EnsureChain(root.transform, byPath, parentPath);
                }
                var go = new GameObject(path.Substring(lastSlash + 1));
                go.transform.SetParent(parent, false);
                go.transform.localPosition = new Vector3(0f, boneLengthM, 0f);
                byPath[path] = go.transform;
            }
            return root.transform;
        }

        static Transform EnsureChain(Transform root,
            Dictionary<string, Transform> byPath, string path)
        {
            Transform parent = root;
            string acc = null;
            foreach (var part in path.Split('/'))
            {
                acc = acc == null ? part : acc + "/" + part;
                if (!byPath.TryGetValue(acc, out var t))
                {
                    var go = new GameObject(part);
                    go.transform.SetParent(parent, false); // intermediate: at zero
                    t = go.transform;
                    byPath[acc] = t;
                }
                parent = t;
            }
            return parent;
        }

        static bool IsFinite(Quaternion q) =>
            float.IsFinite(q.x) && float.IsFinite(q.y) &&
            float.IsFinite(q.z) && float.IsFinite(q.w);

        // ---- r1 contract: mapping + refusals (unchanged) ----

        [Test]
        public void IdentityProfile_MapsAllSegments_WithProvenance()
        {
            var profile = BuildProfile(SeatedHandSide.Left);
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Left,
                new[]
                {
                    new GLMH05103SegmentBinding
                    { SegmentKey = "left:index01", TargetBonePath = "rig/index01" },
                    new GLMH05103SegmentBinding
                    { SegmentKey = "left:index02", TargetBonePath = "rig/index02" },
                    new GLMH05103SegmentBinding
                    { SegmentKey = "left:thumb01", TargetBonePath = "rig/thumb01" },
                });
            var report = adapter.BuildMapping(profile);
            Assert.That(report.Refusal, Is.EqualTo(GLMH05103Refusal.None));
            Assert.That(report.Segments.Length, Is.EqualTo(3));
            foreach (var m in report.Segments)
            {
                Assert.That(m.Mapped, Is.True, m.SegmentKey + " must map");
                Assert.That(m.Provenance, Is.EqualTo(AnthropometryProvenance.Measured),
                    "provenance carries through to the mapping");
                Assert.That(m.LengthRatio, Is.EqualTo(1.0).Within(1e-9));
            }
        }

        [Test]
        public void ScaleProfiles_AppliedAsOverrides()
        {
            var scaled = BuildProfile(SeatedHandSide.Right, 0.8f);
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right,
                new[]
                {
                    new GLMH05103SegmentBinding
                    { SegmentKey = "right:index01", TargetBonePath = "rig/index01" },
                    new GLMH05103SegmentBinding
                    { SegmentKey = "right:middle03", TargetBonePath = "rig/middle03" },
                });
            var report = adapter.BuildMapping(scaled);
            Assert.That(report.Refusal, Is.EqualTo(GLMH05103Refusal.None));
            foreach (var m in report.Segments)
                Assert.That(m.SourceLengthMeters,
                    Is.EqualTo(0.03f * 0.8f).Within(1e-6f),
                    "the 0.8 scale profile flows into the source length");
        }

        [Test]
        public void MissingSegment_IsRefusedNotGuessed()
        {
            var profile = BuildProfile(SeatedHandSide.Left);
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Left,
                new[]
                {
                    new GLMH05103SegmentBinding
                    { SegmentKey = "left:index01", TargetBonePath = "rig/index01" },
                    new GLMH05103SegmentBinding
                    { SegmentKey = "left:doesnotexist", TargetBonePath = "rig/none" },
                });
            var report = adapter.BuildMapping(profile);
            Assert.That(report.Refusal,
                Is.EqualTo(GLMH05103Refusal.UnknownSegmentKey),
                "a missing segment key is a typed refusal");
            Assert.That(report.Segments[1].Mapped, Is.False);
            Assert.That(report.RefusalDetail, Does.Contain("doesnotexist"));
        }

        [Test]
        public void WrongHandedProfile_IsRefused()
        {
            var rightProfile = BuildProfile(SeatedHandSide.Right);
            var adapter = new GLMH01103WrongHandAdapter();
            var report = adapter.BuildMapping(rightProfile);
            Assert.That(report.Refusal,
                Is.EqualTo(GLMH05103Refusal.WrongHandedProfile));
            Assert.That(report.Segments.Length, Is.EqualTo(0));
        }

        [Test]
        public void ZeroScaleOverride_IsRefused()
        {
            var profile = BuildProfile(SeatedHandSide.Left);
            var bindings = new[]
            {
                new GLMH05103SegmentBinding
                {
                    SegmentKey = "left:index01",
                    TargetBonePath = "rig/index01",
                    ScaleOverride = 0f,
                },
            };
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Left, bindings);
            var report = adapter.BuildMapping(profile);
            Assert.That(report.Refusal,
                Is.EqualTo(GLMH05103Refusal.ZeroOrNegativeScale));
        }

        // ---- r2: hour17 rework — source motion actually flows ----

        [Test]
        public void RealElenaRig_SourceMotion_ChangesProposal_NoTransformWrites()
        {
            var rig = Resources.Load<ElenaNativeRigProfile>(
                "Rig/ElenaFF/ElenaNativeRig_R");
            Assert.That(rig, Is.Not.Null, "the real Elena rig profile exists");
            Assert.That(rig.bones.Length, Is.GreaterThanOrEqualTo(14));
            var openLocals = new Quaternion[rig.bones.Length];
            for (int i = 0; i < rig.bones.Length; i++)
                openLocals[i] = rig.bones[i].openLocal;

            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right,
                new GLMH05103SegmentBinding[0]);

            // (a) Empty source map: every joint falls back to the open
            // pose, and with the bind compensation equal to the target
            // bind the proposal IS the open local rotation.
            var rest = adapter.ProposeRetargetedLocalRotations(rig,
                new Dictionary<int, Quaternion>());
            Assert.That(rest.Count, Is.EqualTo(rig.bones.Length));
            for (int i = 0; i < rig.bones.Length; i++)
            {
                Assert.That(IsFinite(rest[rig.bones[i].path]), Is.True,
                    rig.bones[i].path + " proposal must be finite");
                Assert.That(Quaternion.Angle(rest[rig.bones[i].path],
                    openLocals[i]), Is.LessThan(0.01f),
                    rig.bones[i].path + " stays at the open pose");
            }

            // (b) A real source pose — 30 degrees of curl around X on
            // every joint. delta = src * conj(bind); proposal = delta *
            // bind = src: the source motion provably flows through.
            var curl = Quaternion.AngleAxis(30f, Vector3.right);
            var driven = new Dictionary<int, Quaternion>();
            for (int jointId = 1; jointId <= rig.bones.Length; jointId++)
                driven[jointId] = curl;
            var proposals = adapter.ProposeRetargetedLocalRotations(rig, driven);
            Assert.That(proposals.Count, Is.EqualTo(rig.bones.Length));
            for (int i = 0; i < rig.bones.Length; i++)
            {
                Assert.That(Quaternion.Angle(proposals[rig.bones[i].path], curl),
                    Is.LessThan(0.01f),
                    rig.bones[i].path + " proposal is the source local");
                if (Quaternion.Angle(openLocals[i], curl) > 1f)
                    Assert.That(Quaternion.Angle(
                            proposals[rig.bones[i].path], openLocals[i]),
                        Is.GreaterThan(1f),
                        rig.bones[i].path + " moved off the open pose");
            }

            // (c) No transform writes: the profile asset is untouched.
            for (int i = 0; i < rig.bones.Length; i++)
                Assert.That(rig.bones[i].openLocal, Is.EqualTo(openLocals[i]));
        }

        // ---- r2: hour17 rework — residuals against REAL geometry ----

        [Test]
        public void BothHands_FourteenSegments_MapAndResidual_WithRealGeometry()
        {
            var rightRig = Resources.Load<ElenaNativeRigProfile>(
                "Rig/ElenaFF/ElenaNativeRig_R");
            Assert.That(rightRig, Is.Not.Null,
                "the real Elena right rig profile exists");
            var leftRig = BuildMirroredLeftRig(rightRig);

            var rightAdapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right,
                FourteenBindings(rightRig, "right"));
            var leftAdapter = new GLMH05103RetargetAdapter(SeatedHandSide.Left,
                FourteenBindings(leftRig, "left"));

            var rightReport = rightAdapter.BuildMapping(BuildProfile(
                SeatedHandSide.Right));
            var leftReport = leftAdapter.BuildMapping(BuildProfile(
                SeatedHandSide.Left, 0.8f));
            Assert.That(rightReport.Refusal, Is.EqualTo(GLMH05103Refusal.None));
            Assert.That(leftReport.Refusal, Is.EqualTo(GLMH05103Refusal.None));
            Assert.That(rightReport.Segments.Length, Is.EqualTo(14));
            Assert.That(leftReport.Segments.Length, Is.EqualTo(14));
            foreach (var m in rightReport.Segments)
                Assert.That(m.Mapped, Is.True, m.SegmentKey + " must map");
            foreach (var m in leftReport.Segments)
                Assert.That(m.Mapped, Is.True, m.SegmentKey + " must map");

            // Live rig instances with DIFFERENT bone lengths per side:
            // 30 mm on the right, 36 mm on the left. The residuals must
            // read these from the transforms, not assume anything.
            var rightRoot = BuildRigInstance(rightRig, "H05103_RightInstance", 0.03f);
            var leftRoot = BuildRigInstance(leftRig, "H05103_LeftInstance", 0.036f);
            try
            {
                var rightResiduals = rightAdapter.PerSegmentLengthResidual(
                    rightRig, rightRoot, rightReport,
                    out var rightSources, out var rightTargets);
                var leftResiduals = leftAdapter.PerSegmentLengthResidual(
                    leftRig, leftRoot, leftReport,
                    out var leftSources, out var leftTargets);

                Assert.That(rightResiduals.Length, Is.EqualTo(14));
                Assert.That(leftResiduals.Length, Is.EqualTo(14));
                foreach (var residual in rightResiduals)
                    Assert.That(residual, Is.EqualTo(0.0).Within(1e-6),
                        "0.03 m profile segments on a 0.03 m rig: zero residual");
                foreach (var target in rightTargets)
                    Assert.That(target, Is.EqualTo(0.03).Within(1e-6));
                foreach (var residual in leftResiduals)
                    Assert.That(residual, Is.EqualTo(0.012).Within(1e-6),
                        "0.024 m profile segments on a 0.036 m rig: 12 mm residual");
                foreach (var target in leftTargets)
                    Assert.That(target, Is.EqualTo(0.036).Within(1e-6),
                        "the target length is READ from the rig, not assumed");
                foreach (var source in rightSources)
                    Assert.That(source, Is.EqualTo(0.03).Within(1e-6));
                foreach (var source in leftSources)
                    Assert.That(source, Is.EqualTo(0.024).Within(1e-6));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rightRoot.gameObject);
                UnityEngine.Object.DestroyImmediate(leftRoot.gameObject);
                UnityEngine.Object.DestroyImmediate(leftRig);
            }
        }
    }

    /// <summary>A wrong-handed adapter shim (the adapter refuses inside
    /// BuildMapping; this test wraps the construction).</summary>
    public class GLMH01103WrongHandAdapter
    {
        public GLMH05103RetargetReport BuildMapping(HandAnthropometryProfile profile)
        {
            var adapter = new GLMH05103RetargetAdapter(
                profile.Handedness == SeatedHandSide.Left
                    ? SeatedHandSide.Right : SeatedHandSide.Left,
                new GLMH05103SegmentBinding[0]);
            return adapter.BuildMapping(profile);
        }
    }
}
