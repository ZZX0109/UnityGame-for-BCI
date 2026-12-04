using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Control.Synergy;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// H15-102: self-consistency validation of a versioned model intent
    /// frame. Pure value checks - no provider state, no decoding.
    /// </summary>
    public class LowDimensionalIntentFrameTests
    {
        const int Rank = 2;

        static LowDimensionalIntentFrame Valid() =>
            new LowDimensionalIntentFrame(SeatedHandSide.Left, IntentSourceCategory.ModelPrediction,
                "DS-H15-023", "1", "basis", 1, 1, 0.1,
                new float[] { 0.1f, 0.2f }, null, 0f);

        [Test]
        public void ValidFrame_PassesSelfValidation()
        {
            Assert.AreEqual(IntentFrameRefusal.None, Valid().Validate(Rank));
        }

        [Test]
        public void MissingSourceIdentity_IsRefused()
        {
            Assert.AreEqual(IntentFrameRefusal.SourceMissing, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.ModelPrediction,
                "", "1", "basis", 1, 1, 0.1, new float[] { 0f }, null, 0f).Validate(Rank));
            Assert.AreEqual(IntentFrameRefusal.SourceMissing, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.ModelPrediction,
                "src", "  ", "basis", 1, 1, 0.1, new float[] { 0f }, null, 0f).Validate(Rank));
            Assert.AreEqual(IntentFrameRefusal.BasisIdMissing, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.ModelPrediction,
                "src", "1", null, 1, 1, 0.1, new float[] { 0f }, null, 0f).Validate(Rank));
        }

        [Test]
        public void UndeclaredSourceCategory_IsRefused()
        {
            var frame = new LowDimensionalIntentFrame(SeatedHandSide.Left,
                (IntentSourceCategory)99, "src", "1", "basis", 1, 1, 0.1,
                new float[] { 0f }, null, 0f);
            Assert.AreEqual(IntentFrameRefusal.SourceCategoryInvalid, frame.Validate(Rank));
        }

        [Test]
        public void NonPositiveStreamBookkeeping_IsRefused()
        {
            Assert.AreEqual(IntentFrameRefusal.EpochInvalid, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 0, 1, 0.1, new float[] { 0f }, null, 0f).Validate(Rank));
            Assert.AreEqual(IntentFrameRefusal.SequenceInvalid, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 1, 0, 0.1, new float[] { 0f }, null, 0f).Validate(Rank));
        }

        [Test]
        public void NonFiniteOrNegativeTimestamp_IsRefused()
        {
            Assert.AreEqual(IntentFrameRefusal.TimestampInvalid, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 1, 1, double.NaN, new float[] { 0f }, null, 0f).Validate(Rank));
            Assert.AreEqual(IntentFrameRefusal.TimestampInvalid, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 1, 1, -0.5, new float[] { 0f }, null, 0f).Validate(Rank));
        }

        [Test]
        public void UserLatent_IsRequired_AndRankBounded()
        {
            Assert.AreEqual(IntentFrameRefusal.UserLatentMissing, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 1, 1, 0.1, null, null, 0f).Validate(Rank));
            Assert.AreEqual(IntentFrameRefusal.LatentTooLong, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 1, 1, 0.1, new float[3], null, 0f).Validate(Rank));
            // The frozen basis zero-pads shorter latents; rank-equal is fine.
            Assert.AreEqual(IntentFrameRefusal.None, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 1, 1, 0.1, new float[2], new float[2], 0f).Validate(Rank));
        }

        [Test]
        public void NonFiniteLatentValues_AreRefused()
        {
            Assert.AreEqual(IntentFrameRefusal.LatentNonFinite, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 1, 1, 0.1, new float[] { float.NaN }, null, 0f).Validate(Rank));
            Assert.AreEqual(IntentFrameRefusal.LatentNonFinite, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 1, 1, 0.1, new float[] { 0f }, new float[] { float.PositiveInfinity }, 0f).Validate(Rank));
        }

        [Test]
        public void AuthorityOutsideFrozenRange_IsRefusedNotClamped()
        {
            Assert.AreEqual(IntentFrameRefusal.AuthorityOutOfRange, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 1, 1, 0.1, new float[] { 0f }, null, -0.1f).Validate(Rank));
            Assert.AreEqual(IntentFrameRefusal.AuthorityOutOfRange, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 1, 1, 0.1, new float[] { 0f }, null, 1.01f).Validate(Rank));
            Assert.AreEqual(IntentFrameRefusal.AuthorityNonFinite, new LowDimensionalIntentFrame(
                SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "src", "1", "basis", 1, 1, 0.1, new float[] { 0f }, null, float.NaN).Validate(Rank));
        }
    }

    /// <summary>
    /// H15-102: versioned model frames flow through the EXISTING
    /// HandSynergyInputProvider into the existing decoder and Router route.
    /// No second provider, no direct bone write. Also exports the declared
    /// synthetic fixtures for the Python reference parity check.
    /// </summary>
    public class LowDimensionalIntentHandPoseProviderTests
    {
        static HandSynergyBasis FixtureBasis()
        {
            var mean = new float[HandSynergyBasis.ControlCount];
            for (int i = 0; i < mean.Length; i++) mean[i] = 0.2f + 0.01f * i;
            var c0 = new float[HandSynergyBasis.ControlCount]; c0[0] = 1f;
            var c1 = new float[HandSynergyBasis.ControlCount]; c1[2] = 1f;
            return new HandSynergyBasis(mean, new[] { c0, c1 },
                new[] { 0.4f, 0.1f }, new[] { 0.16f, 0.01f }, new[] { 0.8f, 0.2f },
                128, 2, true);
        }

        static HandSynergyInputProvider Provider() => new HandSynergyInputProvider(FixtureBasis());

        static LowDimensionalIntentFrame Frame(long seq, float[] user, float[] assist, float authority,
            long epoch = 1, double ts = 0.1) =>
            new LowDimensionalIntentFrame(SeatedHandSide.Left, IntentSourceCategory.Synthetic,
                "DS-H15-023", "1", HandSynergyInputProvider.BasisFingerprint(FixtureBasis()),
                epoch, seq, ts, user, assist, authority);

        static bool Submit(HandSynergyInputProvider p, LowDimensionalIntentFrame frame,
            out HandSynergyDecodeResult result, out IntentFrameRefusal refusal) =>
            p.TrySubmitModelFrame(frame, out result, out refusal);

        [Test]
        public void ValidFrame_Accepted_GetPoseIsFinalOutput_WithinFrozenBounds()
        {
            var p = Provider();
            Assert.IsTrue(Submit(p, Frame(1, new float[] { 0.5f, 0f }, null, 0f),
                out var result, out var refusal));
            Assert.AreEqual(IntentFrameRefusal.None, refusal);
            var pose = p.GetPose(SeatedHandSide.Left);
            Assert.IsNotNull(pose);
            Assert.AreEqual(HandSynergyBasis.ControlCount, pose.Length);
            for (int i = 0; i < pose.Length; i++)
            {
                Assert.IsTrue(float.IsFinite(pose[i]), "control " + i + " must be finite");
                Assert.GreaterOrEqual(pose[i], 0f);
                Assert.LessOrEqual(pose[i], 1f);
            }
            CollectionAssert.AreEqual(result.FinalOutput, pose);
        }

        [Test]
        public void ZeroAssistance_FinalOutputEqualsUserOnlyBitExact()
        {
            var p = Provider();
            Assert.IsTrue(Submit(p, Frame(1, new float[] { 0.5f, -0.25f }, null, 0f),
                out var result, out _));
            CollectionAssert.AreEqual(result.UserOnly, result.FinalOutput,
                "zero assistance must leave the final output bit-identical to user-only");
            CollectionAssert.AreEqual(result.UserOnly, result.CounterfactualNoAssistance);
            Assert.IsTrue(p.TrySubmitModelFrame(Frame(2, new float[] { 0.9f, 0.3f },
                new float[] { 0.7f, 0f }, 0f), out result, out _));
            CollectionAssert.AreEqual(result.UserOnly, result.FinalOutput,
                "an all-zero assistance command must also be bit-exact");
        }

        [Test]
        public void AssistedFrame_LanesStaySeparated()
        {
            var p = Provider();
            Assert.IsTrue(Submit(p, Frame(1, new float[] { 0.5f, 0f }, new float[] { 1f, 0f }, 0.5f),
                out var result, out _));
            // user_only[0] = clamp(0.2 + 0.5*0.4*1) = 0.4; command[0] = 1*0.4 = 0.4;
            // final[0] = 0.4 + 0.5*0.4 = 0.6; counterfactual stays 0.4.
            Assert.AreEqual(0.4f, result.UserOnly[0], 1e-6f);
            Assert.AreEqual(0.4f, result.AssistanceCommand[0], 1e-6f);
            Assert.AreEqual(0.6f, result.FinalOutput[0], 1e-6f);
            Assert.AreEqual(result.UserOnly[0], result.CounterfactualNoAssistance[0], 1e-6f);
            float[] effect = result.AssistEffect();
            Assert.AreEqual(0.2f, effect[0], 1e-6f);
            Assert.IsTrue(p.TryGetSeparatedLanes(SeatedHandSide.Left, out _, out _, out _,
                out var inference, out var assistance, out var final, out var authority));
            CollectionAssert.AreEqual(result.UserOnly, inference);
            CollectionAssert.AreEqual(result.AssistanceCommand, assistance);
            CollectionAssert.AreEqual(result.FinalOutput, final);
            Assert.AreEqual(0.5f, authority, 1e-6f);
        }

        [Test]
        public void StaleSequence_Refused_LastPoseUntouched()
        {
            var p = Provider();
            Assert.IsTrue(Submit(p, Frame(2, new float[] { 0.5f, 0f }, null, 0f), out var first, out _));
            var before = p.GetPose(SeatedHandSide.Left);
            Assert.IsFalse(Submit(p, Frame(2, new float[] { 0.9f, 0f }, null, 0f),
                out _, out var refusal));
            Assert.AreEqual(IntentFrameRefusal.SequenceStale, refusal);
            CollectionAssert.AreEqual(before, p.GetPose(SeatedHandSide.Left),
                "a refused frame must leave the last accepted pose unchanged");
            Assert.IsTrue(Submit(p, Frame(3, new float[] { 0.7f, 0f }, null, 0f), out _, out _));
        }

        [Test]
        public void TimestampRewind_Refused()
        {
            var p = Provider();
            Assert.IsTrue(Submit(p, Frame(1, new float[] { 0.5f, 0f }, null, 0f, ts: 0.5), out _, out _));
            var before = p.GetPose(SeatedHandSide.Left);
            Assert.IsFalse(Submit(p, Frame(2, new float[] { 0.5f, 0f }, null, 0f, ts: 0.4),
                out _, out var refusal));
            Assert.AreEqual(IntentFrameRefusal.TimestampNonMonotonic, refusal);
            CollectionAssert.AreEqual(before, p.GetPose(SeatedHandSide.Left));
        }

        [Test]
        public void NewEpoch_ReplacesDeadEpochPose_EvenWithLowerSequence()
        {
            var p = Provider();
            Assert.IsTrue(Submit(p, Frame(5, new float[] { 0.5f, 0f }, null, 0f, epoch: 1, ts: 0.5),
                out var oldResult, out _));
            Assert.IsTrue(Submit(p, Frame(1, new float[] { 0.1f, 0f }, null, 0f, epoch: 2, ts: 0.1),
                out var newResult, out _));
            CollectionAssert.AreNotEqual(oldResult.FinalOutput, p.GetPose(SeatedHandSide.Left));
            CollectionAssert.AreEqual(newResult.FinalOutput, p.GetPose(SeatedHandSide.Left));
        }

        [Test]
        public void BasisMismatch_Refused_PoseUntouched()
        {
            var p = Provider();
            Assert.IsTrue(Submit(p, Frame(1, new float[] { 0.5f, 0f }, null, 0f), out _, out _));
            var before = p.GetPose(SeatedHandSide.Left);
            var stranger = new LowDimensionalIntentFrame(SeatedHandSide.Left,
                IntentSourceCategory.Synthetic, "DS-H15-023", "1", "0000000000000000",
                1, 2, 0.2, new float[] { 0.5f, 0f }, null, 0f);
            Assert.IsFalse(Submit(p, stranger, out _, out var refusal));
            Assert.AreEqual(IntentFrameRefusal.BasisMismatch, refusal);
            CollectionAssert.AreEqual(before, p.GetPose(SeatedHandSide.Left));
        }

        [Test]
        public void MalformedFrames_NeverCreateAGhostPose()
        {
            var p = Provider();
            Assert.IsFalse(p.TrySubmitModelFrame(null, out _, out var refusal));
            Assert.AreEqual(IntentFrameRefusal.NullFrame, refusal);
            Assert.IsNull(p.GetPose(SeatedHandSide.Left), "no pose may exist before an accepted frame");
            Assert.IsFalse(Submit(p, Frame(1, new float[] { float.NaN, 0f }, null, 0f),
                out _, out refusal));
            Assert.AreEqual(IntentFrameRefusal.LatentNonFinite, refusal);
            Assert.IsFalse(Submit(p, Frame(1, null, null, 0f), out _, out refusal));
            Assert.AreEqual(IntentFrameRefusal.UserLatentMissing, refusal);
            Assert.IsFalse(Submit(p, Frame(1, new float[] { 0f }, null, 2f), out _, out refusal));
            Assert.AreEqual(IntentFrameRefusal.AuthorityOutOfRange, refusal);
            Assert.IsNull(p.GetPose(SeatedHandSide.Left));
            Assert.IsFalse(p.IsActive, "refused frames must not activate the provider");
        }

        [Test]
        public void BilateralSides_StayIndependent()
        {
            var p = Provider();
            Assert.IsTrue(Submit(p, Frame(1, new float[] { 0.8f, 0f }, null, 0f), out var left, out _));
            var rightFrame = new LowDimensionalIntentFrame(SeatedHandSide.Right,
                IntentSourceCategory.Synthetic, "DS-H15-023", "1",
                HandSynergyInputProvider.BasisFingerprint(FixtureBasis()),
                1, 1, 0.1, new float[] { 0f, 0f }, null, 0f);
            Assert.IsTrue(p.TrySubmitModelFrame(rightFrame, out var right, out _));
            CollectionAssert.AreNotEqual(left.FinalOutput, right.FinalOutput);
            CollectionAssert.AreEqual(left.FinalOutput, p.GetPose(SeatedHandSide.Left));
            CollectionAssert.AreEqual(right.FinalOutput, p.GetPose(SeatedHandSide.Right));
            // A stale LEFT frame must not disturb the RIGHT pose.
            Assert.IsFalse(Submit(p, Frame(1, new float[] { 0.8f, 0f }, null, 0f), out _, out _));
            CollectionAssert.AreEqual(right.FinalOutput, p.GetPose(SeatedHandSide.Right));
        }

        [Test]
        public void LegacyManualPath_UnaffectedByFrameStream()
        {
            var p = Provider();
            Assert.IsTrue(Submit(p, Frame(3, new float[] { 0.5f, 0f }, null, 0f), out _, out _));
            // The frame path never touches the legacy MANUAL ordering
            // watermark: the next valid manual sequence (1, below the frame
            // counter) is still accepted.
            Assert.IsTrue(p.TrySubmit(SeatedHandSide.Left, 1, new float[] { 0.3f, 0.1f }, null, 0f,
                out var legacyResult));
            CollectionAssert.AreEqual(legacyResult.FinalOutput, p.GetPose(SeatedHandSide.Left));
            // And the frame stream continues on its own epoch bookkeeping.
            Assert.IsTrue(Submit(p, Frame(4, new float[] { 0.6f, 0f }, null, 0f), out var after, out _));
            CollectionAssert.AreEqual(after.FinalOutput, p.GetPose(SeatedHandSide.Left));
        }

        [Test]
        public void ManualModelManual_Interleaving_KeepsManualWatermarkClean()
        {
            // r3 (hour00) exact counterexample: manual 100 accepted, then a
            // model frame, then the NEXT valid manual sequence 101 must
            // still be accepted (the r2 shared counter rejected it).
            var p = Provider();
            Assert.IsTrue(p.TrySubmit(SeatedHandSide.Left, 100,
                new float[] { 0.3f, 0f }, null, 0f, out var manual1));
            Assert.IsTrue(Submit(p, Frame(1, new float[] { 0.5f, 0f }, null, 0f),
                out var frame1, out _));
            Assert.IsTrue(p.TrySubmit(SeatedHandSide.Left, 101,
                new float[] { 0.4f, 0f }, null, 0f, out var manual2));
            CollectionAssert.AreEqual(manual2.FinalOutput, p.GetPose(SeatedHandSide.Left));
            CollectionAssert.AreNotEqual(manual1.FinalOutput, manual2.FinalOutput);
        }

        [Test]
        public void OlderEpochReplay_IsRefused()
        {
            var p = Provider();
            Assert.IsTrue(Submit(p, Frame(1, new float[] { 0.5f, 0f }, null, 0f, epoch: 2, ts: 0.5),
                out var newer, out _));
            var before = p.GetPose(SeatedHandSide.Left);
            // Replay an epoch OLDER than the accepted one - must be refused
            // as a typed miss with the pose untouched.
            Assert.IsFalse(Submit(p, Frame(9, new float[] { 0.9f, 0f }, null, 0f, epoch: 1, ts: 0.9),
                out _, out var refusal));
            Assert.AreEqual(IntentFrameRefusal.EpochStale, refusal);
            CollectionAssert.AreEqual(before, p.GetPose(SeatedHandSide.Left));
            // A strictly newer epoch is still accepted.
            Assert.IsTrue(Submit(p, Frame(1, new float[] { 0.2f, 0f }, null, 0f, epoch: 3, ts: 0.6),
                out var newest, out _));
            CollectionAssert.AreEqual(newest.FinalOutput, p.GetPose(SeatedHandSide.Left));
        }

        [Test]
        public void BothInterleavings_ThroughRouter_PublishMonotonicRevisions()
        {
            // r3 (hour00): both stream interleavings must route through the
            // REAL Router with distinct outputs and monotonically increasing
            // published revisions - neither stream may starve the other.
            var fixture = new RouterFixture();
            try
            {
                long revision = 0;
                float[] previous = null;

                // manual -> model -> manual
                Assert.IsTrue(fixture.Host.TrySubmitIntent(SeatedHandSide.Left, 1,
                    new float[] { 0.30f, 0f }, null, 0f, out _));
                revision = fixture.RouteAndAssertRevisionAbove(revision);
                previous = fixture.LastInferenceControls();

                Assert.IsTrue(fixture.Router.IntentSource.TrySubmitModelFrame(
                    fixture.Frame(1, 0.1, new float[] { 0.50f, 0f }, null, 0f),
                    out _, out _));
                revision = fixture.RouteAndAssertRevisionAbove(revision);
                var modelControls = fixture.LastInferenceControls();
                CollectionAssert.AreNotEqual(previous, modelControls);
                previous = modelControls;

                Assert.IsTrue(fixture.Host.TrySubmitIntent(SeatedHandSide.Left, 2,
                    new float[] { 0.36f, 0f }, null, 0f, out _),
                    "the next valid manual sequence must be accepted after a frame");
                revision = fixture.RouteAndAssertRevisionAbove(revision);
                CollectionAssert.AreNotEqual(previous, fixture.LastInferenceControls());

                // model -> manual -> model
                Assert.IsTrue(fixture.Router.IntentSource.TrySubmitModelFrame(
                    fixture.Frame(2, 0.2, new float[] { 0.20f, 0f }, null, 0f),
                    out _, out _));
                revision = fixture.RouteAndAssertRevisionAbove(revision);
                previous = fixture.LastInferenceControls();

                Assert.IsTrue(fixture.Host.TrySubmitIntent(SeatedHandSide.Left, 3,
                    new float[] { 0.42f, 0f }, null, 0f, out _));
                revision = fixture.RouteAndAssertRevisionAbove(revision);
                CollectionAssert.AreNotEqual(previous, fixture.LastInferenceControls());

                Assert.IsTrue(fixture.Router.IntentSource.TrySubmitModelFrame(
                    fixture.Frame(3, 0.3, new float[] { 0.60f, 0f }, null, 0f),
                    out _, out _));
                revision = fixture.RouteAndAssertRevisionAbove(revision);
                CollectionAssert.AreNotEqual(previous, fixture.LastInferenceControls());
            }
            finally
            {
                fixture.Dispose();
            }
        }

         [Test]
        public void SecondFrame_AdvancesRouterRevision_LanesRefresh()
        {
            // r2 (hour23): the REAL Router integration counterexample - two
            // frames of one model stream with DIFFERENT latents must refresh
            // the Router lanes (revision gate) and keep them separated.
            var fixture = new RouterFixture();
            try
            {
                Assert.IsTrue(fixture.Router.IntentSource.TrySubmitModelFrame(
                    fixture.Frame(1, 0.5, new float[] { 0.5f, 0f }, null, 0f),
                    out var first, out var refusal));
                Assert.AreEqual(IntentFrameRefusal.None, refusal);
                Assert.IsTrue(fixture.Router.RouteInputForTesting(0.02f, 1));
                Assert.IsTrue(fixture.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left,
                    out var snap1));
                var inference1 = Array.Find(snap1.Lanes, x =>
                    x.Source == AuthorizedHandInputSource.Inference);
                Assert.That(inference1.Active, Is.True);
                Assert.That(inference1.AcceptedFrames, Is.EqualTo(1));
                CollectionAssert.AreEqual(first.UserOnly, inference1.Controls20);

                // SECOND frame, different intent, same model stream.
                Assert.IsTrue(fixture.Router.IntentSource.TrySubmitModelFrame(
                    fixture.Frame(2, 0.6, new float[] { 0.1f, 0.2f }, null, 0f),
                    out var second, out _));
                CollectionAssert.AreNotEqual(first.UserOnly, second.UserOnly,
                    "the two fixtures must decode to different user poses");
                Assert.IsTrue(fixture.Router.RouteInputForTesting(0.02f, 2));
                fixture.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var snap2);
                var inference2 = Array.Find(snap2.Lanes, x =>
                    x.Source == AuthorizedHandInputSource.Inference);
                Assert.That(inference2.Revision, Is.GreaterThan(inference1.Revision),
                    "the second frame must publish as a NEW router revision");
                Assert.That(inference2.AcceptedFrames, Is.EqualTo(2));
                CollectionAssert.AreEqual(second.UserOnly, inference2.Controls20,
                    "the router must carry the SECOND frame's controls");
                var final2 = Array.Find(snap2.Lanes, x =>
                    x.Source == AuthorizedHandInputSource.FinalOutput);
                CollectionAssert.AreEqual(second.FinalOutput, final2.Controls20);

                // And an old-epoch replay through the same router is refused:
                // advance to epoch 2 first, then replay epoch 1.
                Assert.IsTrue(fixture.Router.IntentSource.TrySubmitModelFrame(
                    fixture.Frame(1, 0.7, new float[] { 0.3f, 0f }, null, 0f, epoch: 2),
                    out var epochTwo, out _));
                Assert.IsFalse(fixture.Router.IntentSource.TrySubmitModelFrame(
                    fixture.Frame(9, 0.9, new float[] { 0.9f, 0.9f }, null, 0f, epoch: 1),
                    out _, out var replayRefusal));
                Assert.AreEqual(IntentFrameRefusal.EpochStale, replayRefusal);
                CollectionAssert.AreEqual(epochTwo.FinalOutput, fixture.Router.IntentSource.GetPose(SeatedHandSide.Left),
                    "the refused replay must not replace the epoch-2 pose");
            }
            finally
            {
                fixture.Dispose();
            }
        }

        /// <summary>
        /// Minimal real production seam: actual Elena rig + Router + Host,
        /// intent configured through the authored Host.ConfigureIntent
        /// route (Resources basis), frames submitted through the provider
        /// the Router itself consumes.
        /// </summary>
        sealed class RouterFixture : IDisposable
        {
            const string PrefabFolder = "Assets/VirtualHand/Prefabs/ElenaFF/";

            public readonly GameObject Root = new GameObject("h15-102 router fixture");
            public readonly HandInputRouter Router;
            public readonly VirtualHandHost Host;

            public RouterFixture()
            {
                try
                {
                    var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                        PrefabFolder + "ElenaHand_L.prefab");
                    Assert.That(asset, Is.Not.Null);
                    var instance = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(asset, Root.transform);
                    var driver = instance.GetComponentInChildren<HandRigDriver>(true);
                    Assert.That(driver, Is.Not.Null);
                    Assert.That(driver.CacheBones(), Is.True,
                        "the production seam must exercise the actual Elena rig");
                    Router = Root.AddComponent<HandInputRouter>();
                    Host = Root.AddComponent<VirtualHandHost>();
                    // In EditMode AddComponent does not invoke Awake; bind the
                    // authored scene reference explicitly (same as the
                    // authorized-ingress tests do).
                    Host.inputRouter = Router;
                    var basis = Resources.Load<TextAsset>("Control/H15SyntheticBasis");
                    Assert.That(basis, Is.Not.Null);
                    Host.ConfigureIntent(basis);
                    Assert.That(Router.IntentSource, Is.Not.Null);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public LowDimensionalIntentFrame Frame(long seq, double ts, float[] user,
                float[] assist, float authority, long epoch = 1) =>
                new LowDimensionalIntentFrame(SeatedHandSide.Left,
                    IntentSourceCategory.Synthetic, "DS-H15-023", "1",
                    HandSynergyInputProvider.BasisFingerprint(Router.IntentSource.Basis),
                    epoch, seq, ts, user, assist, authority);

            /// <summary>Route one tick and assert the published inference
            /// revision moved past <paramref name="previous"/>.</summary>
            public long RouteAndAssertRevisionAbove(long previous)
            {
                Assert.IsTrue(Router.RouteInputForTesting(0.02f, ++_tick),
                    "the router must accept the routing tick");
                Assert.IsTrue(Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left,
                    out var snapshot));
                var inference = Array.Find(snapshot.Lanes,
                    x => x.Source == AuthorizedHandInputSource.Inference);
                Assert.That(inference.Active, Is.True, "the inference lane must stay active");
                Assert.That(inference.Revision, Is.GreaterThan(previous),
                    "every accepted submission must publish a NEW router revision");
                return inference.Revision;
            }

            public float[] LastInferenceControls()
            {
                Assert.IsTrue(Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left,
                    out var snapshot));
                var inference = Array.Find(snapshot.Lanes,
                    x => x.Source == AuthorizedHandInputSource.Inference);
                return inference.Controls20;
            }

            long _tick;

            public void Dispose()
            {
                if (Root)
                    UnityEngine.Object.DestroyImmediate(Root);
            }
        }

        [Test]
        public void ParityFixtures_ExportedForPythonReference()
        {
            var p = Provider();
            var cases = new[]
            {
                (name: "user_only", user: new float[] { 0.5f, 0f }, assist: (float[])null, authority: 0f),
                (name: "assisted_half", user: new float[] { 0.5f, 0f }, assist: new float[] { 1f, 0f }, authority: 0.5f),
                (name: "negative_latent", user: new float[] { -0.5f, 0.5f }, assist: new float[] { -1f, 0f }, authority: 0.25f),
                (name: "full_authority_clamp", user: new float[] { 2f, 0f }, assist: new float[] { 1f, 0f }, authority: 1f),
            };
            var json = new StringBuilder();
            json.Append("{\n  \"fixture\": \"GLM-H15-102 frozen synthetic basis, rank 2 of 20 controls\",\n");
            json.Append("  \"basis\": ");
            AppendBasis(json);
            json.Append(",\n  \"cases\": [\n");
            for (int c = 0; c < cases.Length; c++)
            {
                var frame = new LowDimensionalIntentFrame(SeatedHandSide.Left,
                    IntentSourceCategory.Synthetic, "DS-H15-023", "1",
                    HandSynergyInputProvider.BasisFingerprint(FixtureBasis()),
                    1, c + 1, 0.1 + c, cases[c].user, cases[c].assist, cases[c].authority);
                Assert.IsTrue(p.TrySubmitModelFrame(frame, out var result, out var refusal),
                    "fixture case " + cases[c].name + " refused: " + refusal);
                // C# self-check of the contract before exporting it.
                CollectionAssert.AreEqual(result.UserOnly, result.CounterfactualNoAssistance);
                json.Append("    {\"name\": \"").Append(cases[c].name).Append("\", \"userLatent\": ")
                    .Append(FloatArray(cases[c].user)).Append(", \"assistanceLatent\": ")
                    .Append(cases[c].assist == null ? "null" : FloatArray(cases[c].assist))
                    .Append(", \"authority\": ").Append(Float(cases[c].authority))
                    .Append(", \"userOnly\": ").Append(FloatArray(result.UserOnly))
                    .Append(", \"assistanceCommand\": ").Append(FloatArray(result.AssistanceCommand))
                    .Append(", \"finalOutput\": ").Append(FloatArray(result.FinalOutput))
                    .Append(", \"counterfactualNoAssistance\": ")
                    .Append(FloatArray(result.CounterfactualNoAssistance))
                    .Append("}").Append(c < cases.Length - 1 ? ",\n" : "\n");
            }
            json.Append("  ]\n}\n");
            Directory.CreateDirectory("evidence/GLM-H15-102");
            File.WriteAllText("evidence/GLM-H15-102/csharp-fixtures.json", json.ToString());
        }

        static void AppendBasis(StringBuilder json)
        {
            var basis = FixtureBasis();
            // The frozen fixture components are explicit test constants
            // (unit rows on channels 0 and 2); export them directly.
            var c0 = new float[HandSynergyBasis.ControlCount]; c0[0] = 1f;
            var c1 = new float[HandSynergyBasis.ControlCount]; c1[2] = 1f;
            json.Append("{\"controlCount\": ").Append(HandSynergyBasis.ControlCount)
                .Append(", \"rank\": ").Append(basis.Rank)
                .Append(", \"mean\": ").Append(FloatArray(basis.Mean));
            json.Append(", \"components\": [")
                .Append(FloatArray(c0)).Append(", ").Append(FloatArray(c1)).Append("]");
            json.Append(", \"latentScale\": ").Append(FloatArray(basis.LatentScale));
            json.Append(", \"eigenvalues\": ").Append(FloatArray(basis.Eigenvalues));
            json.Append("}");
        }

        static string Float(float value) =>
            value.ToString("R", CultureInfo.InvariantCulture);

        static string FloatArray(float[] values)
        {
            var sb = new StringBuilder("[");
            for (int i = 0; i < values.Length; i++)
                sb.Append(i > 0 ? ", " : "").Append(Float(values[i]));
            return sb.Append("]").ToString();
        }
    }
}
