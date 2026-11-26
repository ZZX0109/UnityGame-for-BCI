using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using StreetCrossing.Integration;

namespace StreetCrossing.Tests.EditMode
{
    /// <summary>
    /// Regression for the controller-fallback handedness bug: one rendered palm
    /// faced forward while the other faced backward because both controllers fed
    /// the same raw grip quaternion into a per-side geometric palm frame whose
    /// normal flips for mirrored anatomy. The fix maps the grip rotation into the
    /// per-side tracked convention (<see cref="StreetTrackedHands.ControllerGripToPalmFrame"/>);
    /// this test pins that a COMMON controller orientation renders matching
    /// physical palm directions on both actual prefab hands.
    /// </summary>
    public sealed class StreetTrackedHandsControllerHandednessTests
    {
        const string FullBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        GameObject _instance;

        [TearDown]
        public void TearDown()
        {
            if (_instance)
                Object.DestroyImmediate(_instance);
        }

        [Test]
        public void CommonGripRotationRendersMatchingPhysicalPalmDirectionsOnBothHands()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "The test requires the delivered full-body prefab.");

            _instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsNotNull(_instance);

            FullBodyPoseController controller = _instance.GetComponentInChildren<FullBodyPoseController>(true);
            Assert.IsNotNull(controller);

            HandRigDriver[] drivers = controller.GetComponentsInChildren<HandRigDriver>(true);
            Assert.AreEqual(2, drivers.Length, "The prefab should contain both Elena hand drivers.");
            foreach (var candidate in drivers)
                Assert.IsTrue(candidate && candidate.CacheBones(),
                    "The real Elena driver must resolve and initialize its finger rig.");

            ElenaWristAligner.HealBody(_instance.transform);

            var trackedHands = _instance.AddComponent<StreetTrackedHands>();
            trackedHands.Bind(controller, null);

            // Both controllers in the same physical pose: pointing world +Z, tops up.
            Quaternion commonGrip = Quaternion.identity;
            Quaternion rightPalm = StreetTrackedHands.ControllerGripToPalmFrame(commonGrip, SeatedHandSide.Right);
            Quaternion leftPalm = StreetTrackedHands.ControllerGripToPalmFrame(commonGrip, SeatedHandSide.Left);

            // The mapping must actually differ per side — the raw grip fed to both
            // sides is exactly the regression this test exists to catch. Identity
            // vs a 180° roll are antipodal here.
            float sideAngle = Quaternion.Angle(rightPalm, leftPalm);
            Assert.Greater(sideAngle, 179f,
                "the per-side mapping must flip exactly one side's palm convention");

            Assert.IsTrue(trackedHands.ApplyTrackedPalmOrientation(SeatedHandSide.Right, rightPalm),
                "the right wrist must accept the mapped controller palm frame");
            Assert.IsTrue(trackedHands.ApplyTrackedPalmOrientation(SeatedHandSide.Left, leftPalm),
                "the left wrist must accept the mapped controller palm frame");

            Vector3 rightForward, rightNormal, leftForward, leftNormal;
            MeasureRenderedPalm(controller.rightWrist, out rightForward, out rightNormal);
            MeasureRenderedPalm(controller.leftWrist, out leftForward, out leftNormal);

            Assert.Less(Vector3.Angle(rightNormal, leftNormal), 1f,
                "both rendered palms must physically face the same way for a common grip");
            Assert.Less(Vector3.Angle(rightForward, leftForward), 1f,
                "both rendered fingers must point the same way for a common grip");

            // And they must face the anatomically correct way: palms down (away from
            // the grip's handle-top up axis), fingers along the pointing direction.
            Vector3 gripUp = commonGrip * Vector3.up;
            Assert.Greater(Vector3.Dot(rightNormal, -gripUp), 0.9f,
                "the right rendered palm must face away from the grip's handle-top axis");
            Assert.Greater(Vector3.Dot(leftNormal, -gripUp), 0.9f,
                "the left rendered palm must face away from the grip's handle-top axis");
            Vector3 gripForward = commonGrip * Vector3.forward;
            Assert.Greater(Vector3.Dot(rightForward, gripForward), 0.9f,
                "the right rendered fingers must follow the pointing direction");
            Assert.Greater(Vector3.Dot(leftForward, gripForward), 0.9f,
                "the left rendered fingers must follow the pointing direction");
        }

        [Test]
        public void ControllerGripToPalmFrame_FollowsTheDocumentedConvention()
        {
            Quaternion grip = Quaternion.Euler(30f, 40f, 50f);

            Quaternion right = StreetTrackedHands.ControllerGripToPalmFrame(grip, SeatedHandSide.Right);
            Quaternion left = StreetTrackedHands.ControllerGripToPalmFrame(grip, SeatedHandSide.Left);

            // Right: 180° roll about the pointing axis keeps the grip forward but
            // negates the frame's up (palm normal out of the palm).
            Assert.Less(Quaternion.Angle(right * Quaternion.Euler(0f, 0f, 180f), grip), 0.1f,
                "right maps to grip rolled 180° about the pointing axis");
            Assert.AreEqual(grip, left, "left already matches the mirrored tracked convention");
        }

        /// <summary>
        /// Physical palm direction of a rendered Elena hand copy: the landmark
        /// triangle normal from the same wrist/middle/index measurements the
        /// runtime capture uses. Mirrored anatomy reverses the triangle normal;
        /// account for chirality to measure the physical palm on each side.
        /// </summary>
        static void MeasureRenderedPalm(Transform wrist, out Vector3 forward, out Vector3 palmNormal)
        {
            Transform modelWrist = FindLandmark(wrist, "hand.R_02");
            Transform middleBase = FindLandmark(wrist, "middle_01.R_025");
            Transform indexBase = FindLandmark(wrist, "index_01.R_017");
            Assert.IsNotNull(modelWrist);
            Assert.IsNotNull(middleBase);
            Assert.IsNotNull(indexBase);

            forward = (middleBase.position - modelWrist.position).normalized;
            palmNormal = Vector3.Cross(forward, indexBase.position - modelWrist.position).normalized;
            var driver = wrist.GetComponentInChildren<HandRigDriver>(true);
            Assert.IsNotNull(driver);
            if (driver.IsMirrored) palmNormal = -palmNormal;
        }

        static Transform FindLandmark(Transform wrist, string semanticName)
        {
            foreach (Transform candidate in wrist.GetComponentsInChildren<Transform>(true))
                if (ElenaNativeRigProfile.MatchesBone(candidate.name, semanticName))
                    return candidate;
            return null;
        }
    }
}
