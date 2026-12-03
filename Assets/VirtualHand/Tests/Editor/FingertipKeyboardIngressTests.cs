using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-106: true ten-independent-fingertip keyboard ingress. Core
    /// invariants: every fingertip of both hands is an independent contact
    /// actor with its own identity; the buffer channel is derived from the
    /// tip's OWN identity (never a whole-hand root nor a fixed index-finger
    /// default); all ten tips can hold episodes simultaneously.
    /// </summary>
    public class FingertipKeyboardIngressTests
    {
        FingertipKeyboardIngress _ingress;

        [SetUp]
        public void SetUp()
        {
            _ingress = new FingertipKeyboardIngress();
        }

        private static Vector3 Probe(char key)
        {
            int row = "QWERTYUIOP".IndexOf(key) >= 0 ? 0
                : "ASDFGHJKL".IndexOf(key) >= 0 ? 1 : 2;
            string rowText = row == 0 ? "QWERTYUIOP" : row == 1 ? "ASDFGHJKL" : "ZXCVBNM";
            int col = rowText.IndexOf(key);
            float x = (VirtualKeyboardGeometry.KeyLeftUM(row, col)
                + VirtualKeyboardGeometry.KeyExtentUM * 0.5f) * 1e-6f;
            float y = (VirtualKeyboardGeometry.KeyBottomUM(row)
                + VirtualKeyboardGeometry.KeyExtentUM * 0.5f) * 1e-6f;
            return new Vector3(x, y, 0f);
        }

        // ------------------------------------------------------------------
        // FingertipIdentity contract
        // ------------------------------------------------------------------

        [Test]
        public void Identity_TenDenseChannels_AllDistinct()
        {
            Assert.AreEqual(10, FingertipIdentity.All.Length);
            for (int i = 0; i < 10; i++)
            {
                Assert.AreEqual(i, FingertipIdentity.All[i].ChannelId, "dense channel order");
            }
            Assert.AreEqual(0, FingertipIdentity.Left(FingertipIdentity.Kind.Thumb).ChannelId);
            Assert.AreEqual(9, FingertipIdentity.Right(FingertipIdentity.Kind.Pinky).ChannelId);
        }

        [Test]
        public void Identity_LetterFinger_MapsEachNonThumbTipOntoItsOwnChannel()
        {
            // Left hand is pinky-first on KeyboardLab.Finger.
            Assert.AreEqual(KeyboardLab.Finger.LeftIndex, FingertipIdentity.Left(FingertipIdentity.Kind.Index).LetterFinger);
            Assert.AreEqual(KeyboardLab.Finger.LeftMiddle, FingertipIdentity.Left(FingertipIdentity.Kind.Middle).LetterFinger);
            Assert.AreEqual(KeyboardLab.Finger.LeftRing, FingertipIdentity.Left(FingertipIdentity.Kind.Ring).LetterFinger);
            Assert.AreEqual(KeyboardLab.Finger.LeftPinky, FingertipIdentity.Left(FingertipIdentity.Kind.Pinky).LetterFinger);
            // Right hand is index-first.
            Assert.AreEqual(KeyboardLab.Finger.RightIndex, FingertipIdentity.Right(FingertipIdentity.Kind.Index).LetterFinger);
            Assert.AreEqual(KeyboardLab.Finger.RightMiddle, FingertipIdentity.Right(FingertipIdentity.Kind.Middle).LetterFinger);
            Assert.AreEqual(KeyboardLab.Finger.RightRing, FingertipIdentity.Right(FingertipIdentity.Kind.Ring).LetterFinger);
            Assert.AreEqual(KeyboardLab.Finger.RightPinky, FingertipIdentity.Right(FingertipIdentity.Kind.Pinky).LetterFinger);
        }

        [Test]
        public void Identity_ThumbHasNoLetterChannel_TypedThrow()
        {
            Assert.Throws<System.InvalidOperationException>(() =>
                _ = FingertipIdentity.Left(FingertipIdentity.Kind.Thumb).LetterFinger);
            Assert.IsTrue(FingertipIdentity.Left(FingertipIdentity.Kind.Thumb).IsThumb);
            Assert.IsTrue(FingertipIdentity.Right(FingertipIdentity.Kind.Thumb).IsThumb);
        }

        [Test]
        public void Identity_FromChannel_RoundTripAndBounds()
        {
            var tip = FingertipIdentity.FromChannel(6);
            Assert.AreEqual(FingertipIdentity.HandSide.Right, tip.Side);
            Assert.AreEqual(FingertipIdentity.Kind.Index, tip.Finger);
            Assert.AreEqual(tip, FingertipIdentity.FromChannel(tip.ChannelId));

            Assert.IsFalse(FingertipIdentity.TryFromChannel(-1, out _));
            Assert.IsFalse(FingertipIdentity.TryFromChannel(10, out _));
            Assert.IsTrue(FingertipIdentity.TryFromChannel(9, out _));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => _ = new FingertipIdentity((FingertipIdentity.HandSide)7, FingertipIdentity.Kind.Thumb));
        }

        // ------------------------------------------------------------------
        // Ten independent contact actors
        // ------------------------------------------------------------------

        [Test]
        public void AllTenTips_HoldEpisodesSimultaneously()
        {
            // 8 letter tips + 2 thumbs, one episode each, all live at once.
            FingertipIdentity[] tips =
            {
                FingertipIdentity.Left(FingertipIdentity.Kind.Index),
                FingertipIdentity.Left(FingertipIdentity.Kind.Middle),
                FingertipIdentity.Left(FingertipIdentity.Kind.Ring),
                FingertipIdentity.Left(FingertipIdentity.Kind.Pinky),
                FingertipIdentity.Right(FingertipIdentity.Kind.Index),
                FingertipIdentity.Right(FingertipIdentity.Kind.Middle),
                FingertipIdentity.Right(FingertipIdentity.Kind.Ring),
                FingertipIdentity.Right(FingertipIdentity.Kind.Pinky),
            };
            char[] letters = { 'F', 'D', 'S', 'A', 'J', 'K', 'L', 'P' };
            for (int i = 0; i < 8; i++)
            {
                Assert.IsTrue(_ingress.HandleContactDown(100 + i, tips[i], letters[i], Probe(letters[i])),
                    "letter tip " + tips[i] + " must hold while the others do");
            }
            Assert.IsTrue(_ingress.HandleContactDown(200, FingertipIdentity.Left(FingertipIdentity.Kind.Thumb), ' ', Probe('A')));
            Assert.IsTrue(_ingress.HandleContactDown(201, FingertipIdentity.Right(FingertipIdentity.Kind.Thumb), ' ', Probe('J')));

            Assert.AreEqual("FDSAJKLP  ", _ingress.Text,
                "eight letters then the two independent thumb spaces, in press order");
            Assert.IsTrue(_ingress.IsHeld(FingertipIdentity.Left(FingertipIdentity.Kind.Thumb)));
            Assert.IsTrue(_ingress.IsHeld(FingertipIdentity.Right(FingertipIdentity.Kind.Thumb)));
        }

        [Test]
        public void TipChannelComesFromTheTipsOwnIdentity_NotFromLayoutAssignment()
        {
            // The LEFT MIDDLE tip physically probes 'Q' (standard layout
            // assigns Q to the left pinky). The typed episode still belongs
            // to the left-middle actor: the fixed index-finger/whole-hand
            // mapping is gone.
            var tip = FingertipIdentity.Left(FingertipIdentity.Kind.Middle);
            Assert.IsTrue(_ingress.HandleContactDown(1, tip, 'Q', Probe('Q')));
            Assert.IsTrue(_ingress.IsHeld(tip));
            Assert.AreEqual(1, _ingress.LiveEpisodeId(tip));

            // A DIFFERENT tip may press the very same key at the same time.
            var other = FingertipIdentity.Left(FingertipIdentity.Kind.Pinky);
            Assert.IsTrue(_ingress.HandleContactDown(2, other, 'Q', Probe('Q')));
            Assert.IsTrue(_ingress.IsHeld(other));
        }

        // ------------------------------------------------------------------
        // Episode lifecycle: duplicates, stale terminals, transactionality
        // ------------------------------------------------------------------

        [Test]
        public void SameTip_SecondDownWhileHolding_IsRefusedTransactionally()
        {
            var tip = FingertipIdentity.Right(FingertipIdentity.Kind.Index);
            Assert.IsTrue(_ingress.HandleContactDown(5, tip, 'J', Probe('J')));

            Assert.IsFalse(_ingress.HandleContactDown(6, tip, 'K', Probe('K')),
                "a tip holds at most one live episode");
            Assert.AreEqual(1, _ingress.DuplicateCount);
            Assert.IsTrue(_ingress.IsHeld(tip), "the first hold survives");
            Assert.AreEqual(5, _ingress.LiveEpisodeId(tip), "no episode flip on refusal");
            Assert.AreEqual(1, _ingress.ConfirmedCount, "confirmed counter does not drift");
        }

        [Test]
        public void EpisodeId_ReusableAcrossTips_IsACrossTipTheftRefusal()
        {
            var left = FingertipIdentity.Left(FingertipIdentity.Kind.Index);
            var right = FingertipIdentity.Right(FingertipIdentity.Kind.Index);
            Assert.IsTrue(_ingress.HandleContactDown(9, left, 'F', Probe('F')));

            Assert.IsFalse(_ingress.HandleContactDown(9, right, 'J', Probe('J')),
                "an episode id consumed through ANY tip is terminal");
            Assert.AreEqual(1, _ingress.DuplicateCount);
            Assert.IsFalse(_ingress.IsHeld(right), "the thief tip gains nothing");
        }

        [Test]
        public void StaleUp_IsACountedNoOp_TheHoldStaysIntact()
        {
            var tip = FingertipIdentity.Left(FingertipIdentity.Kind.Ring);
            Assert.IsTrue(_ingress.HandleContactDown(11, tip, 'S', Probe('S')));

            Assert.IsFalse(_ingress.HandleContactUp(999, tip), "unknown episode id");
            Assert.AreEqual(1, _ingress.StaleUpCount);
            Assert.IsTrue(_ingress.IsHeld(tip));

            Assert.IsFalse(_ingress.HandleContactUp(11,
                FingertipIdentity.Right(FingertipIdentity.Kind.Ring)), "wrong-tip Up with a live id elsewhere");
            Assert.AreEqual(2, _ingress.StaleUpCount);
            Assert.IsTrue(_ingress.IsHeld(tip), "the original hold is untouched");
        }

        [Test]
        public void UpReleasesAndTheTipCanRepress_WithAFreshEpisode()
        {
            var tip = FingertipIdentity.Right(FingertipIdentity.Kind.Middle);
            Assert.IsTrue(_ingress.HandleContactDown(21, tip, 'K', Probe('K')));
            Assert.IsTrue(_ingress.HandleContactUp(21, tip));
            Assert.IsFalse(_ingress.IsHeld(tip));

            Assert.IsTrue(_ingress.HandleContactDown(22, tip, 'K', Probe('K')),
                "a released tip is free for a NEW episode");
            Assert.AreEqual(22, _ingress.LiveEpisodeId(tip));
            Assert.AreEqual("KK", _ingress.Text);
            Assert.AreEqual(0, _ingress.StaleUpCount);
        }

        // ------------------------------------------------------------------
        // Typed loss paths
        // ------------------------------------------------------------------

        [Test]
        public void LetterTipDeclaringSpace_AndThumbDeclaringLetter_AreTypedMisses()
        {
            var pinky = FingertipIdentity.Right(FingertipIdentity.Kind.Pinky);
            Assert.IsFalse(_ingress.HandleContactDown(30, pinky, ' ', Probe('P')),
                "a letter fingertip never types the space bar");
            Assert.AreEqual(1, _ingress.MissedCount);
            Assert.IsFalse(_ingress.IsHeld(pinky));

            var thumb = FingertipIdentity.Right(FingertipIdentity.Kind.Thumb);
            Assert.IsFalse(_ingress.HandleContactDown(31, thumb, 'P', Probe('P')),
                "thumbs hold space only");
            Assert.AreEqual(2, _ingress.MissedCount);
            Assert.IsFalse(_ingress.IsHeld(thumb));
        }

        [Test]
        public void OffBoardOrDisagreeingProbes_AreMissedAndConsumeNothing()
        {
            var tip = FingertipIdentity.Left(FingertipIdentity.Kind.Index);
            Assert.IsFalse(_ingress.HandleContactDown(40, tip, 'F', new Vector3(99f, 99f, 0f)),
                "off-board contact");
            Assert.IsFalse(_ingress.HandleContactDown(41, tip, 'F', Probe('J')),
                "probe classifies J but declaration says F");
            Assert.AreEqual(2, _ingress.MissedCount);
            Assert.AreEqual(0, _ingress.ConfirmedCount);

            // The refused episode ids were never consumed: the same tip
            // still presses normally with a fresh id...
            Assert.IsTrue(_ingress.HandleContactDown(42, tip, 'F', Probe('F')));
            // ...and a RETRY with a consumed-style duplicate id stays a refusal.
            Assert.IsFalse(_ingress.HandleContactDown(42, tip, 'F', Probe('F')));
            Assert.AreEqual(1, _ingress.DuplicateCount);
            Assert.AreEqual("F", _ingress.Text);
        }

        // ------------------------------------------------------------------
        // Session reset
        // ------------------------------------------------------------------

        // ------------------------------------------------------------------
        // Rework r2 (Codex review 2026-12-03): three defect classes
        // ------------------------------------------------------------------

        [Test]
        public void Rework2_IdentityTableMutation_DoesNotAffectTheIngress()
        {
            var snapshot = FingertipIdentity.All;
            snapshot[0] = FingertipIdentity.Right(FingertipIdentity.Kind.Pinky); // tamper

            var fresh = FingertipIdentity.FromChannel(0);
            Assert.AreEqual(FingertipIdentity.HandSide.Left, fresh.Side,
                "the shared identity table is immune to caller-side mutation");
            Assert.AreEqual(FingertipIdentity.Kind.Thumb, fresh.Finger);
            Assert.AreEqual(0, fresh.ChannelId);
        }

        [Test]
        public void Rework2_SentinelAndNonPositiveEpisodeIds_AreTypedCancels()
        {
            var tip = FingertipIdentity.Left(FingertipIdentity.Kind.Index);

            Assert.IsFalse(_ingress.HandleContactDown(long.MinValue, tip, 'F', Probe('F')),
                "the idle sentinel can never become a live episode id");
            Assert.IsFalse(_ingress.HandleContactDown(0, tip, 'F', Probe('F')));
            Assert.IsFalse(_ingress.HandleContactDown(-5, tip, 'F', Probe('F')));
            Assert.IsFalse(_ingress.IsHeld(tip), "nothing was held");
            _ingress.Counters(out _, out _, out _, out int cancelled, out _);
            Assert.AreEqual(3, cancelled, "each invalid id is a typed cancel");
            Assert.AreEqual(0, _ingress.ConfirmedCount);

            // The sentinel id was never consumed: a valid id works normally.
            Assert.IsTrue(_ingress.HandleContactDown(1, tip, 'F', Probe('F')));

            // The sentinel itself stays rejected while the tip is free.
            var other = FingertipIdentity.Right(FingertipIdentity.Kind.Index);
            Assert.IsTrue(_ingress.HandleContactDown(long.MaxValue, other, 'J', Probe('J')),
                "any positive, non-sentinel id is a valid episode id");
            Assert.AreEqual(long.MaxValue, _ingress.LiveEpisodeId(other));
        }

        [Test]
        public void Rework2_CancelledUp_ReleasesTheHoldAndCountsCancelled()
        {
            var tip = FingertipIdentity.Left(FingertipIdentity.Kind.Middle);
            Assert.IsTrue(_ingress.HandleContactDown(70, tip, 'D', Probe('D')));
            Assert.AreEqual("D", _ingress.Text);

            Assert.IsTrue(_ingress.HandleContactUp(70, tip, cancelled: true),
                "a mid-episode contact loss terminates the episode");
            Assert.IsFalse(_ingress.IsHeld(tip), "the hold is released");
            _ingress.Counters(out _, out _, out _, out int cancelled, out _);
            Assert.AreEqual(1, cancelled, "CancelledCount has a real incrementing path");

            // A clean Up afterwards does not add to the cancel counter.
            Assert.IsTrue(_ingress.HandleContactDown(71, tip, 'D', Probe('D')));
            Assert.IsTrue(_ingress.HandleContactUp(71, tip));
            _ingress.Counters(out _, out _, out _, out cancelled, out _);
            Assert.AreEqual(1, cancelled);

            // A stale cancelled Up on an unknown episode is still a stale no-op.
            Assert.IsFalse(_ingress.HandleContactUp(999, tip, cancelled: true));
            Assert.AreEqual(1, _ingress.StaleUpCount);
            _ingress.Counters(out _, out _, out _, out cancelled, out _);
            Assert.AreEqual(1, cancelled, "stale terminals never reach the cancel counter");
        }

        [Test]
        public void ResetSession_ClearsTextHoldsAndCounters()
        {
            var tip = FingertipIdentity.Left(FingertipIdentity.Kind.Middle);
            Assert.IsTrue(_ingress.HandleContactDown(50, tip, 'D', Probe('D')));
            Assert.IsFalse(_ingress.HandleContactUp(51, tip)); // stale

            _ingress.ResetSession();

            Assert.AreEqual(string.Empty, _ingress.Text);
            Assert.IsFalse(_ingress.IsHeld(tip));
            _ingress.Counters(out int confirmed, out int duplicate, out int missed, out int cancelled, out int staleUp);
            Assert.AreEqual(0, confirmed);
            Assert.AreEqual(0, duplicate);
            Assert.AreEqual(0, missed);
            Assert.AreEqual(0, cancelled);
            Assert.AreEqual(0, staleUp);

            // A reset episode id may be consumed again through the same tip.
            Assert.IsTrue(_ingress.HandleContactDown(50, tip, 'D', Probe('D')));
            Assert.AreEqual("D", _ingress.Text);
        }
    }
}
