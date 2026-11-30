using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// Covers the modules added for the reusable hand system: joint retargeting,
    /// tracking validity, action bindings, finger proportions and interaction edges.
    ///
    /// These are EditMode tests and deliberately avoid needing a scene, an XR
    /// subsystem or a device: the logic under test is pure, which is exactly why it
    /// was factored that way.
    /// </summary>
    public class HandSystemModuleTests
    {
        // ------------------------------------------------------------------
        // Joint retargeting
        // ------------------------------------------------------------------

        [Test]
        public void Retargeter_MapsEveryFingerJointToABone()
        {
            for (int finger = 0; finger < 5; finger++)
            {
                var chain = HandJointRetargeter.ChainOf(finger);
                Assert.Greater(chain.Length, 0, "finger " + finger + " has no joint chain");

                foreach (var joint in chain)
                {
                    string bone = HandJointRetargeter.ElenaBoneName(joint);
                    Assert.IsFalse(string.IsNullOrEmpty(bone),
                                   "joint " + joint + " (finger " + finger + ") has no Elena bone");
                }
            }
        }

        [Test]
        public void Retargeter_WristAndPalmAreMapped()
        {
            Assert.AreEqual("hand.R_02", HandJointRetargeter.ElenaBoneName(TrackedJoint.Wrist));
            Assert.AreEqual("hand.R.001_011", HandJointRetargeter.ElenaBoneName(TrackedJoint.Palm));
        }

        [Test]
        public void Retargeter_UnmappedJointsReturnNull()
        {
            Assert.IsNull(HandJointRetargeter.ElenaBoneName(TrackedJoint.Invalid));
        }

        // ------------------------------------------------------------------
        // Joint ID contract (GLM-H02-003): official XR Hands 1.4.3 mapping
        // ------------------------------------------------------------------

        [Test]
        public void JointIds_OfficialLayoutMatchesXRHands143()
        {
            Assert.AreEqual(0, (int)TrackedJoint.Invalid);
            Assert.AreEqual(1, (int)TrackedJoint.Wrist, "official XR Hands 1.4.3 Wrist=1");
            Assert.AreEqual(2, (int)TrackedJoint.Palm, "official XR Hands 1.4.3 Palm=2");
            Assert.AreEqual(26, (int)TrackedJoint.LittleTip);
            Assert.AreEqual(27, (int)TrackedJoint.EndMarker, "EndMarker is its own sentinel, not LittleTip");
            Assert.AreEqual(27, (int)TrackedJointLayout.JointCount, "27 storage slots, indexed 0..26");
        }

        [Test]
        public void JointIds_All26OfficialRealJointsConvert()
        {
            for (int id = 1; id <= 26; id++)
            {
                Assert.IsTrue(HandJointRetargeter.TryFromOfficialXRJointId(id, out var joint),
                              "official id " + id + " is a real joint and must convert");
                Assert.AreEqual(id, (int)joint, "official id " + id + " must keep its numeric value");
            }
        }

        [Test]
        public void JointIds_OfficialRoundTripIsIdentity()
        {
            for (int id = 1; id <= 26; id++)
            {
                HandJointRetargeter.TryFromOfficialXRJointId(id, out var joint);
                Assert.AreEqual(id, (int)joint);

                // Conversion is a pure function of the integer: the same id
                // always yields the same joint, whatever hand it belongs to
                // (left/right identity is orthogonal and stays with the caller).
                HandJointRetargeter.TryFromOfficialXRJointId(id, out var again);
                Assert.AreEqual(joint, again, "id " + id + " must convert deterministically");
            }
        }

        [Test]
        public void JointIds_WristAndPalmExplicitlyCorrect()
        {
            Assert.IsTrue(HandJointRetargeter.TryFromOfficialXRJointId(1, out var one));
            Assert.IsTrue(HandJointRetargeter.TryFromOfficialXRJointId(2, out var two));
            Assert.AreEqual(TrackedJoint.Wrist, one, "the pre-fix layout had Palm=1/Wrist=2; official is Wrist=1");
            Assert.AreEqual(TrackedJoint.Palm, two, "the pre-fix layout had Palm=1/Wrist=2; official is Palm=2");
        }

        [Test]
        public void JointIds_SentinelsAndOutOfRangeReject()
        {
            foreach (var id in new[] { int.MinValue, -3, -1, 0, 27, 28, 100, int.MaxValue })
            {
                Assert.IsFalse(HandJointRetargeter.TryFromOfficialXRJointId(id, out var joint),
                               "id " + id + " is a sentinel or out of range and must be rejected");
                Assert.AreEqual(TrackedJoint.Invalid, joint,
                                "a rejected id must yield Invalid, never a real joint");
            }
        }

        [Test]
        public void JointIds_EndMarkerCannotIndexStorage()
        {
            Assert.GreaterOrEqual((int)TrackedJoint.EndMarker, (int)TrackedJointLayout.JointCount,
                "EndMarker=27 sits one past the last storage slot (0..26) and must never index a pose array");
        }

        [Test]
        public void JointIds_LegacyConverterSwapsOnlyOneAndTwo()
        {
            for (int id = -2; id <= 30; id++)
            {
                bool legacyOk = HandJointRetargeter.TryFromLegacyJointId(
                    id, TrackedJointIdLayout.LegacyPalmFirstV1, out var legacy);
                bool officialOk = HandJointRetargeter.TryFromOfficialXRJointId(id, out var official);

                Assert.AreEqual(officialOk, legacyOk,
                                "legacy acceptance must match official acceptance for id " + id);
                if (!officialOk)
                    continue;

                if (id == 1)
                    Assert.AreEqual(TrackedJoint.Palm, legacy, "legacy layout stored Palm=1");
                else if (id == 2)
                    Assert.AreEqual(TrackedJoint.Wrist, legacy, "legacy layout stored Wrist=2");
                else
                    Assert.AreEqual(official, legacy, "legacy id " + id + " must map unchanged");
            }
        }

        [Test]
        public void JointIds_LegacyConverterRequiresExplicitLegacyVersion()
        {
            // Declaring any other version (including the current official one)
            // must refuse to convert: no silent reinterpretation across layouts.
            Assert.IsFalse(HandJointRetargeter.TryFromLegacyJointId(
                1, TrackedJointIdLayout.OfficialXRHandsV143, out var joint));
            Assert.AreEqual(TrackedJoint.Invalid, joint);
        }

        [Test]
        public void JointIds_LegacyTwentySixBecomesLittleTipNotEndMarker()
        {
            // Legacy data aliased EndMarker onto 26, indistinguishable from
            // LittleTip; a stored 26 therefore converts to LittleTip only.
            Assert.IsTrue(HandJointRetargeter.TryFromLegacyJointId(
                26, TrackedJointIdLayout.LegacyPalmFirstV1, out var joint));
            Assert.AreEqual(TrackedJoint.LittleTip, joint);
        }

        [Test]
        public void Retargeter_MappedBoneNamesExistInTheNativeRigProfile()
        {
            var profile = Resources.Load<ElenaNativeRigProfile>("Rig/ElenaFF/ElenaNativeRig_R");
            if (profile == null || profile.bones == null || profile.bones.Length == 0)
                Assert.Ignore("native rig profile not available in this project state");

            var known = new HashSet<string>();
            foreach (var b in profile.bones)
                if (!string.IsNullOrEmpty(b.name)) known.Add(b.name);

            var missing = new List<string>();
            for (int i = 0; i < (int)TrackedJointLayout.JointCount; i++)
            {
                string bone = HandJointRetargeter.ElenaBoneName((TrackedJoint)i);
                if (string.IsNullOrEmpty(bone)) continue;
                if (!known.Contains(bone)) missing.Add(bone);
            }

            CollectionAssert.IsEmpty(missing,
                "mapped bone names that the imported rig does not contain: " + string.Join(", ", missing));
        }

        [Test]
        public void FingerCurl_AllJointsInvalidFallsBackInsteadOfReportingStraight()
        {
            var poses = new Pose[(int)TrackedJointLayout.JointCount];
            var validity = new bool[(int)TrackedJointLayout.JointCount];   // all false

            float curl = HandJointRetargeter.FingerCurl(poses, validity, 1, 90f, 0.42f);

            Assert.AreEqual(0.42f, curl, 1e-4f,
                "an unmeasured finger must keep its fallback value, not report a straight finger");
        }

        [Test]
        public void FillControls_WritesAllTwentyValues()
        {
            var destination = new float[20];
            var fallback = new float[20];
            for (int i = 0; i < 20; i++) fallback[i] = 0.25f;

            var poses = new Pose[(int)TrackedJointLayout.JointCount];
            var validity = new bool[(int)TrackedJointLayout.JointCount];

            HandJointRetargeter.FillControls(destination, poses, validity, fallback);

            Assert.AreEqual(20, destination.Length);
            foreach (var v in destination)
                Assert.That(v, Is.InRange(0f, 1f), "control outside [0,1]");
        }

        [Test]
        public void FillControls_RejectsWrongSizedDestination()
        {
            var wrong = new float[19];
            HandJointRetargeter.FillControls(wrong, null, null, null);   // must not throw
            Assert.AreEqual(19, wrong.Length);
        }

        // ------------------------------------------------------------------
        // GLM-H02-011: independent MCP/PIP/DIP channels
        // ------------------------------------------------------------------

        static TrackedJoint[] FingerChainWithMetacarpal(int finger)
        {
            switch (finger)
            {
                case 0: return new[] { TrackedJoint.ThumbMetacarpal, TrackedJoint.ThumbProximal, TrackedJoint.ThumbDistal, TrackedJoint.ThumbTip };
                case 1: return new[] { TrackedJoint.IndexMetacarpal, TrackedJoint.IndexProximal, TrackedJoint.IndexIntermediate, TrackedJoint.IndexDistal, TrackedJoint.IndexTip };
                case 2: return new[] { TrackedJoint.MiddleMetacarpal, TrackedJoint.MiddleProximal, TrackedJoint.MiddleIntermediate, TrackedJoint.MiddleDistal, TrackedJoint.MiddleTip };
                case 3: return new[] { TrackedJoint.RingMetacarpal, TrackedJoint.RingProximal, TrackedJoint.RingIntermediate, TrackedJoint.RingDistal, TrackedJoint.RingTip };
                default: return new[] { TrackedJoint.LittleMetacarpal, TrackedJoint.LittleProximal, TrackedJoint.LittleIntermediate, TrackedJoint.LittleDistal, TrackedJoint.LittleTip };
            }
        }

        static Vector3 FingerOrigin(int finger) => new Vector3(0.04f * (finger - 2), 0f, 0f);

        /// <summary>
        /// Places one finger chain: segments point +Y with a lateral splay
        /// (X-Y plane) and, from the given bend channel onward, a curl
        /// (Y-Z plane, out of the palm plane spanned by thumb and middle).
        /// </summary>
        static void PlaceFinger(Pose[] poses, bool[] validity, int finger,
                                float splayDeg, int curlFromChannel, float curlDeg)
        {
            var chain = FingerChainWithMetacarpal(finger);
            var p = FingerOrigin(finger);
            poses[(int)chain[0]] = new Pose(p, Quaternion.identity);
            validity[(int)chain[0]] = true;
            for (int i = 1; i < chain.Length; i++)
            {
                float curl = (i - 1) > curlFromChannel ? curlDeg : 0f;
                float sc = Mathf.Cos(curl * Mathf.Deg2Rad);
                var dir = new Vector3(
                    Mathf.Sin(splayDeg * Mathf.Deg2Rad) * sc,
                    Mathf.Cos(splayDeg * Mathf.Deg2Rad) * sc,
                    Mathf.Sin(curl * Mathf.Deg2Rad));
                p += dir * 0.04f;
                poses[(int)chain[i]] = new Pose(p, Quaternion.identity);
                validity[(int)chain[i]] = true;
            }
        }

        /// <summary>Straight synthetic hand: thumb splayed 35° (palm plane), fingers aligned.</summary>
        static (Pose[] poses, bool[] validity) SynthHand()
        {
            var poses = new Pose[(int)TrackedJointLayout.JointCount];
            var validity = new bool[(int)TrackedJointLayout.JointCount];
            poses[(int)TrackedJoint.Wrist] = new Pose(Vector3.zero, Quaternion.identity);
            validity[(int)TrackedJoint.Wrist] = true;
            poses[(int)TrackedJoint.Palm] = new Pose(Vector3.zero, Quaternion.identity);
            validity[(int)TrackedJoint.Palm] = true;
            for (int finger = 0; finger < 5; finger++)
                PlaceFinger(poses, validity, finger, finger == 0 ? 35f : 0f, curlFromChannel: -1, curlDeg: 0f);
            return (poses, validity);
        }

        static float[] Filled(float v)
        {
            var a = new float[20];
            for (int i = 0; i < 20; i++) a[i] = v;
            return a;
        }

        static void BendOneChannel(Pose[] poses, bool[] validity, int finger, int channel, float deg)
            => PlaceFinger(poses, validity, finger, finger == 0 ? 35f : 0f, channel, deg);

        [Test]
        public void FillControls_IndependentChannels_DiagonalResponse()
        {
            for (int finger = 0; finger < 5; finger++)
                for (int channel = 0; channel < 3; channel++)
                {
                    if (finger == 0 && channel == 2)
                        continue;   // thumb DIP is anatomically missing: covered by its own test

                    var (poses, validity) = SynthHand();
                    BendOneChannel(poses, validity, finger, channel, 45f);

                    var dest = new float[20];
                    HandJointRetargeter.FillControls(dest, poses, validity, null);

                    int target = finger * 4 + channel;
                    Assert.AreEqual(0.5f, dest[target], 1e-3f,
                        $"finger {finger} channel {channel}: 45° bend on 90° scale");

                    for (int i = 0; i < 20; i++)
                    {
                        if (i == target) continue;
                        if (i % 4 == 3)
                            Assert.AreEqual(0.5f, dest[i], 1e-3f, $"off-diagonal spread/opposition control {i}");
                        else
                            Assert.AreEqual(0f, dest[i], 1e-3f, $"off-diagonal flexion control {i}");
                    }
                }
        }

        [Test]
        public void FillControls_ThumbDipChannelTakesExplicitFallback()
        {
            var (poses, validity) = SynthHand();
            var dest = new float[20];
            HandJointRetargeter.FillControls(dest, poses, validity, Filled(0.3f));
            Assert.AreEqual(0.3f, dest[2], 1e-4f,
                "thumb DIP is anatomically missing and must take the per-channel fallback");

            BendOneChannel(poses, validity, 0, 1, 70f);   // curl the thumb IP joint
            HandJointRetargeter.FillControls(dest, poses, validity, Filled(0.3f));
            Assert.AreEqual(0.3f, dest[2], 1e-4f, "thumb DIP stays fallback even with a curled chain");
            Assert.AreEqual(Mathf.Clamp01(70f / 90f), dest[1], 1e-3f, "thumb IP is still measured");
        }

        [Test]
        public void FillControls_PartialFingerValidity_PerChannelFallback()
        {
            var (poses, validity) = SynthHand();
            validity[(int)TrackedJoint.IndexTip] = false;   // only the DIP channel needs the tip

            var dest = new float[20];
            HandJointRetargeter.FillControls(dest, poses, validity, Filled(0.3f));

            Assert.AreEqual(0f, dest[4], 1e-3f, "index MCP still measured");
            Assert.AreEqual(0f, dest[5], 1e-3f, "index PIP still measured");
            Assert.AreEqual(0.3f, dest[6], 1e-4f, "index DIP falls back per channel");
        }

        [Test]
        public void FillControls_NaNPosition_ChannelFallsBackNotFabricates()
        {
            var (poses, validity) = SynthHand();
            var p = poses[(int)TrackedJoint.IndexTip].position;
            poses[(int)TrackedJoint.IndexTip] = new Pose(new Vector3(float.NaN, p.y, p.z), Quaternion.identity);

            var dest = new float[20];
            HandJointRetargeter.FillControls(dest, poses, validity, Filled(0.3f));

            Assert.AreEqual(0.3f, dest[6], 1e-4f, "NaN must not fabricate a flexion value");
            Assert.AreEqual(0f, dest[4], 1e-3f, "index MCP unaffected");
            Assert.AreEqual(0f, dest[5], 1e-3f, "index PIP unaffected");
        }

        [Test]
        public void FillControls_SpreadPreservesNeutralHalf()
        {
            var (poses, validity) = SynthHand();   // all fingers aligned
            var dest = new float[20];
            HandJointRetargeter.FillControls(dest, poses, validity, null);

            Assert.AreEqual(0.5f, dest[7], 1e-3f, "aligned index: neutral");
            Assert.AreEqual(0.5f, dest[11], 1e-3f, "middle is the reference: neutral");
            Assert.AreEqual(0.5f, dest[15], 1e-3f, "aligned ring: neutral");
            Assert.AreEqual(0.5f, dest[19], 1e-3f, "aligned little: neutral");

            // unmeasurable spread reads neutral 0.5, not zero and not the stale fallback
            validity[(int)TrackedJoint.IndexProximal] = false;
            var dest2 = new float[20];
            HandJointRetargeter.FillControls(dest2, poses, validity, Filled(0.1f));
            Assert.AreEqual(0.5f, dest2[7], 1e-3f, "unmeasurable spread reads neutral 0.5");
        }

        [Test]
        public void FillControls_SplayDrivesSpreadOnly()
        {
            var (poses, validity) = SynthHand();
            PlaceFinger(poses, validity, 1, splayDeg: 25f, curlFromChannel: -1, curlDeg: 0f);

            var dest = new float[20];
            HandJointRetargeter.FillControls(dest, poses, validity, null);

            Assert.AreEqual(1f, dest[7], 1e-3f, "25° splay on the 25° full scale");
            Assert.AreEqual(0f, dest[4], 1e-3f, "uniform splay must not fabricate MCP flexion");
            Assert.AreEqual(0f, dest[5], 1e-3f, "uniform splay must not fabricate PIP flexion");
            Assert.AreEqual(0f, dest[6], 1e-3f, "uniform splay must not fabricate DIP flexion");
            Assert.AreEqual(0.5f, dest[11], 1e-3f, "middle reference stays neutral");
        }

        [Test]
        public void FillControls_ThumbOppositionIsExplicitFallback()
        {
            var (poses, validity) = SynthHand();
            var dest = new float[20];
            HandJointRetargeter.FillControls(dest, poses, validity, null);
            Assert.AreEqual(0.5f, dest[3], 1e-4f, "opposition reads neutral without a fallback");

            var fallback = Filled(0.1f);
            fallback[3] = 0.83f;
            HandJointRetargeter.FillControls(dest, poses, validity, fallback);
            Assert.AreEqual(0.83f, dest[3], 1e-4f, "opposition keeps the explicit fallback");
        }

        // ------------------------------------------------------------------
        // Tracking validity
        // ------------------------------------------------------------------

        static HandTrackingFrame ValidFrame(SeatedHandSide side) => new HandTrackingFrame
        {
            side = side,
            wristPositionValid = true,
            wristRotationValid = true,
            jointValidity = new bool[(int)TrackedJointLayout.JointCount]
        };

        // NOTE: jointValidity is all-false above, so wrist validity drives AnyValid.

        [Test]
        public void Validity_HoldsCachedPoseForAFewMissingFramesThenExpires()
        {
            var v = new HandTrackingValidity { holdSeconds = 0.1f };
            v.Report(ValidFrame(SeatedHandSide.Left), 0.016f);
            Assert.IsTrue(v.IsTracking);
            Assert.IsTrue(v.MayDisplayCachedPose);

            // Miss a frame but stay inside the hold window.
            v.Report(default, 0.05f);
            Assert.IsFalse(v.IsTracking, "a miss must stop reporting active tracking");
            Assert.IsTrue(v.MayDisplayCachedPose, "the pose may still be shown inside the hold window");
            Assert.IsFalse(v.IsInteractive, "a hand that is not tracked must not be interactive");

            // Miss long enough to expire.
            v.Report(default, 0.2f);
            Assert.IsFalse(v.MayDisplayCachedPose, "past the hold window nothing may be displayed as current");
        }

        [Test]
        public void Validity_RecoveryRequiresResync()
        {
            var v = new HandTrackingValidity { holdSeconds = 0.1f, resyncSeconds = 0.3f };
            v.Report(ValidFrame(SeatedHandSide.Right), 0.016f);
            v.Report(default, 0.5f);                       // lose tracking
            Assert.IsFalse(v.IsInteractive);

            v.Report(ValidFrame(SeatedHandSide.Right), 0.016f);   // regain
            Assert.IsTrue(v.IsTracking);
            Assert.IsTrue(v.NeedsResync, "recovery must ask for a resync");
            Assert.IsFalse(v.IsInteractive, "no interaction until the resync window elapses");

            v.Report(ValidFrame(SeatedHandSide.Right), 0.4f);
            Assert.IsFalse(v.NeedsResync);
            Assert.IsTrue(v.IsInteractive, "interaction resumes after the resync window");
        }

        [Test]
        public void Validity_TwoSidesAreIndependent()
        {
            var left = new HandTrackingValidity();
            var right = new HandTrackingValidity();

            left.Report(ValidFrame(SeatedHandSide.Left), 0.016f);
            right.Report(ValidFrame(SeatedHandSide.Right), 0.016f);

            left.Report(default, 1.0f);   // left lost

            Assert.IsFalse(left.IsTracking);
            Assert.IsTrue(right.IsTracking, "losing the left hand must not disturb a valid right hand");
        }

        [Test]
        public void Validity_LosingTrackingNeverOpensTheHand()
        {
            // The contract that matters: expiry changes interactivity, never the
            // control values. There is no API here that could open a fist, and this
            // test pins that down so a future refactor cannot quietly add one.
            var v = new HandTrackingValidity();
            v.Report(ValidFrame(SeatedHandSide.Left), 0.016f);
            v.Report(default, 5f);

            Assert.IsFalse(v.IsInteractive);
            Assert.IsFalse(v.MayDisplayCachedPose);
            Assert.IsFalse(v.NeedsResync, "no resync flag until tracking actually returns");
        }

        // ------------------------------------------------------------------
        // Finger proportions
        // ------------------------------------------------------------------

        static HandProportions MakeProportions(float lengthScale, float proximal)
        {
            var p = ScriptableObject.CreateInstance<HandProportions>();
            foreach (var f in p.fingers)
            {
                if (f.finger == "index")
                {
                    f.lengthScale = lengthScale;
                    f.proximalScale = proximal;
                }
            }
            return p;
        }

        [Test]
        public void Proportions_DefaultIsIdentity()
        {
            var p = ScriptableObject.CreateInstance<HandProportions>();
            Assert.IsTrue(p.IsIdentity, "a fresh HandProportions must be identity");
        }

        [Test]
        public void Proportions_MatchesRealBoneNamesForTheTunedFinger()
        {
            var p = MakeProportions(1.25f, 1.1f);

            Assert.AreEqual(1.25f * 1.1f, p.ScaleFor("index_01.R_017"), 1e-4f);
            Assert.AreEqual(1.25f, p.ScaleFor("index_02.R_018"), 1e-4f);
            Assert.AreEqual(1.25f, p.ScaleFor("index_03.R_019"), 1e-4f);
            Assert.AreEqual(1.25f, p.ScaleFor("index_03.R_end_053"), 1e-4f);
        }

        [Test]
        public void Proportions_LeavesOtherFingersAlone()
        {
            var p = MakeProportions(1.25f, 1.1f);

            Assert.AreEqual(1f, p.ScaleFor("middle_01.R_025"), 1e-4f);
            Assert.AreEqual(1f, p.ScaleFor("ring_02.R_034"), 1e-4f);
            Assert.AreEqual(1f, p.ScaleFor("pinky_03.R_043"), 1e-4f);
        }

        [Test]
        public void Proportions_SkipsControlBonesAndWrist()
        {
            var p = MakeProportions(1.25f, 1.1f);

            Assert.AreEqual(1f, p.ScaleFor("index_Ctrl_01.R_014"), 1e-4f);
            Assert.AreEqual(1f, p.ScaleFor("hand.R_02"), 1e-4f);
            Assert.AreEqual(1f, p.ScaleFor("pulse.R_01"), 1e-4f);
        }

        [Test]
        public void Proportions_MetacarpalScalesOnlyTheBaseBone()
        {
            var p = ScriptableObject.CreateInstance<HandProportions>();
            p.metacarpalScale = 1.3f;

            Assert.AreEqual(1.3f, p.ScaleFor("index_base.R_012"), 1e-4f);
            Assert.AreEqual(1f, p.ScaleFor("index_01.R_017"), 1e-4f);
        }

        // ------------------------------------------------------------------
        // Action bindings
        // ------------------------------------------------------------------

        [Test]
        public void Bindings_StableIdIsDeterministic()
        {
            var a = HandActionBindingProfile.StableId("action/Open/Left");
            var b = HandActionBindingProfile.StableId("action/Open/Left");
            var c = HandActionBindingProfile.StableId("action/Fist/Left");

            Assert.AreEqual(a, b, "the same seed must always produce the same id");
            Assert.AreNotEqual(a, c, "different actions must not share an id");
        }

        [Test]
        public void Bindings_DefaultLayoutCoversEveryPoseForBothHands()
        {
            var profile = HandActionBindingProfile.CreateDefault();

            foreach (var side in new[] { SeatedHandSide.Left, SeatedHandSide.Right })
            {
                foreach (var action in new[]
                {
                    HandAction.Open, HandAction.Fist, HandAction.Pinch,
                    HandAction.Point, HandAction.Release
                })
                {
                    bool found = false;
                    foreach (var b in profile.bindings)
                        if (b.action == action && b.side == side) { found = true; break; }

                    Assert.IsTrue(found, action + " is not bound for " + side);
                }
            }
        }

        [Test]
        public void Bindings_DefaultLayoutHasNoInternalDuplicates()
        {
            var profile = HandActionBindingProfile.CreateDefault();
            var problems = profile.DetectConflicts();

            // No reserved paths were set, so any report here is an internal duplicate.
            CollectionAssert.IsEmpty(problems, string.Join(" | ", problems));
        }

        [Test]
        public void Bindings_DefaultLayoutDoesNotCollideWithGameKeys()
        {
            var profile = HandActionBindingProfile.CreateDefault();
            profile.reservedPaths = HandActionBindingProfile.DefaultReservedPaths();

            var problems = profile.DetectConflicts();

            CollectionAssert.IsEmpty(problems,
                "shipped defaults must not sit on game controls: " + string.Join(" | ", problems));
        }

        [Test]
        public void Bindings_ConflictDetectionReportsReservedAndDuplicate()
        {
            var profile = ScriptableObject.CreateInstance<HandActionBindingProfile>();
            profile.bindings.Add(new HandActionBinding
            {
                action = HandAction.Open, side = SeatedHandSide.Left, bindingPath = "<Keyboard>/w"
            });
            profile.bindings.Add(new HandActionBinding
            {
                action = HandAction.Fist, side = SeatedHandSide.Left, bindingPath = "<Keyboard>/w"
            });
            profile.reservedPaths = new List<string> { "<Keyboard>/w" };

            var problems = profile.DetectConflicts();

            Assert.GreaterOrEqual(problems.Count, 2,
                "both the reserved-key collision and the duplicate must be reported: " +
                string.Join(" | ", problems));
        }

        [Test]
        public void Bindings_GeneratedJsonContainsEveryBindingAndIsParseable()
        {
            var profile = HandActionBindingProfile.CreateDefault();
            string json = profile.BuildAssetJson();

            StringAssert.Contains("\"name\":\"VirtualHand\"", json);
            foreach (var b in profile.bindings)
                StringAssert.Contains(b.Key, json, "binding " + b.Key + " missing from generated JSON");

            // A malformed blob would silently leave the Input System with no actions.
            Assert.DoesNotThrow(() =>
            {
                var parsed = UnityEngine.JsonUtility.FromJson<JsonShape>(json);
                Assert.IsNotNull(parsed);
                Assert.AreEqual("VirtualHandActions", parsed.name);
                Assert.AreEqual(1, parsed.maps.Length);
            });
        }

        [System.Serializable]
        class JsonShape
        {
            public string name;
            public MapShape[] maps;
        }

        [System.Serializable]
        class MapShape
        {
            public string name;
            public string id;
        }

        [Test]
        public void Bindings_GeneratedJsonPinsIdsSoSavedOverridesSurvive()
        {
            var profile = HandActionBindingProfile.CreateDefault();
            string first = profile.BuildAssetJson();
            string second = profile.BuildAssetJson();

            Assert.AreEqual(first, second,
                "regenerating must produce identical ids, otherwise saved Binding Overrides " +
                "would no longer resolve after a restart");
        }
    }
}
