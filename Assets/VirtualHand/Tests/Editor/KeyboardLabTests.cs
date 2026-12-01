using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-101: Keyboard Lab layout, fingertip mapping and text buffer.
    /// Deterministic pure-C# checks — geometry, mapping completeness and
    /// press/commit semantics.
    /// </summary>
    public class KeyboardLabTests
    {
        // ------------------------------------------------------------------
        // Layout geometry
        // ------------------------------------------------------------------

        [Test]
        public void LayoutContainsExactlyTwentySixLetters()
        {
            Assert.AreEqual(26, KeyboardLab.Keys.Count);
            for (char c = 'A'; c <= 'Z'; c++)
            {
                Assert.IsTrue(KeyboardLab.Keys.ContainsKey(c), "missing letter " + c);
            }
        }

        [Test]
        public void KeyCentersAreDistinctAndOnPitchGrid()
        {
            var seen = new HashSet<Vector2>();
            foreach (var kv in KeyboardLab.Keys)
            {
                Assert.IsFalse(seen.Contains(kv.Value.CenterMeters),
                    "duplicate center for " + kv.Key);
                seen.Add(kv.Value.CenterMeters);

                // Half-pitch row stagger is a design feature: x must be a
                // multiple of HALF a pitch (0.5 * pitch * integer).
                float halfPitch = KeyboardLab.KeyPitchMeters * 0.5f;
                float remainder = Mathf.Repeat(kv.Value.CenterMeters.x, halfPitch);
                Assert.That(remainder <= 1e-5f || remainder >= halfPitch - 1e-5f, Is.True,
                    "center x must sit on the half-pitch stagger grid: " + kv.Key);
            }
        }

        [Test]
        public void RowsAreStaggeredAndOrderedTopToBottom()
        {
            Assert.IsTrue(KeyboardLab.TryGetKey('Q', out var q));
            Assert.IsTrue(KeyboardLab.TryGetKey('A', out var a));
            Assert.IsTrue(KeyboardLab.TryGetKey('Z', out var z));

            // QWERTY stagger: row 1 starts half a pitch right of row 0.
            Assert.That(a.CenterMeters.x, Is.EqualTo(q.CenterMeters.x + KeyboardLab.KeyPitchMeters * 0.5f).Within(1e-5f));
            // Rows descend.
            Assert.That(a.CenterMeters.y, Is.LessThan(q.CenterMeters.y));
            Assert.That(z.CenterMeters.y, Is.LessThan(a.CenterMeters.y));
        }

        // ------------------------------------------------------------------
        // Fingertip mapping
        // ------------------------------------------------------------------

        [Test]
        public void HomeRowMapsToStandardTouchTypingFingers()
        {
            Assert.AreEqual(KeyboardLab.Finger.LeftPinky, KeyboardLab.Keys['A'].Finger);
            Assert.AreEqual(KeyboardLab.Finger.LeftRing, KeyboardLab.Keys['S'].Finger);
            Assert.AreEqual(KeyboardLab.Finger.LeftMiddle, KeyboardLab.Keys['D'].Finger);
            Assert.AreEqual(KeyboardLab.Finger.LeftIndex, KeyboardLab.Keys['F'].Finger);
            Assert.AreEqual(KeyboardLab.Finger.RightIndex, KeyboardLab.Keys['J'].Finger);
            Assert.AreEqual(KeyboardLab.Finger.RightMiddle, KeyboardLab.Keys['K'].Finger);
            Assert.AreEqual(KeyboardLab.Finger.RightRing, KeyboardLab.Keys['L'].Finger);
        }

        [Test]
        public void EveryLetterHasAFingerAndFingersHaveKeys()
        {
            var lettersWithFinger = new HashSet<char>();
            for (char c = 'A'; c <= 'Z'; c++)
            {
                KeyboardLab.TryGetKey(c, out var info);
                lettersWithFinger.Add(c);
            }

            var fingersSeen = new HashSet<KeyboardLab.Finger>();
            foreach (KeyboardLab.Finger finger in System.Enum.GetValues(typeof(KeyboardLab.Finger)))
            {
                var owned = KeyboardLab.KeysForFinger(finger);
                Assert.That(owned.Count, Is.GreaterThanOrEqualTo(1),
                    "every finger owns at least one letter: " + finger);
                fingersSeen.Add(finger);
                foreach (var key in owned)
                {
                    Assert.IsTrue(lettersWithFinger.Contains(key.Character));
                }
            }
            Assert.AreEqual(8, fingersSeen.Count, "all eight fingers are in use");
        }

        // ------------------------------------------------------------------
        // Press target
        // ------------------------------------------------------------------

        [Test]
        public void PressTargetUsesKeyCenterAtHoverHeight()
        {
            KeyboardLab.TryGetKey('G', out var g);
            Vector3 target = KeyboardLab.PressTargetPositionMeters('G', 0.05f);
            Assert.AreEqual(g.CenterMeters.x, target.x, 1e-6f);
            Assert.AreEqual(g.CenterMeters.y, target.y, 1e-6f);
            Assert.AreEqual(0.05f, target.z, 1e-6f);

            Assert.Throws<System.ArgumentException>(() => KeyboardLab.PressTargetPositionMeters('1', 0.05f),
                "non-letter keys are rejected");
            Assert.Throws<System.ArgumentException>(() => KeyboardLab.PressTargetPositionMeters('G', float.NaN),
                "NaN hover height is rejected");
            Assert.Throws<System.ArgumentException>(() => KeyboardLab.PressTargetPositionMeters('G', -1f),
                "negative hover height is rejected");
        }

        // ------------------------------------------------------------------
        // Text buffer semantics
        // ------------------------------------------------------------------

        [Test]
        public void AimThenConfirmAppendsLetter()
        {
            var buffer = new KeyboardTextBuffer();
            Assert.IsTrue(buffer.Aim('h'));
            Assert.IsTrue(buffer.Confirm());
            Assert.AreEqual("H", buffer.Text);
            Assert.AreEqual(1, buffer.ConfirmedPresses);
            Assert.AreEqual(0, buffer.RejectedPresses);
        }

        [Test]
        public void InvalidLetterAndConfirmWithoutAimAreCountedRejections()
        {
            var buffer = new KeyboardTextBuffer();
            Assert.IsFalse(buffer.Aim('1'), "non-letter must be rejected");
            Assert.IsFalse(buffer.Confirm(), "confirm without aim must be rejected");
            Assert.AreEqual("", buffer.Text);
            Assert.AreEqual(0, buffer.ConfirmedPresses);
            Assert.AreEqual(2, buffer.RejectedPresses);
        }

        [Test]
        public void BackspaceAndResetBehaveDeterministically()
        {
            var buffer = new KeyboardTextBuffer();
            buffer.Aim('h');
            buffer.Confirm();
            buffer.Aim('i');
            buffer.Confirm();
            Assert.AreEqual("HI", buffer.Text);

            Assert.IsTrue(buffer.Backspace());
            Assert.AreEqual("H", buffer.Text);
            Assert.IsTrue(buffer.Backspace());
            Assert.AreEqual("", buffer.Text);
            Assert.IsFalse(buffer.Backspace(), "backspace on an empty buffer must be a no-op");

            buffer.Reset();
            Assert.AreEqual("", buffer.Text);
        }

        [Test]
        public void LowercaseAimIsNormalizedToUpper()
        {
            var buffer = new KeyboardTextBuffer();
            Assert.IsTrue(buffer.Aim('q'));
            Assert.IsTrue(buffer.Confirm());
            Assert.AreEqual("Q", buffer.Text, "aim must normalize to the layout's uppercase keys");
        }
    }
}
