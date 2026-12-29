using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class AuthorizedManualIngressTests
    {
        [Test]
        public void BilateralManualAndReplayUseTheExistingWriterOncePerTick()
        {
            using var h = new IngressFixture();
            var left = Controls(0.03f, 0.001f);
            var right = Controls(0.68f, -0.01f);
            var manual = h.Authorize(AuthorizedHandInputSource.Manual, "sandbox.keyboard");
            var replay = h.Authorize(AuthorizedHandInputSource.Replay, "sandbox.fixture");

            Assert.That(h.Submit(manual, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.keyboard", 1, 1, 1d, left)), Is.True);
            Assert.That(h.Submit(replay, Frame(SeatedHandSide.Right,
                AuthorizedHandInputSource.Replay, "sandbox.fixture", 1, 1, 1d, right)), Is.True);
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left), Is.Zero,
                "Admission must not bypass the router tick.");

            Assert.That(h.Router.RouteInputForTesting(0.02f, 100), Is.True);
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left), Is.EqualTo(1));
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Right), Is.EqualTo(1));
            Assert.That(h.Router.RouteInputForTesting(0.02f, 100), Is.False,
                "A second caller in one update step must be a no-op.");
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left), Is.EqualTo(1));
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Right), Is.EqualTo(1));

            Assert.That(h.Router.RouteInputForTesting(0.02f, 101), Is.True);
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left), Is.EqualTo(2));
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Right), Is.EqualTo(2));
            for (int i = 0; i < 20; i++)
            {
                Assert.That(h.Left.LastControls[i], Is.GreaterThan(0f), $"left channel {i}");
                Assert.That(h.Right.LastControls[i], Is.GreaterThan(0f), $"right channel {i}");
                Assert.That(h.Left.LastControls[i], Is.InRange(0f, 1f));
                Assert.That(h.Right.LastControls[i], Is.InRange(0f, 1f));
            }

            Assert.That(h.Host.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Left, out var leftState), Is.True);
            Assert.That(leftState.Source,
                Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(Array.Find(leftState.Lanes, x => x.Source ==
                AuthorizedHandInputSource.FinalOutput).Routed, Is.True);
            Assert.That(Array.Find(leftState.Lanes, x => x.Source ==
                leftState.Source).Authority, Is.EqualTo(800));
            Assert.That(leftState.RoutedEpoch, Is.EqualTo(1));
            Assert.That(leftState.RoutedRevision, Is.EqualTo(1));
            Assert.That(leftState.ProductionWrites, Is.EqualTo(2));

            Assert.That(h.Host.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Right, out var rightState), Is.True);
            Assert.That(rightState.Source,
                Is.EqualTo(AuthorizedHandInputSource.Replay));
            Assert.That(Array.Find(rightState.Lanes, x => x.Source ==
                rightState.Source).Authority, Is.EqualTo(700));
            Assert.That(rightState.ProductionWrites, Is.EqualTo(2));
            Assert.That(h.Left.LastControls[0], Is.Not.EqualTo(h.Right.LastControls[0]),
                "The two composer histories must remain independent.");
        }

        [Test]
        public void ForgedOrInvalidLanesFailClosedWithoutRigWrites()
        {
            using var h = new IngressFixture();
            foreach (var source in new[]
                     {
                         AuthorizedHandInputSource.Device,
                         AuthorizedHandInputSource.Inference,
                         AuthorizedHandInputSource.Assistance
                     })
            {
                Assert.That(h.Host.TryAuthorizeSoftwareInput(source, "forged",
                    out var forbidden, out var authorization), Is.False);
                Assert.That(forbidden, Is.Null);
                Assert.That(authorization.Refusal,
                    Is.EqualTo(AuthorizedHandInputRefusal.SourceNotPermitted));
            }

            var manual = h.Authorize(AuthorizedHandInputSource.Manual, "sandbox.manual");
            var valid = Controls(0.5f);
            Assert.That(h.Host.TrySubmitAuthorizedInput(null,
                Frame(SeatedHandSide.Left, AuthorizedHandInputSource.Manual,
                    "sandbox.manual", 1, 1, 1d, valid), out var unauthorized), Is.False);
            Assert.That(unauthorized.Refusal,
                Is.EqualTo(AuthorizedHandInputRefusal.Unauthorized));

            Assert.That(h.Host.TrySubmitAuthorizedInput(manual,
                Frame(SeatedHandSide.Left, AuthorizedHandInputSource.Device,
                    "sandbox.manual", 1, 1, 1d, valid), out var forgedDevice), Is.False);
            Assert.That(forgedDevice.Refusal,
                Is.EqualTo(AuthorizedHandInputRefusal.SourceNotPermitted));

            var nonFinite = Controls(0.5f);
            nonFinite[4] = float.NaN;
            Assert.That(h.Host.TrySubmitAuthorizedInput(manual,
                Frame(SeatedHandSide.Left, AuthorizedHandInputSource.Manual,
                    "sandbox.manual", 1, 1, 1d, nonFinite), out var nan), Is.False);
            Assert.That(nan.Refusal, Is.EqualTo(AuthorizedHandInputRefusal.InvalidControls));

            var outOfRange = Controls(0.5f);
            outOfRange[19] = 1.001f;
            Assert.That(h.Host.TrySubmitAuthorizedInput(manual,
                Frame(SeatedHandSide.Left, AuthorizedHandInputSource.Manual,
                    "sandbox.manual", 1, 1, 1d, outOfRange), out var range), Is.False);
            Assert.That(range.Refusal, Is.EqualTo(AuthorizedHandInputRefusal.InvalidControls));

            var badWrist = Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.manual", 1, 1, 1d,
                valid, true, Vector3.zero,
                new Quaternion(float.NaN, 0f, 0f, 1f));
            Assert.That(h.Host.TrySubmitAuthorizedInput(manual, badWrist,
                out var wrist), Is.False);
            Assert.That(wrist.Refusal, Is.EqualTo(AuthorizedHandInputRefusal.InvalidWrist));

            Assert.That(h.Router.RouteInputForTesting(0.02f, 1), Is.True);
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left), Is.Zero);
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Right), Is.Zero);
        }

        [Test]
        public void EpochRevisionTimestampAndLossRequireFreshMonotoneIdentity()
        {
            using var h = new IngressFixture();
            var manual = h.Authorize(AuthorizedHandInputSource.Manual, "sandbox.manual");
            var otherManual = h.Authorize(AuthorizedHandInputSource.Manual, "sandbox.manual-2");
            var replay = h.Authorize(AuthorizedHandInputSource.Replay, "sandbox.replay");
            var controls = Controls(0.7f);

            Assert.That(h.Submit(manual, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.manual",
                10, 1, 10d, controls)), Is.True);
            h.Router.RouteInputForTesting(0.02f, 10);

            AssertRejected(h, manual, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.manual",
                    10, 1, 11d, controls),
                AuthorizedHandInputRefusal.DuplicateRevision);
            AssertRejected(h, otherManual, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.manual-2",
                    10, 1, 11d, controls),
                AuthorizedHandInputRefusal.SourceSwitchRequiresNewEpoch);
            AssertRejected(h, manual, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.manual",
                    9, 2, 11d, controls),
                AuthorizedHandInputRefusal.StaleEpoch);
            AssertRejected(h, manual, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.manual",
                    10, 2, 10d, controls),
                AuthorizedHandInputRefusal.NonMonotonicTimestamp);

            Assert.That(h.Submit(replay, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Replay, "sandbox.replay",
                1, 1, 1d, Controls(0.2f))), Is.True,
                "Replay has an independent epoch lane and need not outrun Manual.");
            Assert.That(h.Router.RouteInputForTesting(0.02f, 11), Is.True);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var arbitrated);
            Assert.That(arbitrated.Source, Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(Array.Find(arbitrated.Lanes, x => x.Source ==
                arbitrated.Source).Authority, Is.EqualTo(800));
            Assert.That(Array.Find(arbitrated.Lanes,
                x => x.Source == AuthorizedHandInputSource.Replay).Routed, Is.True);

            Assert.That(h.Submit(manual, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.manual",
                10, 3, 12d, controls)), Is.True);
            AssertRejected(h, manual, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.manual",
                    10, 2, 13d, controls),
                AuthorizedHandInputRefusal.StaleRevision);

            Assert.That(h.Host.EndAuthorizedInput(manual, SeatedHandSide.Left), Is.True);
            Assert.That(h.Host.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Left, out var lost), Is.True);
            Assert.That(lost.Active, Is.True,
                "The independent Replay lane remains authorized after Manual loss.");
            AssertRejected(h, manual, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.manual",
                    10, 4, 14d, controls),
                AuthorizedHandInputRefusal.StaleEpoch);

            Assert.That(h.Router.RouteInputForTesting(0.02f, 12), Is.True);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var replayFallback);
            Assert.That(replayFallback.Source,
                Is.EqualTo(AuthorizedHandInputSource.Replay));
            Assert.That(replayFallback.Epoch, Is.EqualTo(1));

            Assert.That(h.Submit(manual, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.manual",
                11, 1, 14d, controls)), Is.True);
            Assert.That(h.Router.RouteInputForTesting(0.02f, 13), Is.True);
            Assert.That(h.Host.TryGetAuthorizedInputSnapshot(
                SeatedHandSide.Left, out var recovered), Is.True);
            Assert.That(recovered.Active, Is.True);
            Assert.That(recovered.Epoch, Is.EqualTo(11));
            Assert.That(recovered.RoutedEpoch, Is.EqualTo(11));
            Assert.That(recovered.RoutedRevision, Is.EqualTo(1));
        }

        [Test]
        public void WristIsNormalizedAndWholeQuaternionSignIsEquivalent()
        {
            using var h = new ProductionHandsFixture();
            var grant = h.Authorize(AuthorizedHandInputSource.Manual, "sandbox.wrist");
            var controls = Controls(0.35f);
            var position = new Vector3(0.12f, 1.04f, -0.31f);

            Assert.That(h.Submit(grant, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.wrist", 1, 1, 1d,
                controls, true, position, new Quaternion(0f, 0f, 0f, 2f))), Is.True);
            h.Router.RouteInputForTesting(0.02f, 1);
            h.Pair.ApplyBeforeRenderWristSamples(default, default);
            Assert.That(h.Router.ActiveProviderLeft.TryGetWrist(
                SeatedHandSide.Left, out var routedPosition, out var q), Is.True);
            Assert.That(routedPosition, Is.EqualTo(position));
            Assert.That(Mathf.Sqrt(Quaternion.Dot(q, q)), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(Vector3.Distance(h.Pair.leftWrist.transform.position,
                    h.Origin.transform.TransformPoint(position)),
                Is.LessThan(1e-5f),
                "The existing ControllerHandPair/FirstPersonWrist path must consume the pose.");
            Assert.That(Quaternion.Angle(h.Pair.leftWrist.transform.rotation,
                    h.Origin.transform.rotation * q),
                Is.LessThan(1e-4f));

            Assert.That(h.Submit(grant, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.wrist", 1, 2, 2d,
                controls, true, position, new Quaternion(0f, 0f, 0f, -3f))), Is.True);
            h.Router.RouteInputForTesting(0.02f, 2);
            h.Pair.ApplyBeforeRenderWristSamples(default, default);
            Assert.That(h.Router.ActiveProviderLeft.TryGetWrist(
                SeatedHandSide.Left, out _, out var negativeQ), Is.True);
            Assert.That(Quaternion.Angle(q, negativeQ), Is.EqualTo(0f).Within(1e-5f),
                "q and -q are one rotation; component-wise sign matching is forbidden.");
        }

        [Test]
        public void PendingEpochAndRevisionNeverExposePreviousRoutedPayload()
        {
            using var h = new IngressFixture();
            var grant = h.Authorize(AuthorizedHandInputSource.Manual, "sandbox.identity");
            Assert.That(h.Submit(grant, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.identity", 1, 1, 1d,
                Controls(0f), true, Vector3.one,
                Quaternion.identity)), Is.True);
            h.Router.RouteInputForTesting(0.02f, 1);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var first);
            Assert.That(first.RoutedEpoch, Is.EqualTo(1));
            Assert.That(first.RoutedRevision, Is.EqualTo(1));
            Assert.That(first.ComposedControls20, Is.Not.Null);
            Assert.That(first.HasWrist, Is.True);

            Assert.That(h.Submit(grant, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.identity", 2, 1, 2d,
                Controls(0.6f), true, Vector3.right,
                Quaternion.Euler(0f, 30f, 0f))), Is.True);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var pending);
            Assert.That(pending.Epoch, Is.EqualTo(2));
            Assert.That(pending.Revision, Is.EqualTo(1));
            Assert.That(pending.RoutedEpoch, Is.Zero);
            Assert.That(pending.RoutedRevision, Is.Zero);
            Assert.That(pending.ComposedControls20, Is.Null);
            Assert.That(pending.HasWrist, Is.False);
            Assert.That(h.Router.ActiveProviderLeft, Is.Null,
                "Old composed controls and wrist cannot survive admission of a new identity.");

            h.Router.RouteInputForTesting(0.02f, 2);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var routed);
            Assert.That(routed.RoutedEpoch, Is.EqualTo(2));
            Assert.That(routed.RoutedRevision, Is.EqualTo(1));
            Assert.That(routed.ComposedControls20, Is.Not.Null);
            Assert.That(routed.HasWrist, Is.True);
        }

        [Test]
        public void WristOnlyLogicalFramesPublishLineageWithoutFingerWrites()
        {
            using var h = new ProductionHandsFixture();
            var grant = h.Authorize(AuthorizedHandInputSource.Manual, "sandbox.wrist-only");
            // A wrist-only logical frame carries the already-displayed controls:
            // no new finger target is requested, so the sole writer must not be
            // asked to change them, while wrist lineage still routes.
            h.Pair.leftHand.ResetControls();
            var zero = (float[])h.Pair.leftHand.LastControls.Clone();
            Assert.That(h.Submit(grant, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.wrist-only", 1, 1, 1d,
                zero, true, Vector3.left * 0.1f, Quaternion.identity)), Is.True);
            h.Router.RouteInputForTesting(0.02f, 1);
            h.Pair.ApplyBeforeRenderWristSamples(default, default);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var first);
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left), Is.Zero);
            Assert.That(first.ProductionWrites, Is.EqualTo(1));
            Assert.That(first.WristRevision, Is.EqualTo(1));

            Assert.That(h.Submit(grant, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.wrist-only", 1, 2, 2d,
                zero, true, Vector3.left * 0.2f,
                Quaternion.Euler(0f, 10f, 0f))), Is.True);
            h.Router.RouteInputForTesting(0.02f, 2);
            h.Pair.ApplyBeforeRenderWristSamples(default, default);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var second);
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left), Is.Zero);
            Assert.That(second.ProductionWrites, Is.EqualTo(2));
            Assert.That(second.WristRevision, Is.EqualTo(2));
        }

        [TestCase(SeatedHandSide.Left)]
        [TestCase(SeatedHandSide.Right)]
        public void SameFistRequiresOnePoseRefreshPerManualReplaySwitch(SeatedHandSide side)
        {
            using var h = new ProductionHandsFixture();
            var hand = side == SeatedHandSide.Left ? h.Pair.leftHand : h.Pair.rightHand;
            var manual = h.Authorize(AuthorizedHandInputSource.Manual, "sandbox.hand");
            var replay = h.Authorize(AuthorizedHandInputSource.Replay, "sandbox.clip");
            var open = (float[])hand.ProfileOpen.Clone();
            Assert.That(h.Submit(manual, Frame(side, AuthorizedHandInputSource.Manual,
                "sandbox.hand", 1, 1, 1d, open, true, Vector3.up, Quaternion.identity)), Is.True);
            h.Router.RouteInputForTesting(.02f, 1);
            Assert.That(h.Router.ControlWrites(side), Is.Zero);

            var fist = (float[])hand.ProfileFist.Clone();
            Assert.That(h.Submit(manual, Frame(side, AuthorizedHandInputSource.Manual,
                "sandbox.hand", 1, 2, 2d, fist)), Is.True);
            Assert.That(h.Submit(replay, Frame(side, AuthorizedHandInputSource.Replay,
                "sandbox.clip", 1, 1, 2d, fist)), Is.True);
            for (int tick = 2; tick <= 101; tick++)
                h.Router.RouteInputForTesting(.02f, tick);
            Assert.That(hand.LastControls, Is.EqualTo(fist));
            var bones = hand.GetComponentsInChildren<Transform>(true);
            var closed = bones.Select(b => b.localRotation).ToArray();
            long settled = h.Router.ControlWrites(side);
            Assert.That(settled, Is.GreaterThan(0));
            Assert.That(h.Host.EndAuthorizedInput(manual, side), Is.True);
            h.Router.RouteInputForTesting(.02f, 102);
            Assert.That(h.Router.ControlWrites(side), Is.EqualTo(settled + 1));
            Assert.That(bones.Select((b, i) => Quaternion.Angle(b.localRotation, closed[i])).Max(),
                Is.GreaterThan(1f), "A replay must release the extra manual closure.");
            Assert.That(hand.LastControls, Is.EqualTo(fist));

            Assert.That(h.Submit(manual, Frame(side, AuthorizedHandInputSource.Manual,
                "sandbox.hand", 2, 1, 3d, fist)), Is.True);
            h.Router.RouteInputForTesting(.02f, 103);
            h.Router.RouteInputForTesting(.02f, 104);
            Assert.That(h.Router.ControlWrites(side), Is.EqualTo(settled + 2));
            Assert.That(bones.Select((b, i) => Quaternion.Angle(b.localRotation, closed[i])).Max(),
                Is.LessThan(.1f), "Manual mode must restore the same closed geometry.");
            Assert.That(hand.LastControls, Is.EqualTo(fist));
        }

        [Test]
        public void CapabilityIsRouterBoundAndDisableRequiresNewGrantAndEpoch()
        {
            using var first = new IngressFixture();
            using var second = new IngressFixture();
            var grant = first.Authorize(AuthorizedHandInputSource.Manual, "sandbox.owner");
            var frame = Frame(SeatedHandSide.Left, AuthorizedHandInputSource.Manual,
                "sandbox.owner", 1, 1, 1d, Controls(0.3f));

            Assert.That(second.Host.TrySubmitAuthorizedInput(grant, frame,
                out var crossRouter), Is.False);
            Assert.That(crossRouter.Refusal,
                Is.EqualTo(AuthorizedHandInputRefusal.Unauthorized));
            AssertRejected(first, grant, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.wrong",
                    1, 1, 1d, Controls(0.3f)),
                AuthorizedHandInputRefusal.InvalidSourceIdentity);

            Assert.That(first.Submit(grant, frame), Is.True);
            first.Router.RouteInputForTesting(0.02f, 1);
            first.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left,
                out var beforeDisable);
            long oldFinalEpoch = Array.Find(beforeDisable.Lanes, x => x.Source ==
                AuthorizedHandInputSource.FinalOutput).Epoch;
            first.Host.IsEnabled = false;
            first.Host.IsEnabled = true;
            Assert.That(first.Host.TrySubmitAuthorizedInput(grant,
                Frame(SeatedHandSide.Left, AuthorizedHandInputSource.Manual,
                    "sandbox.owner", 2, 1, 2d, Controls(0.4f)),
                out var revoked), Is.False);
            Assert.That(revoked.Refusal,
                Is.EqualTo(AuthorizedHandInputRefusal.GrantRevoked));

            var fresh = first.Authorize(AuthorizedHandInputSource.Manual, "sandbox.owner");
            AssertRejected(first, fresh, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.owner",
                    1, 2, 2d, Controls(0.4f)),
                AuthorizedHandInputRefusal.StaleEpoch);
            Assert.That(first.Submit(fresh, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.owner",
                2, 1, 2d, Controls(0.4f))), Is.True);
            first.Router.RouteInputForTesting(0.02f, 2);
            first.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left,
                out var afterEnable);
            Assert.That(Array.Find(afterEnable.Lanes, x => x.Source ==
                AuthorizedHandInputSource.FinalOutput).Epoch,
                Is.GreaterThan(oldFinalEpoch));
        }

        [Test]
        public void BoundaryDiagnosticsAreTypedAndDoNotMutateTheWriter()
        {
            using var h = new IngressFixture();
            var grant = h.Authorize(AuthorizedHandInputSource.Manual, "sandbox.boundary");
            var valid = Controls(0f);
            AssertRejected(h, grant, Frame(SeatedHandSide.Unspecified,
                    AuthorizedHandInputSource.Manual, "sandbox.boundary",
                    1, 1, 1d, valid), AuthorizedHandInputRefusal.InvalidSide);
            AssertRejected(h, grant, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.boundary",
                    0, 1, 1d, valid), AuthorizedHandInputRefusal.InvalidEpoch);
            AssertRejected(h, grant, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.boundary",
                    1, 0, 1d, valid), AuthorizedHandInputRefusal.InvalidRevision);
            AssertRejected(h, grant, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.boundary",
                    1, 1, double.NaN, valid), AuthorizedHandInputRefusal.InvalidTimestamp);
            AssertRejected(h, grant, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.boundary",
                    1, 1, double.PositiveInfinity, valid),
                AuthorizedHandInputRefusal.InvalidTimestamp);

            foreach (var invalid in new[]
                     {
                         null, new float[19], new float[21],
                         ControlsWith(0, float.NaN),
                         ControlsWith(1, float.PositiveInfinity),
                         ControlsWith(2, -0.001f), ControlsWith(3, 1.001f)
                     })
            {
                AssertRejected(h, grant, Frame(SeatedHandSide.Left,
                        AuthorizedHandInputSource.Manual, "sandbox.boundary",
                        1, 1, 1d, invalid),
                    AuthorizedHandInputRefusal.InvalidControls);
            }

            AssertRejected(h, grant, Frame(SeatedHandSide.Left,
                    AuthorizedHandInputSource.Manual, "sandbox.boundary",
                    1, 1, 1d, valid, true, Vector3.zero, default),
                AuthorizedHandInputRefusal.InvalidWrist);
            Assert.That(h.Submit(grant, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.boundary",
                1, 1, 1d, valid)), Is.True);
            Assert.That(h.Router.RouteInputForTesting(float.NaN, 10), Is.True);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var badDt);
            Assert.That(badDt.LastRefusal,
                Is.EqualTo(AuthorizedHandInputRefusal.InvalidDeltaTime));
            Assert.That(badDt.ComposedControls20, Is.Null);
            Assert.That(h.Router.ControlWrites(SeatedHandSide.Left), Is.Zero);
            Assert.That(h.Router.RouteInputForTesting(0.02f, 11), Is.True);
            Assert.That(h.Router.RouteInputForTesting(0.02f, 10), Is.False);
        }

        [Test]
        public void SoftwareIngressNeverQualifiesAsMeasuredContact()
        {
            using var h = new IngressFixture();
            var manual = h.Authorize(AuthorizedHandInputSource.Manual, "sandbox.manual");
            var replay = h.Authorize(AuthorizedHandInputSource.Replay, "sandbox.replay");
            Assert.That(h.Submit(manual, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.manual", 1, 1, 1d,
                Controls(0.4f))), Is.True);
            Assert.That(h.Submit(replay, Frame(SeatedHandSide.Right,
                AuthorizedHandInputSource.Replay, "sandbox.replay", 1, 1, 1d,
                Controls(0.6f))), Is.True);
            h.Router.RouteInputForTesting(0.02f, 1);

            Assert.That(h.Host.TryGetContactFrame(SeatedHandSide.Left,
                out _, out _, out _), Is.False);
            Assert.That(h.Host.TryGetContactFrame(SeatedHandSide.Right,
                out _, out _, out _), Is.False);
        }

        [Test]
        public void ConfiguredInferenceAssistanceAndFinalRemainSeparateLanes()
        {
            using var h = new IngressFixture();
            var basis = Resources.Load<TextAsset>("Control/H15SyntheticBasis");
            Assert.That(basis, Is.Not.Null);
            h.Host.ConfigureIntent(basis);
            Assert.That(h.Host.TrySubmitIntent(SeatedHandSide.Left, 1,
                new[] { 0.4f, -0.2f }, new[] { 0.1f, 0.3f }, 0.5f,
                out var result), Is.True);
            h.Router.RouteInputForTesting(0.02f, 1);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var snapshot);

            var inference = Array.Find(snapshot.Lanes,
                x => x.Source == AuthorizedHandInputSource.Inference);
            var assistance = Array.Find(snapshot.Lanes,
                x => x.Source == AuthorizedHandInputSource.Assistance);
            var final = Array.Find(snapshot.Lanes,
                x => x.Source == AuthorizedHandInputSource.FinalOutput);
            Assert.That(inference.Controls20, Is.EqualTo(result.UserOnly));
            Assert.That(assistance.Controls20, Is.EqualTo(result.AssistanceCommand));
            Assert.That(assistance.SharedControlAuthority, Is.EqualTo(0.5f));
            Assert.That(final.Controls20, Is.EqualTo(result.FinalOutput));
            Assert.That(snapshot.Source,
                Is.EqualTo(AuthorizedHandInputSource.Assistance));
            Assert.That(final.Routed, Is.True);

            var manual = h.Authorize(AuthorizedHandInputSource.Manual,
                "sandbox.intent-override");
            Assert.That(h.Submit(manual, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.intent-override",
                1, 1, 2d, Controls(0.25f))), Is.True);
            h.Router.RouteInputForTesting(0.02f, 2);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var composed);
            Assert.That(composed.Source,
                Is.EqualTo(AuthorizedHandInputSource.Manual));
            Assert.That(Array.Find(composed.Lanes, x => x.Source ==
                composed.Source).Authority, Is.EqualTo(800));
            Assert.That(Array.Find(composed.Lanes,
                x => x.Source == AuthorizedHandInputSource.Assistance).Routed, Is.True);
        }

        [Test]
        public void RevocationClearsBothSidesAndCannotBeReused()
        {
            using var h = new IngressFixture();
            var grant = h.Authorize(AuthorizedHandInputSource.Manual, "sandbox.bilateral");
            Assert.That(h.Submit(grant, Frame(SeatedHandSide.Left,
                AuthorizedHandInputSource.Manual, "sandbox.bilateral", 1, 1, 1d,
                Controls(0.3f))), Is.True);
            Assert.That(h.Submit(grant, Frame(SeatedHandSide.Right,
                AuthorizedHandInputSource.Manual, "sandbox.bilateral", 1, 1, 1d,
                Controls(0.7f))), Is.True);
            h.Router.RouteInputForTesting(0.02f, 1);

            Assert.That(h.Host.RevokeAuthorizedInput(grant), Is.True);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Left, out var left);
            h.Host.TryGetAuthorizedInputSnapshot(SeatedHandSide.Right, out var right);
            Assert.That(left.Active, Is.False);
            Assert.That(right.Active, Is.False);

            Assert.That(h.Host.TrySubmitAuthorizedInput(grant,
                Frame(SeatedHandSide.Left, AuthorizedHandInputSource.Manual,
                    "sandbox.bilateral", 2, 1, 2d, Controls(0.5f)),
                out var revoked), Is.False);
            Assert.That(revoked.Refusal,
                Is.EqualTo(AuthorizedHandInputRefusal.GrantRevoked));
        }

        static AuthorizedHandInputFrame Frame(
            SeatedHandSide side, AuthorizedHandInputSource source, string sourceId,
            long epoch, long revision, double timestamp, float[] controls,
            bool hasWrist = false, Vector3 position = default,
            Quaternion rotation = default)
        {
            return new AuthorizedHandInputFrame(side, source, sourceId, epoch,
                revision, timestamp, controls, hasWrist, position, rotation);
        }

        static float[] Controls(float start, float step = 0f)
        {
            var values = new float[20];
            for (int i = 0; i < values.Length; i++)
                values[i] = Mathf.Clamp01(start + step * i);
            return values;
        }

        static float[] ControlsWith(int index, float value)
        {
            var controls = Controls(0.5f);
            controls[index] = value;
            return controls;
        }

        static void AssertRejected(IngressFixture h, AuthorizedHandInputGrant grant,
                                   AuthorizedHandInputFrame frame,
                                   AuthorizedHandInputRefusal expected)
        {
            Assert.That(h.Host.TrySubmitAuthorizedInput(grant, frame,
                out var decision), Is.False);
            Assert.That(decision.Refusal, Is.EqualTo(expected));
        }

        sealed class IngressFixture : IDisposable
        {
            const string PrefabFolder = "Assets/VirtualHand/Prefabs/ElenaFF/";

            public readonly GameObject Root = new GameObject("authorized ingress fixture");
            public readonly HandRigDriver Left;
            public readonly HandRigDriver Right;
            public readonly HandInputRouter Router;
            public readonly VirtualHandHost Host;

            public IngressFixture()
            {
                try
                {
                    Left = Load("ElenaHand_L", true);
                    Right = Load("ElenaHand_R", false);
                    Router = Root.AddComponent<HandInputRouter>();
                    Host = Root.AddComponent<VirtualHandHost>();
                    // In EditMode AddComponent does not invoke Awake; the authored
                    // scene carries this serialized reference, so bind it explicitly.
                    Host.inputRouter = Router;
                    Assert.That(Host.inputRouter, Is.SameAs(Router));
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            HandRigDriver Load(string name, bool mirrored)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(
                    PrefabFolder + name + ".prefab");
                Assert.That(asset, Is.Not.Null);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, Root.transform);
                var driver = instance.GetComponentInChildren<HandRigDriver>(true);
                Assert.That(driver, Is.Not.Null);
                Assert.That(driver.IsMirrored, Is.EqualTo(mirrored));
                Assert.That(driver.CacheBones(), Is.True,
                    "The production seam must exercise the actual Elena rig.");
                Assert.That(driver.HasNativeProfileBindings, Is.True);
                return driver;
            }

            public AuthorizedHandInputGrant Authorize(
                AuthorizedHandInputSource source, string sourceId)
            {
                Assert.That(Host.TryAuthorizeSoftwareInput(source, sourceId,
                    out var grant, out var decision), Is.True, decision.Detail);
                Assert.That(decision.Accepted, Is.True);
                return grant;
            }

            public bool Submit(AuthorizedHandInputGrant grant,
                               AuthorizedHandInputFrame frame)
            {
                bool accepted = Host.TrySubmitAuthorizedInput(grant, frame,
                    out var decision);
                if (!accepted)
                    Assert.Fail(decision.Refusal + ": " + decision.Detail);
                return accepted;
            }

            public void Dispose()
            {
                if (Root)
                    Object.DestroyImmediate(Root);
            }
        }

        sealed class ProductionHandsFixture : IDisposable
        {
            const string PrefabPath =
                "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";

            public readonly GameObject Origin = new GameObject("ingress tracking origin");
            public readonly GameObject Root;
            public readonly HandInputRouter Router;
            public readonly VirtualHandHost Host;
            public readonly ControllerHandPair Pair;
            readonly bool _hadSettings;
            readonly string _savedSettings;

            public ProductionHandsFixture()
            {
                try
                {
                    string key = SeatedHandSettingsPresenter.DefaultPlayerPrefsKey;
                    _hadSettings = PlayerPrefs.HasKey(key);
                    _savedSettings = _hadSettings ? PlayerPrefs.GetString(key) : null;
                    PlayerPrefs.DeleteKey(key);
                    Origin.transform.SetPositionAndRotation(
                        new Vector3(0.7f, 0.2f, -0.4f), Quaternion.Euler(0f, 37f, 0f));
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                    Assert.That(prefab, Is.Not.Null);
                    Root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, Origin.transform);
                    Router = Root.GetComponent<HandInputRouter>();
                    Host = Root.GetComponent<VirtualHandHost>();
                    Pair = Root.GetComponent<ControllerHandPair>();
                    Assert.That(Router, Is.Not.Null);
                    Assert.That(Host, Is.Not.Null);
                    Assert.That(Pair, Is.Not.Null);
                    // EditMode prefab instantiation does not invoke Awake.
                    Host.inputRouter = Router;
                    Assert.That(Pair.leftHand.CacheBones(), Is.True);
                    Assert.That(Pair.rightHand.CacheBones(), Is.True);
                    Assert.That(Pair.leftHand.HasNativeProfileBindings, Is.True);
                    Assert.That(Pair.rightHand.HasNativeProfileBindings, Is.True);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public AuthorizedHandInputGrant Authorize(
                AuthorizedHandInputSource source, string sourceId)
            {
                Assert.That(Host.TryAuthorizeSoftwareInput(source, sourceId,
                    out var grant, out var decision), Is.True, decision.Detail);
                return grant;
            }

            public bool Submit(AuthorizedHandInputGrant grant,
                               AuthorizedHandInputFrame frame)
            {
                bool accepted = Host.TrySubmitAuthorizedInput(grant, frame,
                    out var decision);
                if (!accepted)
                    Assert.Fail(decision.Refusal + ": " + decision.Detail);
                return accepted;
            }

            public void Dispose()
            {
                if (Origin)
                    Object.DestroyImmediate(Origin);
                string key = SeatedHandSettingsPresenter.DefaultPlayerPrefsKey;
                if (_hadSettings)
                    PlayerPrefs.SetString(key, _savedSettings);
                else
                    PlayerPrefs.DeleteKey(key);
            }
        }
    }
}
