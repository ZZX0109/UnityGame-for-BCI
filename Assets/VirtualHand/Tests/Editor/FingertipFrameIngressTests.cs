using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-106 rework 3: the frame-to-ingress bridge. Codex acceptance
    /// gaps covered here: (1) canonical per-finger frames with distal joint
    /// ids 6/11/16/21/26, validity and provenance are actually consumed;
    /// (2) the accepted KeyboardContactIngress and the H12-103 function-key
    /// layer are the real consumers (typed text and counters move);
    /// (3) function keys (Space) are reachable through the same ten-fingertip
    /// path; plus epoch switching, provenance refusal and hysteresis.
    /// </summary>
    public class FingertipFrameIngressTests
    {
        FingertipFrameIngress _ingress;
        GameObject _boardGo;
        Transform _board;

        [SetUp]
        public void SetUp()
        {
            _boardGo = new GameObject("board");
            _board = _boardGo.transform;
            _ingress = _boardGo.AddComponent<FingertipFrameIngress>();
            _ingress.board = _board;
            _ingress.EnterMeters = 0.004f;
            _ingress.ExitMeters = 0.008f;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_boardGo);
        }

        /// <summary>A minimal valid frame: provenance declared, 27 slots, all valid.</summary>
        /// <summary>
        /// R7: a frame must carry ALL ten tips valid (invalidity is contact
        /// loss for live holds) - the operated tip at the given world point,
        /// the other nine parked safely above the exit plane.
        /// </summary>
        private static HandTrackingFrame FrameWith(SeatedHandSide side, double timestamp,
            FingertipIdentity.Kind opKind, Vector3 world,
            FingertipIdentity.Kind? pinnedKind = null, Vector3 pinnedWorld = default)
        {
            var f = Frame(side, timestamp);
            for (int k = 0; k < 5; k++)
            {
                var kind = (FingertipIdentity.Kind)k;
                if (kind == opKind)
                    SetTip(ref f, kind, world);
                else if (pinnedKind.HasValue && kind == pinnedKind.Value)
                    SetTip(ref f, kind, pinnedWorld); // R7: a held slot stays HELD
                else
                    SetTip(ref f, kind, new Vector3(0f, 0.05f, -0.05f)); // safe hover
            }
            return f;
        }

        private static HandTrackingFrame Frame(SeatedHandSide side, double timestamp)
        {
            return new HandTrackingFrame
            {
                timestamp = timestamp,
                side = side,
                inputSource = "test-source",
                validityWindow = 1.0,
                jointPoses = new Pose[(int)TrackedJoint.JointCount],
                jointValidity = new bool[(int)TrackedJoint.JointCount],
            };
        }

        private static void SetTip(ref HandTrackingFrame frame, FingertipIdentity.Kind kind, Vector3 world)
        {
            int slot = FingertipFrameIngress.DistalJointSlot(kind);
            frame.jointPoses[slot] = new Pose(world, Quaternion.identity);
            frame.jointValidity[slot] = true;
        }

        /// <summary>World point at a synthetic seam key (function-key row extends the board by code).</summary>
        private static Vector3 FunctionKeyPointUnused(char seamKey, float height)
        {
            // '1'/'2'/'3' sit on the frozen grid via VirtualKeyboardGeometry.Rows
            // only for A-Z; the function-key test points are placed by the
            // test itself on the plane (row 0 prefix positions are letters),
            // so we park them at explicit plane coordinates instead.
            float x = seamKey == '1' ? 0.001f : seamKey == '2' ? 0.192f : 0.383f;
            return new Vector3(x, height, -0.005f);
        }

        /// <summary>World point above/at/below the board plane at a letter key (board at origin).</summary>
        private static Vector3 Above(char key, float height)
        {
            Vector2 c = KeyboardLab.KeyCenterMeters(key);
            return new Vector3(c.x, height, c.y);
        }

        [Test]
        public void LetterPress_TypeThroughTheAcceptedIngress()
        {
            var f = Frame(SeatedHandSide.Right, 10.0);
            SetTip(ref f, FingertipIdentity.Kind.Index, Above('J', -0.005f)); // 10 mm below the plane
            Assert.IsTrue(_ingress.SubmitFrame(f));

            var tip = FingertipIdentity.Right(FingertipIdentity.Kind.Index);
            Assert.IsTrue(_ingress.IsHeld(tip), "a deep tip opens an episode");
            Assert.AreEqual("j", _ingress.Text, "R8 final text: the letter lands lowercase without the Shift latch");

            // Hysteresis: inside the dead band the hold stays.
            var f2 = Frame(SeatedHandSide.Right, 10.1);
            SetTip(ref f2, FingertipIdentity.Kind.Index, Above('J', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f2));
            Assert.IsTrue(_ingress.IsHeld(tip), "between Enter and Exit the hold survives");

            // Above the exit line: the episode closes.
            var f3 = Frame(SeatedHandSide.Right, 10.2);
            SetTip(ref f3, FingertipIdentity.Kind.Index, Above('J', +0.020f));
            Assert.IsTrue(_ingress.SubmitFrame(f3));
            Assert.IsFalse(_ingress.IsHeld(tip));
        }

        [Test]
        public void ThumbSpace_GoesThroughTheFunctionKeyLayer()
        {
            var f = Frame(SeatedHandSide.Left, 20.0);
            SetTip(ref f, FingertipIdentity.Kind.Thumb, Above('A', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f));

            var tip = FingertipIdentity.Left(FingertipIdentity.Kind.Thumb);
            Assert.IsTrue(_ingress.IsHeld(tip));
            Assert.AreEqual(" ", _ingress.Text, "space landed through the accepted thumb channel");

            var f2 = Frame(SeatedHandSide.Left, 20.5);
            SetTip(ref f2, FingertipIdentity.Kind.Thumb, Above('A', +0.020f));
            Assert.IsTrue(_ingress.SubmitFrame(f2));
            Assert.IsFalse(_ingress.IsHeld(tip));

            // Re-press appends a second space (episode ids never reused).
            var f3 = Frame(SeatedHandSide.Left, 21.0);
            SetTip(ref f3, FingertipIdentity.Kind.Thumb, Above('A', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f3));
            Assert.AreEqual("  ", _ingress.Text);
        }

        [Test]
        public void InvalidMidEpisode_TypedCancel_ReleasesWithoutTerminal()
        {
            var f = Frame(SeatedHandSide.Right, 30.0);
            SetTip(ref f, FingertipIdentity.Kind.Middle, Above('K', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f));
            var tip = FingertipIdentity.Right(FingertipIdentity.Kind.Middle);
            Assert.IsTrue(_ingress.IsHeld(tip));

            // The contact is lost: validity drops mid-episode.
            var f2 = Frame(SeatedHandSide.Right, 30.1);
            int slot = FingertipFrameIngress.DistalJointSlot(FingertipIdentity.Kind.Middle);
            f2.jointPoses[slot] = new Pose(Above('K', -0.005f), Quaternion.identity);
            f2.jointValidity[slot] = false;
            Assert.IsTrue(_ingress.SubmitFrame(f2));

            Assert.IsFalse(_ingress.IsHeld(tip), "the lost contact released the hold");
            Assert.AreEqual(1, _ingress.BridgeCancelledCount, "the cancel path is the typed one");
        }

        [Test]
        public void ProvenanceAndShape_Gates_RefuseFramesWholesale()
        {
            var noSource = Frame(SeatedHandSide.Right, 40.0);
            noSource.inputSource = null;
            SetTip(ref noSource, FingertipIdentity.Kind.Index, Above('F', -0.005f));
            Assert.IsFalse(_ingress.SubmitFrame(noSource));

            var noWindow = Frame(SeatedHandSide.Right, 40.1);
            noWindow.validityWindow = 0;
            Assert.IsFalse(_ingress.SubmitFrame(noWindow));

            var noSide = Frame(SeatedHandSide.Unspecified, 40.2);
            Assert.IsFalse(_ingress.SubmitFrame(noSide));

            var shortFrame = Frame(SeatedHandSide.Right, 40.3);
            shortFrame.jointPoses = new Pose[5];
            shortFrame.jointValidity = new bool[5];
            Assert.IsFalse(_ingress.SubmitFrame(shortFrame));

            Assert.AreEqual(4, _ingress.RefusedFrameCount);
            Assert.AreEqual("", _ingress.Text, "nothing typed through refused frames");
        }

        [Test]
        public void SourceSwitch_CancelsLiveEpisodes_NeverLeaksAcrossEpochs()
        {
            var f = Frame(SeatedHandSide.Right, 50.0);
            f.sourceSwitchReason = "device-A";
            SetTip(ref f, FingertipIdentity.Kind.Index, Above('F', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f));
            var tip = FingertipIdentity.Right(FingertipIdentity.Kind.Index);
            Assert.IsTrue(_ingress.IsHeld(tip));
            Assert.AreEqual("device-A", _ingress.CurrentEpochId);

            // The same source continues: the hold survives.
            var f2 = Frame(SeatedHandSide.Right, 50.1);
            f2.sourceSwitchReason = "device-A";
            SetTip(ref f2, FingertipIdentity.Kind.Index, Above('F', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f2));
            Assert.IsTrue(_ingress.IsHeld(tip), "a same-epoch frame does not cancel holds");

            // A new source: every live episode is a typed cancel.
            var f3 = Frame(SeatedHandSide.Right, 50.2);
            f3.sourceSwitchReason = "replay-B";
            SetTip(ref f3, FingertipIdentity.Kind.Ring, Above('O', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f3));
            Assert.IsFalse(_ingress.IsHeld(tip), "holds never leak across a source switch");
            Assert.AreEqual("replay-B", _ingress.CurrentEpochId);
            Assert.AreEqual(1, _ingress.BridgeCancelledCount, "the epoch switch cancelled the hold");
        }

        [Test]
        public void TenFingers_IndependentEpisodes_ThroughTheRealFrames()
        {
            // All ten tips deep: 8 letters + 2 thumb spaces.
            var f = Frame(SeatedHandSide.Left, 60.0);
            // kind order Thumb, Index, Middle, Ring, Pinky — the thumb probes
            // the Q slot but types SPACE (its identity, not the key below it).
            char[] left = { 'Q', 'A', 'Z', 'W', 'S' };
            for (int k = 0; k < 5; k++)
            {
                SetTip(ref f, (FingertipIdentity.Kind)k, Above(left[k], -0.005f));
            }
            Assert.IsTrue(_ingress.SubmitFrame(f));

            var fr = Frame(SeatedHandSide.Right, 60.05);
            char[] right = { 'J', 'K', 'M', 'U', 'I' };
            for (int k = 0; k < 5; k++)
            {
                SetTip(ref fr, (FingertipIdentity.Kind)k, Above(right[k], -0.005f));
            }
            Assert.IsTrue(_ingress.SubmitFrame(fr));

            Assert.AreEqual(" azws kmui", _ingress.Text,
                "thumbs typed their spaces by identity; the eight letter tips typed letters");
        }



        // ------------------------------------------------------------------
        // Rework 4 (Codex review 2026-12-04 latest-five): board gate order,
        // real hysteresis, function-key path, staleness clock
        // ------------------------------------------------------------------

        [Test]
        public void Rework4_UnconfiguredBoard_IsATypedRefusal_NotAnNRE()
        {
            var unboarded = new GameObject("no-board");
            var bare = unboarded.AddComponent<FingertipFrameIngress>(); // board left null
            try
            {
                var f = Frame(SeatedHandSide.Right, 5.0);
                SetTip(ref f, FingertipIdentity.Kind.Index, Above('J', -0.005f));
                Assert.IsFalse(bare.SubmitFrame(f), "an unconfigured board is a typed refusal");
                Assert.AreEqual(1, bare.RefusedFrameCount);
                Assert.AreEqual("", bare.Text);
            }
            finally
            {
                Object.DestroyImmediate(unboarded);
            }
        }

        [Test]
        public void Rework4_Hysteresis_IsReal_EnterBelowExitAbove()
        {
            var tip = FingertipIdentity.Right(FingertipIdentity.Kind.Index);
            _ingress.EnterMeters = 0.004f;
            _ingress.ExitMeters = 0.008f;

            // 5 mm below: past the enter line -> episode opens.
            var down = Frame(SeatedHandSide.Right, 70.0);
            SetTip(ref down, FingertipIdentity.Kind.Index, Above('J', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(down));
            Assert.IsTrue(_ingress.IsHeld(tip), "5 mm >= EnterMeters(4 mm) fires the Down");

            // 2 mm below: inside the dead band -> the hold SURVIVES.
            var band = Frame(SeatedHandSide.Right, 70.1);
            SetTip(ref band, FingertipIdentity.Kind.Index, Above('J', -0.002f));
            Assert.IsTrue(_ingress.SubmitFrame(band));
            Assert.IsTrue(_ingress.IsHeld(tip), "the dead band holds");

            // 2 mm ABOVE the plane: still not past the exit line -> holds.
            var above = Frame(SeatedHandSide.Right, 70.2);
            SetTip(ref above, FingertipIdentity.Kind.Index, Above('J', +0.002f));
            Assert.IsTrue(_ingress.SubmitFrame(above));
            Assert.IsTrue(_ingress.IsHeld(tip), "2 mm above < ExitMeters(8 mm): held");

            // 10 mm above: past the exit line -> the episode releases.
            var up = Frame(SeatedHandSide.Right, 70.3);
            SetTip(ref up, FingertipIdentity.Kind.Index, Above('J', +0.010f));
            Assert.IsTrue(_ingress.SubmitFrame(up));
            Assert.IsFalse(_ingress.IsHeld(tip), "10 mm > ExitMeters releases the hold");
        }

        [Test]
        public void Rework5_LetterKeysAreNeverHijackedByFunctionKeys()
        {
            // Rework 5 review: X/C/V previously hijacked letter entry. They
            // must type as ordinary letters now.
            var tip = FingertipIdentity.Right(FingertipIdentity.Kind.Index);
            var f = Frame(SeatedHandSide.Right, 80.0);
            SetTip(ref f, FingertipIdentity.Kind.Index, Above('X', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f));
            Assert.AreEqual("x", _ingress.Text, "R8 final text: X types lowercase (not a function key)");
            var up = Frame(SeatedHandSide.Right, 80.1);
            SetTip(ref up, FingertipIdentity.Kind.Index, Above('X', +0.010f));
            Assert.IsTrue(_ingress.SubmitFrame(up));

            var f2 = Frame(SeatedHandSide.Right, 80.2);
            SetTip(ref f2, FingertipIdentity.Kind.Index, Above('C', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f2));
            Assert.AreEqual("xc", _ingress.Text, "R8 final text: X/C type lowercase letters");
            var up2 = Frame(SeatedHandSide.Right, 80.3);
            SetTip(ref up2, FingertipIdentity.Kind.Index, Above('C', +0.010f));
            Assert.IsTrue(_ingress.SubmitFrame(up2));

            var f3 = Frame(SeatedHandSide.Right, 80.4);
            SetTip(ref f3, FingertipIdentity.Kind.Index, Above('V', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f3));
            Assert.AreEqual("xcv", _ingress.Text, "R8 final text: X/C/V all type lowercase letters");
            Assert.AreEqual(3, _ingress.LetterIngress.ConfirmedCount);
        }

        [Test]
        public void Rework4_StaleFrames_AreRefusedByTheConsumptionClock()
        {
            double now = 100.0;
            _ingress.SetConsumerClockForTest(() => now);

            var f = Frame(SeatedHandSide.Right, 95.0); // timestamp 95, window 1 -> stale at 96
            SetTip(ref f, FingertipIdentity.Kind.Index, Above('J', -0.005f));
            Assert.IsFalse(_ingress.SubmitFrame(f), "95 + 1 < 100: a stale replay cannot press keys");
            Assert.AreEqual(1, _ingress.RefusedFrameCount);
            Assert.AreEqual("", _ingress.Text);

            now = 95.5; // inside the window
            Assert.IsTrue(_ingress.SubmitFrame(f), "the same frame is consumable while fresh");
            Assert.IsTrue(_ingress.IsHeld(FingertipIdentity.Right(FingertipIdentity.Kind.Index)));
        }

        // ------------------------------------------------------------------
        // Rework 7 (hour review v21): the accepted H12-103 layer is
        // integrated as a PRODUCTION CONSUMER — dedicated function-key
        // slots right of the letter field route to GLMH12103Runtime
        // (Backspace/Enter/Shift + repeat), while every letter press stays
        // with the accepted letter ingress.
        // ------------------------------------------------------------------

        /// <summary>Board-local point (m) on a function-key slot: 0=Backspace, 1=Enter, 2=Shift.</summary>
        private static Vector3 FnSlot(int row, float height, int offsetSlots = 0)
        {
            double uUM = FingertipFrameIngress.LetterFieldRightUM
                + FingertipFrameIngress.FunctionKeyMarginUM
                + offsetSlots * FingertipFrameIngress.FunctionKeySlotUM;
            // Slot centre in metres: + half a slot (u) / half a pitch (v).
            double uM = uUM * 1e-6 + 0.0085;
            double vM = row * 0.019 + 0.0095;
            return new Vector3((float)uM, height, (float)vM);
        }

        [Test]
        public void R7_FunctionKeySlot_RoutesToTheAcceptedRuntime()
        {
            // Seed one character INTO THE RUNTIME LEDGER via a Shift chord
            // (Shift slot hold + letter press), then delete it via the
            // Backspace slot — all through the accepted H12-103 runtime.
            var shift = FrameWith(SeatedHandSide.Right, 9.8,
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(shift));

            var letter = FrameWith(SeatedHandSide.Right, 9.85,
                FingertipIdentity.Kind.Pinky, Above('J', -0.005f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(letter));
            Assert.AreEqual("J", _ingress.FunctionKeys.Text,
                "the chord landed in the runtime ledger");

            var letterUp = FrameWith(SeatedHandSide.Right, 9.87,
                FingertipIdentity.Kind.Pinky, Above('J', +0.020f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(letterUp));

            var f = FrameWith(SeatedHandSide.Right, 10.0,
                FingertipIdentity.Kind.Index, FnSlot(0, -0.005f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f)); // Backspace slot
            Assert.IsTrue(_ingress.SubmitFrame(f));

            var tip = FingertipIdentity.Right(FingertipIdentity.Kind.Index);
            Assert.IsTrue(_ingress.IsHeld(tip), "the slot press opens an episode");
            Assert.AreEqual(3, _ingress.FunctionKeys.ConfirmedCount,
                "Shift hold + chord + Backspace: three runtime confirmations");
            Assert.AreEqual("", _ingress.FunctionKeys.Text,
                "the Backspace deleted the seeded chord character");
            Assert.AreEqual("", _ingress.Text,
                "R8: the PUBLIC final text is coherent - the chord J is gone after Backspace");

            var f2 = FrameWith(SeatedHandSide.Right, 10.2,
                FingertipIdentity.Kind.Index, FnSlot(0, +0.020f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(f2));
            Assert.IsFalse(_ingress.IsHeld(tip), "the release closed the function-key episode");
        }

        [Test]
        public void R7_ShiftThenLetter_ChordsThroughTheTwoConsumers()
        {
            // Hold SHIFT on its slot (right middle-finger row).
            var shift = FrameWith(SeatedHandSide.Right, 10.0,
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(shift));
            Assert.IsTrue(_ingress.FunctionKeys.IsShiftHeld, "the slot held the Shift latch");
            Assert.IsTrue(_ingress.IsHeld(FingertipIdentity.Right(FingertipIdentity.Kind.Middle)),
                "the Shift episode stays open while the tip is on the slot");

            // Another fingertip presses L on the letter field: the chord
            // must surface the SHIFTED character through the ledger.
            var letter = FrameWith(SeatedHandSide.Right, 10.1,
                FingertipIdentity.Kind.Index, Above('L', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(letter));
            Assert.AreEqual("L", _ingress.Text, "R8: the PUBLIC final text shows the SHIFTED character");

            // The ledger separates original intent from the final char.
            var events = _ingress.FunctionKeys.Events;
            Assert.Greater(events.Count, 0);
            bool chordSeen = false;
            foreach (var e in events)
                if (e.OriginalKey == 'L' && e.Character == 'L')
                    chordSeen = true;
            Assert.IsTrue(chordSeen, "the event ledger carries original-key/final-char separately");

            // Release the Shift: the latch drops, letters return to lowercase.
            var up = FrameWith(SeatedHandSide.Right, 10.3,
                FingertipIdentity.Kind.Middle, FnSlot(2, +0.020f));
            Assert.IsTrue(_ingress.SubmitFrame(up));
            Assert.IsFalse(_ingress.FunctionKeys.IsShiftHeld);
        }

        [Test]
        public void R8_PublicFinalText_ReflectsShiftAndBackspace_Coherently()
        {
            // Shift slot hold + chord L: public text gains the shifted 'L'.
            var shift = FrameWith(SeatedHandSide.Right, 10.0,
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(shift));
            var letter = FrameWith(SeatedHandSide.Right, 10.1,
                FingertipIdentity.Kind.Pinky, Above('L', -0.005f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(letter));
            Assert.AreEqual("L", _ingress.Text, "shifted final char in the public text");

            var letterUp = FrameWith(SeatedHandSide.Right, 10.2,
                FingertipIdentity.Kind.Pinky, Above('L', +0.020f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(letterUp));

            // Backspace slot: the public text shortens - one coherent view.
            var bs = FrameWith(SeatedHandSide.Right, 10.3,
                FingertipIdentity.Kind.Index, FnSlot(0, -0.005f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(bs));
            Assert.AreEqual("", _ingress.Text, "the deletion reached the PUBLIC final text");

            // Release the Shift, then a lowercase letter afterwards.
            var shiftUp = FrameWith(SeatedHandSide.Right, 10.4,
                FingertipIdentity.Kind.Middle, FnSlot(2, +0.020f));
            Assert.IsTrue(_ingress.SubmitFrame(shiftUp));
            var low = FrameWith(SeatedHandSide.Right, 10.5,
                FingertipIdentity.Kind.Pinky, Above('K', -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(low));
            Assert.AreEqual("k", _ingress.Text, "post-release letters type lowercase");
        }

        [Test]
        public void R9_LongPressRepeats_UpdateThePublicFinalText()
        {
            // Seed "ab" through the chord ledger (Shift slot + two letters).
            var shift = FrameWith(SeatedHandSide.Right, 9.8,
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(shift));
            var l1 = FrameWith(SeatedHandSide.Right, 9.85,
                FingertipIdentity.Kind.Pinky, Above('A', -0.005f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(l1));
            var l2 = FrameWith(SeatedHandSide.Right, 9.87,
                FingertipIdentity.Kind.Ring, Above('S', -0.005f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(l2));
            Assert.AreEqual("AS", _ingress.Text, "two chord finals in the public text (shifted)");

            // A Backspace slot press deletes one character IMMEDIATELY, and
            // the held long-press repeats keep deleting through the bridge
            // tick — the public text must track every repeat.
            var bs = FrameWith(SeatedHandSide.Right, 10.0,
                FingertipIdentity.Kind.Index, FnSlot(0, -0.005f),
                FingertipIdentity.Kind.Middle, FnSlot(2, -0.005f));
            Assert.IsTrue(_ingress.SubmitFrame(bs));
            Assert.AreEqual("A", _ingress.Text, "the tap deletion reached the public text");

            _ingress.FunctionKeys.HoldSeconds = 0.1;
            _ingress.FunctionKeys.RepeatSeconds = 0.1;
            Assert.GreaterOrEqual(_ingress.TickFunctionKeys(10.2), 1,
                "the first repeat fires through the bridge (the pinned Shift one-shot may also fire)");
            Assert.AreEqual("", _ingress.Text, "R9: the repeat deletion reached the PUBLIC text");

            // No text left: further repeats delete nothing (typed misses).
            Assert.AreEqual(0, _ingress.TickFunctionKeys(10.4));
            Assert.AreEqual("", _ingress.Text);
        }

        [Test]
        public void R7_FunctionKeysTick_DrivesLongPressRepeat_ThroughTheBridge()
        {
            // Press Enter on its slot (an action key, no buffer dependency).
            var f = FrameWith(SeatedHandSide.Right, 10.0,
                FingertipIdentity.Kind.Index, FnSlot(1, -0.005f)); // Enter slot
            Assert.IsTrue(_ingress.SubmitFrame(f));
            Assert.AreEqual(1, _ingress.FunctionKeys.EnterConfirmedCount,
                "the accepted runtime confirmed the Enter action");

            // The hold survives between the frames; the repeat clock is
            // drivable through the bridge (a one-shot long-press for Enter).
            var hold = FrameWith(SeatedHandSide.Right, 10.05,
                FingertipIdentity.Kind.Index, FnSlot(1, -0.004f));
            Assert.IsTrue(_ingress.SubmitFrame(hold));
            _ingress.FunctionKeys.HoldSeconds = 0.1;
            Assert.AreEqual(1, _ingress.TickFunctionKeys(10.2),
                "the bridge drives the accepted runtime's repeat clock");
            Assert.AreEqual(0, _ingress.TickFunctionKeys(10.25), "one-shot: no auto-repeat for Enter");
        }

        [Test]
        public void R7_FunctionKeyGeometry_RejectsLetterFieldAndGap()
        {
            // A letter-field point is NOT a function key.
            Vector2 c = KeyboardLab.KeyCenterMeters('A');
            Assert.IsNull(FingertipFrameIngress.FunctionKeyAt(new Vector3(c.x, 0f, c.y)));
            // The gap band between the letter field and the slots is no key.
            double edge = FingertipFrameIngress.LetterFieldRightUM + 0.5e-6;
            Assert.IsNull(FingertipFrameIngress.FunctionKeyAt(
                new Vector3((float)(edge * 1e-6), 0f, 0.0095f)));
            // Above the slab is refused by the shared n-contract.
            Assert.IsNull(FingertipFrameIngress.FunctionKeyAt(
                new Vector3((float)((FingertipFrameIngress.LetterFieldRightUM + 1e-6) * 1e-6), 0.01f, 0.0095f)));
            // The slot centre IS a key: row 1 = Enter.
            var k = FingertipFrameIngress.FunctionKeyAt(FnSlot(1, 0f));
            Assert.IsTrue(k.HasValue && k.Value == FunctionKey.Enter);
        }
    }
}
