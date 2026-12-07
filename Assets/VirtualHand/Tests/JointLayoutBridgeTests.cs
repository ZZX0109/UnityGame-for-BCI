using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H02-021: bounds-safe bridge between the public 26-object payload
    /// (index = id-1) and the legacy enum-indexed 27-slot table. Every
    /// sentinel mutation must be rejected with a typed code, the roundtrip
    /// must be exact for all 26 IDs under randomized validity masks, and the
    /// HandJointRetargeter must consume only adapter output.
    /// </summary>
    public class JointLayoutBridgeTests
    {
        private static readonly TrackedJoint[] AllJoints =
        {
            TrackedJoint.Wrist, TrackedJoint.Palm,
            TrackedJoint.ThumbMetacarpal, TrackedJoint.ThumbProximal, TrackedJoint.ThumbDistal, TrackedJoint.ThumbTip,
            TrackedJoint.IndexMetacarpal, TrackedJoint.IndexProximal, TrackedJoint.IndexIntermediate, TrackedJoint.IndexDistal, TrackedJoint.IndexTip,
            TrackedJoint.MiddleMetacarpal, TrackedJoint.MiddleProximal, TrackedJoint.MiddleIntermediate, TrackedJoint.MiddleDistal, TrackedJoint.MiddleTip,
            TrackedJoint.RingMetacarpal, TrackedJoint.RingProximal, TrackedJoint.RingIntermediate, TrackedJoint.RingDistal, TrackedJoint.RingTip,
            TrackedJoint.LittleMetacarpal, TrackedJoint.LittleProximal, TrackedJoint.LittleIntermediate, TrackedJoint.LittleDistal, TrackedJoint.LittleTip,
        };

        private static PublicJointSample Sample(TrackedJoint id, float seed, bool valid = true)
        {
            var pos = new Vector3(seed, seed * 2f, seed * 3f);
            var rot = Quaternion.Euler(seed, seed, seed);
            return new PublicJointSample(id, new Pose(pos, rot), valid, "prov-" + (int)id);
        }

        private static PublicJointSample[] CanonicalPayload(float seed, bool[] validMask = null)
        {
            var payload = new PublicJointSample[26];
            for (int i = 0; i < 26; i++)
                payload[i] = Sample(AllJoints[i], seed + i, validMask == null || validMask[i]);
            return payload;
        }

        private static bool RngBit(System.Random rng) => rng.Next(2) == 1;

        // ---------- roundtrip ----------

        [Test]
        public void Roundtrip_AllTwentySixIds_ExactIdentity()
        {
            var payload = CanonicalPayload(0.25f);
            var legacy = new PublicJointSample[27];
            var back = new PublicJointSample[26];

            Assert.IsTrue(JointLayoutBridge.ToLegacySlots(payload, legacy).Ok);
            Assert.IsTrue(JointLayoutBridge.ToPublicPayload(legacy, back).Ok);

            for (int i = 0; i < 26; i++)
            {
                Assert.AreEqual(payload[i].Id, back[i].Id, "id " + i);
                Assert.AreEqual(payload[i].Value.position, back[i].Value.position, "position " + i);
                Assert.AreEqual(payload[i].Value.rotation, back[i].Value.rotation, "rotation " + i);
                Assert.AreEqual(payload[i].Valid, back[i].Valid, "validity " + i);
                Assert.AreEqual(payload[i].Provenance, back[i].Provenance, "provenance " + i);
            }
        }

        [Test]
        public void Roundtrip_RandomizedValidityMasks_ExactIdentity()
        {
            var rng = new System.Random(20261130);
            for (int trial = 0; trial < 100; trial++)
            {
                var mask = new bool[26];
                for (int i = 0; i < 26; i++) mask[i] = RngBit(rng);

                var payload = CanonicalPayload(0.1f * trial, mask);
                var legacy = new PublicJointSample[27];
                var back = new PublicJointSample[26];

                Assert.IsTrue(JointLayoutBridge.ToLegacySlots(payload, legacy).Ok, "trial " + trial);
                Assert.IsTrue(JointLayoutBridge.ToPublicPayload(legacy, back).Ok, "trial " + trial);

                for (int i = 0; i < 26; i++)
                {
                    Assert.AreEqual(payload[i].Id, back[i].Id, $"trial {trial} id {i}");
                    Assert.AreEqual(payload[i].Valid, back[i].Valid, $"trial {trial} validity {i}");
                    Assert.AreEqual(payload[i].Value.position, back[i].Value.position, $"trial {trial} position {i}");
                }
            }
        }

        [Test]
        public void LegacyTable_PopulatesEnumIndexedSlots_WithSentinelZeroEmpty()
        {
            var legacy = new PublicJointSample[27];
            Assert.IsTrue(JointLayoutBridge.ToLegacySlots(CanonicalPayload(0.5f), legacy).Ok);

            Assert.IsNull(legacy[0], "slot 0 is the Invalid sentinel and must stay empty");
            Assert.AreEqual(TrackedJoint.Wrist, legacy[1].Id, "slot 1 is Wrist");
            Assert.AreEqual(TrackedJoint.Palm, legacy[2].Id, "slot 2 is Palm");
            Assert.AreEqual(TrackedJoint.LittleTip, legacy[26].Id, "slot 26 is LittleTip");
        }

        // ---------- sentinel mutations ----------

        [Test]
        public void Slot0NonEmpty_Rejected()
        {
            var legacy = new PublicJointSample[27];
            legacy[0] = Sample(TrackedJoint.Wrist, 1f);
            var back = new PublicJointSample[26];

            var result = JointLayoutBridge.ToPublicPayload(legacy, back);
            Assert.IsFalse(result.Ok);
            Assert.AreEqual("SLOT0", result.Code);
        }

        [Test]
        public void Id27Serialized_Rejected()
        {
            var payload = CanonicalPayload(1f);
            payload[25] = new PublicJointSample(TrackedJoint.EndMarker, payload[25].Value, true, "prov");

            var result = JointLayoutBridge.ToLegacySlots(payload, new PublicJointSample[27]);
            Assert.IsFalse(result.Ok);
            Assert.AreEqual("SENTINEL_ID", result.Code);
        }

        [Test]
        public void MissingLittleTip_Rejected()
        {
            var payload = new PublicJointSample[25];
            for (int i = 0; i < 25; i++) payload[i] = Sample(AllJoints[i], 2f);

            var result = JointLayoutBridge.ToLegacySlots(payload, new PublicJointSample[27]);
            Assert.IsFalse(result.Ok);
            Assert.AreEqual("PAYLOAD_LENGTH", result.Code);

            // a null member (slot for LittleTip) is also a missing joint
            var full = CanonicalPayload(2f);
            full[25] = null;
            var result2 = JointLayoutBridge.ToLegacySlots(full, new PublicJointSample[27]);
            Assert.IsFalse(result2.Ok);
            Assert.AreEqual("MISSING_JOINT", result2.Code);
        }

        [Test]
        public void DuplicateId_RejectedByIdMismatch()
        {
            var payload = CanonicalPayload(3f);
            payload[10] = payload[9];   // duplicate IndexDistal's id at slot 10

            var result = JointLayoutBridge.ToLegacySlots(payload, new PublicJointSample[27]);
            Assert.IsFalse(result.Ok);
            Assert.AreEqual("ID_MISMATCH", result.Code);
        }

        [Test]
        public void LegacyPalmFirstMutation_RejectedNotReinterpreted()
        {
            // legacy Palm=1/Wrist=2 fixture: Wrist and Palm data swapped in the table
            var legacy = new PublicJointSample[27];
            Assert.IsTrue(JointLayoutBridge.ToLegacySlots(CanonicalPayload(4f), legacy).Ok);
            (legacy[1], legacy[2]) = (legacy[2], legacy[1]);

            var back = new PublicJointSample[26];
            var result = JointLayoutBridge.ToPublicPayload(legacy, back);
            Assert.IsFalse(result.Ok, "a swapped table must be refused, not silently reinterpreted");
            Assert.AreEqual("LAYOUT_MISMATCH", result.Code);
        }

        [Test]
        public void ArrayAlias_Rejected()
        {
            var payload = CanonicalPayload(5f);
            Assert.IsFalse(JointLayoutBridge.ToLegacySlots(payload, payload).Ok,
                "the same array as source and destination must be refused");

            var legacy = new PublicJointSample[27];
            Assert.IsTrue(JointLayoutBridge.ToLegacySlots(payload, legacy).Ok);
            var distinct = new PublicJointSample[26];
            Assert.IsTrue(JointLayoutBridge.ToPublicPayload(legacy, distinct).Ok, "distinct arrays accepted");
        }

        [Test]
        public void DeepCopy_NoAliasing_SourceMutationLeavesOutputStable()
        {
            var payload = CanonicalPayload(6f);
            var legacy = new PublicJointSample[27];
            Assert.IsTrue(JointLayoutBridge.ToLegacySlots(payload, legacy).Ok);

            // mutate a source sample's pose after the bridge ran
            var original = payload[5].Value;
            payload[5] = new PublicJointSample(payload[5].Id,
                new Pose(new Vector3(999f, 999f, 999f), Quaternion.identity), false, "mutated");

            Assert.AreEqual(original.position, legacy[6].Value.position,
                "the legacy table must hold a deep copy, not the source object");

            var back = new PublicJointSample[26];
            Assert.IsTrue(JointLayoutBridge.ToPublicPayload(legacy, back).Ok);
            Assert.AreNotSame(payload[5], back[5], "bridge outputs fresh objects");
            Assert.AreEqual("prov-6", back[5].Provenance, "provenance is carried verbatim");
        }

        // ---------- integration: retargeter consumes only adapter output ----------

        [Test]
        public void Retargeter_ConsumesAdapterOutput_WithoutDirectPublicIndexing()
        {
            var payload = CanonicalPayload(7f);
            var legacy = new PublicJointSample[27];
            Assert.IsTrue(JointLayoutBridge.ToLegacySlots(payload, legacy).Ok);

            // overwrite the index chain with a straight synthetic pose so the
            // flexion metric is exactly defined
            var p = new Vector3(0.02f, 0, 0);
            for (int slot = (int)TrackedJoint.IndexMetacarpal; slot <= (int)TrackedJoint.IndexTip; slot++)
            {
                legacy[slot] = new PublicJointSample((TrackedJoint)slot, new Pose(p, Quaternion.identity), true, "straight");
                p += new Vector3(0, 0.04f, 0);
            }

            // consume the adapter output exactly as a retargeter call site would
            var poses = new Pose[(int)TrackedJointLayout.JointCount];
            var validity = new bool[(int)TrackedJointLayout.JointCount];
            for (int slot = 1; slot <= 26; slot++)
            {
                poses[slot] = legacy[slot].Value;
                validity[slot] = legacy[slot].Valid;
            }

            float curl = HandJointRetargeter.FingerCurl(poses, validity, 1, 90f, 0.42f);
            Assert.AreEqual(0f, curl, 1e-3f,
                "the straight canonical chain must read zero flexion through the bridge");
        }

        [Test]
        public void ValidateLayout_CanonicalSequence_Accepted()
        {
            Assert.IsTrue(JointLayoutBridge.ValidatePayload(CanonicalPayload(8f)).Ok);
        }

        // ---------- GLM-H02-021 rework 2: production consumer + atomicity ----------

        [Test]
        public void HandTrackingFrame_TryGetLegacyJointTable_RoutesThroughBridge()
        {
            var frame = TrackedJointSourceSeam.BuildFrame(SeatedHandSide.Right,
                new FakeH03Source().Samples, 1, "fixture", "replay");

            var legacy = new PublicJointSample[27];
            Assert.IsTrue(frame.TryGetLegacyJointTable(legacy, out var code), code);
            Assert.IsNull(code);

            // enum-indexed semantics hold at the real consumer: slot 1 = Wrist
            Assert.IsNull(legacy[0], "sentinel slot stays empty");
            Assert.AreEqual(TrackedJoint.Wrist, legacy[1].Id);
            Assert.AreEqual(TrackedJoint.LittleTip, legacy[26].Id);
            Assert.AreEqual("replay", legacy[1].Provenance, "provenance flows through the bridge");
        }

        [Test]
        public void HandTrackingFrame_TryGetLegacyJointTable_FailureLeavesDestinationUntouched()
        {
            // a wrong-length destination must fail typed BEFORE any slot is
            // written: the caller's array keeps its old content entirely.
            var frame = TrackedJointSourceSeam.BuildFrame(SeatedHandSide.Right,
                new FakeH03Source().Samples, 1, "fixture", "replay");

            var sentinel = new PublicJointSample(TrackedJoint.Wrist, default, true, "sentinel-marker");
            var wrongLength = new PublicJointSample[26];   // must be 27
            for (int i = 0; i < 26; i++) wrongLength[i] = sentinel;

            Assert.IsFalse(frame.TryGetLegacyJointTable(wrongLength, out var code));
            Assert.AreEqual("SLOTS_LENGTH", code);
            for (int i = 0; i < 26; i++)
                Assert.AreSame(sentinel, wrongLength[i], "failed bridge call must not mutate the destination");
        }

        // ---------- GLM-H02-021 rework 4: typed ingress driving the live retargeter ----------

        static Pose[] StraightHandPoses()
        {
            var poses = new Pose[26];
            for (int i = 0; i < 26; i++)
                poses[i] = new Pose(new Vector3(0f, 0.1f * i, 0f), Quaternion.identity);
            return poses;
        }

        static Pose[] AnatomicalHandPoses()
        {
            var poses = new Pose[26];
            SetPose(poses, 1, new Vector3(0f, 0f, 0f));
            SetPose(poses, 2, new Vector3(0f, 1f, 0f));
            SetPose(poses, 3, new Vector3(-0.5f, 2f, 0f));
            SetPose(poses, 4, new Vector3(-1f, 3f, 0f));
            SetPose(poses, 5, new Vector3(-1.5f, 4f, 0f));
            SetPose(poses, 6, new Vector3(-2f, 5f, 0f));
            SetFinger(poses, 7, -0.35f);
            SetFinger(poses, 12, 0f);
            SetFinger(poses, 17, 0.35f);
            SetFinger(poses, 22, 0.7f);
            return poses;
        }

        static void SetFinger(Pose[] poses, int firstId, float x)
        {
            for (int joint = 0; joint < 5; joint++)
                SetPose(poses, firstId + joint, new Vector3(x, 1.7f + joint, 0f));
        }

        static void SetPose(Pose[] poses, int officialId, Vector3 position)
        {
            poses[officialId - 1] = new Pose(position, Quaternion.identity);
        }

        static void BendIndexPip(Pose[] poses, float angleDeg)
        {
            Vector3 palmNormal = Vector3.Cross(
                poses[(int)TrackedJoint.MiddleMetacarpal - 1].position -
                    poses[(int)TrackedJoint.Palm - 1].position,
                poses[(int)TrackedJoint.LittleMetacarpal - 1].position -
                    poses[(int)TrackedJoint.IndexMetacarpal - 1].position).normalized;
            Vector3 incoming = poses[(int)TrackedJoint.IndexIntermediate - 1].position -
                               poses[(int)TrackedJoint.IndexProximal - 1].position;
            Vector3 flexionAxis = Vector3.Cross(palmNormal, incoming.normalized).normalized;
            Vector3 pivot = poses[(int)TrackedJoint.IndexIntermediate - 1].position;
            Quaternion bend = Quaternion.AngleAxis(angleDeg, flexionAxis);
            for (int officialId = (int)TrackedJoint.IndexDistal;
                 officialId <= (int)TrackedJoint.IndexTip; officialId++)
            {
                int index = officialId - 1;
                Vector3 relative = poses[index].position - pivot;
                poses[index] = new Pose(pivot + bend * relative,
                                        bend * poses[index].rotation);
            }
        }

        static PublicJointSample[] TypedFrom(Pose[] poses, bool[] validity, string provenance)
            => XRHandsPoseProvider.BuildTypedPayload(
                poses, XRHandsPoseProvider.CanonicalDeclaredIds(), validity, provenance);

        [Test]
        public void IndependentRetargeting_ExposesFrameValidityPerChannelAndSide()
        {
            var provider = new XRHandsPoseProvider
            {
                retargetingMode = HandJointRetargetingMode.IndependentJointAngles,
                maxMissingFrames = 2
            };
            var leftPoses = StraightHandPoses();
            BendIndexPip(leftPoses, 45f);
            var fullValidity = new bool[26];
            for (int i = 0; i < fullValidity.Length; i++) fullValidity[i] = true;

            Assert.IsTrue(provider.SubmitTypedJointPayload(SeatedHandSide.Left,
                TypedFrom(leftPoses, fullValidity, "left-full")));
            var leftControls = new float[20];
            var leftValidity = new bool[20];
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Left, leftControls));
            Assert.IsTrue(provider.TryGetRetargetedChannelValidity(SeatedHandSide.Left, leftValidity));
            Assert.IsTrue(leftValidity[5], "the current index PIP channel must be marked frame-valid");
            Assert.That(leftControls[5], Is.GreaterThan(0.4f),
                "the initial bent pose must establish a non-neutral held value");
            Assert.IsFalse(provider.TryGetRetargetedChannelValidity(SeatedHandSide.Right,
                new bool[20]), "right-side validity is independent before a right frame is accepted");

            var partialValidity = (bool[])fullValidity.Clone();
            partialValidity[(int)TrackedJoint.IndexDistal - 1] = false;
            Assert.IsTrue(provider.SubmitTypedJointPayload(SeatedHandSide.Left,
                TypedFrom(leftPoses, partialValidity, "left-index-distal-missing")));
            var heldControls = new float[20];
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Left, heldControls));
            Assert.IsTrue(provider.TryGetRetargetedChannelValidity(SeatedHandSide.Left, leftValidity));
            Assert.That(heldControls[5], Is.EqualTo(leftControls[5]).Within(1e-6f),
                "the current fallback may hold a value while the validity mask reports loss");
            Assert.IsFalse(leftValidity[5]);
            Assert.IsFalse(leftValidity[6]);
            Assert.IsTrue(leftValidity[4]);
            Assert.IsTrue(leftValidity[7]);

            Assert.IsTrue(provider.SubmitTypedJointPayload(SeatedHandSide.Left,
                TypedFrom(leftPoses, partialValidity, "left-index-distal-missing-2")));
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Left, heldControls));
            Assert.That(heldControls[5], Is.EqualTo(leftControls[5]).Within(1e-6f),
                "the configured hold window retains the last valid PIP value");

            Assert.IsTrue(provider.SubmitTypedJointPayload(SeatedHandSide.Left,
                TypedFrom(leftPoses, partialValidity, "left-index-distal-missing-3")));
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Left, heldControls));
            Assert.That(heldControls[5], Is.EqualTo(leftControls[5] * 0.5f).Within(0.01f),
                "after the hold window, the missing PIP channel fades toward extension");

            Assert.IsTrue(provider.SubmitTypedJointPayload(SeatedHandSide.Left,
                TypedFrom(leftPoses, partialValidity, "left-index-distal-missing-4")));
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Left, heldControls));
            Assert.That(heldControls[5], Is.EqualTo(0f).Within(0.01f),
                "the missing flexion channel reaches its neutral value after the release window");

            var rightPoses = StraightHandPoses();
            Assert.IsTrue(provider.SubmitTypedJointPayload(SeatedHandSide.Right,
                TypedFrom(rightPoses, fullValidity, "right-full")));
            var rightValidity = new bool[20];
            Assert.IsTrue(provider.TryGetRetargetedChannelValidity(SeatedHandSide.Right,
                rightValidity));
            Assert.IsTrue(rightValidity[5], "right validity must reflect its own complete frame");
            Assert.IsFalse(leftValidity[5], "accepting the right frame must not change left validity");

            Assert.IsTrue(provider.SubmitTypedJointPayload(SeatedHandSide.Left,
                TypedFrom(leftPoses, fullValidity, "left-index-restored")));
            Assert.IsTrue(provider.TryGetRetargetedChannelValidity(SeatedHandSide.Left,
                leftValidity));
            Assert.IsTrue(leftValidity[5], "valid input must restore the left PIP channel immediately");
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Left, heldControls));
            Assert.That(heldControls[5], Is.EqualTo(leftControls[5]).Within(1e-6f));
        }

        [Test]
        public void RuntimeIngress_WristPalmAndValidity_EndToEnd()
        {
            var provider = new XRHandsPoseProvider();
            var poses = StraightHandPoses();
            var validity = new bool[26];
            for (int i = 0; i < 26; i++) validity[i] = true;
            validity[5] = false;   // ThumbTip (id 6) unmeasured

            var typed = TypedFrom(poses, validity, "xr-hands-frame-42");
            Assert.IsTrue(provider.SubmitTypedJointPayload(SeatedHandSide.Right, typed));
            Assert.IsTrue(provider.IsPayloadValid(SeatedHandSide.Right));

            // end-to-end: Wrist/Palm semantics verified on the runtime path
            var slots = provider.GetLegacySlots(SeatedHandSide.Right);
            Assert.IsNull(slots[0], "sentinel slot empty at runtime");
            Assert.AreEqual(TrackedJoint.Wrist, slots[1].Id, "slot 1 is Wrist end-to-end");
            Assert.AreEqual(TrackedJoint.Palm, slots[2].Id, "slot 2 is Palm end-to-end");
            Assert.AreEqual(TrackedJoint.LittleTip, slots[26].Id, "slot 26 is LittleTip end-to-end");

            // declared poses carried verbatim into the enum-indexed table
            Assert.AreEqual(poses[0].position, slots[1].Value.position, "Wrist pose carried verbatim");
            Assert.AreEqual(poses[1].position, slots[2].Value.position, "Palm pose carried verbatim");

            // typed per-sample validity flows end-to-end (no null-validity escape hatch)
            Assert.IsFalse(slots[6].Valid, "explicitly invalid sample stays invalid");
            Assert.IsTrue(slots[1].Valid);
            Assert.AreEqual("xr-hands-frame-42", slots[1].Provenance, "provenance retained verbatim");

            // the accepted payload drove the live retargeter
            var controls = new float[20];
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Right, controls));
        }

        [Test]
        public void RuntimeIngress_RefusedPayload_InvalidatesSide()
        {
            var provider = new XRHandsPoseProvider();
            var poses = StraightHandPoses();
            var validity = new bool[26];
            for (int i = 0; i < 26; i++) validity[i] = true;

            Assert.IsTrue(provider.SubmitTypedJointPayload(
                SeatedHandSide.Left, TypedFrom(poses, validity, "test")));

            // a wrong-length typed payload is refused and INVALIDATES the side
            Assert.IsFalse(provider.SubmitTypedJointPayload(
                SeatedHandSide.Left, new PublicJointSample[25]));
            Assert.IsFalse(provider.IsPayloadValid(SeatedHandSide.Left),
                "a refused payload must invalidate the side (fail closed)");

            // a null payload is refused the same way
            Assert.IsFalse(provider.SubmitTypedJointPayload(SeatedHandSide.Left, null));
            Assert.IsFalse(provider.IsPayloadValid(SeatedHandSide.Left));

            // the other side is unaffected
            Assert.IsTrue(provider.SubmitTypedJointPayload(
                SeatedHandSide.Right, TypedFrom(poses, validity, "test")));
            Assert.IsTrue(provider.IsPayloadValid(SeatedHandSide.Right));
        }

        [Test]
        public void RuntimeIngress_MislabelledPayload_RefusedNotReinterpreted()
        {
            var provider = new XRHandsPoseProvider();
            var poses = StraightHandPoses();
            var validity = new bool[26];
            for (int i = 0; i < 26; i++) validity[i] = true;

            // accepted baseline first: its retargeted controls are the reference
            Assert.IsTrue(provider.SubmitTypedJointPayload(
                SeatedHandSide.Right, TypedFrom(poses, validity, "good-frame")));
            var baseline = new float[20];
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Right, baseline));

            // legacy Palm=1/Wrist=2 layout DECLARED as-is must be refused:
            // the typed payload carries supplied IDs, and the swapped sequence
            // contradicts the canonical order
            var mislabelled = TypedFrom(poses, validity, "legacy-frame");
            (mislabelled[0], mislabelled[1]) = (mislabelled[1], mislabelled[0]);

            var untouched = new float[20];
            for (int i = 0; i < 20; i++) untouched[i] = -7.5f;

            Assert.IsFalse(provider.SubmitTypedJointPayload(SeatedHandSide.Right, mislabelled),
                "swapped declared IDs must be refused, not reinterpreted");
            Assert.IsFalse(provider.IsPayloadValid(SeatedHandSide.Right));

            // fail closed: the refusal leaves the retargeted controls of the
            // last acceptance in place and exposes no fresh output
            Assert.IsFalse(provider.TryGetRetargetedControls(SeatedHandSide.Right, untouched),
                "a refused payload must not produce retargeter output");
            for (int i = 0; i < 20; i++)
                Assert.AreEqual(-7.5f, untouched[i], "failed call must not write the destination");
        }

        [Test]
        public void RuntimeIngress_AsymmetricSample_DrivesLiveRetargeter()
        {
            var provider = new XRHandsPoseProvider();
            var validity = new bool[26];
            for (int i = 0; i < 26; i++) validity[i] = true;

            // baseline: straight hand along +Y, all segments parallel
            var baseline = TypedFrom(StraightHandPoses(), validity, "straight");
            Assert.IsTrue(provider.SubmitTypedJointPayload(SeatedHandSide.Right, baseline));
            var straightControls = new float[20];
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Right, straightControls));

            // asymmetric sample: only the index chain bends 90 degrees at the
            // proximal joint (segment direction +Z against the joint up +Y)
            var bent = StraightHandPoses();
            bent[7] = new Pose(new Vector3(0f, 0.7f, 0f), Quaternion.identity);       // IndexProximal (id 8)
            bent[8] = new Pose(new Vector3(0f, 0.7f, 0.1f), Quaternion.identity);     // IndexIntermediate (id 9)
            bent[9] = new Pose(new Vector3(0f, 0.7f, 0.2f), Quaternion.identity);     // IndexDistal (id 10)
            bent[10] = new Pose(new Vector3(0f, 0.7f, 0.3f), Quaternion.identity);    // IndexTip (id 11)
            Assert.IsTrue(provider.SubmitTypedJointPayload(
                SeatedHandSide.Right, TypedFrom(bent, validity, "bent-index")));

            var bentControls = new float[20];
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Right, bentControls));

            // the correctly mapped asymmetric sample must move the output
            bool differs = false;
            for (int i = 0; i < 20; i++)
                if (Mathf.Abs(straightControls[i] - bentControls[i]) > 1e-3f) { differs = true; break; }
            Assert.IsTrue(differs,
                "the retargeter output must change for an asymmetric correctly mapped sample");

            // independent ground truth: consume the same declared payload
            // straight through the enum-indexed table, bypassing the provider
            var poses27 = new Pose[(int)TrackedJointLayout.JointCount];
            var validity27 = new bool[(int)TrackedJointLayout.JointCount];
            for (int i = 0; i < 26; i++)
            {
                poses27[i + 1] = bent[i];
                validity27[i + 1] = validity[i];
            }
            var expected = new float[20];
            HandJointRetargeter.FillControls(expected, poses27, validity27, null);
            for (int i = 0; i < 20; i++)
                Assert.AreEqual(expected[i], bentControls[i], 1e-5f,
                    "provider output must equal direct enum-indexed FillControls consumption (no slot shift, no dropped joint)");
        }

        [Test]
        public void RuntimeIngress_IndependentMode_PreservesAcceptedControlsAcrossPartialFrame()
        {
            var provider = new XRHandsPoseProvider
            {
                retargetingMode = HandJointRetargetingMode.IndependentJointAngles
            };
            var poses = AnatomicalHandPoses();
            BendIndexPip(poses, 45f);
            var allValid = new bool[26];
            for (int i = 0; i < allValid.Length; i++) allValid[i] = true;

            Assert.IsTrue(provider.SubmitTypedJointPayload(
                SeatedHandSide.Left, TypedFrom(poses, allValid, "independent-full-frame")));
            var accepted = new float[20];
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Left, accepted));
            Assert.AreEqual(0.5f, accepted[5], 0.02f,
                "the complete baseline frame must establish a non-neutral independent PIP value");

            var partialValidity = new bool[26];
            for (int i = 0; i < partialValidity.Length; i++) partialValidity[i] = true;
            partialValidity[(int)TrackedJoint.Wrist - 1] = false;
            partialValidity[(int)TrackedJoint.Palm - 1] = false;
            Assert.IsTrue(provider.SubmitTypedJointPayload(
                SeatedHandSide.Left, TypedFrom(poses, partialValidity, "independent-partial-frame")));

            var afterPartial = new float[20];
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Left, afterPartial));
            for (int channel = 0; channel < accepted.Length; channel++)
                Assert.AreEqual(accepted[channel], afterPartial[channel], 1e-6f,
                    "a same-mode partial frame without a palm basis must preserve accepted channel " + channel);
        }

        [Test]
        public void RuntimeIngress_RetargetingModeSwitchDoesNotReusePriorModeFallback()
        {
            var provider = new XRHandsPoseProvider();
            var poses = AnatomicalHandPoses();
            BendIndexPip(poses, 45f);
            var allValid = new bool[26];
            for (int i = 0; i < allValid.Length; i++) allValid[i] = true;

            Assert.IsTrue(provider.SubmitTypedJointPayload(
                SeatedHandSide.Right, TypedFrom(poses, allValid, "legacy-full-frame")));
            var legacy = new float[20];
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Right, legacy));
            Assert.Greater(legacy[5], 0f,
                "the baseline legacy pose must contain a non-zero finger curl");

            provider.retargetingMode = HandJointRetargetingMode.IndependentJointAngles;
            var partialValidity = new bool[26];
            for (int i = 0; i < partialValidity.Length; i++) partialValidity[i] = true;
            partialValidity[(int)TrackedJoint.Wrist - 1] = false;
            partialValidity[(int)TrackedJoint.Palm - 1] = false;
            Assert.IsTrue(provider.SubmitTypedJointPayload(
                SeatedHandSide.Right, TypedFrom(poses, partialValidity, "independent-after-switch")));

            var independent = new float[20];
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Right, independent));
            Assert.AreEqual(0f, independent[5], 1e-6f,
                "a mode switch with no palm basis must start from Independent mode's neutral value, not the legacy fallback");
            Assert.AreEqual(0.5f, independent[7], 1e-6f,
                "centered spread must use the new mode's neutral value after a mode switch");
        }

        [Test]
        public void ToLegacySlots_FailureIsAtomic_DestinationPreserved()
        {
            // a payload with a duplicate id fails validation BEFORE the clear:
            // the 27-slot destination (including slot 0) keeps its old content.
            var payload = CanonicalPayload(10f);
            payload[10] = payload[9];   // duplicate id

            var sentinel = new PublicJointSample(TrackedJoint.Wrist, default, true, "sentinel-marker");
            var legacy = new PublicJointSample[27];
            for (int i = 0; i < 27; i++) legacy[i] = sentinel;

            var result = JointLayoutBridge.ToLegacySlots(payload, legacy);
            Assert.IsFalse(result.Ok);
            Assert.AreEqual("ID_MISMATCH", result.Code);
            for (int i = 0; i < 27; i++)
                Assert.AreSame(sentinel, legacy[i],
                    "a validation failure must leave every destination slot untouched (no partial clear)");
        }

        [Test]
        public void ToPublicPayload_FailureIsAtomic_DestinationPreserved()
        {
            var legacy = new PublicJointSample[27];
            Assert.IsTrue(JointLayoutBridge.ToLegacySlots(CanonicalPayload(9f), legacy).Ok);

            // mutate AFTER a valid load: swapped Palm/Wrist must fail the call
            (legacy[1], legacy[2]) = (legacy[2], legacy[1]);

            var preExisting = new PublicJointSample(TrackedJoint.ThumbTip, default, true, "marker");
            var payload = new PublicJointSample[26];
            for (int i = 0; i < 26; i++) payload[i] = preExisting;

            var result = JointLayoutBridge.ToPublicPayload(legacy, payload);
            Assert.IsFalse(result.Ok);
            Assert.AreEqual("LAYOUT_MISMATCH", result.Code);

            for (int i = 0; i < 26; i++)
                Assert.AreSame(preExisting, payload[i],
                    "a late validation failure must leave every destination element untouched");
        }
        // ---------- rework 5: real producer -> receiver -> consumer lifecycle ----------

        [Test]
        public void Rework5_SyntheticProducerFeedsIngress_OutputDrivesConsumer()
        {
            // lifecycle: producer (H03 replay) -> checked receiver -> consumer
            var receiverGo = TrackNGO(new GameObject("receiver"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            var producerGo = receiverGo.AddComponent<SyntheticHandFrameProducer>();
            producerGo.target = receiver;

            // straight hand baseline through the REAL producer path
            producerGo.syntheticJointValidity = new bool[26];
            for (int i = 0; i < 26; i++) producerGo.syntheticJointValidity[i] = true;
            Assert.IsTrue(producerGo.StepBothHands(
                new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity));
            Assert.IsTrue(receiver.IsPayloadValid(SeatedHandSide.Right));
            var straight = new float[20];
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Right, straight));

            // asymmetric frame through the REAL producer path: index chain bent
            var bent = new Vector3[26];
            for (int i = 0; i < 26; i++) bent[i] = new Vector3(0.2f, 0.4f + 0.1f * i, 0.3f);
            bent[7] = new Vector3(0.2f, 1.1f, 0.4f);    // IndexProximal (id 8)
            bent[8] = new Vector3(0.2f, 1.1f, 0.5f);
            bent[9] = new Vector3(0.2f, 1.1f, 0.6f);
            bent[10] = new Vector3(0.2f, 1.1f, 0.7f);
            producerGo.syntheticJointPositions = bent;
            producerGo.syntheticJointValidity = new bool[26];
            for (int i = 0; i < 26; i++) producerGo.syntheticJointValidity[i] = true;
            Assert.IsTrue(producerGo.StepBothHands(
                new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity));
            var asymmetric = new float[20];
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Right, asymmetric));

            bool differs = false;
            for (int i = 0; i < 20; i++)
                if (!Mathf.Approximately(straight[i], asymmetric[i])) { differs = true; break; }
            Assert.IsTrue(differs,
                "producer -> receiver -> consumer: an asymmetric frame must move the retargeted output");
        }

        [Test]
        public void Rework5_SwappedDeclaredIdsThroughProducer_AreRefused()
        {
            var receiverGo = TrackNGO(new GameObject("receiver"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();

            // build a payload with SWAPPED declared IDs (Palm/Wrist) — the
            // producer path must hand it to the bridge, which refuses it
            var poses = new Pose[26];
            for (int i = 0; i < 26; i++) poses[i] = new Pose(new Vector3(0f, 0.1f * i, 0f), Quaternion.identity);
            var ids = XRHandsPoseProvider.CanonicalDeclaredIds();
            (ids[0], ids[1]) = (ids[1], ids[0]);
            var payload = XRHandsPoseProvider.BuildTypedPayload(poses, ids, null, "swapped");

            Assert.IsFalse(receiver.SubmitTypedJointPayload(SeatedHandSide.Right, payload),
                "swapped declared IDs must be refused by the checked ingress");
            Assert.IsFalse(receiver.IsPayloadValid(SeatedHandSide.Right));
            Assert.IsFalse(receiver.TryGetRetargetedControls(SeatedHandSide.Right, new float[20]),
                "a refused payload must not produce retargeted controls");
        }

        [Test]
        public void Rework5_BuildTypedPayload_RequiresExplicitIds()
        {
            var poses = new Pose[26];
            // no declaredIds -> the index-derived overload is gone; calling
            // without IDs is a compile-time impossibility, verified here by
            // the explicit-null rejection
            Assert.Throws<System.ArgumentException>(
                () => XRHandsPoseProvider.BuildTypedPayload(poses, null, null, "x"));

            var wrongLengthIds = new TrackedJoint[25];
            Assert.Throws<System.ArgumentException>(
                () => XRHandsPoseProvider.BuildTypedPayload(poses, wrongLengthIds, null, "x"));

            // explicit canonical IDs + null validity -> all joints INVALID
            var payload = XRHandsPoseProvider.BuildTypedPayload(
                poses, XRHandsPoseProvider.CanonicalDeclaredIds(), null, "x");
            for (int i = 0; i < payload.Length; i++)
                Assert.IsFalse(payload[i].Valid, "null validity fails closed");
        }

        System.Collections.Generic.List<GameObject> _lifecycleObjects;

        GameObject TrackNGO(GameObject go)
        {
            if (_lifecycleObjects == null) _lifecycleObjects = new System.Collections.Generic.List<GameObject>();
            _lifecycleObjects.Add(go);
            return go;
        }

        [TearDown]
        public void TearDown_LifecycleObjects()
        {
            if (_lifecycleObjects == null) return;
            foreach (var go in _lifecycleObjects)
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            _lifecycleObjects.Clear();
        }

        // ---------- rework 6: real H03 seam poll -> typed adapter -> controls ----------

        /// <summary>
        /// A minimal ITrackedJointSource fake over the ACCEPTED H03 seam
        /// interface (cherry-picked f822f25): 26 samples indexed by official
        /// id - 1, IsRunning/Timestamp/origin/provenance declared by the
        /// source itself.
        /// </summary>
        class FakeH03Source : Neuralife.VirtualHand.Tracking.ITrackedJointSource
        {
            public bool Running = true;
            public double Timestamp_ = 10.0;
            // rework 7: per-side availability so one side can go silent while
            // the other keeps feeding (the source-level Timestamp is the H03
            // contract; per-side frame freshness is the provider waterline)
            public bool LeftRunning = true, RightRunning = true;
            // rework 8: fresh-malformed injection modes for the RIGHT side —
            // a fresh TryGetJoints that returns a null sample array or a
            // short (partial) array
            public bool RightNull = false, RightShort = false;
            public string InputSource_ = "replay";
            public Neuralife.VirtualHand.Tracking.TrackedJointSample[] Samples = BuildSamples();

            public bool IsRunning => Running;
            public double Timestamp => Timestamp_;
            public string TrackingOriginId => "test-origin";
            public string InputSource => InputSource_;

            public bool TryGetJoints(Neuralife.VirtualHand.SeatedHandSide side,
                out Neuralife.VirtualHand.Tracking.TrackedJointSample[] samples)
            {
                bool isRight = side == Neuralife.VirtualHand.SeatedHandSide.Right;
                bool sideRunning = isRight ? RightRunning : LeftRunning;
                if (!sideRunning)
                {
                    samples = null;
                    return false;
                }
                // rework 8: fresh malformed modes (RIGHT side only)
                if (isRight && RightNull)
                {
                    samples = null;    // fresh but null: BuildFrame rejects, declared payload null
                    return true;
                }
                if (isRight && RightShort)
                {
                    samples = new Neuralife.VirtualHand.Tracking.TrackedJointSample[10];  // fresh but partial
                    for (int i = 0; i < 10; i++)
                        samples[i] = Samples[i];
                    return true;
                }
                samples = Samples;
                return true;
            }

            static Neuralife.VirtualHand.Tracking.TrackedJointSample[] BuildSamples()
            {
                var s = new Neuralife.VirtualHand.Tracking.TrackedJointSample[26];
                for (int i = 0; i < 26; i++)
                    s[i] = new Neuralife.VirtualHand.Tracking.TrackedJointSample
                    {
                        JointId = i + 1,                        // official id: Wrist=1 .. LittleTip=26
                        Pose = new Pose(new Vector3(0.02f * i, 0.1f, 0f), Quaternion.identity),
                        IsValid = true,
                    };
                return s;
            }
        }

        sealed class SequencedFakeH03Source : FakeH03Source,
            Neuralife.VirtualHand.Tracking.ITrackedJointEpochSource,
            Neuralife.VirtualHand.ITrackedJointSequenceSource
        {
            public long LeftSequence = 101;
            public long RightSequence = 201;
            public long LeftEpoch = 4;
            public long RightEpoch = 8;
            public bool LeftSequenceAvailable = true;
            public bool RightSequenceAvailable = true;

            public bool TryGetSourceSequence(SeatedHandSide side, out long sequence)
            {
                if (side == SeatedHandSide.Left)
                {
                    sequence = LeftSequence;
                    return LeftSequenceAvailable;
                }
                if (side == SeatedHandSide.Right)
                {
                    sequence = RightSequence;
                    return RightSequenceAvailable;
                }
                sequence = -1;
                return false;
            }

            public long GetSourceEpoch(SeatedHandSide side)
                => side == SeatedHandSide.Left ? LeftEpoch
                 : side == SeatedHandSide.Right ? RightEpoch : -1;
        }

        [Test]
        public void Rework9_PollFromSource_PreservesPerHandEpochAndSequence()
        {
            var receiverGo = TrackNGO(new GameObject("sequenced receiver"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            var source = new SequencedFakeH03Source();
            receiver.SetSource(source);

            Assert.IsTrue(receiver.PollFromSource());
            Assert.IsTrue(receiver.TryGetAcceptedSourceFrameIdentity(
                SeatedHandSide.Left, out var leftIdentity));
            Assert.IsTrue(receiver.TryGetAcceptedSourceFrameIdentity(
                SeatedHandSide.Right, out var rightIdentity));
            Assert.AreEqual((long?)101, leftIdentity.sourceSequence);
            Assert.AreEqual((long?)201, rightIdentity.sourceSequence);
            Assert.AreEqual((long?)4, leftIdentity.sourceEpoch);
            Assert.AreEqual((long?)8, rightIdentity.sourceEpoch);
            Assert.AreEqual(SeatedHandSide.Left, leftIdentity.hand);
            Assert.AreEqual("replay", leftIdentity.source);
            Assert.AreEqual("test-origin", leftIdentity.trackingOriginId);
            Assert.AreEqual(10.0, leftIdentity.timestamp);
            Assert.AreEqual("replay", leftIdentity.provenance);
            Assert.IsTrue(leftIdentity.isValid);
            Assert.AreEqual(1, leftIdentity.revision);
            Assert.AreEqual(1, rightIdentity.revision);

            source.Timestamp_ += 0.01;
            source.LeftSequence++;
            source.RightSequence++;
            Assert.IsTrue(receiver.PollFromSource());
            Assert.AreEqual(2, receiver.AcceptedSamples(SeatedHandSide.Left));
            Assert.AreEqual(2, receiver.AcceptedSamples(SeatedHandSide.Right));

            // A newer timestamp cannot make a duplicate source sequence fresh.
            source.Timestamp_ += 0.01;
            source.RightSequence++;
            Assert.IsTrue(receiver.PollFromSource());
            Assert.AreEqual(2, receiver.AcceptedSamples(SeatedHandSide.Left));
            Assert.AreEqual(3, receiver.AcceptedSamples(SeatedHandSide.Right));

            // A source that advertises sequences but omits one frame's identity
            // is rejected for that side; the other hand remains independent.
            source.Timestamp_ += 0.01;
            source.LeftSequenceAvailable = false;
            source.RightSequence++;
            Assert.IsTrue(receiver.PollFromSource());
            Assert.AreEqual(2, receiver.AcceptedSamples(SeatedHandSide.Left));
            Assert.IsFalse(receiver.TryGetAcceptedSourceFrameIdentity(
                SeatedHandSide.Left, out _));
            Assert.AreEqual(4, receiver.AcceptedSamples(SeatedHandSide.Right));

            // Missing identity must not clear the last source-owned sequence
            // watermark inside the same epoch.
            source.Timestamp_ += 0.01;
            source.LeftSequenceAvailable = true;
            source.LeftSequence = 102;
            source.RightSequence++;
            Assert.IsTrue(receiver.PollFromSource());
            Assert.AreEqual(2, receiver.AcceptedSamples(SeatedHandSide.Left));
            Assert.IsFalse(receiver.TryGetAcceptedSourceFrameIdentity(
                SeatedHandSide.Left, out _));

            source.Timestamp_ += 0.01;
            source.LeftSequence = 103;
            source.RightSequence++;
            Assert.IsTrue(receiver.PollFromSource());
            Assert.AreEqual(3, receiver.AcceptedSamples(SeatedHandSide.Left));
            Assert.IsTrue(receiver.TryGetAcceptedSourceFrameIdentity(
                SeatedHandSide.Left, out leftIdentity));
            Assert.AreEqual((long?)103, leftIdentity.sourceSequence);
            Assert.AreEqual(3, leftIdentity.revision);

            // A declared source epoch change permits the source sequence to restart.
            source.Timestamp_ += 0.01;
            source.LeftEpoch++;
            source.LeftSequence = 1;
            source.RightSequence++;
            Assert.IsTrue(receiver.PollFromSource());
            Assert.AreEqual(4, receiver.AcceptedSamples(SeatedHandSide.Left));
            Assert.IsTrue(receiver.TryGetAcceptedSourceFrameIdentity(
                SeatedHandSide.Left, out leftIdentity));
            Assert.AreEqual((long?)source.LeftEpoch, leftIdentity.sourceEpoch);
            Assert.AreEqual((long?)1, leftIdentity.sourceSequence);
        }

        [Test]
        public void Rework9_MeasuredFrameRequiresNonNegativeSourceIdentity()
        {
            var receiverGo = TrackNGO(new GameObject("measured sequenced receiver"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            var source = new SequencedFakeH03Source { InputSource_ = "device" };
            receiver.SetMeasuredSource(source);

            Assert.IsTrue(receiver.PollFromSource());
            Assert.IsTrue(receiver.IsMeasuredFrame(
                receiver.GetFrame(SeatedHandSide.Left)));
            Assert.IsTrue(receiver.TryGetAcceptedSourceFrameIdentity(
                SeatedHandSide.Left, out var measuredIdentity));
            Assert.IsTrue(measuredIdentity.isValid);

            source.Timestamp_ += 0.01;
            source.LeftSequenceAvailable = false;
            source.RightSequence++;
            Assert.IsTrue(receiver.PollFromSource());
            Assert.IsFalse(receiver.IsMeasuredFrame(
                receiver.GetFrame(SeatedHandSide.Left)));
            Assert.IsFalse(receiver.TryGetAcceptedSourceFrameIdentity(
                SeatedHandSide.Left, out _));

            source.Timestamp_ += 0.01;
            source.LeftSequenceAvailable = true;
            source.LeftSequence++;
            source.LeftEpoch = -1;
            source.RightSequence++;
            Assert.IsTrue(receiver.PollFromSource());
            Assert.IsFalse(receiver.IsMeasuredFrame(
                receiver.GetFrame(SeatedHandSide.Left)));
        }

        [Test]
        public void Rework6_PollFromSource_ConsumesTypedAdapterBothSides()
        {
            var receiverGo = TrackNGO(new GameObject("receiver"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03Source();
            receiver.SetSource(source);

            // the REAL poll path: UpdateFromSource + typed adapter + bridge
            Assert.IsTrue(receiver.PollFromSource());
            Assert.IsTrue(receiver.IsTypedPayloadValid(SeatedHandSide.Left));
            Assert.IsTrue(receiver.IsTypedPayloadValid(SeatedHandSide.Right));
            Assert.IsTrue(receiver.IsPayloadValid(SeatedHandSide.Left));
            Assert.IsTrue(receiver.IsPayloadValid(SeatedHandSide.Right));

            // the typed adapter produced retargeted controls for BOTH sides
            var left = new float[20];
            var right = new float[20];
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Left, left));
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Right, right));

            // both sides carry the same declared payload -> identical output
            for (int i = 0; i < 20; i++)
                Assert.AreEqual(left[i], right[i], 1e-5f,
                    "identical declared payloads on both sides produce identical controls");
        }

        [Test]
        public void Rework6_PollFromSource_MovesOutputWhenSourceChanges()
        {
            var receiverGo = TrackNGO(new GameObject("receiver"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03Source();
            receiver.SetSource(source);

            Assert.IsTrue(receiver.PollFromSource());
            var baseline = new float[20];
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Right, baseline));

            // flex the index chain in the source and poll again: the straight
            // chain runs along +X (90 deg off the identity-rotation up axis),
            // so the flexed chain must drop its direction-to-up angle
            for (int i = 7; i <= 10; i++)
                source.Samples[i] = new Neuralife.VirtualHand.Tracking.TrackedJointSample
                {
                    JointId = i + 1,
                    Pose = new Pose(new Vector3(0.02f * i, 0.1f + 0.1f * (i - 6), 0f), Quaternion.identity),
                    IsValid = true,
                };
            source.Timestamp_ = 11.0;
            Assert.IsTrue(receiver.PollFromSource());
            var asymmetric = new float[20];
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Right, asymmetric));

            bool differs = false;
            for (int i = 0; i < 20; i++)
                if (!Mathf.Approximately(baseline[i], asymmetric[i])) { differs = true; break; }
            Assert.IsTrue(differs,
                "the real poll path must reflect a source change in the retargeted output");
        }

        [Test]
        public void Rework6_WrongDeclaredID_InPollPayload_Refused()
        {
            var receiverGo = TrackNGO(new GameObject("receiver"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03Source();
            receiver.SetSource(source);

            Assert.IsTrue(receiver.PollFromSource());

            // Mutate the real source packet instead of invoking the separate direct
            // diagnostic API while the provider already owns an injected stream.
            var samples = source.Samples;
            (samples[0], samples[1]) = (samples[1], samples[0]);
            source.Timestamp_++;
            Assert.IsFalse(receiver.PollFromSource(),
                "swapped joint IDs must be refused by the actual source poll");
            Assert.IsFalse(receiver.IsPayloadValid(SeatedHandSide.Right));
            Assert.IsFalse(receiver.TryGetRetargetedControls(SeatedHandSide.Right, new float[20]),
                "a refused poll payload must not produce retargeted controls");
        }

        [Test]
        public void Rework6_SourceStopped_PollReturnsFalseFreshnessCleared()
        {
            var receiverGo = TrackNGO(new GameObject("receiver"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03Source();
            receiver.SetSource(source);

            Assert.IsTrue(receiver.PollFromSource());
            Assert.IsTrue(receiver.IsTypedPayloadValid(SeatedHandSide.Right));

            source.Running = false;
            Assert.IsFalse(receiver.PollFromSource(), "a stopped source yields no update");
        }

        // ---------- rework 7: per-side freshness, declared IDs, live Update ----------

        [Test]
        public void Rework7_OneSideSilent_OtherSideKeepsFresh_InvalidatesSilentControls()
        {
            var receiverGo = TrackNGO(new GameObject("receiver-r7a"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03Source();
            receiver.SetSource(source);

            Assert.IsTrue(receiver.PollFromSource());
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Left, new float[20]));
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Right, new float[20]));

            // LEFT goes silent: its cached frame must NOT be recycled — the
            // side's fresh controls are invalidated while RIGHT keeps feeding
            source.LeftRunning = false;
            source.Timestamp_ = 11.0;
            Assert.IsTrue(receiver.PollFromSource(), "the right side produced a new frame");
            Assert.IsFalse(receiver.IsTypedPayloadValid(SeatedHandSide.Left),
                "a silent side is not recycled from cache");
            Assert.IsFalse(receiver.TryGetRetargetedControls(SeatedHandSide.Left, new float[20]),
                "the silent side's fresh controls are invalidated, not just the typed flag");
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Right, new float[20]),
                "the feeding side keeps its fresh controls");
        }

        [Test]
        public void Rework7_StoppedSource_InvalidatesFreshControls()
        {
            var receiverGo = TrackNGO(new GameObject("receiver-r7b"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03Source();
            receiver.SetSource(source);

            Assert.IsTrue(receiver.PollFromSource());
            Assert.IsTrue(receiver.IsPayloadValid(SeatedHandSide.Right));

            source.Running = false;
            receiver.PollFromSource();
            Assert.IsFalse(receiver.IsPayloadValid(SeatedHandSide.Right),
                "a stopped source invalidates the side's fresh controls, not only the typed flag");
            Assert.IsFalse(receiver.IsPayloadValid(SeatedHandSide.Left));
        }

        [Test]
        public void Rework7_DeclaredPayloadFlowsthrough_PalmWristLittleTipMapping()
        {
            var receiverGo = TrackNGO(new GameObject("receiver-r7c"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            receiver.SetSource(new FakeH03Source());

            Assert.IsTrue(receiver.PollFromSource());

            // the legacy table via the frame's declared payload: slot 1 =
            // Wrist, slot 2 = Palm, slot 26 = LittleTip with provenance
            var frame = default(HandTrackingFrame);
            var samples = new TrackedJointSample[26];
            for (int i = 0; i < 26; i++)
                samples[i] = new TrackedJointSample { JointId = i + 1, Pose = new Pose(new Vector3(i, 0, 0), Quaternion.identity), IsValid = true };
            frame = TrackedJointSourceSeam.BuildFrame(SeatedHandSide.Right, samples, 1.0, "o", "replay");
            Assert.IsNotNull(frame.declaredTypedPayload, "BuildFrame assembles the declared payload");
            Assert.AreEqual(TrackedJoint.Wrist, frame.declaredTypedPayload[0].Id);
            Assert.AreEqual(TrackedJoint.Palm, frame.declaredTypedPayload[1].Id);
            Assert.AreEqual(TrackedJoint.LittleTip, frame.declaredTypedPayload[25].Id);
            Assert.AreEqual("replay", frame.declaredTypedPayload[0].Provenance);

            // a null sample array declares NO payload (display-only)
            var empty = TrackedJointSourceSeam.BuildFrame(SeatedHandSide.Left, null, 1.0, "o", "replay");
            Assert.IsNull(empty.declaredTypedPayload);
        }

        // ---------- rework 8: fresh malformed input clears the measured-control cache ----------

        /// <summary>
        /// rework 8: a PRIOR-VALID side receiving a FRESH NULL frame through
        /// the production Update path must have its measured-control cache
        /// cleared, while the other side and the held display stay intact.
        /// </summary>
        [Test]
        public void Rework8_FreshNullThroughUpdate_ClearsThatSide_PreservesOtherAndDisplay()
        {
            var receiverGo = TrackNGO(new GameObject("receiver-r8a"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03Source();
            receiver.SetSource(source);

            receiver.PollFromSource();   // prior valid: both sides populated
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Left, new float[20]));
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Right, new float[20]));

            // a FRESH frame whose sample array is null (declared payload null)
            source.RightNull = true;
            source.Timestamp_ = 11.0;
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            receiver.SendMessage("Update");   // the production Update path

            Assert.IsFalse(receiver.TryGetRetargetedControls(SeatedHandSide.Right, new float[20]),
                "a fresh malformed null frame must clear that side's measured-control cache");
            Assert.IsFalse(receiver.IsTypedPayloadValid(SeatedHandSide.Right));
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Left, new float[20]),
                "the other side's cache is preserved");

            // held display: the side's frame remains readable display state
            Assert.IsNotNull(receiver.GetFrame(SeatedHandSide.Right).jointPoses,
                "the held display frame survives the control-cache invalidation");
        }

        /// <summary>
        /// rework 8: a FRESH SHORT (partial) sample array is refused by the
        /// layout bridge and must clear that side's measured-control cache,
        /// preserving the other side.
        /// </summary>
        [Test]
        public void Rework8_FreshShortThroughUpdate_ClearsThatSide_PreservesOther()
        {
            var receiverGo = TrackNGO(new GameObject("receiver-r8b"));
            var receiver = receiverGo.AddComponent<XRHandsPoseProvider>();
            var source = new FakeH03Source();
            receiver.SetSource(source);

            receiver.PollFromSource();   // prior valid
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Right, new float[20]));

            source.RightShort = true;    // fresh but partial (10 of 26)
            source.Timestamp_ = 11.0;
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex("ShouldRunBehaviour"));
            receiver.SendMessage("Update");   // the production Update path

            Assert.IsFalse(receiver.TryGetRetargetedControls(SeatedHandSide.Right, new float[20]),
                "a fresh short payload is refused by the bridge and clears that side's cache");
            Assert.IsFalse(receiver.IsTypedPayloadValid(SeatedHandSide.Right));
            Assert.IsTrue(receiver.TryGetRetargetedControls(SeatedHandSide.Left, new float[20]),
                "the other side's cache is preserved");
        }

        [Test]
        public void CalibratedPoseWrite_ReportsInvalidSideAndLengthWithoutTouchingEitherTarget()
        {
            var providerGo = TrackNGO(new GameObject("calibrated-pose-contract"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var values = new float[20];
            for (int i = 0; i < values.Length; i++) values[i] = 0.25f;
            var poses = StraightHandPoses();
            var validity = new bool[26];
            for (int i = 0; i < validity.Length; i++) validity[i] = true;
            Assert.IsTrue(provider.SubmitTypedJointPayload(SeatedHandSide.Right,
                TypedFrom(poses, validity, "right-valid-cache")));
            Assert.IsTrue(provider.TryGetRetargetedControls(SeatedHandSide.Right, new float[20]));
            var rightTargetBefore = (float[])ReadCalibratedTarget(provider, SeatedHandSide.Right).Clone();

            Assert.IsFalse(provider.TrySetCalibratedPose((SeatedHandSide)99, values, out var sideStatus));
            Assert.AreEqual(CalibratedPoseWriteStatus.InvalidHandSide, sideStatus);
            Assert.IsFalse(provider.TrySetCalibratedPose(SeatedHandSide.Left,
                new float[19], out var lengthStatus));
            Assert.AreEqual(CalibratedPoseWriteStatus.InvalidLength, lengthStatus);

            CollectionAssert.AreEqual(new float[20], ReadCalibratedTarget(provider, SeatedHandSide.Left));
            CollectionAssert.AreEqual(rightTargetBefore,
                ReadCalibratedTarget(provider, SeatedHandSide.Right));
            Assert.IsFalse(provider.TryGetRetargetedControls((SeatedHandSide)99, new float[20]),
                "an invalid hand enum must not alias the right-hand cache");
        }

        [Test]
        public void CalibratedPoseWrite_RejectsNonFiniteAndOutOfRangeValuesAtomically()
        {
            var providerGo = TrackNGO(new GameObject("calibrated-pose-atomic"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var accepted = new float[20];
            for (int i = 0; i < accepted.Length; i++) accepted[i] = 0.35f;
            Assert.IsTrue(provider.TrySetCalibratedPose(SeatedHandSide.Left, accepted, out var acceptedStatus));
            Assert.AreEqual(CalibratedPoseWriteStatus.Accepted, acceptedStatus);

            var invalid = (float[])accepted.Clone();
            invalid[7] = float.NaN;
            Assert.IsFalse(provider.TrySetCalibratedPose(SeatedHandSide.Left, invalid, out var nanStatus));
            Assert.AreEqual(CalibratedPoseWriteStatus.NonFiniteValue, nanStatus);
            CollectionAssert.AreEqual(accepted, ReadCalibratedTarget(provider, SeatedHandSide.Left),
                "a rejected vector must not partially overwrite the last accepted target");

            invalid[7] = 1.01f;
            Assert.IsFalse(provider.TrySetCalibratedPose(SeatedHandSide.Left, invalid, out var rangeStatus));
            Assert.AreEqual(CalibratedPoseWriteStatus.OutOfNormalizedRange, rangeStatus);
            CollectionAssert.AreEqual(accepted, ReadCalibratedTarget(provider, SeatedHandSide.Left),
                "out-of-contract channels must leave the previous target intact");
        }

        private static float[] ReadCalibratedTarget(XRHandsPoseProvider provider, SeatedHandSide side)
        {
            string fieldName = side == SeatedHandSide.Left ? "_leftTarget" : "_rightTarget";
            var field = typeof(XRHandsPoseProvider).GetField(fieldName,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(field, "the calibrated target field must exist for the atomicity assertion");
            return (float[])field.GetValue(provider);
        }

    }
}
