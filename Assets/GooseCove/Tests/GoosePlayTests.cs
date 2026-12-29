using System.Collections;
using GooseCove.Workshop;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace GooseCove.Sorting.Tests
{
    public class GoosePlayTests
    {
        GameObject root;

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (root != null) Object.Destroy(root);
            yield return null;
        }

        [UnityTest]
        public IEnumerator WorkshopRestartsWithoutBindings()
        {
            root = new GameObject("Workshop test");
            var scene = root.AddComponent<FreeHandSandbox>();
            scene.task = Bench.Free;
            scene.ticksPerReplayFrame = 1;
            yield return null;
            for (int i = 0; i < 30; i++) yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, scene.Core.Handovers);
            scene.task = Bench.Sort;
            scene.alternateLayout = true;
            scene.Restart();
            foreach (var item in scene.Core.Parts) Assert.AreEqual(-1, item.Owner);
            for (int i = 0; i < 120; i++) yield return new WaitForFixedUpdate();
            Assert.IsTrue(scene.Core.Order.Complete);
            Assert.AreEqual(3, scene.Core.Places);
        }

        [UnityTest]
        public IEnumerator AssistedLossSwapsCloserWithNoCredit()
        {
            root = new GameObject("Assisted retry test");
            var game = root.AddComponent<GooseTable>();
            game.initialInput = GooseInput.ExternalHold;
            game.policy = GoosePolicy.Fixed;
            game.nearRetry = true;
            var events = new List<GooseTable.Entry>();
            game.Recorded += events.Add;
            yield return null;
            int far = 0;
            for (int i = 1; i < 6; i++) if (game.Anchor(i).z > game.Anchor(far).z) far = i;
            Vector3 before = game.Anchor(far);
            Assert.IsTrue(game.BeginHold(game.Epoch, 1, far, 0, true, true));
            Assert.IsFalse(game.Observe(game.Epoch, 1, far, 0, before, false, true));
            Assert.IsTrue(game.Anchor(far).z < before.z);
            Assert.IsTrue(events.Exists(e => e.action == "near_retry" && e.assistedRetry && e.swapId >= 0));
            Assert.AreEqual(GooseResult.Rejected, game.Release(game.Epoch, 1, far, 0, before, true, true));
            Assert.AreEqual(0, game.Groups);
            Assert.IsTrue(game.BeginHold(game.Epoch, 2, far, 0, true, true));
        }

        [UnityTest]
        public IEnumerator CourseRespectsSideBoundsAndNextRound()
        {
            root = new GameObject("Course play test");
            var game = root.AddComponent<GooseTable>();
            game.policy = GoosePolicy.Adaptive;
            game.side = GooseSide.Right;
            game.initialInput = GooseInput.ExternalHold;
            var entries = new List<GooseTable.Entry>();
            game.Recorded += entries.Add;
            yield return null;
            Assert.IsFalse(game.Blocked);
            Assert.AreEqual(2, game.Goal);
            Assert.AreEqual(GoosePlace.Hidden, game.Place(6));
            Assert.IsFalse(game.BeginHold(game.Epoch, 1, 0, 0, true, true));
            Assert.IsTrue(game.BeginHold(game.Epoch, 2, 0, 1, true, true));
            Assert.IsFalse(game.Observe(game.Epoch, 2, 0, 1, game.Anchor(0) + Vector3.up, true, true));
            Assert.IsTrue(entries.Exists(e => e.action == "outside_limits"));
            game.StartRound(GooseInput.ExternalHold);
            Vector3 tray = root.transform.Find("Goose Cove/Drop volume").position;
            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(game.BeginHold(game.Epoch, i+1, i, 1, true, true));
                Assert.IsTrue(game.Observe(game.Epoch, i+1, i, 1, game.Anchor(i) + Vector3.up * .05f, true, true));
                Assert.IsTrue(game.Observe(game.Epoch, i+1, i, 1, tray, true, true));
                Assert.AreNotEqual(GooseResult.Rejected, game.Release(game.Epoch, i+1, i, 1, tray, true, true));
            }
            Assert.IsTrue(entries.Exists(e => e.action == "Won" && e.level == 1 && e.side == "Right"));
            game.NewRound();
            Assert.AreEqual(2, game.Level);
            Assert.AreEqual(4, game.Goal);
            game.lateralLimit = .05f;
            game.StartRound(GooseInput.ExternalHold);
            Assert.IsTrue(game.Blocked);
            Assert.IsFalse(game.BeginHold(game.Epoch, 1, 0, 1, true, true));
        }

        [UnityTest]
        public IEnumerator W02DisablesTheSecondWriter()
        {
            root = new GameObject("W02 play test");
            var game = root.AddComponent<GooseTable>();
            game.useW02 = true;
            game.initialInput = GooseInput.ExternalHold;
            var entries = new List<GooseTable.Entry>();
            game.Recorded += entries.Add;
            yield return null;
            Assert.IsTrue(entries.Exists(e => e.action == "start" && e.source == "W02"));
            Assert.IsFalse(game.BeginHold(game.Epoch, 1, 0, 0, true, true));
            Assert.IsFalse(game.CancelHold(game.Epoch, 1, 0, 0));
            Assert.AreEqual(-1, game.Held);
            Assert.AreEqual(0, game.Groups);
        }

        [TestCase(.044999, GooseSample.Fresh)]
        [TestCase(.045, GooseSample.Lost)]
        [TestCase(.045001, GooseSample.Lost)]
        public void W02AgeAndFrameGapAreStrict(double elapsed, GooseSample expected)
        {
            var clock = new GooseFrameClock();
            clock.Reset(1, 0);
            Assert.AreEqual(expected, clock.Accept(1, 1, 0, elapsed));
            clock.Reset(2, 0);
            Assert.AreEqual(GooseSample.Fresh, clock.Accept(2, 1, 0, 0));
            Assert.AreEqual(GooseSample.Reused, clock.Accept(2, 1, 0, .001));
            Assert.AreEqual(expected, clock.Accept(2, 2, elapsed, elapsed));
            Assert.AreEqual(GooseSample.Lost, clock.Accept(2, 1, 0, elapsed));
        }

        [TestCase(.149999, true)]
        [TestCase(.150, true)]
        [TestCase(.150001, false)]
        public void CarryObservationGapIsInclusive(double elapsed, bool accepted)
        {
            var session = new GooseSession();
            session.Reset(GooseInput.ExternalHold, .025f);
            Assert.IsTrue(session.Begin(session.Epoch, 1, 0, 0, 0, true, true, false));
            Assert.AreEqual(accepted, session.Sample(session.Epoch, 1, 0, 0, elapsed, .025f, false, true, true));
            Assert.AreEqual(accepted, session.Lifted);
            Assert.AreEqual(accepted ? 0 : -1, session.Held);
        }

        [UnityTest]
        public IEnumerator ExternalCancellationRequiresCurrentOwnerAndCannotScore()
        {
            root = new GameObject("External cancellation test");
            var game = root.AddComponent<GooseTable>();
            game.initialInput = GooseInput.ExternalHold;
            game.fixedSeed = 73;
            var events = new List<GooseTable.Entry>();
            game.Recorded += events.Add;
            yield return null;
            var tray = root.transform.Find("Goose Cove/Drop volume").position;
            for (int hand = 0; hand < 2; hand++)
            {
                game.NewRound();
                long epoch = game.Epoch;
                var home = game.Anchor(0);
                events.Clear();
                Assert.IsTrue(game.BeginHold(epoch, 1, 0, hand, true, true));
                Assert.IsFalse(game.BeginHold(epoch, 2, 0, 1 - hand, true, true));
                Assert.IsFalse(game.CancelHold(epoch - 1, 1, 0, hand));
                Assert.IsFalse(game.CancelHold(epoch, 2, 0, hand));
                Assert.IsFalse(game.CancelHold(epoch, 1, 1, hand));
                Assert.IsFalse(game.CancelHold(epoch, 1, 0, 1 - hand));
                Assert.IsFalse(game.CancelHold(epoch, 1, 0, hand, (GooseCancelReason)99));
                Assert.IsTrue(game.Observe(epoch, 1, 0, hand, home + Vector3.up * .05f, true, true));
                Assert.IsTrue(game.Observe(epoch, 1, 0, hand, tray, true, true));
                Assert.IsTrue(game.CancelHold(epoch, 1, 0, hand, GooseCancelReason.TrackingLost));
                Assert.IsFalse(game.CancelHold(epoch, 1, 0, hand));
                Assert.AreEqual(GooseResult.Rejected, game.Release(epoch, 1, 0, hand, tray, true, true));
                Assert.AreEqual(home, game.Anchor(0));
                Assert.AreEqual(-1, game.Held);
                Assert.AreEqual(GoosePlace.Table, game.Place(0));
                Assert.AreEqual(1, events.FindAll(e => e.action == "tracking_lost").Count);
                Assert.AreEqual(1, events.FindAll(e => e.action == "auto_return").Count);
                Assert.IsFalse(events.Exists(e => e.action == "opening_observed" || e.stores > 0));
                Assert.IsFalse(game.BeginHold(epoch, 1, 0, hand, true, true));
                Assert.IsTrue(game.BeginHold(epoch, 3, 0, hand, true, true));
                Assert.IsTrue(game.CancelHold(epoch, 3, 0, hand, GooseCancelReason.SupportLost));
                Assert.IsTrue(events.Exists(e => e.action == "support_lost" && e.ticket == 3));
                Assert.IsTrue(game.BeginHold(epoch, 4, 0, hand, true, true));
                game.NewRound();
                Assert.IsTrue(game.BeginHold(game.Epoch, 4, 0, hand, true, true));
                Assert.IsFalse(game.CancelHold(epoch, 4, 0, hand));
                Assert.IsTrue(game.CancelHold(game.Epoch, 4, 0, hand));
                Assert.IsTrue(events.Exists(e => e.action == "stale_or_owner_changed" && e.ticket == 4));
            }
        }

        [UnityTest]
        public IEnumerator InterruptedExternalTransferCannotResumeOnItsOldTicket()
        {
            root = new GameObject("External interruption test");
            var game = root.AddComponent<GooseTable>();
            game.initialInput = GooseInput.ExternalHold;
            var events = new List<GooseTable.Entry>();
            game.Recorded += events.Add;
            yield return null;
            var tray = root.transform.Find("Goose Cove/Drop volume").position;
            for (int step = 0; step < 4; step++)
            {
                long epoch = game.Epoch;
                long ticket = step + 1;
                Assert.IsTrue(game.BeginHold(epoch, ticket, 0, 1, true, true));
                Assert.IsTrue(game.Observe(epoch, ticket, 0, 1, game.Anchor(0) + Vector3.up * .05f, true, true));
                Assert.IsTrue(game.Observe(epoch, ticket, 0, 1, tray, true, true));
                switch (step)
                {
                    case 0:
                        game.SendMessage("OnApplicationPause", true);
                        game.SendMessage("OnApplicationPause", false);
                        break;
                    case 1:
                        game.SendMessage("OnApplicationFocus", false);
                        game.SendMessage("OnApplicationFocus", true);
                        break;
                    case 2:
                        game.Recenter();
                        break;
                    case 3:
                        game.enabled = false;
                        game.enabled = true;
                        break;
                }
                Assert.Greater(game.Epoch, epoch);
                Assert.AreEqual(-1, game.Held);
                Assert.AreEqual(GooseResult.Rejected, game.Release(epoch, ticket, 0, 1, tray, true, true));
            }
            Assert.AreEqual(4, events.FindAll(e => e.action == "auto_return").Count);
            Assert.IsFalse(events.Exists(e => e.action == "opening_observed" || e.stores > 0));
        }

        [UnityTest]
        public IEnumerator AssessmentHasOneOwnerAndTerminalRecord()
        {
            root = new GameObject("Assessment evidence");
            var game = root.AddComponent<GooseTable>();
            game.autoSelectRay = false;
            game.initialInput = GooseInput.PinchPractice;
            game.purpose = GoosePurpose.Assessment;
            game.policy = GoosePolicy.Fixed;
            game.side = GooseSide.Left;
            game.nearRetry = true;
            var entries = new List<GooseTable.Entry>();
            game.Recorded += entries.Add;
            yield return null;
            Assert.IsTrue(game.Blocked);
            game.purpose = GoosePurpose.Practice;
            game.StartRound(GooseInput.PinchPractice);
            Assert.IsFalse(game.Blocked);
            Assert.IsFalse(game.BeginHold(game.Epoch, 1, 0, 0, true, true));
            game.purpose = GoosePurpose.Assessment;
            game.StartRound(GooseInput.ExternalHold);
            Assert.IsFalse(game.Blocked);
            Assert.IsFalse(root.transform.Find("Goose Cove/HINT").gameObject.activeSelf);
            Assert.IsFalse(root.transform.Find("Goose Cove/UNDO").gameObject.activeSelf);
            game.purpose = GoosePurpose.Practice; // Changing the inspector cannot change an active trial.
            Assert.AreEqual(GoosePurpose.Assessment, game.Purpose);
            string key = entries[entries.Count - 1].round;
            Vector3 origin = game.Anchor(0);
            Assert.IsTrue(game.BeginHold(game.Epoch, 1, 0, 0, true, true));
            Assert.IsFalse(game.Observe(game.Epoch, 1, 0, 0, origin, false, true));
            Assert.AreEqual(origin, game.Anchor(0));
            var tray = root.transform.Find("Goose Cove/Drop volume").position;
            for (int i = 0; i < 6; i++)
            {
                Assert.IsTrue(game.BeginHold(game.Epoch, i+2, i, 0, true, true));
                Assert.IsTrue(game.Observe(game.Epoch, i+2, i, 0, game.Anchor(i) + .04f * Vector3.up, true, true));
                Assert.IsTrue(game.Observe(game.Epoch, i+2, i, 0, tray, true, true));
                game.Release(game.Epoch, i+2, i, 0, tray, true, true);
                Assert.AreEqual(GooseResult.Rejected, game.Release(game.Epoch, i+2, i, 0, tray, true, true));
            }
            Assert.IsTrue(game.RoundEnded);
            game.NewRound();
            var trial = entries.FindAll(e => e.round == key);
            for (int i = 0; i < trial.Count; i++)
            {
                Assert.AreEqual(i+1, trial[i].serial);
                Assert.IsFalse(trial[i].assistedRetry);
            }
            Assert.AreEqual(1, trial.FindAll(e => e.action == "round_end").Count);
            Assert.AreEqual("won", trial[trial.Count - 1].endReason);
            Assert.IsTrue(trial.Exists(e => e.action == "Won" && e.stores == 6 &&
                e.observations == 2 && e.ticket == 7 && e.peakRise > .035f));
        }

        [UnityTest]
        public IEnumerator DropRequiresPriorLiftAndConfirmation()
        {
            root = new GameObject("Goose play test");
            var game = root.AddComponent<GooseTable>();
            game.fixedSeed = 73;
            game.initialInput = GooseInput.ExternalHold;
            var events = new List<string>();
            game.Recorded += e => events.Add(e.action);
            yield return null;
            var bodies = root.GetComponentsInChildren<SphereCollider>();
            int enabled = 0;
            foreach (var collider in bodies)
                if (collider.enabled && collider.isTrigger) enabled++;
            Assert.AreEqual(18, enabled);
            var tray = root.transform.Find("Goose Cove/Drop volume");
            Assert.IsNotNull(tray);
            Vector3 target = tray.position;
            long epoch = game.Epoch;
            var p = game.Anchor(0);
            Assert.IsTrue(game.BeginHold(epoch, 1, 0, 0, true, true));
            // Dragging into the tray and raising inside it cannot count as a transfer.
            Assert.IsTrue(game.Observe(epoch, 1, 0, 0, target, true, true));
            Assert.AreEqual(GooseResult.Rejected, game.Release(epoch, 1, 0, 0, target, true, true));
            Assert.AreEqual(p, game.Anchor(0));
            CollectionAssert.Contains(events, "not_lifted");
            CollectionAssert.Contains(events, "auto_return");

            Assert.IsTrue(game.BeginHold(epoch, 2, 0, 0, true, true));
            Assert.IsFalse(game.Observe(epoch, 2, 0, 0, p, false, true));
            Assert.AreEqual(GooseResult.Rejected, game.Release(epoch, 2, 0, 0, target, true, true));
            Assert.AreEqual(GoosePlace.Table, game.Place(0));
            CollectionAssert.Contains(events, "tracking_lost");

            for (int id = 0; id < 18; id++)
            {
                int hand = id % 2;
                long ticket = id + 3;
                Assert.IsTrue(game.BeginHold(epoch, ticket, id, hand, true, true));
                Vector3 up = game.Anchor(id) + Vector3.up * .05f;
                Assert.IsTrue(game.Observe(epoch, ticket, id, hand, up, true, true));
                Assert.IsTrue(game.Observe(epoch, ticket, id, hand, target, true, true));
                Assert.AreNotEqual(GooseResult.Rejected, game.Release(epoch, ticket, id, hand, target, true, true));
                Assert.AreEqual(GooseResult.Rejected, game.Release(epoch, ticket, id, hand, target, true, true));
            }
            Assert.AreEqual(6, game.Groups);
            CollectionAssert.Contains(events, "Won");
            game.StartRound(GooseInput.ExternalHold);
            Assert.AreEqual(0, game.Groups);
            Assert.IsFalse(game.BeginHold(epoch, 30, 0, 0, true, true));
            Assert.AreEqual(p, game.Anchor(0));
        }
    }
}
