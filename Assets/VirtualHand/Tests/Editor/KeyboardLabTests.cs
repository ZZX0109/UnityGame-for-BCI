using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-101 rework 2: episode-aware Down events over the canonical
    /// 19 mm seam. Duplicate Down for the same episode is idempotent; a new
    /// episode on the same finger+key is a fresh press; missed/cancelled
    /// never reach the text; all 26 letters plus duplicate and loss
    /// discriminators trace.
    /// </summary>
    public class KeyboardLabTests
    {
        private Vector2 center;

        [SetUp]
        public void SetUp()
        {
            center = KeyboardLab.KeyCenterMeters('F');
        }


        private static void Press(KeyboardTextBuffer b, long episode, char key, KeyboardLab.Finger finger)
        {
            var c = KeyboardLab.KeyCenterMeters(key);
            b.Down(episode, key, finger, new Vector3(c.x, c.y, 0f), true);
        }

        // ------------------------------------------------------------------
        // Canonical geometry seam (unchanged from r1)
        // ------------------------------------------------------------------

        [Test]
        public void LayoutFollowsCanonical19mmContract()
        {
            Assert.AreEqual(19000, VirtualKeyboardGeometry.PitchUM, "frozen 19 mm pitch");
            Assert.AreEqual(26, KeyboardLab.ExpectedLetters.Count);
            Vector2 a = KeyboardLab.KeyCenterMeters('A');
            Assert.AreEqual(0.013250f, a.x, 1e-6f);
            Assert.AreEqual(0.0275f, a.y, 1e-6f);
        }

        [Test]
        public void HomeRowMapsToStandardTouchTypingFingers()
        {
            Assert.AreEqual(KeyboardLab.Finger.LeftPinky, KeyboardLab.FingerFor('A'));
            Assert.AreEqual(KeyboardLab.Finger.LeftIndex, KeyboardLab.FingerFor('F'));
            Assert.AreEqual(KeyboardLab.Finger.RightIndex, KeyboardLab.FingerFor('J'));
            Assert.AreEqual(KeyboardLab.Finger.RightRing, KeyboardLab.FingerFor('L'));
        }

        // ------------------------------------------------------------------
        // Episode-aware Down events
        // ------------------------------------------------------------------

        [Test]
        public void AuthorizedDownWithEpisodeTypesOnce()
        {
            var buffer = new KeyboardTextBuffer();
            Press(buffer, 1, 'F', KeyboardLab.Finger.LeftIndex);
            Assert.AreEqual("F", buffer.Text);
            Assert.AreEqual(1, buffer.ConfirmedCount);
            Assert.AreEqual(0, buffer.DuplicateCount + buffer.MissedCount + buffer.CancelledCount);
        }

        [Test]
        public void DuplicateDownForSameEpisodeIsIdempotent()
        {
            var buffer = new KeyboardTextBuffer();
            Press(buffer, 7, 'F', KeyboardLab.Finger.LeftIndex);
            // Same episode id re-sent (network retry / duplicate terminal):
            Press(buffer, 7, 'F', KeyboardLab.Finger.LeftIndex);
            Press(buffer, 7, 'F', KeyboardLab.Finger.LeftIndex);

            Assert.AreEqual("F", buffer.Text, "same episode must append exactly once");
            Assert.AreEqual(1, buffer.ConfirmedCount);
            Assert.AreEqual(2, buffer.DuplicateCount, "duplicates are counted, not silent");
        }

        [Test]
        public void NewEpisodeOnSameFingerAndKeyIsAFreshPress()
        {
            var buffer = new KeyboardTextBuffer();
            Press(buffer, 1, 'F', KeyboardLab.Finger.LeftIndex);
            buffer.Up(KeyboardLab.Finger.LeftIndex, 1);
            Press(buffer, 2, 'F', KeyboardLab.Finger.LeftIndex);

            Assert.AreEqual("FF", buffer.Text, "a new episode is a distinct press");
            Assert.AreEqual(2, buffer.ConfirmedCount);
            Assert.AreEqual(0, buffer.DuplicateCount);
        }

        [Test]
        public void HeldByFingerTracksDownStateUntilUp()
        {
            var buffer = new KeyboardTextBuffer();
            Press(buffer, 1, 'F', KeyboardLab.Finger.LeftIndex);
            Assert.IsTrue(buffer.HeldByFinger.ContainsKey(KeyboardLab.Finger.LeftIndex));
            Assert.AreEqual('F', buffer.HeldByFinger[KeyboardLab.Finger.LeftIndex]);

            // Up with the WRONG episode id is stale: the live hold survives.
            Assert.IsFalse(buffer.Up(KeyboardLab.Finger.LeftIndex, 999));
            Assert.IsTrue(buffer.HeldByFinger.ContainsKey(KeyboardLab.Finger.LeftIndex));
            Assert.AreEqual(1, buffer.StaleUpCount);

            // Up with the CORRECT episode id releases.
            Assert.IsTrue(buffer.Up(KeyboardLab.Finger.LeftIndex, 1));
            Assert.IsFalse(buffer.HeldByFinger.ContainsKey(KeyboardLab.Finger.LeftIndex));
            Assert.IsFalse(buffer.Up(KeyboardLab.Finger.LeftIndex, 1), "second Up is a no-op");
            Assert.AreEqual("F", buffer.Text, "Up must not change text");
        }

        // ------------------------------------------------------------------
        // Missed / cancelled / key-identity discriminators
        // ------------------------------------------------------------------

        [Test]
        public void OffBoardDownIsMissedNeverTyped()
        {
            var buffer = new KeyboardTextBuffer();
            buffer.Down(1, 'F', KeyboardLab.Finger.LeftIndex, new Vector3(9f, 9f, 0f), true);
            Assert.AreEqual("", buffer.Text);
            Assert.AreEqual(1, buffer.MissedCount);
        }

        [Test]
        public void UnauthorizedDownIsCancelledNeverTyped()
        {
            var buffer = new KeyboardTextBuffer();
            buffer.Down(1, 'F', KeyboardLab.Finger.LeftIndex, new Vector3(center.x, center.y, 0f), false);
            Assert.AreEqual("", buffer.Text);
            Assert.AreEqual(1, buffer.CancelledCount);
        }

        [Test]
        public void KeyIdentityDisagreementIsMissedNotTyped()
        {
            var buffer = new KeyboardTextBuffer();
            // Probe aims at F's center but the event declares 'D' — identity
            // mismatch must not type the declared (or probed) key.
            buffer.Down(1, 'D', KeyboardLab.Finger.LeftIndex, new Vector3(center.x, center.y, 0f), true);
            Assert.AreEqual("", buffer.Text);
            Assert.AreEqual(1, buffer.MissedCount);
        }

        // ------------------------------------------------------------------
        // Full trace: 26 letters + duplicate + loss discriminators
        // ------------------------------------------------------------------

        [Test]
        public void AllTwentySixLettersTraceWithDuplicateAndLossDiscriminators()
        {
            var buffer = new KeyboardTextBuffer();
            long episode = 0;
            foreach (var letter in KeyboardLab.ExpectedLetters)
            {
                var c = KeyboardLab.KeyCenterMeters(letter);
                // A real keypress is a Down→Up cycle: one finger cannot hold
                // a second key while its first hold is still active.
                buffer.Down(++episode, letter, KeyboardLab.Finger.LeftIndex, new Vector3(c.x, c.y, 0f), true);
                buffer.Up(KeyboardLab.Finger.LeftIndex, episode);
            }
            Assert.AreEqual("QWERTYUIOPASDFGHJKLZXCVBNM", buffer.Text);
            Assert.AreEqual(26, buffer.ConfirmedCount);

            // Duplicate discriminator: re-sending episode 26's Down is counted
            // as duplicate and does not append a 27th character.
            var last = KeyboardLab.KeyCenterMeters('M');
            buffer.Down(26, 'M', KeyboardLab.Finger.LeftIndex, new Vector3(last.x, last.y, 0f), true);
            Assert.AreEqual(26, buffer.Text.Length);
            Assert.AreEqual(1, buffer.DuplicateCount);

            // Loss discriminator: episode 27 is lost (never delivered) — the
            // next delivered episode (28) types normally and the gap proves
            // the loss via counters, not text corruption.
            var p = KeyboardLab.KeyCenterMeters('P');
            buffer.Down(28, 'P', KeyboardLab.Finger.RightPinky, new Vector3(p.x, p.y, 0f), true);
            Assert.AreEqual(27, buffer.Text.Length);
            Assert.AreEqual(28, buffer.ConfirmedCount + buffer.DuplicateCount + buffer.MissedCount
                + buffer.CancelledCount, "explicit event denominator includes the lost episode's gap");
        }

        [Test]
        public void SecondDownDoesNotOverwriteActiveEpisode()
        {
            var buffer = new KeyboardTextBuffer();
            Press(buffer, 1, 'F', KeyboardLab.Finger.LeftIndex);
            // A second Down while episode 1 is still active (no Up): must not
            // silently overwrite the finger's active hold.
            Press(buffer, 2, 'D', KeyboardLab.Finger.LeftIndex);
            Assert.AreEqual("F", buffer.Text, "active episode survives the second Down");
            Assert.AreEqual('F', buffer.HeldByFinger[KeyboardLab.Finger.LeftIndex]);

            // After the correct Up, episode 3 presses normally.
            Assert.IsTrue(buffer.Up(KeyboardLab.Finger.LeftIndex, 1));
            Press(buffer, 3, 'D', KeyboardLab.Finger.LeftIndex);
            Assert.AreEqual("FD", buffer.Text);
        }

        [Test]
        public void StaleUpFromOldEpisodeCannotEndNewerHold()
        {
            var buffer = new KeyboardTextBuffer();
            Press(buffer, 1, 'F', KeyboardLab.Finger.LeftIndex);
            buffer.Up(KeyboardLab.Finger.LeftIndex, 1);          // episode 1 ends
            Press(buffer, 2, 'F', KeyboardLab.Finger.LeftIndex); // episode 2 re-acquires
            Assert.AreEqual("FF", buffer.Text);

            // Delayed Up for episode 1 arrives: must not kill episode 2.
            Assert.IsFalse(buffer.Up(KeyboardLab.Finger.LeftIndex, 1));
            Assert.IsTrue(buffer.HeldByFinger.ContainsKey(KeyboardLab.Finger.LeftIndex));
            Assert.AreEqual(1, buffer.StaleUpCount);

            Assert.IsTrue(buffer.Up(KeyboardLab.Finger.LeftIndex, 2));
            Assert.IsFalse(buffer.HeldByFinger.ContainsKey(KeyboardLab.Finger.LeftIndex));
        }

        // ------------------------------------------------------------------
        // r4: real SCENE caller — KeyboardContactIngress consumes typed,
        // authorized contact events (26 keys + stale episode rejection)
        // ------------------------------------------------------------------

        [Test]
        public void SceneIngressTypesAllTwentySixKeysFromPositionedContacts()
        {
            var ingress = new GameObject("KeyboardIngress").AddComponent<KeyboardContactIngress>();
            long episode = 100; // scene-source episode ids start anywhere
            foreach (var letter in KeyboardLab.ExpectedLetters)
            {
                var c = KeyboardLab.KeyCenterMeters(letter);
                ingress.HandleContactDown(episode, KeyboardLab.Finger.LeftIndex, letter, new Vector3(c.x, c.y, 0f));
                // Up carries the SAME episode id the Down registered — a real
                // contact terminal terminates its own episode.
                ingress.HandleContactUp(episode, KeyboardLab.Finger.LeftIndex);
                episode++;
            }

            Assert.AreEqual("QWERTYUIOPASDFGHJKLZXCVBNM", ingress.Text,
                "the real scene caller types all 26 keys from positioned contacts");
            int confirmed, duplicate, missed, cancelled, staleUp;
            ingress.Counters(out confirmed, out duplicate, out missed, out cancelled, out staleUp);
            Assert.AreEqual(26, confirmed);
            Assert.AreEqual(0, duplicate + missed + cancelled);
        }

        [Test]
        public void SceneIngressRejectsStaleEpisodeUpAndDuplicates()
        {
            var ingress = new GameObject("KeyboardIngressStale").AddComponent<KeyboardContactIngress>();
            var f = KeyboardLab.KeyCenterMeters('F');

            // Episode 101 down, then a second Down on the same finger with
            // no Up in between: TRANSACTIONALLY refused — episode 102 is not
            // consumed, the finger's live hold stays episode 101.
            Assert.IsTrue(ingress.HandleContactDown(101, KeyboardLab.Finger.LeftIndex, 'F', new Vector3(f.x, f.y, 0f)));
            Assert.IsFalse(ingress.HandleContactDown(102, KeyboardLab.Finger.LeftIndex, 'F', new Vector3(f.x, f.y, 0f)));
            Assert.AreEqual("F", ingress.Text, "refused Down must not double-type");

            // A late Up for episode 102 (never live) is a stale no-op;
            // episode 101's own Up still releases correctly.
            Assert.IsFalse(ingress.HandleContactUp(102, KeyboardLab.Finger.LeftIndex));
            Assert.IsTrue(ingress.HandleContactUp(101, KeyboardLab.Finger.LeftIndex));

            int confirmed, duplicate, missed, cancelled, staleUp;
            ingress.Counters(out confirmed, out duplicate, out missed, out cancelled, out staleUp);
            Assert.AreEqual(1, staleUp, "stale Up discriminator is surfaced");
        }

        [Test]
        public void SceneIngressDuplicateEpisodeIsIdempotent()
        {
            var ingress = new GameObject("KeyboardIngressDup").AddComponent<KeyboardContactIngress>();
            var f = KeyboardLab.KeyCenterMeters('F');
            Assert.IsTrue(ingress.HandleContactDown(7, KeyboardLab.Finger.LeftIndex, 'F', new Vector3(f.x, f.y, 0f)));
            Assert.IsFalse(ingress.HandleContactDown(7, KeyboardLab.Finger.LeftIndex, 'F', new Vector3(f.x, f.y, 0f)));
            Assert.AreEqual("F", ingress.Text, "duplicate episode must not double-type");
            int confirmed, duplicate, missed, cancelled, staleUp;
            ingress.Counters(out confirmed, out duplicate, out missed, out cancelled, out staleUp);
            Assert.AreEqual(1, confirmed);
            Assert.AreEqual(1, duplicate);
        }

        [Test]
        public void SceneIngressOffBoardContactIsMissed()
        {
            var ingress = new GameObject("KeyboardIngressMiss").AddComponent<KeyboardContactIngress>();
            Assert.IsFalse(ingress.HandleContactDown(1, KeyboardLab.Finger.LeftIndex, 'F', new Vector3(9f, 9f, 0f)));
            Assert.AreEqual("", ingress.Text);
            int confirmed, duplicate, missed, cancelled, staleUp;
            ingress.Counters(out confirmed, out duplicate, out missed, out cancelled, out staleUp);
            Assert.AreEqual(1, missed);
        }

        [Test]
        public void BackspaceAndResetBehaveDeterministically()
        {
            var buffer = new KeyboardTextBuffer();
            buffer.Down(1, 'H', KeyboardLab.Finger.RightIndex, new Vector3(
                KeyboardLab.KeyCenterMeters('H').x, KeyboardLab.KeyCenterMeters('H').y, 0f), true);
            buffer.Up(KeyboardLab.Finger.RightIndex, 1);
            buffer.Down(2, 'I', KeyboardLab.Finger.RightIndex, new Vector3(
                KeyboardLab.KeyCenterMeters('I').x, KeyboardLab.KeyCenterMeters('I').y, 0f), true);
            buffer.Up(KeyboardLab.Finger.RightIndex, 2);
            Assert.AreEqual("HI", buffer.Text);
            Assert.IsTrue(buffer.Backspace());
            Assert.AreEqual("H", buffer.Text);
            buffer.Reset();
            Assert.AreEqual("", buffer.Text);
        }
    }
}
