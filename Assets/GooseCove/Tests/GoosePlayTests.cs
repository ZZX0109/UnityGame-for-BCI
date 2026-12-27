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
            Assert.AreEqual(-1, game.Held);
            Assert.AreEqual(0, game.Groups);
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
