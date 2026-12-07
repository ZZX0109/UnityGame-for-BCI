using NUnit.Framework;
using UnityEngine;
using System.Globalization;

namespace Neuralife.VirtualHand.Tests
{
    public class HandJointRetargeterChannelTests
    {
        static readonly int[] FlexChannels =
        {
            0, 1, 2,
            4, 5, 6,
            8, 9, 10,
            12, 13, 14,
            16, 17, 18
        };

        [Test]
        public void FillIndependentControls_MapsEachFlexionJointToItsOwnChannel()
        {
            int frame = 0;
            foreach (bool mirrored in new[] { false, true })
            {
                foreach (int channel in FlexChannels)
                {
                    var poses = StraightHand(mirrored);
                    var validity = AllValid();
                    BendChannel(poses, channel, 40f);
                    ResetRotations(poses);

                    var controls = new float[20];
                    HandJointRetargeter.FillIndependentControls(controls, poses, validity, null);
                    var legacyControls = new float[20];
                    HandJointRetargeter.FillControls(legacyControls, poses, validity, null);
                    WriteTrace("independent_flexion",
                               mirrored ? "left_mirrored" : "right_reference", frame++,
                               "joint_position_bend", channel, 40f, "deg",
                               poses, validity, legacyControls, controls);

                    Assert.That(controls[channel], Is.EqualTo(40f / 90f).Within(0.01f),
                        "channel " + channel + " must reflect its own 40 degree joint bend");
                    foreach (int other in FlexChannels)
                        if (other != channel)
                            Assert.That(controls[other], Is.EqualTo(0f).Within(0.01f),
                                "bending channel " + channel + " moved non-target flex channel " + other);
                    foreach (int spreadChannel in new[] { 7, 11, 15, 19 })
                        Assert.That(controls[spreadChannel], Is.EqualTo(0.5f).Within(0.01f),
                            "bending channel " + channel + " leaked into spread channel " + spreadChannel);
                    if (channel >= 4)
                        Assert.That(controls[3], Is.EqualTo(0.5f).Within(0.01f),
                            "finger flexion must not move thumb opposition");
                }
            }
        }

        [Test]
        public void Provider_NeutralCaptureWaitsForCompleteOpenPoseAndRebasesPerSide()
        {
            var host = new GameObject("A2 neutral capture test");
            try
            {
                var provider = host.AddComponent<XRHandsPoseProvider>();
                Assert.IsFalse(provider.RequestIndependentRetargetingNeutralCapture(
                    SeatedHandSide.Right), "neutral capture is only available in the opt-in independent mode");

                provider.retargetingMode = HandJointRetargetingMode.IndependentJointAngles;
                Assert.IsTrue(provider.RequestIndependentRetargetingNeutralCapture(
                    SeatedHandSide.Right));

                var poses = StraightHand(false);
                var validity = AllValid();
                BendChannel(poses, 5, 80f);
                validity[(int)TrackedJoint.IndexDistal] = false;
                Assert.IsTrue(provider.SubmitTypedJointPayload(
                    SeatedHandSide.Right, ToTypedPayload(poses, validity)));
                Assert.AreEqual(IndependentRetargetingCalibrationState.WaitingForCompleteChannels,
                    provider.GetIndependentRetargetingCalibrationState(SeatedHandSide.Right));

                validity = AllValid();
                Assert.IsTrue(provider.SubmitTypedJointPayload(
                    SeatedHandSide.Right, ToTypedPayload(poses, validity)));
                Assert.AreEqual(IndependentRetargetingCalibrationState.WaitingForNeutralPose,
                    provider.GetIndependentRetargetingCalibrationState(SeatedHandSide.Right),
                    "a strongly flexed capture pose must not consume the neutral calibration request");

                poses = StraightHand(false);
                BendChannel(poses, 5, 18f);
                Assert.IsTrue(provider.SubmitTypedJointPayload(
                    SeatedHandSide.Right, ToTypedPayload(poses, AllValid())));
                Assert.AreEqual(IndependentRetargetingCalibrationState.Captured,
                    provider.GetIndependentRetargetingCalibrationState(SeatedHandSide.Right));
                Assert.IsTrue(provider.HasIndependentRetargetingNeutralCapture(
                    SeatedHandSide.Right));
                Assert.AreEqual(IndependentRetargetingCalibrationState.NotCaptured,
                    provider.GetIndependentRetargetingCalibrationState(SeatedHandSide.Left),
                    "left and right calibration state must remain independent");

                var controls = new float[20];
                Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Right, controls));
                Assert.That(controls[5], Is.EqualTo(0f).Within(0.01f),
                    "the captured PIP angle maps to neutral flexion");
                Assert.That(controls[7], Is.EqualTo(0.5f).Within(0.01f),
                    "the captured index fan maps to centered spread");
                Assert.That(controls[3], Is.EqualTo(0.5f).Within(0.01f),
                    "the captured thumb ray maps to centered opposition");

