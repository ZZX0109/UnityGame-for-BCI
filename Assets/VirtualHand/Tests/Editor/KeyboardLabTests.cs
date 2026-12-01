using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-101 rework 1: event-driven keyboard lab over the H12-151
    /// canonical geometry seam (19 mm frozen pitch). Text enters ONLY through
    /// positioned fingertip probes with authorized contact; missed and
    /// cancelled inputs stay out of the text; all 26 letters trace.
    /// </summary>
    public class KeyboardLabTests
    {
        // ------------------------------------------------------------------
        // Canonical geometry seam
        // ------------------------------------------------------------------

        [Test]
        public void LayoutFollowsCanonical19mmContract()
        {
            Assert.AreEqual(19000, VirtualKeyboardGeometry.PitchUM, "frozen 19 mm pitch");
            foreach (var letter in KeyboardLab.ExpectedLetters)
            {
                Assert.DoesNotThrow(() => KeyboardLab.KeyCenterMeters(letter),
                    "every letter must resolve through the canonical seam: " + letter);
            }
            Assert.AreEqual(26, KeyboardLab.ExpectedLetters.Count);
        }

        [Test]
        public void KeyCentersComeFromCanonicalTable()
        {
            // A: row 1, col 0. KeyLeftUM = RowOffsetUM[1] = 4750 um → center x
            // (4750 + 8500) um = 0.013250 m; KeyBottomUM = 19000 → center y
            // (19000 + 8500) um = 0.0275 m.
            Vector2 a = KeyboardLab.KeyCenterMeters('A');
            Assert.AreEqual(0.013250f, a.x, 1e-6f);
            Assert.AreEqual(0.0275f, a.y, 1e-6f);
        }

        [Test]
        public void HomeRowMapsToStandardTouchTypingFingers()
        {
            Assert.AreEqual(KeyboardLab.Finger.LeftPinky, KeyboardLab.FingerFor('A'));
            Assert.AreEqual(KeyboardLab.Finger.LeftRing, KeyboardLab.FingerFor('S'));
            Assert.AreEqual(KeyboardLab.Finger.LeftMiddle, KeyboardLab.FingerFor('D'));
            Assert.AreEqual(KeyboardLab.Finger.LeftIndex, KeyboardLab.FingerFor('F'));
            Assert.AreEqual(KeyboardLab.Finger.RightIndex, KeyboardLab.FingerFor('J'));
            Assert.AreEqual(KeyboardLab.Finger.RightMiddle, KeyboardLab.FingerFor('K'));
            Assert.AreEqual(KeyboardLab.Finger.RightRing, KeyboardLab.FingerFor('L'));
        }

        // ------------------------------------------------------------------
        // Event-driven text entry
        // ------------------------------------------------------------------

        [Test]
        public void PositionedAuthorizedProbeTypesItsKey()
        {
            var buffer = new KeyboardTextBuffer();
            Vector2 center = KeyboardLab.KeyCenterMeters('F');
            buffer.Press(KeyboardLab.Finger.LeftIndex, new Vector3(center.x, center.y, 0.001f), true);
            Assert.AreEqual("F", buffer.Text);
            Assert.AreEqual(1, buffer.ConfirmedCount);
            Assert.AreEqual(0, buffer.MissedCount);
            Assert.AreEqual(0, buffer.CancelledCount);
        }

        [Test]
        public void OffBoardProbeIsMissedNeverTyped()
        {
            var buffer = new KeyboardTextBuffer();
            // Far outside the board plane extent.
            buffer.Press(KeyboardLab.Finger.LeftIndex, new Vector3(9f, 9f, 0f), true);
            Assert.AreEqual("", buffer.Text);
            Assert.AreEqual(1, buffer.MissedCount);
            Assert.AreEqual(0, buffer.ConfirmedCount);
        }

        [Test]
        public void UnauthorizedContactIsCancelledNeverTyped()
        {
            var buffer = new KeyboardTextBuffer();
            Vector2 center = KeyboardLab.KeyCenterMeters('G');
            buffer.Press(KeyboardLab.Finger.LeftIndex, new Vector3(center.x, center.y, 0f), false);
            Assert.AreEqual("", buffer.Text, "unauthorized contact must never enter text");
            Assert.AreEqual(1, buffer.CancelledCount);
            Assert.AreEqual(0, buffer.ConfirmedCount);
            Assert.AreEqual(0, buffer.MissedCount);
        }

        [Test]
        public void AllTwentySixLettersTraceFromPositionedProbes()
        {
            var buffer = new KeyboardTextBuffer();
            var expected = new List<char>(KeyboardLab.ExpectedLetters);
            foreach (var letter in expected)
            {
                Vector2 center = KeyboardLab.KeyCenterMeters(letter);
                buffer.Press(KeyboardLab.Finger.LeftIndex, new Vector3(center.x, center.y, 0f), true);
            }
            Assert.AreEqual("QWERTYUIOPASDFGHJKLZXCVBNM", buffer.Text,
                "all 26 expected characters typed in frozen row order");
            Assert.AreEqual(26, buffer.ConfirmedCount);
            Assert.AreEqual(0, buffer.MissedCount + buffer.CancelledCount);
        }

        [Test]
        public void BackspaceAndResetBehaveDeterministically()
        {
            var buffer = new KeyboardTextBuffer();
            foreach (var letter in new[] { 'H', 'I' })
            {
                Vector2 center = KeyboardLab.KeyCenterMeters(letter);
                buffer.Press(KeyboardLab.Finger.LeftIndex, new Vector3(center.x, center.y, 0f), true);
            }
            Assert.AreEqual("HI", buffer.Text);
            Assert.IsTrue(buffer.Backspace());
            Assert.AreEqual("H", buffer.Text);
            Assert.IsTrue(buffer.Backspace());
            Assert.AreEqual("", buffer.Text);
            Assert.IsFalse(buffer.Backspace(), "empty buffer backspace is a no-op");
        }

        [Test]
        public void MixedEventsEachCountExactlyOnce()
        {
            var buffer = new KeyboardTextBuffer();
            Vector2 f = KeyboardLab.KeyCenterMeters('F');
            buffer.Press(KeyboardLab.Finger.LeftIndex, new Vector3(f.x, f.y, 0f), true);   // confirmed
            buffer.Press(KeyboardLab.Finger.LeftIndex, new Vector3(9f, 9f, 0f), true);     // missed
            buffer.Press(KeyboardLab.Finger.LeftIndex, new Vector3(f.x, f.y, 0f), false);  // cancelled

            Assert.AreEqual("F", buffer.Text);
            Assert.AreEqual(1, buffer.ConfirmedCount);
            Assert.AreEqual(1, buffer.MissedCount);
            Assert.AreEqual(1, buffer.CancelledCount);
            Assert.AreEqual(3, buffer.ConfirmedCount + buffer.MissedCount + buffer.CancelledCount,
                "every event is exactly one of confirmed/missed/cancelled");
        }
    }
}
