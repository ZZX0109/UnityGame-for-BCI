using System.Globalization;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Body;
using StreetCrossing.Integration;

namespace StreetCrossing.Tests.EditMode
{
    /// <summary>
    /// Integration over the actual delivered FirstPersonFullBody prefab: the
    /// authored flexion-range calibration must map REAL measured joint bends onto
    /// the driver's control span. Closing the tracked joints to the same geometric
    /// bend the authored closed clip produces must read control 1; the authored
    /// open pose must read 0 — measured on bone geometry, not restated thresholds.
    /// </summary>
    public sealed class NativeFlexionCalibrationTests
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
        public void AuthoredOpenAndClosedBendsMapToControlSpan()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab, "The test requires the delivered full-body prefab.");

            _instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            FullBodyPoseController controller = _instance.GetComponentInChildren<FullBodyPoseController>(true);
            HandRigDriver driver = _instance.GetComponentInChildren<HandRigDriver>(true);
            Assert.IsNotNull(controller);
            Assert.IsNotNull(driver);
            Assert.IsTrue(driver.CacheBones(), "the Elena driver must resolve its rig");
            ElenaWristAligner.HealBody(_instance.transform);

            // Calibrate exactly like the runtime: pose the model at the authored
            // open and closed clips, measure the 15 triplet bends on the bones.
            var openBend = new float[15];
            var closedBend = new float[15];
            Assert.IsTrue(MeasureClips(driver, openBend, closedBend),
                "every flexion landmark must exist on the native rig");

            // Record every measured channel so the QA run can distinguish real
            // articulation from authored channels that are stationary or inverted.
            int calibratedChannels = 0;
            for (int i = 0; i < 15; i++)
            {
                Assert.IsFalse(float.IsNaN(openBend[i]) || float.IsInfinity(openBend[i]) ||
                               float.IsNaN(closedBend[i]) || float.IsInfinity(closedBend[i]),
                    $"channel {i} must have finite open and closed bends");
                Assert.That(openBend[i], Is.InRange(0f, 180f), $"open channel {i} must be a valid bend");
                Assert.That(closedBend[i], Is.InRange(0f, 180f), $"closed channel {i} must be a valid bend");
                if (closedBend[i] - openBend[i] >= 0.5f) calibratedChannels++;
            }
            TestContext.WriteLine("Native flexion open bends (deg): " + FormatBends(openBend));
            TestContext.WriteLine("Native flexion closed bends (deg): " + FormatBends(closedBend));
            TestContext.WriteLine("Native flexion deltas (deg): " + FormatDeltas(openBend, closedBend));
            TestContext.WriteLine("Native flexion calibrated channels: " + calibratedChannels + "/15");
            Assert.Greater(calibratedChannels, 0,
                "The authored clips must articulate at least one channel for range calibration to be exercised.");

            var validity = new bool[(int)TrackedJoint.JointCount];
            for (int i = 0; i < validity.Length; i++) validity[i] = true;

            // A tracked hand bent exactly like the authored CLOSED clip → control 1.
            var joints = SynthesizeJointsFromBends(closedBend);
            AssertSyntheticBends(closedBend, joints, "closed");
            var destination = new float[20];
            var fallback = new float[20];
            for (int i = 0; i < 20; i++) fallback[i] = 0.5f;   // detect non-writes
            HandJointRetargeter.FillControls(destination, joints, validity, fallback,
                openBend, closedBend, 90f);

            for (int finger = 0; finger < 5; finger++)
                for (int channel = 0; channel < 3; channel++)
                    AssertChannel(destination, openBend, closedBend, closedBend, finger, channel, 1f);

            // A tracked hand held at the authored OPEN clip's bends → control 0.
            joints = SynthesizeJointsFromBends(openBend);
            AssertSyntheticBends(openBend, joints, "open");
            HandJointRetargeter.FillControls(destination, joints, validity, fallback,
                openBend, closedBend, 90f);

            for (int finger = 0; finger < 5; finger++)
                for (int channel = 0; channel < 3; channel++)
                    AssertChannel(destination, openBend, closedBend, openBend, finger, channel, 0f);
        }

        /// <summary>
        /// A non-degenerate authored range maps the clip's closed/open bend to
        /// control 1/0; a degenerate range (the clip does not articulate that
        /// channel) falls back to raw bend/90 normalization, which must equal
        /// Clamp01(sampledBend/90) at that sample.
        /// </summary>
        static void AssertChannel(float[] destination, float[] openBend, float[] closedBend,
                                  float[] sampledBend,
                                  int finger, int channel, float expected)
        {
            int i = finger * 3 + channel;
            float control = destination[finger * 4 + channel];
            if (closedBend[i] - openBend[i] >= 0.5f)
                Assert.That(control, Is.EqualTo(expected).Within(0.02f),
                    $"finger {finger} channel {channel}: authored range must map closed->1/open->0");
            else
                Assert.That(control, Is.EqualTo(Mathf.Clamp01(sampledBend[i] / 90f)).Within(0.02f),
                    $"finger {finger} channel {channel}: degenerate range must fall back to raw normalization");
        }

        [Test]
        public void HalfwayBendMapsToHalfControl()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FullBodyPrefabPath);
            Assert.IsNotNull(prefab);
            _instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;

            HandRigDriver driver = _instance.GetComponentInChildren<HandRigDriver>(true);
            Assert.IsTrue(driver.CacheBones());
            ElenaWristAligner.HealBody(_instance.transform);

            var openBend = new float[15];
            var closedBend = new float[15];
            Assert.IsTrue(MeasureClips(driver, openBend, closedBend));

            var midpoint = new float[15];
            for (int i = 0; i < 15; i++)
                midpoint[i] = 0.5f * (openBend[i] + closedBend[i]);

            var validity = new bool[(int)TrackedJoint.JointCount];
            for (int i = 0; i < validity.Length; i++) validity[i] = true;
            var joints = SynthesizeJointsFromBends(midpoint);
            AssertSyntheticBends(midpoint, joints, "midpoint");
            var destination = new float[20];
            var fallback = new float[20];
            for (int i = 0; i < 20; i++) fallback[i] = 0.5f;
            HandJointRetargeter.FillControls(destination, joints, validity, fallback,
                openBend, closedBend, 90f);

            for (int finger = 0; finger < 5; finger++)
                for (int channel = 0; channel < 3; channel++)
                    AssertChannel(destination, openBend, closedBend, midpoint, finger, channel, 0.5f);
        }

        /// <summary>
        /// Poses the actual model at each authored clip through the real driver
        /// path and records the geometric bend of all 15 triplets.
        /// </summary>
        static bool MeasureClips(HandRigDriver driver, float[] openBend, float[] closedBend)
        {
            float[] openControls = PoseLibrary.OpenPose(driver);
            float[] fistControls = PoseLibrary.FistPose(driver);
            if (openControls == null || fistControls == null)
                return false;

            float[] savedControls = (float[])driver.LastControls.Clone();
            Transform[] transforms = driver.GetComponentsInChildren<Transform>(true);
            var savedRotations = new Quaternion[transforms.Length];
            for (int i = 0; i < transforms.Length; i++) savedRotations[i] = transforms[i].localRotation;

            try
            {
                driver.SetControls(openControls);
                if (!MeasureAllTriplets(driver, openBend)) return false;
                driver.SetControls(fistControls);
                if (!MeasureAllTriplets(driver, closedBend)) return false;
                return true;
            }
            finally
            {
                driver.SetControls(savedControls);
                for (int i = 0; i < transforms.Length; i++)
                    if (transforms[i]) transforms[i].localRotation = savedRotations[i];
            }
        }

        static bool MeasureAllTriplets(HandRigDriver driver, float[] bends)
        {
            for (int finger = 0; finger < 5; finger++)
            {
                for (int channel = 0; channel < 3; channel++)
                {
                    if (!HandJointRetargeter.TryGetFlexionTriplet(finger, channel,
                            out TrackedJoint a, out TrackedJoint m, out TrackedJoint b))
                        return false;

                    Transform aBone = FindBone(driver.transform, a);
                    Transform mBone = FindBone(driver.transform, m);
                    Transform bBone = FindBone(driver.transform, b);
                    if (!aBone || !mBone || !bBone)
                        return false;

                    float bend = HandJointRetargeter.BendDeg(
                        aBone.position, mBone.position, bBone.position);
                    if (float.IsNaN(bend) || float.IsInfinity(bend) || bend < 0f || bend > 180f)
                        return false;
                    bends[finger * 3 + channel] = bend;
                }
            }
            return true;
        }

        /// <summary>
        /// Builds a single continuous tracked-joint chain per finger. Every
        /// requested bend is the cumulative turn from the previous segment, and
        /// every shared joint is written exactly once.
        /// </summary>
        static Pose[] SynthesizeJointsFromBends(float[] bends)
        {
            var poses = new Pose[(int)TrackedJoint.JointCount];
            poses[(int)TrackedJoint.Palm] = new Pose(Vector3.up * 0.02f, Quaternion.identity);
            poses[(int)TrackedJoint.Wrist] = Pose.identity;

            for (int finger = 0; finger < 5; finger++)
            {
                var chain = new TrackedJoint[5];
                for (int channel = 0; channel < 3; channel++)
                {
                    Assert.IsTrue(HandJointRetargeter.TryGetFlexionTriplet(finger, channel,
                        out TrackedJoint a, out TrackedJoint m, out TrackedJoint b));
                    if (channel == 0)
                    {
                        chain[0] = a;
                        chain[1] = m;
                        chain[2] = b;
                    }
                    else
                    {
                        Assert.AreEqual(chain[channel], a,
                            $"finger {finger} channel {channel} must continue the previous triplet");
                        Assert.AreEqual(chain[channel + 1], m,
                            $"finger {finger} channel {channel} must reuse the previous endpoint");
                        chain[channel + 2] = b;
                    }
                }

                Vector3 position = finger == 0 ? Vector3.zero : new Vector3((finger - 2) * 0.06f, 0f, 0f);
                Vector3 direction = Vector3.forward;
                poses[(int)chain[0]] = new Pose(position, Quaternion.identity);
                for (int segment = 1; segment < chain.Length; segment++)
                {
                    // The first edge establishes the straight incoming segment;
                    // each measured joint bend turns the next edge.
                    if (segment > 1)
                    {
                        float bend = bends[finger * 3 + segment - 2];
                        direction = Quaternion.AngleAxis(bend, Vector3.right) * direction;
                    }
                    position += direction * 0.04f;
                    poses[(int)chain[segment]] = new Pose(position, Quaternion.identity);
                }
            }
            return poses;
        }

        static void AssertSyntheticBends(float[] requested, Pose[] joints, string sampleName)
        {
            for (int finger = 0; finger < 5; finger++)
                for (int channel = 0; channel < 3; channel++)
                {
                    Assert.IsTrue(HandJointRetargeter.TryGetFlexionTriplet(finger, channel,
                        out TrackedJoint a, out TrackedJoint m, out TrackedJoint b));
                    float measured = HandJointRetargeter.BendDeg(
                        joints[(int)a].position, joints[(int)m].position, joints[(int)b].position);
                    Assert.That(measured, Is.EqualTo(requested[finger * 3 + channel]).Within(0.02f),
                        $"{sampleName} synthetic finger {finger} channel {channel} must preserve requested bend");
                }
        }

        static string FormatBends(float[] bends)
        {
            var values = new string[bends.Length];
            for (int i = 0; i < bends.Length; i++)
                values[i] = bends[i].ToString("F2", CultureInfo.InvariantCulture);
            return string.Join(", ", values);
        }

        static string FormatDeltas(float[] openBend, float[] closedBend)
        {
            var values = new string[openBend.Length];
            for (int i = 0; i < values.Length; i++)
                values[i] = (closedBend[i] - openBend[i]).ToString("F2", CultureInfo.InvariantCulture);
            return string.Join(", ", values);
        }

        static Transform FindBone(Transform root, TrackedJoint joint)
        {
            string boneName = HandJointRetargeter.ElenaBoneName(joint);
            if (boneName == null) return null;
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                if (ElenaNativeRigProfile.MatchesBone(candidate.name, boneName))
                    return candidate;
            return null;
        }
    }
}
