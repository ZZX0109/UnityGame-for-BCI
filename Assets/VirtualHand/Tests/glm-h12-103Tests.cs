using NUnit.Framework;
using Neuralife.VirtualHand;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-103: function-key layer (Space/Backspace/Enter/Shift,
    /// long-press auto-repeat, Shift+letter chords) on top of the accepted
    /// H12-101/102 keyboard types. Core invariants: Space and Backspace
    /// produce REAL text effects through the accepted KeyboardTextBuffer
    /// (no second text store); episode ids are terminal across all keys;
    /// refusals are transactional.
    /// </summary>
    public class GLMH12103Tests
    {
        GLMH12103Runtime _rt;

        [SetUp]
        public void SetUp()
        {
            _rt = new GLMH12103Runtime();
        }

        // ------------------------------------------------------------------
        // Space — real text effect via the accepted buffer thumb channel
        // ------------------------------------------------------------------

        [Test]
        public void Space_DownUp_AppendsRealSpace_AndReleasesActor()
        {
            Assert.IsTrue(_rt.Down(1, FunctionKey.Space, 0, 10.0));
            Assert.AreEqual(" ", _rt.Text, "the space lands in the accepted buffer text");
            Assert.IsTrue(_rt.IsHeld(0));

            Assert.IsTrue(_rt.Up(1, FunctionKey.Space, 0, 10.2));
            Assert.IsFalse(_rt.IsHeld(0), "the actor is free again");

            Assert.IsTrue(_rt.Down(2, FunctionKey.Space, 0, 11.0), "the same actor can re-press after Up");
            Assert.AreEqual("  ", _rt.Text);
            Assert.AreEqual(2, _rt.ConfirmedCount);
        }

        // ------------------------------------------------------------------
        // Backspace — real deletion through the accepted buffer
        // ------------------------------------------------------------------

        [Test]
        public void Backspace_DeletesLastCharacter()
        {
            Assert.IsTrue(_rt.Down(10, FunctionKey.Space, 3, 1.0));
            Assert.IsTrue(_rt.Up(10, FunctionKey.Space, 3, 1.1));
            Assert.IsTrue(_rt.Down(11, FunctionKey.Backspace, 3, 1.2));
            Assert.AreEqual("", _rt.Text, "backspace deleted the trailing space");
            Assert.IsTrue(_rt.Up(11, FunctionKey.Backspace, 3, 1.3));
            Assert.AreEqual(2, _rt.ConfirmedCount);
        }

        [Test]
        public void Backspace_OnEmptyText_IsATypedMiss_ConsumingNothing()
        {
            Assert.IsFalse(_rt.Down(20, FunctionKey.Backspace, 1, 5.0));
            Assert.AreEqual(1, _rt.MissedCount);
            Assert.IsFalse(_rt.IsHeld(1), "nothing was held — the refusal is transactional");

            // The episode id was never consumed: a fresh press with it works.
            Assert.IsTrue(_rt.Down(21, FunctionKey.Space, 1, 5.1));
            Assert.IsFalse(_rt.Down(21, FunctionKey.Space, 2, 5.2), "consumed id is terminal across keys");
            Assert.AreEqual(1, _rt.DuplicateCount);
        }

        // ------------------------------------------------------------------
        // Enter — action key semantics
        // ------------------------------------------------------------------

        [Test]
        public void Enter_IsAConfirmedActionEvent_NotBufferText()
        {
            Assert.IsTrue(_rt.Down(30, FunctionKey.Enter, 4, 7.0));
            Assert.AreEqual(1, _rt.EnterConfirmedCount);
            Assert.AreEqual(0, _rt.Text.Length, "the accepted buffer stores A-Z/space only — Enter is an action");

            Assert.IsTrue(_rt.Up(30, FunctionKey.Enter, 4, 7.1));
            Assert.IsTrue(_rt.Down(31, FunctionKey.Enter, 4, 7.2));
            Assert.AreEqual(2, _rt.EnterConfirmedCount);
        }

        // ------------------------------------------------------------------
        // Shift — hold latch + pure chord mapping
        // ------------------------------------------------------------------

        [Test]
        public void Shift_HoldLatchGatesChordCase()
        {
            Assert.IsFalse(_rt.IsShiftHeld);
            Assert.AreEqual('a', _rt.ApplyChord('A'), "no shift held → lower case");

            Assert.IsTrue(_rt.Down(40, FunctionKey.Shift, 0, 8.0));
            Assert.IsTrue(_rt.IsShiftHeld);
            Assert.AreEqual('A', _rt.ApplyChord('a'), "shift held → upper case");
            Assert.AreEqual('Q', _rt.ApplyChord('q'));

            Assert.IsTrue(_rt.Up(40, FunctionKey.Shift, 0, 8.5));
            Assert.IsFalse(_rt.IsShiftHeld, "the latch releases with the hold");
            Assert.AreEqual('b', _rt.ApplyChord('B'));
        }

        [Test]
        public void Shift_TwoActorsHold_TheLatchSurvivesOneRelease()
        {
            Assert.IsTrue(_rt.Down(50, FunctionKey.Shift, 0, 9.0));
            Assert.IsTrue(_rt.Down(51, FunctionKey.Shift, 9, 9.1));
            Assert.IsTrue(_rt.IsShiftHeld);

            Assert.IsTrue(_rt.Up(50, FunctionKey.Shift, 0, 9.2));
            Assert.IsTrue(_rt.IsShiftHeld, "the second actor still holds shift");

            Assert.IsTrue(_rt.Up(51, FunctionKey.Shift, 9, 9.3));
            Assert.IsFalse(_rt.IsShiftHeld);
        }

        [Test]
        public void TypeChord_RequiresShift_RoutesFinalCharacterIntoTheBuffer()
        {
            // No shift held: a typed miss, nothing consumed.
            Assert.IsFalse(_rt.TypeChord(601, 'z', 3, 11.0));
            Assert.AreEqual(1, _rt.MissedCount);
            Assert.AreEqual("", _rt.Text);

            Assert.IsTrue(_rt.Down(60, FunctionKey.Shift, 2, 11.0));
            Assert.IsTrue(_rt.TypeChord(601, 'z', 3, 11.1));
            Assert.AreEqual("Z", _rt.Text, "the FINAL (shifted) character is in the accepted buffer");
            var ev = _rt.Events[_rt.Events.Count - 1];
            Assert.AreEqual('Z', ev.Character, "the event stream records the same final character");

            Assert.IsTrue(_rt.Up(60, FunctionKey.Shift, 2, 11.2));
            Assert.IsFalse(_rt.TypeChord(602, 'z', 3, 11.3), "latch released: chord refused again");
            Assert.AreEqual("Z", _rt.Text, "no second character without the modifier");
        }

        // ------------------------------------------------------------------
        // Long-press auto-repeat (Backspace)
        // ------------------------------------------------------------------

        [Test]
        public void Backspace_LongPress_AutoRepeats_UntilTextExhausted()
        {
            // Seed the accepted buffer with 3 characters (3 spaces).
            for (long ep = 100; ep < 103; ep++)
            {
                double t = 20.0 + 0.1 * (ep - 100); // monotonically forward (rework-6 watermark)
                Assert.IsTrue(_rt.Down(ep, FunctionKey.Space, 8, t));
                Assert.IsTrue(_rt.Up(ep, FunctionKey.Space, 8, t + 0.05));
            }
            Assert.AreEqual("   ", _rt.Text);

            _rt.HoldSeconds = 0.5;
            _rt.RepeatSeconds = 0.15;
            Assert.AreEqual(0, _rt.Tick(20.9), "before the hold threshold nothing fires");

            Assert.IsTrue(_rt.Down(200, FunctionKey.Backspace, 8, 21.0)); // 1 tap deletion → "  "
            Assert.AreEqual("  ", _rt.Text);

            Assert.AreEqual(1, _rt.Tick(21.5), "long-press fires once at down+0.5");
            Assert.AreEqual(" ", _rt.Text, "the long-press fired one real deletion");

            Assert.AreEqual(0, _rt.Tick(21.6), "repeat not due yet");
            Assert.AreEqual(1, _rt.Tick(21.65), "auto-repeat at +0.15");
            Assert.AreEqual("", _rt.Text);

            Assert.AreEqual(0, _rt.Tick(21.8), "text exhausted — repeats stop");
            Assert.AreEqual(0, _rt.Tick(22.0));

            Assert.IsTrue(_rt.Up(200, FunctionKey.Backspace, 8, 22.1));
            Assert.AreEqual(0, _rt.Tick(23.0), "no repeat after release");
        }

        [Test]
        public void NonBackspace_LongPress_IsOneShot()
        {
            Assert.IsTrue(_rt.Down(300, FunctionKey.Enter, 5, 30.0));
            Assert.AreEqual(1, _rt.Tick(30.5), "one long-press event");
            int before = _rt.Events.Count;
            Assert.AreEqual(0, _rt.Tick(31.0), "non-Backspace long-press does not auto-repeat");
            Assert.AreEqual(0, _rt.Tick(31.5));
            Assert.AreEqual(before, _rt.Events.Count);
            Assert.IsTrue(_rt.Up(300, FunctionKey.Enter, 5, 31.6));
        }

        // ------------------------------------------------------------------
        // Episode / actor discipline
        // ------------------------------------------------------------------

        [Test]
        public void ActorHoldsAtMostOneKey_RefusalsAreTransactional()
        {
            Assert.IsTrue(_rt.Down(400, FunctionKey.Shift, 6, 40.0));
            Assert.IsFalse(_rt.Down(401, FunctionKey.Enter, 6, 40.1), "same actor, second key");
            Assert.AreEqual(1, _rt.DuplicateCount);
            Assert.AreEqual(0, _rt.EnterConfirmedCount, "no drift on refusal");
            Assert.IsTrue(_rt.IsShiftHeld, "the original hold survives");
        }

        [Test]
        public void StaleUp_IsACountedNoOp()
        {
            Assert.IsTrue(_rt.Down(500, FunctionKey.Space, 7, 50.0));
            Assert.IsFalse(_rt.Up(999, FunctionKey.Space, 7, 50.1), "unknown episode");
            Assert.AreEqual(1, _rt.StaleUpCount);
            Assert.IsTrue(_rt.IsHeld(7));

            Assert.IsFalse(_rt.Up(500, FunctionKey.Backspace, 7, 50.2), "wrong key identity");
            Assert.AreEqual(2, _rt.StaleUpCount);
            Assert.IsTrue(_rt.IsHeld(7), "the hold is intact");

            Assert.IsFalse(_rt.Up(500, FunctionKey.Space, 3, 50.3), "wrong actor");
            Assert.AreEqual(3, _rt.StaleUpCount);

            Assert.IsTrue(_rt.Up(500, FunctionKey.Space, 7, 50.4));
            Assert.AreEqual(3, _rt.StaleUpCount, "the clean Up adds no stale count");
        }

        [Test]
        public void KeysAreIndependent_SpaceAvailableWhileShiftHeld()
        {
            Assert.IsTrue(_rt.Down(600, FunctionKey.Shift, 0, 60.0));
            Assert.IsTrue(_rt.Down(601, FunctionKey.Space, 1, 60.1), "a different actor uses space freely");
            Assert.AreEqual(" ", _rt.Text);
            Assert.IsTrue(_rt.IsShiftHeld);
        }

        // ------------------------------------------------------------------
        // Rework 2 (Codex review 2026-12-03): typed finite-time guards,
        // validated thresholds, immutable event snapshot
        // ------------------------------------------------------------------

        [Test]
        public void Rework5_UnrecognizedFunctionKeyEnum_IsATypedMiss()
        {
            Assert.IsFalse(_rt.Down(960, (FunctionKey)99, 0, 96.0),
                "a cast-through enum value is not a key");
            Assert.AreEqual(1, _rt.MissedCount);
            Assert.IsFalse(_rt.IsHeld(0));
            _rt.Counters(out int confirmed, out _, out _, out _);
            Assert.AreEqual(0, confirmed, "nothing consumed on the unrecognized key");
        }

        [Test]
        public void Rework3_TypeChord_ValidatesChannelAndTime()
        {
            Assert.IsTrue(_rt.Down(950, FunctionKey.Shift, 0, 95.0));

            Assert.IsFalse(_rt.TypeChord(951, 'z', -1, 95.1), "negative channel refused");
            Assert.IsFalse(_rt.TypeChord(952, 'z', 10, 95.2), "out-of-range channel refused");
            Assert.IsFalse(_rt.TypeChord(953, 'z', 1, double.NaN), "non-finite time refused");
            Assert.IsFalse(_rt.TypeChord(954, 'z', 1, double.PositiveInfinity));
            _rt.Counters(out int confirmed, out _, out int missed, out _);
            Assert.AreEqual(4, missed, "each refusal is a typed miss");
            Assert.AreEqual(1, confirmed, "only the Shift Down is confirmed");

            // Valid call still maps through with the held Shift.
            Assert.IsTrue(_rt.TypeChord(955, 'z', 1, 95.5));
            Assert.AreEqual("Z", _rt.Text);
        }

        [Test]
        public void Rework4_SameActorShiftAndChord_IsRefused_CrossActorStillPasses()
        {
            // The actor HOLDING Shift cannot also emit the chord episode:
            // one live episode per actor.
            Assert.IsTrue(_rt.Down(970, FunctionKey.Shift, 4, 97.0));
            Assert.IsFalse(_rt.TypeChord(971, 'z', 4, 97.1), "the Shift holder cannot chord");
            _rt.Counters(out _, out _, out int missed, out _);
            Assert.AreEqual(1, missed, "a typed miss, nothing consumed");
            Assert.IsTrue(_rt.IsHeld(4), "the Shift hold survives the refusal");

            // A DIFFERENT actor's chord goes through normally.
            Assert.IsTrue(_rt.TypeChord(972, 'z', 5, 97.2));
            Assert.AreEqual("Z", _rt.Text, "the cross-actor chord typed the final character");
            Assert.AreEqual(1, missed, "no counter drift");
        }

        [Test]
        public void Rework4_IllegalCharacter_IsATypedMiss_NeverAnException()
        {
            Assert.IsTrue(_rt.Down(980, FunctionKey.Shift, 0, 98.0));
            Assert.IsFalse(_rt.TypeChord(981, '1', 1, 98.1), "a non A-Z chord is a typed loss");
            Assert.IsFalse(_rt.TypeChord(982, ' ', 1, 98.2));
            Assert.AreEqual("", _rt.Text, "nothing typed through illegal chords");
            _rt.Counters(out _, out _, out int missed, out _);
            Assert.AreEqual(2, missed);
            Assert.IsTrue(_rt.IsHeld(0), "the Shift hold is untouched");
        }

        [Test]
        public void Rework2_NonFiniteTimes_AreTypedRefusals()
        {
            Assert.IsFalse(_rt.Down(800, FunctionKey.Enter, 0, double.NaN), "NaN Down refused");
            Assert.IsFalse(_rt.Down(801, FunctionKey.Enter, 0, double.PositiveInfinity));
            Assert.AreEqual(2, _rt.MissedCount, "each is a typed miss");
            Assert.IsFalse(_rt.IsHeld(0));

            // Seed one character so the tap Backspace has something to delete.
            Assert.IsTrue(_rt.Down(802, FunctionKey.Space, 0, 801.9));
            Assert.IsTrue(_rt.Up(802, FunctionKey.Space, 0, 801.95));
            Assert.IsTrue(_rt.Down(803, FunctionKey.Backspace, 0, 802.0));
            Assert.AreEqual(0, _rt.Tick(double.NaN), "NaN Tick fires nothing");
            Assert.AreEqual(0, _rt.Tick(double.PositiveInfinity));
            Assert.IsTrue(_rt.IsHeld(0), "the hold survives the poisoned clock");
            _rt.Counters(out _, out _, out _, out int staleUp);
            Assert.AreEqual(0, _rt.StaleUpCount);
        }

        [Test]
        public void Rework2_Thresholds_RefuseInvalidAssignments()
        {
            _rt.HoldSeconds = 0.4;
            _rt.RepeatSeconds = 0.1;
            Assert.AreEqual(0.4, _rt.HoldSeconds, 1e-9);
            Assert.AreEqual(0.1, _rt.RepeatSeconds, 1e-9);

            _rt.HoldSeconds = double.NaN;
            _rt.HoldSeconds = -1.0;
            _rt.HoldSeconds = 0.0;
            _rt.RepeatSeconds = double.PositiveInfinity;
            _rt.RepeatSeconds = -0.5;
            Assert.AreEqual(0.4, _rt.HoldSeconds, 1e-9, "invalid assignments are refused");
            Assert.AreEqual(0.1, _rt.RepeatSeconds, 1e-9, "invalid assignments are refused");
        }

        [Test]
        public void Rework2_EventsSnapshot_IsImmutable()
        {
            Assert.IsTrue(_rt.Down(900, FunctionKey.Enter, 1, 90.0));
            var snapshot = _rt.Events;
            Assert.AreEqual(1, snapshot.Count);

            Assert.IsTrue(_rt.Down(901, FunctionKey.Enter, 2, 90.1)); // mutate the backing list
            Assert.AreEqual(1, snapshot.Count, "the earlier snapshot is untouched");
            Assert.AreEqual(2, _rt.Events.Count, "the live view is current");
        }

        [Test]
        public void Reset_ClearsEverything()
        {
            Assert.IsTrue(_rt.Down(700, FunctionKey.Space, 0, 70.0));
            Assert.IsTrue(_rt.Down(701, FunctionKey.Shift, 1, 70.1));
            _rt.TypeChord(702, 'x', 2, 70.2);

            _rt.Reset();

            Assert.AreEqual("", _rt.Text);
            Assert.AreEqual(0, _rt.EnterConfirmedCount);
            Assert.AreEqual(0, _rt.Events.Count);
            Assert.IsFalse(_rt.IsShiftHeld);
            Assert.IsFalse(_rt.IsHeld(0));
            _rt.Counters(out int confirmed, out int duplicate, out int missed, out int staleUp);
            Assert.AreEqual(0, confirmed);
            Assert.AreEqual(0, duplicate);
            Assert.AreEqual(0, missed);
            Assert.AreEqual(0, staleUp);
        }

        // ------------------------------------------------------------------
        // Rework 6 (Codex review 2026-12-04 hour18): sentinel refusal,
        // chronology watermark, per-episode cancellation
        // ------------------------------------------------------------------

        [Test]
        public void Rework6_IdleSentinelEpisodeId_IsATypedMissWithZeroSideEffects()
        {
            Assert.IsFalse(_rt.Down(long.MinValue, FunctionKey.Shift, 0, 1.0),
                "the idle sentinel can never name a live episode");
            Assert.AreEqual(1, _rt.MissedCount);
            Assert.IsFalse(_rt.IsHeld(0), "no hold was registered");
            Assert.IsFalse(_rt.IsShiftHeld, "the Shift latch was NOT engaged by the sentinel Down");
            Assert.AreEqual(0, _rt.Events.Count, "no event was emitted");
            _rt.Counters(out int confirmed, out _, out _, out _);
            Assert.AreEqual(0, confirmed, "nothing consumed");

            // The runtime is unpoisoned: a real Down on the same actor works.
            Assert.IsTrue(_rt.Down(1, FunctionKey.Shift, 0, 1.1));
            Assert.IsTrue(_rt.IsShiftHeld);
            Assert.IsTrue(_rt.Up(1, FunctionKey.Shift, 0, 1.2), "a matching Up releases cleanly");
        }

        [Test]
        public void Rework6_InvalidOrBackwardUp_PreservesHoldAndEmitsNothing()
        {
            Assert.IsTrue(_rt.Down(10, FunctionKey.Space, 0, 10.0));

            // NaN / Infinity / backward readings all refuse, transactionally.
            Assert.IsFalse(_rt.Up(10, FunctionKey.Space, 0, double.NaN));
            Assert.IsFalse(_rt.Up(10, FunctionKey.Space, 0, double.PositiveInfinity));
            Assert.IsFalse(_rt.Up(10, FunctionKey.Space, 0, 9.9), "backward time is refused");
            Assert.AreEqual(3, _rt.StaleUpCount, "each invalid release is a counted stale Up");
            Assert.IsTrue(_rt.IsHeld(0), "the live hold survived every invalid Up");
            Assert.AreEqual(1, _rt.Events.Count, "only the Down event exists");
            Assert.AreEqual(" ", _rt.Text, "the thumb slot was NOT released early");

            // A valid later Up still succeeds and releases.
            Assert.IsTrue(_rt.Up(10, FunctionKey.Space, 0, 10.2));
            Assert.IsFalse(_rt.IsHeld(0));
            Assert.AreEqual(2, _rt.Events.Count);
        }

        [Test]
        public void Rework6_BackwardDownAndChord_AreTypedMisses()
        {
            Assert.IsTrue(_rt.Down(20, FunctionKey.Space, 0, 20.0));
            Assert.IsTrue(_rt.Up(20, FunctionKey.Space, 0, 20.5)); // watermark = 20.5

            Assert.IsFalse(_rt.Down(21, FunctionKey.Enter, 0, 20.4), "backward Down refused");
            Assert.AreEqual(1, _rt.MissedCount);
            Assert.AreEqual(0, _rt.EnterConfirmedCount, "no action consumed");
            Assert.IsFalse(_rt.IsHeld(0));
            Assert.AreEqual(2, _rt.Events.Count);

            // Equal times are admitted (non-strict watermark).
            Assert.IsTrue(_rt.Down(22, FunctionKey.Enter, 0, 20.5), "t == watermark is admitted");
        }

        [Test]
        public void Rework6_CancelReleasesOnlyThatActor_StopsRepeat_KeepsText()
        {
            // Seed one space so the Backspace has a character to target;
            // two actors then hold live episodes.
            Assert.IsTrue(_rt.Down(29, FunctionKey.Space, 2, 29.9));
            Assert.IsTrue(_rt.Up(29, FunctionKey.Space, 2, 29.95));
            Assert.IsTrue(_rt.Down(30, FunctionKey.Backspace, 0, 30.0));
            Assert.IsTrue(_rt.Down(31, FunctionKey.Shift, 1, 30.1));
            Assert.IsTrue(_rt.IsShiftHeld);

            Assert.IsTrue(_rt.Cancel(0, CancelReason.TrackingLoss, 30.5));
            Assert.IsFalse(_rt.IsHeld(0), "the cancelled actor is released");
            Assert.IsTrue(_rt.IsHeld(1), "the OTHER actor's hold is untouched");
            Assert.IsTrue(_rt.IsShiftHeld, "actor 1 still latches Shift");

            // The cancelled Backspace repeat never fires again: whatever
            // fires at 31.0 is ONLY actor 1's own Shift long-press one-shot
            // (down 30.1 + hold 0.5 = due 30.6)...
            Assert.AreEqual(1, _rt.Tick(31.0), "only the other actor's one-shot fires");
            var fired = _rt.Events[_rt.Events.Count - 1];
            Assert.AreEqual(1, fired.ActorChannel, "the firing belongs to the OTHER actor");
            Assert.AreEqual(FunctionKeyEventKind.LongPressFired, fired.Kind);
            Assert.AreEqual(FunctionKey.Shift, fired.Key);
            Assert.AreEqual(0, _rt.Tick(32.0), "nothing else fires — the cancelled Backspace stays dead");
            // ...while the other actor keeps its episode id.
            Assert.IsTrue(_rt.Up(31, FunctionKey.Shift, 1, 32.1));

            var cancelled = new System.Collections.Generic.List<FunctionKeyEvent>();
            foreach (var e in _rt.Events)
            {
                if (e.Kind == FunctionKeyEventKind.Cancelled)
                {
                    cancelled.Add(e);
                }
            }
            Assert.AreEqual(1, cancelled.Count, "exactly one Cancelled event");
            Assert.AreEqual(30, cancelled[0].EpisodeId);
            Assert.AreEqual(FunctionKey.Backspace, cancelled[0].Key);
            Assert.AreEqual(CancelReason.TrackingLoss, cancelled[0].Reason);
            Assert.AreEqual(1, _rt.CancelledCount);

            // The cancelled episode id stays terminal (no reuse).
            Assert.IsFalse(_rt.Down(30, FunctionKey.Space, 2, 32.2), "cancelled id is consumed");
        }

        [Test]
        public void Rework6_CancelShiftReleasesLatch_CancelSpaceReleasesThumbSlot()
        {
            Assert.IsTrue(_rt.Down(40, FunctionKey.Shift, 3, 40.0));
            Assert.IsTrue(_rt.Cancel(3, CancelReason.SourceSwitch, 40.5));
            Assert.IsFalse(_rt.IsShiftHeld, "a cancelled Shift hold releases the latch");
            Assert.IsFalse(_rt.TypeChord(401, 'z', 4, 40.6), "latch released: a chord without shift is refused");

            Assert.IsTrue(_rt.Down(41, FunctionKey.Space, 5, 41.0));
            Assert.IsTrue(_rt.Cancel(5, CancelReason.TrackingLoss, 41.5));
            Assert.IsFalse(_rt.IsHeld(5));
            Assert.IsTrue(_rt.Down(42, FunctionKey.Space, 5, 41.6), "thumb slot was released by the cancel");
        }

        [Test]
        public void Rework6_StaleOrInvalidCancels_AreHarmlessNoOps()
        {
            Assert.IsFalse(_rt.Cancel(0, CancelReason.TrackingLoss, 1.0), "cancelling an idle actor");
            Assert.IsTrue(_rt.Down(50, FunctionKey.Enter, 0, 1.0));
            Assert.IsFalse(_rt.Cancel(-1, CancelReason.TrackingLoss, 1.1), "out-of-range actor");
            Assert.IsFalse(_rt.Cancel(0, (CancelReason)99, 1.2), "unknown reason");
            Assert.IsFalse(_rt.Cancel(0, CancelReason.TrackingLoss, 0.9), "backward cancel time");
            Assert.IsTrue(_rt.IsHeld(0), "the hold survived every refused cancel");
            Assert.AreEqual(0, _rt.CancelledCount);
            Assert.IsTrue(_rt.Cancel(0, CancelReason.SourceSwitch, 1.3), "a valid cancel still lands");
        }

        // ------------------------------------------------------------------
        // Rework 7 (hour review v20): the event LEDGER — original-key,
        // correction and final-text are recorded as separate, auditable
        // fields. The PLANNED-FREEZE spec placeholders are a codex-only
        // version-task-spec action and are called out in the receipt.
        // ------------------------------------------------------------------

        [Test]
        public void R7_ChordLedger_SeparatesOriginalKeyFromFinalCharacter()
        {
            Assert.IsTrue(_rt.Down(1, FunctionKey.Shift, 0, 1.0));
            Assert.IsTrue(_rt.TypeChord(2, 'z', 1, 1.1));

            FunctionKeyEvent chord = _rt.Events[_rt.Events.Count - 1];
            Assert.AreEqual('z', chord.OriginalKey, "the UNshifted intent is recorded");
            Assert.AreEqual('Z', chord.Character, "the final character is recorded separately");

            // ApplyChord consistency: original + latch = final.
            Assert.AreEqual(_rt.ApplyChord(chord.OriginalKey), chord.Character);
        }

        [Test]
        public void R7_BackspaceLedger_CarriesBeforeAfterTextAndDeletedChar()
        {
            // Seed "AB " via two chords + a space, then one Backspace.
            Assert.IsTrue(_rt.Down(10, FunctionKey.Shift, 0, 1.0));
            Assert.IsTrue(_rt.TypeChord(11, 'a', 1, 1.1));
            Assert.IsTrue(_rt.TypeChord(12, 'b', 2, 1.2));
            Assert.IsTrue(_rt.Up(10, FunctionKey.Shift, 0, 1.3));
            Assert.IsTrue(_rt.Down(13, FunctionKey.Space, 3, 1.4));
            Assert.IsTrue(_rt.Up(13, FunctionKey.Space, 3, 1.5));
            Assert.AreEqual("AB ", _rt.Text);

            Assert.IsTrue(_rt.Down(14, FunctionKey.Backspace, 4, 1.6));
            FunctionKeyEvent del = _rt.Events[_rt.Events.Count - 1];
            Assert.AreEqual("AB ", del.TextBefore, "correction linkage: full before text");
            Assert.AreEqual("AB", del.TextAfter, "final-text record: full after text");
            Assert.AreEqual(' ', del.Character, "the deleted character is the correction target");
            Assert.AreEqual("AB", _rt.Text, "the buffer itself matches the after record");

            // Auto-repeat deletions carry the same ledger shape: release
            // the first Backspace hold, then press again — the Down itself
            // deletes one character immediately ("AB" -> "A").
            Assert.IsTrue(_rt.Up(14, FunctionKey.Backspace, 4, 1.9));
            Assert.IsTrue(_rt.Down(15, FunctionKey.Backspace, 4, 2.0));
            Assert.AreEqual("A", _rt.Text);
            _rt.HoldSeconds = 0.1;
            _rt.RepeatSeconds = 0.1;
            Assert.AreEqual(1, _rt.Tick(2.11), "long-press fires the first repeat deletion");
            FunctionKeyEvent rep = _rt.Events[_rt.Events.Count - 1];
            Assert.AreEqual(FunctionKeyEventKind.LongPressFired, rep.Kind,
                "the first due firing is the long-press one-shot");
            Assert.AreEqual("A", rep.TextBefore);
            Assert.AreEqual("", rep.TextAfter);
            Assert.AreEqual('A', rep.Character);

            // Seed one more character so the NEXT due firing is a true
            // AutoRepeat with the same ledger shape.
            Assert.IsTrue(_rt.Down(16, FunctionKey.Space, 5, 2.15));
            Assert.IsTrue(_rt.Up(16, FunctionKey.Space, 5, 2.16));
            Assert.AreEqual(1, _rt.Tick(2.22), "auto-repeat fires next");
            FunctionKeyEvent rep2 = _rt.Events[_rt.Events.Count - 1];
            Assert.AreEqual(FunctionKeyEventKind.AutoRepeat, rep2.Kind);
            Assert.AreEqual(" ", rep2.TextBefore);
            Assert.AreEqual("", rep2.TextAfter);
            Assert.AreEqual(' ', rep2.Character);
        }

        [Test]
        public void R7_SpaceLedger_RecordsOriginalAndFinalAsSpace()
        {
            Assert.IsTrue(_rt.Down(20, FunctionKey.Space, 0, 1.0));
            FunctionKeyEvent space = _rt.Events[_rt.Events.Count - 1];
            Assert.AreEqual(' ', space.OriginalKey);
            Assert.AreEqual(' ', space.Character);
            Assert.IsNull(space.TextBefore, "non-Backspace events carry no correction snapshot");
            Assert.IsNull(space.TextAfter);

            // Enter/Shift carry no original key at all.
            Assert.IsTrue(_rt.Down(21, FunctionKey.Enter, 1, 1.1));
            Assert.AreEqual(' ', _rt.Events[_rt.Events.Count - 1].OriginalKey);
        }
    }
}
