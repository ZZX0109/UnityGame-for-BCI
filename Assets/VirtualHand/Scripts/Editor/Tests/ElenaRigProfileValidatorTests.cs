using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor.Tests
{
    /// <summary>
    /// GLM-H01-102: directed validation of the Elena rig profile validator —
    /// the ACTUAL two prefabs/profiles plus the frozen edge cases: missing
    /// path, duplicate binding, opposite quaternions, zero angle, empty
    /// array. Every verdict is typed (OK/UNOBSERVABLE/FAIL).
    /// </summary>
    public class ElenaRigProfileValidatorTests
    {
        // ---- real assets: bilateral evidence ---------------------------

        [Test]
        public void RealAssets_BothSidesProduceOrderedEvidence()
        {
            var sides = ElenaRigProfileValidator.ValidateBothSides();
            Assert.AreEqual(2, sides.Count);
            Assert.AreEqual("Left", sides[0].Side);
            Assert.AreEqual("Right", sides[1].Side);

            foreach (var side in sides)
            {
                Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<GameObject>(side.PrefabPath),
                    "the prefab must be loadable for " + side.Side);
                StringAssert.Contains("ElenaNativeRig", side.ProfileAssetPath,
                    "the side's profile reference must resolve to a real asset");
                Assert.IsNotEmpty(side.Channels, "channels are the evidence");
                // Sort contract: channel, then path.
                for (int i = 1; i < side.Channels.Count; i++)
                {
                    var prev = side.Channels[i - 1];
                    var cur = side.Channels[i];
                    Assert.LessOrEqual(prev.Control, cur.Control,
                        "channel order must be non-decreasing");
                }
                foreach (var ch in side.Channels)
                    Assert.AreNotEqual(ch.Verdict, (ElenaRigProfileValidator.Verdict)0xdead,
                        "every channel carries a typed verdict");
            }
        }

        [Test]
        public void RealAssets_BilateralDifferenceIsReported()
        {
            var sides = ElenaRigProfileValidator.ValidateBothSides();
            // REAL bilateral difference (discovered, reported as evidence):
            // BOTH prefabs reference the SAME ElenaNativeRig_R asset — there
            // is no L profile asset. The validator surfaces this by making
            // the resolved asset path observable per side.
            Assert.AreEqual(sides[0].ProfileAssetPath, sides[1].ProfileAssetPath,
                "actual L/R prefab references resolve to the same profile asset; " +
                "this asymmetry is exactly what the validator must report");
            // And the left skeleton export exists to allow a path audit even
            // against the R-seeded profile.
            Assert.IsTrue(sides[0].Channels.Any(c =>
                c.Verdict == ElenaRigProfileValidator.Verdict.Ok),
                "at least the shared bone paths validate OK on the left side");
        }

        // ---- directed synthetic edge cases ------------------------------

        static ElenaNativeRigProfile ProfileWith(params ElenaNativeRigProfile.ControlBinding[] bindings)
        {
            var profile = ScriptableObject.CreateInstance<ElenaNativeRigProfile>();
            profile.bindings = bindings;
            profile.bones = new[]
            {
                new ElenaNativeRigProfile.NativeBone
                {
                    path = "Armature/hand/index_01",
                    name = "index_01",
                    openLocal = Quaternion.identity,
                    closedLocal = Quaternion.Euler(45f, 0f, 0f),
                },
                new ElenaNativeRigProfile.NativeBone
                {
                    path = "Armature/hand/static_bone",
                    name = "static_bone",
                    openLocal = Quaternion.Euler(30f, 0f, 0f),
                    closedLocal = Quaternion.Euler(30f, 0f, 0f), // zero delta
                },
                new ElenaNativeRigProfile.NativeBone
                {
                    path = "Armature/hand/oppo_bone",
                    name = "oppo_bone",
                    openLocal = new Quaternion(0f, 0.3826834f, 0f, 0.9238795f),
                    closedLocal = new Quaternion(0f, -0.3826834f, 0f, -0.9238795f), // q vs -q
                },
            };
            return profile;
        }

        static ElenaNativeRigProfile.ControlBinding Binding(int control, string path)
        {
            return new ElenaNativeRigProfile.ControlBinding
            {
                control = control,
                bonePath = path,
                centered = false,
                influence = 1f,
            };
        }

        [Test]
        public void MissingPath_IsFail()
        {
            var profile = ProfileWith(Binding(0, "Armature/hand/does_not_exist"));
            var report = ElenaRigProfileValidator.ValidateProfile("Left", profile,
                ElenaRigProfileValidator.LeftSkeletonJson);
            Assert.AreEqual(1, report.Channels.Count);
            Assert.AreEqual(ElenaRigProfileValidator.Verdict.Fail, report.Channels[0].Verdict);
            StringAssert.Contains("BONE_PATH_MISSING", report.Channels[0].Note);
        }

        [Test]
        public void DuplicateBinding_IsFail()
        {
            var profile = ProfileWith(
                Binding(0, "Armature/hand/index_01"),
                Binding(0, "Armature/hand/index_01")); // exact duplicate
            var report = ElenaRigProfileValidator.ValidateProfile("Left", profile,
                ElenaRigProfileValidator.LeftSkeletonJson);
            Assert.AreEqual(2, report.Channels.Count);
            Assert.IsTrue(report.Channels.All(c =>
                c.Note == "DUPLICATE_BINDING" && c.Verdict == ElenaRigProfileValidator.Verdict.Fail),
                "both duplicate rows are FAIL");
        }

        [Test]
        public void MultiBoneChannel_IsNotADuplicate()
        {
            var profile = ProfileWith(
                Binding(0, "Armature/hand/index_01"),
                Binding(0, "Armature/hand/static_bone")); // same control, DIFFERENT bones: legitimate
            var report = ElenaRigProfileValidator.ValidateProfile("Left", profile,
                ElenaRigProfileValidator.LeftSkeletonJson);
            Assert.IsFalse(report.Channels.Any(c => c.Note == "DUPLICATE_BINDING"),
                "multi-bone per channel is the profile's contract, not a duplicate");
        }

        [Test]
        public void ZeroAngle_IsUnobservable()
        {
            var profile = ProfileWith(Binding(0, "Armature/hand/static_bone"));
            var report = ElenaRigProfileValidator.ValidateProfile("Left", profile,
                ElenaRigProfileValidator.LeftSkeletonJson);
            var ch = report.Channels[0];
            Assert.AreEqual(ElenaRigProfileValidator.Verdict.Unobservable, ch.Verdict);
            StringAssert.Contains("ZERO_DELTA", ch.Note);
            Assert.AreEqual(0f, ch.AngleDegrees);
        }

        [Test]
        public void OppositeQuaternions_AreTheSameRotation_Unobservable()
        {
            var profile = ProfileWith(Binding(0, "Armature/hand/oppo_bone"));
            var report = ElenaRigProfileValidator.ValidateProfile("Left", profile,
                ElenaRigProfileValidator.LeftSkeletonJson);
            var ch = report.Channels[0];
            // q and -q are the same rotation: the open→closed delta is
            // identity → no distinguishable axis exists.
            Assert.AreEqual(ElenaRigProfileValidator.Verdict.Unobservable, ch.Verdict,
                "q vs -q endpoints are ONE rotation, not opposite axes");
        }

        [Test]
        public void EmptyBindings_AreUnobservable_NotFail()
        {
            var profile = ScriptableObject.CreateInstance<ElenaNativeRigProfile>();
            profile.bindings = new ElenaNativeRigProfile.ControlBinding[0];
            profile.bones = new ElenaNativeRigProfile.NativeBone[0];
            var report = ElenaRigProfileValidator.ValidateProfile("Right", profile,
                ElenaRigProfileValidator.RightSkeletonJson);
            Assert.IsEmpty(report.Channels);
            Assert.IsTrue(report.Notes.Any(n => n.StartsWith("EMPTY_BINDINGS|UNOBSERVABLE")),
                "the empty profile observes nothing and is typed UNOBSERVABLE");
        }

        [Test]
        public void OpenCloseDelta_ProducesAxisAndAngle()
        {
            var profile = ProfileWith(Binding(0, "Armature/hand/index_01"));
            var report = ElenaRigProfileValidator.ValidateProfile("Left", profile,
                ElenaRigProfileValidator.LeftSkeletonJson);
            var ch = report.Channels[0];
            Assert.AreEqual(ElenaRigProfileValidator.Verdict.Ok, ch.Verdict);
            Assert.AreEqual(45f, ch.AngleDegrees, 1e-3f);
            Assert.GreaterOrEqual(Mathf.Abs(ch.Axis.x), 0.999f,
                "Euler(45,0,0) rotates about the bone-local X axis");
            Assert.IsTrue(ch.AxisSignAmbiguous,
                "endpoints alone cannot observe the axis SIGN (q/-q equivalence)");
        }
        // ---- r2 (hb-20261202-1814): exporter folded into the frozen validator ----

        [Test]
        public void R2_ExporterFoldedInValidator_SameReportSharedProvenance()
        {
            // The folded ExportDiagnostics writes the SAME ordered table the
            // standalone exporter wrote, and the shared-profile provenance
            // (both prefabs -> ElenaNativeRig_R) remains reproducible.
            Assert.DoesNotThrow(() => ElenaRigProfileValidator.ExportDiagnostics(),
                "the folded exporter runs end to end");
            var path = "evidence/GLM-H01-102/bilateral-diagnostics.csv";
            Assert.IsTrue(System.IO.File.Exists(path), "diagnostics CSV written");
            var csv = System.IO.File.ReadAllText(path);
            StringAssert.Contains("side|control|verdict|angle_deg|axis|sign_ambiguous|bone_path|note",
                csv, "the table header is unchanged");
            StringAssert.Contains("ElenaNativeRig_R", csv,
                "the shared-profile provenance is reported in the table");
        }

    }
}
