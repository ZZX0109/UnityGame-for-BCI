// GLM-H17-114 r4 (review hour07): CANCEL is a distinct terminal from UP.
// The ingress exposes HandleContactCancel with its own cancelledCount
// (Up never touches it), and the buffer's Cancel releases the live hold
// without rewriting typed history. Stale cancels are counted no-ops.
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Tests
{
    public class KeyboardContactIngressCancelTests
    {
        KeyboardContactIngress ingress;
        Transform board;

        const long Ep = 42L;

        [SetUp]
        public void SetUp()
        {
            var go = new GameObject("ingress");
            ingress = go.AddComponent<KeyboardContactIngress>();
            board = new GameObject("board").transform;
            ingress.board = board;
        }

        static Vector3 OnKey(char key)
        {
            // Key-centre point from the frozen table, in board-local metres
            // (the unit-scale test board maps um straight to metres).
            for (int row = 0; row < VirtualKeyboardGeometry.Rows.Length; row++)
            {
                int col = VirtualKeyboardGeometry.Rows[row].IndexOf(key);
                if (col < 0) continue;
                double uUM = VirtualKeyboardGeometry.KeyLeftUM(row, col) +
                             VirtualKeyboardGeometry.KeyExtentUM / 2;
                double vUM = VirtualKeyboardGeometry.KeyBottomUM(row) +
                             VirtualKeyboardGeometry.KeyExtentUM / 2;
                return new Vector3((float)(uUM * 1e-6), (float)(vUM * 1e-6), 0f);
            }
            Assert.Fail("no canonical key " + key);
            return default;
        }

        [Test]
        public void Cancel_ReleasesHold_CountsCancelled_DoesNotRewriteText()
        {
            Assert.IsTrue(ingress.HandleContactDown(
                Ep, KeyboardLab.Finger.RightIndex, 'W', OnKey('W')));
            Assert.AreEqual(1, ingress.ConfirmedCount);
            Assert.AreEqual(0, ingress.CancelledCount,
                "a Down alone cancels nothing");

            Assert.IsTrue(ingress.HandleContactCancel(
                Ep, KeyboardLab.Finger.RightIndex));
            ingress.Counters(out _, out _, out _, out int cancelled, out _);
            Assert.AreEqual(1, cancelled,
                "the cancelled path counted exactly one cancellation");
            Assert.AreEqual(0, ingress.CancelledCount - cancelled,
                "no counter drift");
            Assert.AreEqual("W", ingress.Text,
                "Cancel releases the hold; typed history is untouched");
            Assert.AreEqual(0, ingress.HeldByFinger.Count,
                "the hold is released");
        }

        [Test]
        public void UpPath_NeverBumpsCancelledCounter()
        {
            Assert.IsTrue(ingress.HandleContactDown(
                Ep, KeyboardLab.Finger.RightIndex, 'W', OnKey('W')));
            Assert.IsTrue(ingress.HandleContactUp(
                Ep, KeyboardLab.Finger.RightIndex));
            ingress.Counters(out _, out _, out _, out int cancelled, out _);
            Assert.AreEqual(0, cancelled,
                "a normal Up is NOT a cancellation — the counters must differ");
            Assert.AreEqual("W", ingress.Text);
        }

        [Test]
        public void StaleCancel_IsCountedNoOp()
        {
            Assert.IsFalse(ingress.HandleContactCancel(
                Ep + 1, KeyboardLab.Finger.RightIndex),
                "a cancel with no live episode releases nothing");
            ingress.Counters(out _, out _, out _, out _, out int staleUp);
            Assert.AreEqual(1, staleUp,
                "a stale cancel counts in the stale-terminal discriminator");
            Assert.AreEqual(0, ingress.CancelledCount);
        }

        [Test]
        public void CancelThenFreshDown_WorksOnTheSameFinger()
        {
            Assert.IsTrue(ingress.HandleContactDown(
                Ep, KeyboardLab.Finger.LeftIndex, 'F', OnKey('F')));
            Assert.IsTrue(ingress.HandleContactCancel(
                Ep, KeyboardLab.Finger.LeftIndex));

            long fresh = Ep + 1;
            Assert.IsTrue(ingress.HandleContactDown(
                fresh, KeyboardLab.Finger.LeftIndex, 'F', OnKey('F')),
                "the cancelled hold no longer blocks a fresh episode");
            Assert.AreEqual(2, ingress.ConfirmedCount);
            Assert.AreEqual("FF", ingress.Text);
        }
    }
}
