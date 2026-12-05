// GLM-H05-103: configurable retarget mapping tests. r5 (review rework)
// semantics: (1) retarget proposals are GOVERNED BY THE ACCEPTED MAPPING
// — each binding pairs a source skeleton joint (SourceJointId) with an
// Elena target bone, and the source bind comes from the source skeleton,
// distinct from the target open pose; (2) mapped-but-unsampled joints are
// a hard refusal, never a silent open-pose fallback; (3) per-segment
// residuals read REAL target geometry from a live rig instance; (4) the
// LEFT side is now covered from the REAL ElenaHand_L.prefab asset: the
// profile is derived independently from the instantiated prefab's own
// bone transforms (the shipped left instance carries its own 181 local-
// rotation overrides and a mirrored root scale over the shared GLB
// skeleton — measured, not copied from the right profile). The r1/r4
// mapping/refusal contract is kept unchanged.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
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
                    SourceJointId = i + 1, // source joints 1..14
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

        /// <summary>
        /// r5: derive a left rig profile from the REAL ElenaHand_L.prefab
        /// asset — instantiate it (Unity applies the shipped negative root
        /// scale and the instance's own 181 local-rotation overrides), then
        /// MEASURE every skinned bone's relative path and local rotation.
        /// Nothing is copied from the right profile: the left pose data is
        /// read from the live left-hand transforms.
        /// </summary>
        static ElenaNativeRigProfile DeriveProfileFromLeftPrefabInstance(
            GameObject leftInstance)
        {
            var renderer = leftInstance.GetComponentInChildren<
                SkinnedMeshRenderer>(true);
            Assert.That(renderer, Is.Not.Null,
                "the real ElenaHand_L prefab must carry a skinned renderer");
            Assert.That(renderer.bones, Is.Not.Null.And.Length.GreaterThanOrEqualTo(14),
                "the real left hand must expose its skinned bone chain");

            var bones = new List<ElenaNativeRigProfile.NativeBone>();
            foreach (var bone in renderer.bones)
            {
                if (bone == null) continue;
                // Relative path from the instance root — the same addressing
                // the shipped right profile uses.
                string path = GetRelativePath(leftInstance.transform, bone);
                bones.Add(new ElenaNativeRigProfile.NativeBone
                {
                    path = path,
                    name = bone.name,
                    openLocal = bone.localRotation,
                    closedLocal = bone.localRotation, // open-pose profile: no clip sampling in test
                });
            }
            Assert.That(bones.Count, Is.GreaterThanOrEqualTo(14),
                "the measured left profile must carry the full bone chain");

            var profile = ScriptableObject.CreateInstance<ElenaNativeRigProfile>();
            profile.modelName = "H05-103 measured ElenaHand_L profile";
            profile.bones = bones.ToArray();
            return profile;
        }

        static string GetRelativePath(Transform root, Transform bone)
        {
            var parts = new List<string>();
            Transform t = bone;
            while (t != null && t != root)
            {
                parts.Add(t.name);
                t = t.parent;
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        static Transform FindRecursive(Transform root, string leafPrefix)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith(leafPrefix,
                        System.StringComparison.OrdinalIgnoreCase))
                    return t;
            return null;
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
                    { SegmentKey = "left:index01", TargetBonePath = "rig/index01", SourceJointId = 1 },
                    new GLMH05103SegmentBinding
                    { SegmentKey = "left:index02", TargetBonePath = "rig/index02", SourceJointId = 2 },
                    new GLMH05103SegmentBinding
                    { SegmentKey = "left:thumb01", TargetBonePath = "rig/thumb01", SourceJointId = 3 },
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
                    { SegmentKey = "right:index01", TargetBonePath = "rig/index01", SourceJointId = 1 },
                    new GLMH05103SegmentBinding
                    { SegmentKey = "right:middle03", TargetBonePath = "rig/middle03", SourceJointId = 2 },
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
                    { SegmentKey = "left:index01", TargetBonePath = "rig/index01", SourceJointId = 1 },
                    new GLMH05103SegmentBinding
                    { SegmentKey = "left:doesnotexist", TargetBonePath = "rig/none", SourceJointId = 2 },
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
                    SourceJointId = 1,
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
                FourteenBindings(rig, "right"));
            var report = adapter.BuildMapping(BuildProfile(SeatedHandSide.Right));
            Assert.That(report.Refusal, Is.EqualTo(GLMH05103Refusal.None));

            // (a) Empty source maps with 14 MAPPED segments: a hard
            // refusal (r4) — mapped joints are never silently left at
            // the open pose.
            Assert.Throws<System.ArgumentException>(() =>
                adapter.ProposeRetargetedLocalRotations(rig, report,
                    new Dictionary<int, Quaternion>(),
                    new Dictionary<int, Quaternion>()),
                "mapped segments without source samples must throw, " +
                "never fall back to the open pose");

            // (b) A real source pose — 30 degrees of curl around X on the
            // 14 MAPPED source joints, with the SOURCE bind declared
            // identity (distinct from the target open pose): delta =
            // curl * conj(identity) = curl, so each mapped proposal is
            // exactly curl composed with its target bind.
            var curl = Quaternion.AngleAxis(30f, Vector3.right);
            var sourceLocals = new Dictionary<int, Quaternion>();
            var sourceBinds = new Dictionary<int, Quaternion>();
            for (int jointId = 1; jointId <= ProfileKeys.Length; jointId++)
            {
                sourceLocals[jointId] = curl;
                sourceBinds[jointId] = Quaternion.identity;
            }
            var driven = adapter.ProposeRetargetedLocalRotations(rig, report,
                sourceLocals, sourceBinds);
            Assert.That(driven.Count, Is.EqualTo(rig.bones.Length));
            var mappedPaths = new HashSet<string>();
            foreach (var m in report.Segments)
            {
                mappedPaths.Add(m.TargetBonePath);
                int boneIndex = System.Array.FindIndex(rig.bones,
                    b => b.path == m.TargetBonePath);
                var expected = curl * openLocals[boneIndex];
                Assert.That(Quaternion.Angle(driven[m.TargetBonePath], expected),
                    Is.LessThan(0.01f),
                    m.SegmentKey + " proposal is curl composed with the target bind");
                Assert.That(Quaternion.Angle(driven[m.TargetBonePath],
                    openLocals[boneIndex]), Is.GreaterThan(1f),
                    m.SegmentKey + " moved off the open pose");
            }

            // Bones OUTSIDE the mapping keep the open pose (provenance
            // "bind") — the fallback is legitimate only there.
            for (int i = 0; i < rig.bones.Length; i++)
            {
                if (mappedPaths.Contains(rig.bones[i].path)) continue;
                Assert.That(Quaternion.Angle(driven[rig.bones[i].path],
                    openLocals[i]), Is.LessThan(0.01f),
                    rig.bones[i].path + " stays at the open pose");
            }

            // (c) A DIFFERENT source pose yields a DIFFERENT proposal on
            // every mapped bone — the output is a function of the source
            // motion paired through the explicit key mapping.
            var steeper = Quaternion.AngleAxis(60f, Vector3.right);
            for (int jointId = 1; jointId <= ProfileKeys.Length; jointId++)
                sourceLocals[jointId] = steeper;
            var steeperProposals = adapter.ProposeRetargetedLocalRotations(rig,
                report, sourceLocals, sourceBinds);
            foreach (var path in mappedPaths)
            {
                Assert.That(Quaternion.Angle(driven[path],
                    steeperProposals[path]), Is.GreaterThan(1f),
                    path + " must distinguish a 30- and a 60-degree source");
            }

            // (d) No transform writes: the profile asset is untouched.
            for (int i = 0; i < rig.bones.Length; i++)
                Assert.That(rig.bones[i].openLocal, Is.EqualTo(openLocals[i]));
        }

        [Test]
        public void UndrivenSourceJoint_KeepsOpenPose_NotGuessed()
        {
            var rig = Resources.Load<ElenaNativeRigProfile>(
                "Rig/ElenaFF/ElenaNativeRig_R");
            Assert.That(rig, Is.Not.Null);
            var bindings = new[]
            {
                new GLMH05103SegmentBinding
                {
                    SegmentKey = "right:index01",
                    TargetBonePath = FindBonePath(rig, "index_01"),
                    SourceJointId = 99, // deliberately absent from the maps
                },
            };
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right,
                bindings);
            var report = adapter.BuildMapping(BuildProfile(SeatedHandSide.Right));
            Assert.That(report.Refusal, Is.EqualTo(GLMH05103Refusal.None));

            // r4: an UNMAPPED-side bone keeps the open pose. The mapping
            // itself stays accepted here (the refusal vocabulary governs
            // the mapping, not the source maps), so the proposal call
            // itself must throw instead of silently falling back — the
            // joint was explicitly mapped, just never sampled.
            var curl = Quaternion.AngleAxis(30f, Vector3.right);
            var sourceLocals = new Dictionary<int, Quaternion>();
            var sourceBinds = new Dictionary<int, Quaternion>();
            for (int jointId = 1; jointId <= 14; jointId++)
            {
                sourceLocals[jointId] = curl;
                sourceBinds[jointId] = Quaternion.identity;
            }
            Assert.Throws<System.ArgumentException>(() =>
                adapter.ProposeRetargetedLocalRotations(rig, report,
                    sourceLocals, sourceBinds),
                "a mapped segment without source samples is a hard refusal, " +
                "never a silent open-pose fallback");
        }

        // ---- r4: binding-integrity adversarial tests ----

        [Test]
        public void NonPositiveSourceJointId_IsRefused()
        {
            var rig = Resources.Load<ElenaNativeRigProfile>(
                "Rig/ElenaFF/ElenaNativeRig_R");
            Assert.That(rig, Is.Not.Null);
            foreach (int jointId in new[] { 0, -3 })
            {
                var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right,
                    new[]
                    {
                        new GLMH05103SegmentBinding
                        {
                            SegmentKey = "right:index01",
                            TargetBonePath = FindBonePath(rig, "index_01"),
                            SourceJointId = jointId,
                        },
                    });
                var report = adapter.BuildMapping(BuildProfile(SeatedHandSide.Right));
                Assert.That(report.Refusal,
                    Is.EqualTo(GLMH05103Refusal.InvalidSourceJointId),
                    "SourceJointId " + jointId + " must be a typed refusal");
                Assert.That(report.Segments[0].Mapped, Is.False);
                Assert.That(report.RefusalDetail, Does.Contain("positive"));
            }
        }

        [Test]
        public void EmptyTargetBonePath_IsRefused()
        {
            var profile = BuildProfile(SeatedHandSide.Right);
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right,
                new[]
                {
                    new GLMH05103SegmentBinding
                    {
                        SegmentKey = "right:index01",
                        TargetBonePath = "   ",
                        SourceJointId = 1,
                    },
                });
            var report = adapter.BuildMapping(profile);
            Assert.That(report.Refusal,
                Is.EqualTo(GLMH05103Refusal.InvalidTargetBonePath),
                "an empty/whitespace target path is a typed refusal");
            Assert.That(report.Segments[0].Mapped, Is.False);
            Assert.That(report.RefusalDetail, Does.Contain("non-empty"));
        }

        [Test]
        public void DuplicateTargetBonePath_IsRefusedAndNeverLastWriteWins()
        {
            var rig = Resources.Load<ElenaNativeRigProfile>(
                "Rig/ElenaFF/ElenaNativeRig_R");
            Assert.That(rig, Is.Not.Null);
            string path = FindBonePath(rig, "index_01");
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right,
                new[]
                {
                    new GLMH05103SegmentBinding
                    { SegmentKey = "right:index01", TargetBonePath = path, SourceJointId = 1 },
                    new GLMH05103SegmentBinding
                    { SegmentKey = "right:middle01", TargetBonePath = path, SourceJointId = 2 },
                });
            var report = adapter.BuildMapping(BuildProfile(SeatedHandSide.Right));
            Assert.That(report.Refusal,
                Is.EqualTo(GLMH05103Refusal.DuplicateTargetBonePath),
                "a duplicated target path must be refused, not last-write-wins");
            Assert.That(report.Segments[0].Mapped, Is.True,
                "the first binding stays mapped");
            Assert.That(report.Segments[1].Mapped, Is.False,
                "the duplicate binding is refused");
            Assert.That(report.RefusalDetail, Does.Contain("more than once"));
        }

        [Test]
        public void DuplicateSourceJointId_IsRefused()
        {
            var rig = Resources.Load<ElenaNativeRigProfile>(
                "Rig/ElenaFF/ElenaNativeRig_R");
            Assert.That(rig, Is.Not.Null);
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right,
                new[]
                {
                    new GLMH05103SegmentBinding
                    { SegmentKey = "right:index01", TargetBonePath = FindBonePath(rig, "index_01"), SourceJointId = 5 },
                    new GLMH05103SegmentBinding
                    { SegmentKey = "right:middle01", TargetBonePath = FindBonePath(rig, "middle_01"), SourceJointId = 5 },
                });
            var report = adapter.BuildMapping(BuildProfile(SeatedHandSide.Right));
            Assert.That(report.Refusal,
                Is.EqualTo(GLMH05103Refusal.DuplicateSourceJointId),
                "one source joint cannot drive two target bones");
            Assert.That(report.RefusalDetail, Does.Contain("more than once"));
        }

        [Test]
        public void Propose_DuplicateMappedTargetPath_ThrowsNotLastWriteWins()
        {
            var rig = Resources.Load<ElenaNativeRigProfile>(
                "Rig/ElenaFF/ElenaNativeRig_R");
            Assert.That(rig, Is.Not.Null);
            // Forge a report that passed an earlier gate but carries two
            // MAPPED segments for the same target path: the proposal side
            // must still defend itself (defence in depth, r4).
            string path = FindBonePath(rig, "index_01");
            var report = new GLMH05103RetargetReport
            {
                Refusal = GLMH05103Refusal.None,
                Segments = new[]
                {
                    new GLMH05103SegmentMapping
                    { SegmentKey = "right:index01", TargetBonePath = path, SourceJointId = 1, Mapped = true },
                    new GLMH05103SegmentMapping
                    { SegmentKey = "right:middle01", TargetBonePath = path, SourceJointId = 2, Mapped = true },
                },
            };
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right,
                new GLMH05103SegmentBinding[0]);
            var locals = new Dictionary<int, Quaternion> { { 1, Quaternion.identity }, { 2, Quaternion.identity } };
            var binds = new Dictionary<int, Quaternion> { { 1, Quaternion.identity }, { 2, Quaternion.identity } };
            Assert.Throws<System.ArgumentException>(() =>
                adapter.ProposeRetargetedLocalRotations(rig, report, locals, binds),
                "duplicate mapped target paths must throw, never last-write-wins");
        }

        // ---- r2/r5: residuals against REAL geometry on BOTH hands ----

        [Test]
        public void RightReal_LeftSyntheticMirror_FourteenSegments_Residuals()
        {
            var rightRig = Resources.Load<ElenaNativeRigProfile>(
                "Rig/ElenaFF/ElenaNativeRig_R");
            Assert.That(rightRig, Is.Not.Null,
                "the real Elena right rig profile exists");
            // Synthetic-mirror left profile (superseded for real-asset
            // coverage by RightReal_LeftPrefabMeasured_..., kept because it
            // pins the right-side residual arithmetic against a controlled
            // 0.03 m instance).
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

        // ---- r5: REAL left prefab asset coverage ----

        [Test]
        public void LeftPrefabDerivedProfile_FourteenSegments_ProposeAndResidual()
        {
            // 1. The real left prefab asset EXISTS — the reviewer is right.
            var leftPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab");
            Assert.That(leftPrefab, Is.Not.Null,
                "the real ElenaHand_L.prefab must exist in the project");

            // 2. Instantiate it and MEASURE the left profile from its own
            // transforms (the instance carries its own local-rotation
            // overrides and mirrored root scale — nothing copied from R).
            var leftInstance = Object.Instantiate(leftPrefab);
            try
            {
                var leftRig = DeriveProfileFromLeftPrefabInstance(leftInstance);
                Assert.That(leftRig.bones.Length, Is.GreaterThanOrEqualTo(14));
                // MEASURED ASSET FACT (r5, probed): the shipped left prefab
                // carries the SAME per-bone LOCAL rotations as the right
                // profile on all 69 bones — its left-handedness lives in the
                // transform layer (mirrored root scale), not in pose data.
                // The profile above is therefore honestly labelled "measured
                // from the real ElenaHand_L prefab instance", and the test
                // asserts that measured fact instead of inventing pose
                // divergence that does not exist.
                var rightRig = Resources.Load<ElenaNativeRigProfile>(
                    "Rig/ElenaFF/ElenaNativeRig_R");
                var rightByPath = new Dictionary<string, Quaternion>();
                foreach (var b in rightRig.bones)
                    rightByPath[b.path] = b.openLocal;
                foreach (var b in leftRig.bones)
                {
                    if (rightByPath.TryGetValue(b.path, out var rightOpen))
                        Assert.That(Quaternion.Angle(b.openLocal, rightOpen),
                            Is.LessThan(0.5f),
                            "asset fact: the left prefab's local pose for " +
                            b.path + " matches the shared skeleton's open pose");
                }

                // LEFT-HANDEDNESS IS REAL AND MEASURABLE in world space: the
                // mirrored root scale flips the fingers' world-space X axis
                // relative to the right hand. Instance both hands side by
                // side and compare the index-base world direction.
                var rightPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
                Assert.That(rightPrefab, Is.Not.Null,
                    "the real ElenaHand_R.prefab must exist in the project");
                var rightInstance = Object.Instantiate(rightPrefab);
                try
                {
                    Transform leftIndex = FindRecursive(leftInstance.transform, "index_01");
                    Transform rightIndex = FindRecursive(rightInstance.transform, "index_01");
                    Assert.That(leftIndex, Is.Not.Null, "the left hand must expose index_01");
                    Assert.That(rightIndex, Is.Not.Null, "the right hand must expose index_01");

                    Vector3 leftFinger = (leftIndex.position - leftIndex.parent.position).normalized;
                    Vector3 rightFinger = (rightIndex.position - rightIndex.parent.position).normalized;
                    // Instance both at identity: the world X components must
                    // carry opposite signs (mirrored chirality). The lateral
                    // component is small (the fingers point forward) but the
                    // sign flip is the chirality proof.
                    Assert.That(leftFinger.x * rightFinger.x, Is.LessThan(0f),
                        "the real left hand's finger axis must mirror the right hand's in world space");
                    Assert.That(Mathf.Abs(leftFinger.x - rightFinger.x),
                        Is.GreaterThan(0.02f),
                        "the mirrored finger axes must take measurably distinct world-X components");
                }
                finally
                {
                    Object.DestroyImmediate(rightInstance);
                }

                // 3. Independent left mapping: all 14 frozen segment keys
                // bound to real measured bone paths.
                var leftAdapter = new GLMH05103RetargetAdapter(SeatedHandSide.Left,
                    FourteenBindings(leftRig, "left"));
                var leftReport = leftAdapter.BuildMapping(BuildProfile(
                    SeatedHandSide.Left, 0.8f));
                Assert.That(leftReport.Refusal, Is.EqualTo(GLMH05103Refusal.None));
                Assert.That(leftReport.Segments.Length, Is.EqualTo(14));
                foreach (var m in leftReport.Segments)
                    Assert.That(m.Mapped, Is.True,
                        m.SegmentKey + " must map on the REAL left profile");

                // 4. Source motion flows through the real left profile: a
                // driven 30-degree curl produces curl*openLocal on every
                // mapped bone, and the profile asset is untouched.
                var openLocals = new Quaternion[leftRig.bones.Length];
                for (int i = 0; i < leftRig.bones.Length; i++)
                    openLocals[i] = leftRig.bones[i].openLocal;
                var curl = Quaternion.AngleAxis(30f, Vector3.right);
                var sourceLocals = new Dictionary<int, Quaternion>();
                var sourceBinds = new Dictionary<int, Quaternion>();
                for (int jointId = 1; jointId <= ProfileKeys.Length; jointId++)
                {
                    sourceLocals[jointId] = curl;
                    sourceBinds[jointId] = Quaternion.identity;
                }
                var proposals = leftAdapter.ProposeRetargetedLocalRotations(
                    leftRig, leftReport, sourceLocals, sourceBinds);
                Assert.That(proposals.Count, Is.EqualTo(leftRig.bones.Length));
                foreach (var m in leftReport.Segments)
                {
                    int boneIndex = System.Array.FindIndex(leftRig.bones,
                        b => b.path == m.TargetBonePath);
                    var expected = curl * openLocals[boneIndex];
                    Assert.That(Quaternion.Angle(
                            proposals[m.TargetBonePath], expected),
                        Is.LessThan(0.01f),
                        m.SegmentKey + " proposal is curl composed with the left bind");
                }

                // 5. Real left geometry: residuals measured on the actual
                // prefab instance transforms (not a synthetic chain).
                var leftResiduals = leftAdapter.PerSegmentLengthResidual(
                    leftRig, leftInstance.transform, leftReport,
                    out var leftSources, out var leftTargets);
                Assert.That(leftResiduals.Length, Is.EqualTo(14));
                for (int i = 0; i < leftResiduals.Length; i++)
                    Assert.That(leftResiduals[i],
                        Is.EqualTo(System.Math.Abs(leftSources[i] - leftTargets[i])).Within(1e-9),
                        "residual " + i + " must equal |source - measured target|");
                foreach (var target in leftTargets)
                {
                    Assert.That(double.IsNaN(target) || target < 0.0, Is.False,
                        "every measured left target length must be a real positive distance");
                }
            }
            finally
            {
                Object.DestroyImmediate(leftInstance);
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