                Assert.IsTrue(provider.RequestIndependentRetargetingNeutralCapture(
                    SeatedHandSide.Left));
                var leftPose = StraightHand(true);
                BendChannel(leftPose, 5, 36f);
                Assert.IsTrue(provider.SubmitTypedJointPayload(
                    SeatedHandSide.Left, ToTypedPayload(leftPose, AllValid())));
                Assert.IsTrue(provider.HasIndependentRetargetingNeutralCapture(
                    SeatedHandSide.Left));
                Assert.AreEqual(IndependentRetargetingCalibrationState.Captured,
                    provider.GetIndependentRetargetingCalibrationState(SeatedHandSide.Right),
                    "capturing the left side must not replace the right reference");

                poses = StraightHand(false);
                BendChannel(poses, 5, 54f);
                Assert.IsTrue(provider.SubmitTypedJointPayload(
                    SeatedHandSide.Right, ToTypedPayload(poses, AllValid())));
                Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Right, controls));
                Assert.That(controls[5], Is.EqualTo(0.5f).Within(0.02f),
                    "closing from the captured 18 degree baseline to 54 degrees uses the remaining input range");

                leftPose = StraightHand(true);
                BendChannel(leftPose, 5, 54f);
                Assert.IsTrue(provider.SubmitTypedJointPayload(
                    SeatedHandSide.Left, ToTypedPayload(leftPose, AllValid())));
                Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Left, controls));
                Assert.That(controls[5], Is.EqualTo(1f / 3f).Within(0.02f),
                    "left calibration uses its own 36 degree neutral reference");

                validity = AllValid();
                validity[(int)TrackedJoint.IndexDistal] = false;
                Assert.IsTrue(provider.SubmitTypedJointPayload(
                    SeatedHandSide.Right, ToTypedPayload(poses, validity)));
                Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Right, controls));
                Assert.That(controls[5], Is.EqualTo(0.5f).Within(0.02f),
                    "an invalid calibrated channel holds its last mapped output without applying the neutral transform twice");

                Assert.IsTrue(provider.ClearIndependentRetargetingNeutralCapture(
                    SeatedHandSide.Right));
                Assert.IsFalse(provider.HasIndependentRetargetingNeutralCapture(
                    SeatedHandSide.Right));
                Assert.IsTrue(provider.HasIndependentRetargetingNeutralCapture(
                    SeatedHandSide.Left));
                Assert.AreEqual(IndependentRetargetingCalibrationState.NotCaptured,
                    provider.GetIndependentRetargetingCalibrationState(SeatedHandSide.Right));
                Assert.IsTrue(provider.SubmitTypedJointPayload(
                    SeatedHandSide.Right, ToTypedPayload(poses, AllValid())));
                Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Right, controls));
                Assert.That(controls[5], Is.EqualTo(0.6f).Within(0.02f),
                    "clearing calibration restores the uncalibrated candidate mapping");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void FillIndependentControlsWithValidity_MarksHeldChannelsAsUnmeasured()
        {
            var poses = StraightHand(false);
            var validity = AllValid();
            validity[(int)TrackedJoint.IndexDistal] = false;
            var fallback = new float[20];
            for (int i = 0; i < fallback.Length; i++) fallback[i] = 0.25f;
            fallback[5] = 0.73f;
            fallback[6] = 0.81f;
            var controls = new float[20];
            var channelValidity = new bool[20];
            for (int i = 0; i < channelValidity.Length; i++) channelValidity[i] = true;

            HandJointRetargeter.FillIndependentControlsWithValidity(
                controls, poses, validity, fallback, channelValidity);

            Assert.That(controls[5], Is.EqualTo(fallback[5]).Within(1e-6f),
                "the missing PIP landmark keeps the prior control value");
            Assert.That(controls[6], Is.EqualTo(fallback[6]).Within(1e-6f),
                "the missing DIP landmark keeps the prior control value");
            Assert.IsFalse(channelValidity[5], "held PIP output must not be reported as frame-valid");
            Assert.IsFalse(channelValidity[6], "held DIP output must not be reported as frame-valid");
            Assert.IsTrue(channelValidity[4], "MCP remains computable from its own valid segment triplet");
            Assert.IsTrue(channelValidity[7], "index spread remains computable without IndexDistal");
            Assert.IsTrue(channelValidity[8], "an unrelated finger remains frame-valid");

            for (int i = 0; i < channelValidity.Length; i++) channelValidity[i] = true;
            HandJointRetargeter.FillIndependentControlsWithValidity(
                new float[19], poses, validity, fallback, channelValidity);
            for (int i = 0; i < channelValidity.Length; i++)
                Assert.IsFalse(channelValidity[i],
                    "a refused control destination must not leave stale valid-channel bits");
        }

        [Test]
        public void FillIndependentControls_IgnoresOrientationOnlyChangesWithoutSegmentBend()
        {
            var poses = StraightHand(false);
            var validity = AllValid();
            poses[(int)TrackedJoint.IndexIntermediate] = new Pose(
                poses[(int)TrackedJoint.IndexIntermediate].position,
                Quaternion.Euler(45f, 0f, 0f));

            var controls = new float[20];
            HandJointRetargeter.FillIndependentControls(controls, poses, validity, null);

            Assert.That(controls[5], Is.EqualTo(0f).Within(0.01f),
                "absolute joint orientation without a changed segment angle is not a bend");
        }

        [Test]
        public void FillIndependentControls_BendAwayFromPalmDoesNotRegisterAsFlexion()
        {
            foreach (bool mirrored in new[] { false, true })
            {
                var poses = StraightHand(mirrored);
                var validity = AllValid();
                BendChannel(poses, 5, -30f);
                ResetRotations(poses);

                var controls = new float[20];
                HandJointRetargeter.FillIndependentControls(controls, poses, validity, null);

                Assert.That(controls[5], Is.EqualTo(0f).Within(0.01f),
                    "a bend away from the palm must not be reported as positive flexion");
            }
        }

        [Test]
        public void FillIndependentControls_CenteredSpreadIsSignedAndMirrorInvariant()
        {
            int frame = 0;
            foreach (bool mirrored in new[] { false, true })
            {
                var poses = StraightHand(mirrored);
                var validity = AllValid();
                var chain = new[]
                {
                    TrackedJoint.IndexMetacarpal, TrackedJoint.IndexProximal,
                    TrackedJoint.IndexIntermediate, TrackedJoint.IndexDistal,
                    TrackedJoint.IndexTip
                };
                float angle = mirrored ? -8f : 8f;
                RotateTail(poses, chain, 1, Vector3.forward, angle);

                var controls = new float[20];
                HandJointRetargeter.FillIndependentControls(controls, poses, validity, null,
                                                            maxSpreadAngleDeg: 20f);
                var legacyControls = new float[20];
                HandJointRetargeter.FillControls(legacyControls, poses, validity, null);
                WriteTrace("index_splay", mirrored ? "left_mirrored" : "right_reference",
                           frame++, "index_proximal_chain_splay", 7, angle, "deg",
                           poses, validity, legacyControls, controls);

                Assert.That(controls[7], Is.EqualTo(0.7f).Within(0.01f),
                    "index splay away from the middle finger must be positive for either hand");
                Assert.That(controls[4], Is.EqualTo(0f).Within(0.01f),
                    "lateral splay must not leak into MCP flexion");
                Assert.That(controls[11], Is.EqualTo(0.5f).Within(0.01f),
                    "the middle spread channel stays neutral when only index moves");
            }
        }

        [Test]
        public void FillIndependentControls_UsesRemainingPalmLandmarksDuringPartialTracking()
        {
            int frame = 0;
            var missingLandmarks = new[]
            {
                TrackedJoint.Palm,
                TrackedJoint.MiddleMetacarpal,
                TrackedJoint.LittleMetacarpal
            };

            foreach (bool mirrored in new[] { false, true })
            foreach (TrackedJoint missing in missingLandmarks)
            {
                var poses = StraightHand(mirrored);
                var validity = AllValid();
                var indexChain = new[]
                {
                    TrackedJoint.IndexMetacarpal, TrackedJoint.IndexProximal,
                    TrackedJoint.IndexIntermediate, TrackedJoint.IndexDistal,
                    TrackedJoint.IndexTip
                };
                float angle = mirrored ? -8f : 8f;
                RotateTail(poses, indexChain, 1, Vector3.forward, angle);
                validity[(int)missing] = false;

                var controls = new float[20];
                HandJointRetargeter.FillIndependentControls(controls, poses, validity,
                                                            null, maxSpreadAngleDeg: 20f);
                WriteTrace("partial_palm_frame", mirrored ? "left_mirrored" : "right_reference",
                           frame++, "index_splay_missing_" + missing, 7, angle, "deg",
                           poses, validity, new float[20], controls);

                Assert.That(controls[7], Is.EqualTo(0.7f).Within(0.01f),
                    "remaining palm landmarks must preserve the measured index spread when " + missing + " is unavailable");
                Assert.That(controls[4], Is.EqualTo(0f).Within(0.01f),
                    "partial tracking must not reinterpret index lateral splay as MCP flexion");
            }
        }

        [Test]
        public void FillIndependentControls_PreservesFallbackWhenPalmFrameIsUnavailable()
        {
            int frame = 0;
            foreach (bool mirrored in new[] { false, true })
            {
                var poses = StraightHand(mirrored);
                var validity = AllValid();
                var indexChain = new[]
                {
                    TrackedJoint.IndexMetacarpal, TrackedJoint.IndexProximal,
                    TrackedJoint.IndexIntermediate, TrackedJoint.IndexDistal,
                    TrackedJoint.IndexTip
                };
                float angle = mirrored ? -8f : 8f;
                RotateTail(poses, indexChain, 1, Vector3.forward, angle);
                validity[(int)TrackedJoint.Palm] = false;
                validity[(int)TrackedJoint.Wrist] = false;

                var fallback = new float[20];
                for (int channel = 0; channel < fallback.Length; channel++)
                    fallback[channel] = (channel + 1) / 25f;
                var controls = new float[20];
                var legacyControls = new float[20];
                HandJointRetargeter.FillIndependentControls(controls, poses, validity,
                                                            fallback, maxSpreadAngleDeg: 20f);
                HandJointRetargeter.FillControls(legacyControls, poses, validity, fallback);
                WriteTrace("palm_frame_unavailable", mirrored ? "left_mirrored" : "right_reference",
                           frame++, "index_splay_without_palm_or_wrist", 4, angle, "deg",
                           poses, validity, legacyControls, controls);

                CollectionAssert.AreEqual(fallback, controls,
                    "without a signed palm reference, the independent candidate must preserve the last accepted channel state");
            }
        }

        [Test]
        public void FillIndependentControls_ThumbOppositionUsesSignedCenteredRangeForBothHands()
        {
            int frame = 0;
            foreach (bool mirrored in new[] { false, true })
            {
                var poses = StraightHand(mirrored);
                var validity = AllValid();
                var controls = new float[20];
                var legacyControls = new float[20];
                string hand = mirrored ? "left_mirrored" : "right_reference";

                HandJointRetargeter.FillIndependentControls(controls, poses, validity, null);
                HandJointRetargeter.FillControls(legacyControls, poses, validity, null);
                WriteTrace("thumb_opposition", hand, frame++,
                           "unopposed_reference_pose", 3, 0f, "deg",
                           poses, validity, legacyControls, controls);
                Assert.That(controls[3], Is.EqualTo(0.5f).Within(0.01f),
                    "the unopposed reference pose must leave centered opposition neutral");

                Vector3 palm = poses[(int)TrackedJoint.Palm].position;
                Vector3 thumbBase = poses[(int)TrackedJoint.ThumbMetacarpal].position;
                Vector3 indexBase = poses[(int)TrackedJoint.IndexMetacarpal].position;
                Vector3 longitudinal = poses[(int)TrackedJoint.MiddleMetacarpal].position - palm;
                Vector3 lateral = poses[(int)TrackedJoint.LittleMetacarpal].position - indexBase;
                Vector3 palmNormal = Vector3.Cross(longitudinal, lateral).normalized;
                Vector3 awayFromIndex = thumbBase - indexBase;
                float oppositionSign = Mathf.Sign(Vector3.SignedAngle(
                    awayFromIndex, longitudinal, palmNormal));
                Vector3 neutralRay = poses[(int)TrackedJoint.ThumbProximal].position - thumbBase;
                float thumbLength = neutralRay.magnitude;
                neutralRay.Normalize();

                Quaternion towardWristHalfRange = Quaternion.AngleAxis(
                    -oppositionSign * 90f, palmNormal);
                poses[(int)TrackedJoint.ThumbProximal] = new Pose(
                    thumbBase + towardWristHalfRange * neutralRay * thumbLength,
                    Quaternion.identity);
                HandJointRetargeter.FillIndependentControls(controls, poses, validity, null);
                Assert.That(controls[3], Is.EqualTo(0.25f).Within(0.01f),
                    "motion opposite the distal-palm opposition direction must use the lower half-range");

                Quaternion towardFingertipsHalfRange = Quaternion.AngleAxis(
                    oppositionSign * 90f, palmNormal);
                poses[(int)TrackedJoint.ThumbProximal] = new Pose(
                    thumbBase + towardFingertipsHalfRange * neutralRay * thumbLength,
                    Quaternion.identity);
                HandJointRetargeter.FillIndependentControls(controls, poses, validity, null);
                Assert.That(controls[3], Is.EqualTo(0.75f).Within(0.01f),
                    "motion along the distal-palm opposition direction must use the upper half-range");

                poses[(int)TrackedJoint.ThumbProximal] = new Pose(indexBase,
                                                                  Quaternion.identity);
                HandJointRetargeter.FillIndependentControls(controls, poses, validity, null);
                HandJointRetargeter.FillControls(legacyControls, poses, validity, null);
                WriteTrace("thumb_opposition", hand, frame++,
                           "thumb_ray_aligned_to_index_base", 3, 180f, "deg",
                           poses, validity, legacyControls, controls);
                Assert.That(controls[3], Is.EqualTo(1f).Within(0.01f),
                    "a thumb ray aligned toward the index base must reach the opposition endpoint");
                Assert.That(thumbBase, Is.Not.EqualTo(indexBase));
            }
        }

        [Test]
        public void FillIndependentControls_PreservesOnlyChannelsWhoseRequiredJointsAreMissing()
        {
            var poses = StraightHand(false);
            var validity = AllValid();
            validity[(int)TrackedJoint.IndexDistal] = false;
            var fallback = new float[20];
            for (int i = 0; i < fallback.Length; i++)
                fallback[i] = (i + 1) / 25f;

            var controls = new float[20];
            HandJointRetargeter.FillIndependentControls(controls, poses, validity, fallback);

            Assert.That(controls[4], Is.EqualTo(0f).Within(0.01f),
                "index MCP remains measurable without the distal joint");
            Assert.That(controls[5], Is.EqualTo(fallback[5]).Within(1e-6f),
                "missing distal data preserves only the dependent PIP fallback");
            Assert.That(controls[6], Is.EqualTo(fallback[6]).Within(1e-6f),
                "missing distal data preserves the DIP fallback");
            Assert.That(controls[8], Is.EqualTo(0f).Within(0.01f),
                "unrelated middle finger remains measurable");
        }

        [Test]
        public void FillIndependentControls_UnmeasuredCenteredChannelsStartNeutral()
        {
            var controls = new float[20];
            HandJointRetargeter.FillIndependentControls(controls, null, null, null);

            for (int channel = 3; channel < 20; channel += 4)
                Assert.That(controls[channel], Is.EqualTo(0.5f).Within(1e-6f),
                    "centered channel " + channel + " must start at its neutral value");
        }

        static void WriteTrace(string scenario, string hand, int frame,
                               string perturbation, int controlChannel, float inputValue,
                               string inputUnit, Pose[] joints, bool[] validity,
                               float[] legacyControls, float[] independentControls)
        {
            string legacyValues = string.Join(",", System.Array.ConvertAll(legacyControls,
                value => value.ToString("R", CultureInfo.InvariantCulture)));
            string independentValues = string.Join(",", System.Array.ConvertAll(independentControls,
                value => value.ToString("R", CultureInfo.InvariantCulture)));
            var jointSamples = new System.Text.StringBuilder("[");
            for (int jointId = 1; jointId <= (int)TrackedJoint.LittleTip; jointId++)
            {
                if (jointId > 1) jointSamples.Append(",");
                bool valid = joints != null && jointId < joints.Length &&
                             validity != null && jointId < validity.Length &&
                             validity[jointId];
                jointSamples.Append("{\"id\":").Append(jointId)
                    .Append(",\"name\":\"")
                    .Append(System.Enum.GetName(typeof(TrackedJoint), jointId))
                    .Append("\",\"valid\":").Append(valid ? "true" : "false");
                if (valid)
                {
                    Pose pose = joints[jointId];
                    jointSamples.Append(",\"position\":[")
                        .Append(pose.position.x.ToString("R", CultureInfo.InvariantCulture)).Append(",")
                        .Append(pose.position.y.ToString("R", CultureInfo.InvariantCulture)).Append(",")
                        .Append(pose.position.z.ToString("R", CultureInfo.InvariantCulture)).Append("]")
                        .Append(",\"rotation_xyzw\":[")
                        .Append(pose.rotation.x.ToString("R", CultureInfo.InvariantCulture)).Append(",")
                        .Append(pose.rotation.y.ToString("R", CultureInfo.InvariantCulture)).Append(",")
                        .Append(pose.rotation.z.ToString("R", CultureInfo.InvariantCulture)).Append(",")
                        .Append(pose.rotation.w.ToString("R", CultureInfo.InvariantCulture)).Append("]");
                }
                else
                {
                    jointSamples.Append(",\"position\":null,\"rotation_xyzw\":null");
                }
                jointSamples.Append("}");
            }
            jointSamples.Append("]");
            string json = "{\"schema\":\"neuralife-a2-synthetic-control-trace/v1\"," +
                "\"source\":\"Unity EditMode synthetic fixture\",\"hand\":\"" + hand +
                "\",\"scenario\":\"" + scenario + "\",\"frame\":" + frame +
                ",\"control_channel\":" + controlChannel +
                ",\"perturbation\":\"" + perturbation + "\",\"input_value\":" +
                inputValue.ToString("R", CultureInfo.InvariantCulture) +
                ",\"input_unit\":\"" + inputUnit +
                "\",\"joint_position_unit\":\"synthetic_unity_unit\"," +
                "\"joint_sample_count\":" + (int)TrackedJoint.LittleTip +
                ",\"joint_samples\":" + jointSamples +
                ",\"control_unit\":\"normalized_0_1\"," +
                "\"legacy_controls\":[" + legacyValues + "]," +
                "\"independent_controls\":[" + independentValues + "]}";
            TestContext.WriteLine("A2_TRACE:" + json);
        }

        static Pose[] StraightHand(bool mirrorX)
        {
            var poses = new Pose[(int)TrackedJointLayout.JointCount];
            Set(poses, TrackedJoint.Wrist, 0f, 0f, 0f, mirrorX);
            Set(poses, TrackedJoint.Palm, 0f, 1f, 0f, mirrorX);

            Set(poses, TrackedJoint.ThumbMetacarpal, -0.5f, 2f, 0f, mirrorX);
            Set(poses, TrackedJoint.ThumbProximal, -1f, 3f, 0f, mirrorX);
            Set(poses, TrackedJoint.ThumbDistal, -1.5f, 4f, 0f, mirrorX);
            Set(poses, TrackedJoint.ThumbTip, -2f, 5f, 0f, mirrorX);

            SetFinger(poses, mirrorX, -0.35f,
                      TrackedJoint.IndexMetacarpal, TrackedJoint.IndexProximal,
                      TrackedJoint.IndexIntermediate, TrackedJoint.IndexDistal,
                      TrackedJoint.IndexTip);
            SetFinger(poses, mirrorX, 0f,
                      TrackedJoint.MiddleMetacarpal, TrackedJoint.MiddleProximal,
                      TrackedJoint.MiddleIntermediate, TrackedJoint.MiddleDistal,
                      TrackedJoint.MiddleTip);
            SetFinger(poses, mirrorX, 0.35f,
                      TrackedJoint.RingMetacarpal, TrackedJoint.RingProximal,
                      TrackedJoint.RingIntermediate, TrackedJoint.RingDistal,
                      TrackedJoint.RingTip);
            SetFinger(poses, mirrorX, 0.7f,
                      TrackedJoint.LittleMetacarpal, TrackedJoint.LittleProximal,
                      TrackedJoint.LittleIntermediate, TrackedJoint.LittleDistal,
                      TrackedJoint.LittleTip);
            return poses;
        }

        static void SetFinger(Pose[] poses, bool mirrorX, float x,
                              TrackedJoint metacarpal, TrackedJoint proximal,
                              TrackedJoint intermediate, TrackedJoint distal,
                              TrackedJoint tip)
        {
            Set(poses, metacarpal, x, 1.7f, 0f, mirrorX);
            Set(poses, proximal, x, 2.7f, 0f, mirrorX);
            Set(poses, intermediate, x, 3.7f, 0f, mirrorX);
            Set(poses, distal, x, 4.7f, 0f, mirrorX);
            Set(poses, tip, x, 5.7f, 0f, mirrorX);
        }

        static void Set(Pose[] poses, TrackedJoint joint,
                        float x, float y, float z, bool mirrorX)
        {
            poses[(int)joint] = new Pose(
                new Vector3(mirrorX ? -x : x, y, z), Quaternion.identity);
        }

        static bool[] AllValid()
        {
            var validity = new bool[(int)TrackedJointLayout.JointCount];
            for (int i = 1; i <= (int)TrackedJoint.LittleTip; i++)
                validity[i] = true;
            return validity;
        }

        static PublicJointSample[] ToTypedPayload(Pose[] poses, bool[] validity)
        {
            var payload = new PublicJointSample[(int)TrackedJoint.LittleTip];
            for (int jointId = 1; jointId <= (int)TrackedJoint.LittleTip; jointId++)
                payload[jointId - 1] = new PublicJointSample((TrackedJoint)jointId,
                    poses[jointId], validity[jointId], "synthetic-neutral-calibration");
            return payload;
        }

        static void ResetRotations(Pose[] poses)
        {
            for (int i = 1; i < poses.Length; i++)
                poses[i] = new Pose(poses[i].position, Quaternion.identity);
        }

        static void BendChannel(Pose[] poses, int channel, float angleDeg)
        {
            TrackedJoint[] chain;
            int vertexIndex;
            if (channel < 3)
            {
                chain = new[]
                {
                    TrackedJoint.Palm, TrackedJoint.ThumbMetacarpal,
                    TrackedJoint.ThumbProximal, TrackedJoint.ThumbDistal,
                    TrackedJoint.ThumbTip
                };
                vertexIndex = channel + 1;
            }
            else
            {
                switch (channel / 4)
                {
                    case 1: chain = new[] { TrackedJoint.IndexMetacarpal, TrackedJoint.IndexProximal, TrackedJoint.IndexIntermediate, TrackedJoint.IndexDistal, TrackedJoint.IndexTip }; break;
                    case 2: chain = new[] { TrackedJoint.MiddleMetacarpal, TrackedJoint.MiddleProximal, TrackedJoint.MiddleIntermediate, TrackedJoint.MiddleDistal, TrackedJoint.MiddleTip }; break;
                    case 3: chain = new[] { TrackedJoint.RingMetacarpal, TrackedJoint.RingProximal, TrackedJoint.RingIntermediate, TrackedJoint.RingDistal, TrackedJoint.RingTip }; break;
                    default: chain = new[] { TrackedJoint.LittleMetacarpal, TrackedJoint.LittleProximal, TrackedJoint.LittleIntermediate, TrackedJoint.LittleDistal, TrackedJoint.LittleTip }; break;
                }
                vertexIndex = channel % 4 + 1;
            }

            Vector3 previous = poses[(int)chain[vertexIndex - 1]].position;
            Vector3 vertex = poses[(int)chain[vertexIndex]].position;
            Vector3 forward = (vertex - previous).normalized;
            Vector3 palmLongitudinal = poses[(int)TrackedJoint.MiddleMetacarpal].position -
                                       poses[(int)TrackedJoint.Palm].position;
            Vector3 palmLateral = poses[(int)TrackedJoint.LittleMetacarpal].position -
                                  poses[(int)TrackedJoint.IndexMetacarpal].position;
            Vector3 palmNormal = Vector3.Cross(palmLongitudinal, palmLateral).normalized;
            Vector3 flexAxis = Vector3.Cross(palmNormal, forward).normalized;
            Quaternion bend = Quaternion.AngleAxis(angleDeg, flexAxis);
            for (int i = vertexIndex + 1; i < chain.Length; i++)
            {
                int index = (int)chain[i];
                Vector3 relative = poses[index].position - vertex;
                poses[index] = new Pose(vertex + bend * relative,
                                        bend * poses[index].rotation);
            }
        }

        static void RotateTail(Pose[] poses, TrackedJoint[] chain,
                               int vertexIndex, Vector3 axis, float angleDeg)
        {
            Vector3 pivot = poses[(int)chain[vertexIndex]].position;
            Quaternion rotation = Quaternion.AngleAxis(angleDeg, axis);
            for (int i = vertexIndex + 1; i < chain.Length; i++)
            {
                int index = (int)chain[i];
                Vector3 relative = poses[index].position - pivot;
                poses[index] = new Pose(pivot + rotation * relative, poses[index].rotation);
            }
        }
    }
}
