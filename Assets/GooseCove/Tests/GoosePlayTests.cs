using System.Collections;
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
