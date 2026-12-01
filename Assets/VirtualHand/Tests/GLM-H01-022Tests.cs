using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Appearance;
using Neuralife.VirtualHand.Body;
namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H01-022: first-person occlusion policy — the seated/standing,
    /// left/right and camera-mode regression matrix. Every cell of the
    /// matrix is a pinned expectation; unrecognized inputs fail closed with
    /// a typed refusal reason and never delete geometry (the policy only
    /// emits decisions; applying them is the caller's job).
    /// </summary>
    public class GLM_H01_022Tests
    {
        static FirstPersonOcclusionPolicy.VisibilityDecision Eval(
            FirstPersonOcclusionPolicy.CameraMode cam,
            FirstPersonOcclusionPolicy.BodyPose pose,
            bool isLeft,
            FirstPersonOcclusionPolicy.BodyPart part)
        {
            return FirstPersonOcclusionPolicy.EvaluateVisibility(cam, pose, isLeft, part);
        }

        [Test]
        public void ThirdPerson_EveryPartVisible_BothPosesBothSides()
        {
            foreach (FirstPersonOcclusionPolicy.BodyPose pose in Enum.GetValues(typeof(FirstPersonOcclusionPolicy.BodyPose)))
            {
                foreach (bool isLeft in new[] { true, false })
                {
                    foreach (FirstPersonOcclusionPolicy.BodyPart part in Enum.GetValues(typeof(FirstPersonOcclusionPolicy.BodyPart)))
                    {
                        var d = Eval(FirstPersonOcclusionPolicy.CameraMode.ThirdPerson, pose, isLeft, part);
                        Assert.IsTrue(d.Visible, $"third person must show {part} ({pose}, left={isLeft})");
                        Assert.AreEqual("third-person-full-body", d.Reason);
                        Assert.IsTrue(d.InputRecognized);
                    }
                }
            }
        }

        [Test]
        public void FirstPerson_HeadAlwaysOcluded_BothPosesBothSides()
        {
            foreach (FirstPersonOcclusionPolicy.BodyPose pose in Enum.GetValues(typeof(FirstPersonOcclusionPolicy.BodyPose)))
            {
                foreach (bool isLeft in new[] { true, false })
                {
                    var d = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, pose, isLeft,
                        FirstPersonOcclusionPolicy.BodyPart.Head);
                    Assert.IsFalse(d.Visible, "the head is always occluded in first person");
                    Assert.AreEqual("first-person-head-occluded", d.Reason);
                    // the identical head rule holds in headless (camera-less) mode
                    var h = Eval(FirstPersonOcclusionPolicy.CameraMode.Headless, pose, isLeft,
                        FirstPersonOcclusionPolicy.BodyPart.Head);
                    Assert.IsFalse(h.Visible);
                }
            }
        }

        [Test]
        public void FirstPerson_HandsAndWristsVisible_SeatedOrStanding()
        {
            foreach (FirstPersonOcclusionPolicy.BodyPose pose in Enum.GetValues(typeof(FirstPersonOcclusionPolicy.BodyPose)))
            {
                var handL = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, pose, true,
                    FirstPersonOcclusionPolicy.BodyPart.LeftHand);
                var handR = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, pose, false,
                    FirstPersonOcclusionPolicy.BodyPart.RightHand);
                Assert.IsTrue(handL.Visible, "left hand visible while " + pose);
                Assert.IsTrue(handR.Visible, "right hand visible while " + pose);
                Assert.AreEqual("first-person-hand-visible", handL.Reason);

                var wristL = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, pose, true,
                    FirstPersonOcclusionPolicy.BodyPart.LeftWrist);
                Assert.IsTrue(wristL.Visible, "left wrist visible while " + pose);
                Assert.AreEqual("first-person-wrist-visible", wristL.Reason);
            }
        }

        [Test]
        public void FirstPerson_Sleeves_SeatedOccluded_StandingVisible()
        {
            // seated: both sleeves occluded (the arms rest on the lap)
            var sL = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                FirstPersonOcclusionPolicy.BodyPose.Seated, true,
                FirstPersonOcclusionPolicy.BodyPart.LeftSleeve);
            var sR = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                FirstPersonOcclusionPolicy.BodyPose.Seated, false,
                FirstPersonOcclusionPolicy.BodyPart.RightSleeve);
            Assert.IsFalse(sL.Visible, "seated left sleeve is occluded");
            Assert.IsFalse(sR.Visible, "seated right sleeve is occluded");
            Assert.AreEqual("first-person-sleeve-seated-occluded", sL.Reason);

            // standing: both sleeves visible (the arms hang outside the frustum)
            var tL = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                FirstPersonOcclusionPolicy.BodyPose.Standing, true,
                FirstPersonOcclusionPolicy.BodyPart.LeftSleeve);
            var tR = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                FirstPersonOcclusionPolicy.BodyPose.Standing, false,
                FirstPersonOcclusionPolicy.BodyPart.RightSleeve);
            Assert.IsTrue(tL.Visible, "standing left sleeve is visible");
            Assert.IsTrue(tR.Visible, "standing right sleeve is visible");
        }

        [Test]
        public void FirstPerson_TorsoVisible_BothPoses()
        {
            foreach (FirstPersonOcclusionPolicy.BodyPose pose in Enum.GetValues(typeof(FirstPersonOcclusionPolicy.BodyPose)))
            {
                var d = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, pose, true,
                    FirstPersonOcclusionPolicy.BodyPart.Torso);
                Assert.IsTrue(d.Visible, "the torso stays visible in first person while " + pose);
                Assert.AreEqual("first-person-torso-visible", d.Reason);
            }
        }

        [Test]
        public void UnrecognizedInputs_FailClosed_WithTypedReason()
        {
            var d = Eval((FirstPersonOcclusionPolicy.CameraMode)99,
                FirstPersonOcclusionPolicy.BodyPose.Seated, true,
                FirstPersonOcclusionPolicy.BodyPart.LeftHand);
            Assert.IsFalse(d.Visible, "an unrecognized camera mode hides the part (fail closed)");
            Assert.AreEqual("unrecognized-camera-mode", d.Reason);
            Assert.IsFalse(d.InputRecognized, "the refusal is typed as unrecognized input");

            var d2 = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                (FirstPersonOcclusionPolicy.BodyPose)77, true,
                FirstPersonOcclusionPolicy.BodyPart.LeftHand);
            Assert.IsFalse(d2.Visible);
            Assert.AreEqual("unrecognized-body-pose", d2.Reason);
        }

        [Test]
        public void ApplyCameraMode_InvokesCallbackOnlyForRecognizedInput_AndNeverDeletesGeometry()
        {
            bool? applied = null;
            var d = FirstPersonOcclusionPolicy.ApplyCameraMode(
                FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                FirstPersonOcclusionPolicy.BodyPose.Seated, false,
                FirstPersonOcclusionPolicy.BodyPart.Head,
                v => applied = v);
            Assert.IsFalse(d.Visible);
            Assert.AreEqual(false, applied.Value, "the occluded head decision was applied");
            Assert.AreEqual("first-person-head-occluded", d.Reason);

            // unrecognized input: the callback must NOT run (fail closed) and
            // nothing was deleted — the decision simply reports the refusal
            applied = null;
            var d2 = FirstPersonOcclusionPolicy.ApplyCameraMode(
                (FirstPersonOcclusionPolicy.CameraMode)42,
                FirstPersonOcclusionPolicy.BodyPose.Seated, true,
                FirstPersonOcclusionPolicy.BodyPart.Torso,
                v => applied = v);
            Assert.IsNull(applied, "an unrecognized input applies nothing (fail closed)");
            Assert.IsFalse(d2.InputRecognized);
        }

        /// <summary>
        /// The full declared matrix pinned as data: camera mode × pose ×
        /// side × part → expected visibility. Any policy change that breaks
        /// a cell fails this test.
        /// </summary>
        [Test]
        public void FullRegressionMatrix_Pinned()
        {
            var expectations = new List<(string desc, bool visible, Func<bool>)>
            {
                // first person, seated, LEFT
                ("fp/seated/left-head", false, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Seated, true, FirstPersonOcclusionPolicy.BodyPart.Head).Visible),
                ("fp/seated/left-torso", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Seated, true, FirstPersonOcclusionPolicy.BodyPart.Torso).Visible),
                ("fp/seated/left-hand", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Seated, true, FirstPersonOcclusionPolicy.BodyPart.LeftHand).Visible),
                ("fp/seated/left-wrist", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Seated, true, FirstPersonOcclusionPolicy.BodyPart.LeftWrist).Visible),
                ("fp/seated/left-sleeve", false, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Seated, true, FirstPersonOcclusionPolicy.BodyPart.LeftSleeve).Visible),
                // first person, seated, RIGHT
                ("fp/seated/right-head", false, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Seated, false, FirstPersonOcclusionPolicy.BodyPart.Head).Visible),
                ("fp/seated/right-torso", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Seated, false, FirstPersonOcclusionPolicy.BodyPart.Torso).Visible),
                ("fp/seated/right-hand", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Seated, false, FirstPersonOcclusionPolicy.BodyPart.RightHand).Visible),
                ("fp/seated/right-wrist", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Seated, false, FirstPersonOcclusionPolicy.BodyPart.RightWrist).Visible),
                ("fp/seated/right-sleeve", false, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Seated, false, FirstPersonOcclusionPolicy.BodyPart.RightSleeve).Visible),
                // first person, standing, LEFT
                ("fp/standing/left-head", false, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Standing, true, FirstPersonOcclusionPolicy.BodyPart.Head).Visible),
                ("fp/standing/left-torso", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Standing, true, FirstPersonOcclusionPolicy.BodyPart.Torso).Visible),
                ("fp/standing/left-hand", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Standing, true, FirstPersonOcclusionPolicy.BodyPart.LeftHand).Visible),
                ("fp/standing/left-wrist", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Standing, true, FirstPersonOcclusionPolicy.BodyPart.LeftWrist).Visible),
                ("fp/standing/left-sleeve", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Standing, true, FirstPersonOcclusionPolicy.BodyPart.LeftSleeve).Visible),
                // first person, standing, RIGHT
                ("fp/standing/right-head", false, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Standing, false, FirstPersonOcclusionPolicy.BodyPart.Head).Visible),
                ("fp/standing/right-torso", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Standing, false, FirstPersonOcclusionPolicy.BodyPart.Torso).Visible),
                ("fp/standing/right-hand", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Standing, false, FirstPersonOcclusionPolicy.BodyPart.RightHand).Visible),
                ("fp/standing/right-wrist", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Standing, false, FirstPersonOcclusionPolicy.BodyPart.RightWrist).Visible),
                ("fp/standing/right-sleeve", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson, FirstPersonOcclusionPolicy.BodyPose.Standing, false, FirstPersonOcclusionPolicy.BodyPart.RightSleeve).Visible),
                // headless behaves like first person
                ("headless/seated/left-head", false, () => Eval(FirstPersonOcclusionPolicy.CameraMode.Headless, FirstPersonOcclusionPolicy.BodyPose.Seated, true, FirstPersonOcclusionPolicy.BodyPart.Head).Visible),
                ("headless/standing/right-hand", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.Headless, FirstPersonOcclusionPolicy.BodyPose.Standing, false, FirstPersonOcclusionPolicy.BodyPart.RightHand).Visible),
                // third person shows everything
                ("tp/seated/right-sleeve", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.ThirdPerson, FirstPersonOcclusionPolicy.BodyPose.Seated, false, FirstPersonOcclusionPolicy.BodyPart.RightSleeve).Visible),
                ("tp/standing/left-head", true, () => Eval(FirstPersonOcclusionPolicy.CameraMode.ThirdPerson, FirstPersonOcclusionPolicy.BodyPose.Standing, true, FirstPersonOcclusionPolicy.BodyPart.Head).Visible),
            };

            foreach (var (desc, visible, eval) in expectations)
            {
                Assert.AreEqual(visible, eval(), "matrix cell: " + desc);
            }
        }

        /// <summary>Determinism: the same inputs always produce the same decision.</summary>
        [Test]
        public void Determinism_SameInputs_SameDecision()
        {
            var a = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                FirstPersonOcclusionPolicy.BodyPose.Seated, false,
                FirstPersonOcclusionPolicy.BodyPart.LeftSleeve);
            var b = Eval(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                FirstPersonOcclusionPolicy.BodyPose.Seated, false,
                FirstPersonOcclusionPolicy.BodyPart.LeftSleeve);
            Assert.AreEqual(a, b, "the policy is a pure function of its inputs");
        }

        // ------------------------------------------------------------------
        // GLM-H01-022 rework 2: the SINGLE production writer
        // (Body.FirstPersonVisibility) applies merged policy decisions to
        // real renderer.enabled with one ownership ledger, occlusion-wins
        // conflict resolution and full lifecycle restore. Programmatic
        // EditMode fixtures; the authored prefab is exercised by the
        // PlayMode suite.
        // ------------------------------------------------------------------

        static FirstPersonVisibility WriterFixture(
            out Renderer head, out Renderer torso, out Renderer sleeve, out Renderer unmanaged)
        {
            // the head partition is authored as SkinnedMeshRenderer[], so the
            // fixture head carries that renderer type from the start (Unity
            // forbids two renderers on one GameObject)
            var headSmr = new GameObject("head").AddComponent<SkinnedMeshRenderer>();
            head = headSmr;
            torso = new GameObject("torso").AddComponent<MeshRenderer>() as Renderer;
            sleeve = new GameObject("sleeve").AddComponent<MeshRenderer>() as Renderer;
            unmanaged = new GameObject("external").AddComponent<MeshRenderer>() as Renderer;

            var writer = new GameObject("writer").AddComponent<FirstPersonVisibility>();
            writer.HiddenRenderers = new[] { headSmr };
            writer.TorsoRenderers = new[] { torso };
            writer.SleeveRenderers = new[] { sleeve };
            return writer;
        }

        static void DestroyFixture(params MonoBehaviour[] toDestroy)
        {
            foreach (var obj in toDestroy)
                if (obj != null)
                    UnityEngine.Object.DestroyImmediate(obj.gameObject);
        }

        /// <summary>
        /// The writer applies real renderer state across mode and pose
        /// switches, restores exactly, and never touches unmanaged renderers.
        /// </summary>
        [Test]
        public void Writer_RealRendererState_AcrossModeAndPoseSwitches_RestoresExactly()
        {
            Renderer head, torso, sleeve, unmanaged;
            var writer = WriterFixture(out head, out torso, out sleeve, out unmanaged);
            try
            {
                head.enabled = true;
                unmanaged.enabled = false;

                writer.ApplyMode(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                    FirstPersonOcclusionPolicy.BodyPose.Seated);
                Assert.IsFalse(head.enabled, "first-person seated: real head renderer disabled");
                Assert.IsTrue(torso.enabled, "first-person seated: real torso renderer visible");
                Assert.IsFalse(sleeve.enabled, "first-person seated: real sleeve renderer occluded");
                Assert.IsFalse(unmanaged.enabled, "unmanaged renderer never written (no ownership leak)");
                Assert.IsTrue(writer.FirstPersonActive);

                // third person restores exactly
                writer.ApplyMode(FirstPersonOcclusionPolicy.CameraMode.ThirdPerson,
                    FirstPersonOcclusionPolicy.BodyPose.Seated);
                Assert.IsTrue(head.enabled, "third person: head restored");
                Assert.IsTrue(sleeve.enabled, "third person: sleeve restored");
                Assert.IsFalse(writer.FirstPersonActive);

                // first person standing: only the sleeve rule changes
                writer.ApplyMode(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                    FirstPersonOcclusionPolicy.BodyPose.Standing);
                Assert.IsFalse(head.enabled, "first-person standing: head occluded");
                Assert.IsTrue(sleeve.enabled, "first-person standing: sleeve visible");

                // A/B/A: leave first person → exact pre-takeover states
                writer.ApplyMode(FirstPersonOcclusionPolicy.CameraMode.ThirdPerson,
                    FirstPersonOcclusionPolicy.BodyPose.Standing);
                Assert.IsTrue(head.enabled, "head restored to pre-takeover state");
                Assert.IsTrue(sleeve.enabled, "sleeve restored to pre-takeover state");
                Assert.IsFalse(unmanaged.enabled, "unmanaged renderer still untouched");
            }
            finally
            {
                DestroyFixture(writer);
            }
        }

        /// <summary>
        /// A renderer bound to TWO partitions with conflicting decisions is
        /// resolved occlusion-wins: the head claim can never be re-shown by
        /// the torso claim of the same shared mesh.
        /// </summary>
        [Test]
        public void Writer_ConflictingBinding_OcclusionWins_HeadNeverReshown()
        {
            Renderer head, torso, sleeve, unmanaged;
            var writer = WriterFixture(out head, out torso, out sleeve, out unmanaged);
            try
            {
                // the shared mesh: torso partition also lists the head renderer
                var torsoList = new Renderer[] { torso, head };
                writer.TorsoRenderers = torsoList;

                writer.ApplyMode(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                    FirstPersonOcclusionPolicy.BodyPose.Standing);
                Assert.IsFalse(head.enabled,
                    "conflicting binding: hidden (head claim) beats visible (torso claim)");
                Assert.IsTrue(torso.enabled, "the uncontested torso renderer is visible");

                writer.ApplyMode(FirstPersonOcclusionPolicy.CameraMode.ThirdPerson,
                    FirstPersonOcclusionPolicy.BodyPose.Standing);
                Assert.IsTrue(head.enabled, "third person restores the head renderer");
            }
            finally
            {
                DestroyFixture(writer);
            }
        }

        /// <summary>
        /// Externally disabled renderers are restored to their own
        /// pre-takeover state, not to the policy's last write.
        /// </summary>
        [Test]
        public void Writer_PreservesExternallyDisabledRenderer_OnRestore()
        {
            Renderer head, torso, sleeve, unmanaged;
            var writer = WriterFixture(out head, out torso, out sleeve, out unmanaged);
            try
            {
                torso.enabled = false; // external owner disabled the torso

                writer.ApplyMode(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                    FirstPersonOcclusionPolicy.BodyPose.Standing);
                Assert.IsTrue(torso.enabled, "the writer took over and enabled the torso");

                writer.ApplyMode(FirstPersonOcclusionPolicy.CameraMode.ThirdPerson,
                    FirstPersonOcclusionPolicy.BodyPose.Standing);
                Assert.IsFalse(torso.enabled,
                    "restored to the pre-takeover (externally owned) disabled state");
            }
            finally
            {
                DestroyFixture(writer);
            }
        }

        /// <summary>
        /// Unrecognized inputs are refused with zero writes (fail closed).
        /// </summary>
        [Test]
        public void Writer_UnrecognizedInput_WritesNothing()
        {
            Renderer head, torso, sleeve, unmanaged;
            var writer = WriterFixture(out head, out torso, out sleeve, out unmanaged);
            try
            {
                head.enabled = true;
                writer.ApplyMode((FirstPersonOcclusionPolicy.CameraMode)77,
                    FirstPersonOcclusionPolicy.BodyPose.Seated);
                Assert.IsTrue(head.enabled, "unrecognized camera mode: nothing written");
                Assert.IsFalse(writer.FirstPersonActive, "no takeover happened");

                writer.ApplyMode(FirstPersonOcclusionPolicy.CameraMode.FirstPerson,
                    (FirstPersonOcclusionPolicy.BodyPose)66);
                Assert.IsTrue(head.enabled, "unrecognized pose: nothing written");
                Assert.IsFalse(writer.FirstPersonActive);
            }
            finally
            {
                DestroyFixture(writer);
            }
        }

        /// <summary>
        /// The legacy boolean entry keeps its contract (hide on, restore off)
        /// and now routes through the same single ledger.
        /// </summary>
        [Test]
        public void Writer_LegacySetFirstPerson_StillRestores()
        {
            Renderer head, torso, sleeve, unmanaged;
            var writer = WriterFixture(out head, out torso, out sleeve, out unmanaged);
            try
            {
                head.enabled = true;
                writer.SetFirstPerson(true);
                Assert.IsFalse(head.enabled, "legacy entry hides the head");
                writer.SetFirstPerson(true); // repeated request: no double snapshot
                Assert.IsFalse(head.enabled);

                writer.SetFirstPerson(false);
                Assert.IsTrue(head.enabled, "legacy entry restores the head");
                Assert.IsFalse(writer.FirstPersonActive);
            }
            finally
            {
                DestroyFixture(writer);
            }
        }

    }
}
