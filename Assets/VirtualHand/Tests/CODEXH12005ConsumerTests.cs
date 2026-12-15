using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Interaction;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    [TestFixture]
    [Category("CODEXH12005")]
    public sealed class CODEXH12005ConsumerTests
    {
        [Test]
        public void PianoLayoutSupportsConfigurableKeyCountAndMidiRange()
        {
            Dictionary<int, string> octave = VirtualPianoLabDriver.DefaultKeyMap(12, 60);
            Assert.That(octave.Count, Is.EqualTo(12));
            Assert.That(octave[2000], Is.EqualTo("C4"));
            Assert.That(octave[2011], Is.EqualTo("B4"));

            Dictionary<int, string> customRange = VirtualPianoLabDriver.DefaultKeyMap(37, 57);
            Assert.That(customRange.Count, Is.EqualTo(37));
            Assert.That(customRange[2000], Is.EqualTo("A3"));
            Assert.That(customRange[2036], Is.EqualTo("A6"));

            Dictionary<int, string> fullRange = VirtualPianoLabDriver.DefaultKeyMap(88, 21);
            Assert.That(fullRange.Count, Is.EqualTo(88));
            Assert.That(fullRange[2000], Is.EqualTo("A0"));
            Assert.That(fullRange[2087], Is.EqualTo("C8"));
            Dictionary<int, string> lowestRange = VirtualPianoLabDriver.DefaultKeyMap(12, 0);
            Assert.That(lowestRange[2000], Is.EqualTo("C-1"));
            Assert.That(lowestRange[2011], Is.EqualTo("B-1"));

            MethodInfo frequencyOf = typeof(PianoLabSceneDriver).GetMethod("FrequencyOf",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(frequencyOf, Is.Not.Null);
            double cMinusOne = (double)frequencyOf.Invoke(null, new object[] { "C-1" });
            Assert.That(cMinusOne, Is.EqualTo(440d * System.Math.Pow(2d, -69d / 12d))
                .Within(1e-9d));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => VirtualPianoLabDriver.DefaultKeyMap(89, 21));
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => VirtualPianoLabDriver.DefaultKeyMap(12, 120));

            var pianoObject = new GameObject("CODEXH12005_ConfiguredPianoConsumerTest");
            pianoObject.SetActive(false);
            try
            {
                foreach (KeyValuePair<int, string> entry in octave)
                {
                    var key = new GameObject("Key_" + entry.Value + "_" + entry.Key);
                    key.transform.SetParent(pianoObject.transform, false);
                }
                PianoLabSceneDriver sceneDriver = pianoObject.AddComponent<PianoLabSceneDriver>();
                sceneDriver.keysRoot = pianoObject.transform;
                pianoObject.SetActive(true);
                sceneDriver.Initialize();
                Assert.That(sceneDriver.KeyMap.Count, Is.EqualTo(12));
                Assert.That(sceneDriver.KeyMap[2000], Is.EqualTo("C4"));
                Assert.That(sceneDriver.KeyMap[2011], Is.EqualTo("B4"));
            }
            finally
            {
                Object.DestroyImmediate(pianoObject);
            }
        }

        [Test]
        public void TenFingerBridgeSupportsShiftEnterSpaceAndBackspaceRepeat()
        {
            var root = new GameObject("CODEXH12005_KeyboardConsumerTest");
            var board = new GameObject("Board");
            try
            {
                FingertipFrameIngress ingress = root.AddComponent<FingertipFrameIngress>();
                ingress.board = board.transform;
                DexterousInputLabBridge bridge = root.AddComponent<DexterousInputLabBridge>();
                bridge.board = board.transform;
                bridge.frameIngress = ingress;
                bridge.holdSeconds = 0.10d;
                bridge.repeatSeconds = 0.05d;

                KeyboardTargetDescriptor shift = Function(1033, "Shift", FunctionKey.Shift);
                KeyboardTargetDescriptor a = new KeyboardTargetDescriptor
                {
                    ObjectId = 1001,
                    Label = "A",
                    Kind = KeyboardTargetKind.Letter,
                    Letter = 'A',
                };
                KeyboardTargetDescriptor enter = Function(1032, "Enter", FunctionKey.Enter);
                KeyboardTargetDescriptor space = new KeyboardTargetDescriptor
                {
                    ObjectId = 1030,
                    Label = "Space",
                    Kind = KeyboardTargetKind.Space,
                    Function = FunctionKey.Space,
                };
                KeyboardTargetDescriptor backspace = Function(1031, "Backspace", FunctionKey.Backspace);

                Send(bridge, 1, 1.00d, FingerContactEventType.Down,
                    FingerContactHand.Left, FingerContactFinger.Thumb, shift,
                    Vector3.zero);
                Assert.That(bridge.IsShiftHeld, Is.True);
                Send(bridge, 2, 1.01d, FingerContactEventType.Down,
                    FingerContactHand.Right, FingerContactFinger.Little, a,
                    LetterPoint(board.transform, 'A'));
                Assert.That(bridge.Text, Is.EqualTo("A"));
                Send(bridge, 3, 1.02d, FingerContactEventType.Up,
                    FingerContactHand.Right, FingerContactFinger.Little, a,
                    LetterPoint(board.transform, 'A'));
                Send(bridge, 4, 1.03d, FingerContactEventType.Up,
                    FingerContactHand.Left, FingerContactFinger.Thumb, shift,
                    Vector3.zero);

                Send(bridge, 5, 1.04d, FingerContactEventType.Down,
                    FingerContactHand.Right, FingerContactFinger.Thumb, enter,
                    Vector3.zero);
                Assert.That(bridge.Text, Is.EqualTo("A\n"));
                Send(bridge, 6, 1.05d, FingerContactEventType.Up,
                    FingerContactHand.Right, FingerContactFinger.Thumb, enter,
                    Vector3.zero);

                Send(bridge, 7, 1.06d, FingerContactEventType.Down,
                    FingerContactHand.Left, FingerContactFinger.Thumb, space,
                    Vector3.zero);
                Assert.That(bridge.Text, Is.EqualTo("A\n "));
                Send(bridge, 8, 1.07d, FingerContactEventType.Up,
                    FingerContactHand.Left, FingerContactFinger.Thumb, space,
                    Vector3.zero);

                Send(bridge, 9, 2.00d, FingerContactEventType.Down,
                    FingerContactHand.Right, FingerContactFinger.Index, backspace,
                    Vector3.zero);
                Assert.That(bridge.Text, Is.EqualTo("A\n"));
                Assert.That(bridge.TickFunctionKeys(2.11d, default), Is.GreaterThan(0));
                Assert.That(bridge.TickFunctionKeys(2.17d, default), Is.GreaterThan(0));
                Assert.That(bridge.Text, Is.EqualTo(""));
                Send(bridge, 10, 2.20d, FingerContactEventType.Up,
                    FingerContactHand.Right, FingerContactFinger.Index, backspace,
                    Vector3.zero);

                Assert.That(bridge.AcceptedDownCount, Is.EqualTo(5));
                Assert.That(bridge.ActiveEpisodeCount, Is.Zero);
                Assert.That(bridge.RefusedCount, Is.Zero);
                Assert.That(bridge.FunctionEvents, Is.Not.Empty);
                Assert.That(bridge.ExportTrace("A", bridge.Text, 1.2d), Does.Contain("\"function_events\""));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(board);
            }
        }

        [Test]
        public void KeyboardMetricsUseAppliedActivationsAndCommittedTextDenominators()
        {
            var root = new GameObject("CODEXH12005_KeyboardMetricsTest");
            var board = new GameObject("Board");
            try
            {
                FingertipFrameIngress ingress = root.AddComponent<FingertipFrameIngress>();
                ingress.board = board.transform;
                DexterousInputLabBridge bridge = root.AddComponent<DexterousInputLabBridge>();
                bridge.board = board.transform;
                bridge.frameIngress = ingress;
                bridge.holdSeconds = 0.10d;
                bridge.repeatSeconds = 0.05d;

                KeyboardTargetDescriptor a = Letter('A', 1001);
                KeyboardTargetDescriptor b = Letter('B', 1002);
                KeyboardTargetDescriptor c = Letter('C', 1003);
                KeyboardTargetDescriptor d = Letter('D', 1004);
                KeyboardTargetDescriptor backspace = Function(1031, "Backspace", FunctionKey.Backspace);
                Send(bridge, 1, 1.00d, FingerContactEventType.Down,
                    FingerContactHand.Left, FingerContactFinger.Index, a,
                    LetterPoint(board.transform, 'A'));
                Send(bridge, 2, 1.01d, FingerContactEventType.Up,
                    FingerContactHand.Left, FingerContactFinger.Index, a,
                    LetterPoint(board.transform, 'A'));
                Send(bridge, 3, 1.02d, FingerContactEventType.Down,
                    FingerContactHand.Right, FingerContactFinger.Middle, b,
                    LetterPoint(board.transform, 'B'));
                Send(bridge, 4, 1.03d, FingerContactEventType.Up,
                    FingerContactHand.Right, FingerContactFinger.Middle, b,
                    LetterPoint(board.transform, 'B'));
                Send(bridge, 5, 1.04d, FingerContactEventType.Down,
                    FingerContactHand.Left, FingerContactFinger.Ring, c,
                    LetterPoint(board.transform, 'C'));
                Send(bridge, 6, 1.05d, FingerContactEventType.Up,
                    FingerContactHand.Left, FingerContactFinger.Ring, c,
                    LetterPoint(board.transform, 'C'));
                Send(bridge, 7, 1.06d, FingerContactEventType.Down,
                    FingerContactHand.Right, FingerContactFinger.Little, d,
                    LetterPoint(board.transform, 'D'));
                Send(bridge, 8, 1.07d, FingerContactEventType.Up,
                    FingerContactHand.Right, FingerContactFinger.Little, d,
                    LetterPoint(board.transform, 'D'));
                Send(bridge, 9, 2.00d, FingerContactEventType.Down,
                    FingerContactHand.Right, FingerContactFinger.Index, backspace,
                    Vector3.zero);
                Assert.That(bridge.TickFunctionKeys(2.11d, default), Is.GreaterThan(0));
                Assert.That(bridge.TickFunctionKeys(2.17d, default), Is.GreaterThan(0));
                Send(bridge, 10, 2.20d, FingerContactEventType.Up,
                    FingerContactHand.Right, FingerContactFinger.Index, backspace,
                    Vector3.zero);

                Assert.That(bridge.Text, Is.EqualTo("a"));
                string json = bridge.ExportTrace("a", bridge.Text, 6d);
                Assert.That(json, Does.Contain("\"cer\":0"));
                Assert.That(json, Does.Contain("\"cer_status\":\"available\""));
                Assert.That(json, Does.Contain("\"cer_numerator_edit_distance\":0"));
                Assert.That(json, Does.Contain("\"cer_denominator_reference_characters\":1"));
                Assert.That(json, Does.Contain("\"wpm\":2"));
                Assert.That(json, Does.Contain("\"wpm_denominator_elapsed_seconds\":6"));
                Assert.That(json, Does.Contain("\"kspc\":7"));
                Assert.That(json, Does.Contain("\"kspc_status\":\"available\""));
                Assert.That(json, Does.Contain("\"kspc_numerator_key_activations\":7"));
                Assert.That(json, Does.Contain("\"kspc_denominator_committed_characters\":1"));

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string evidenceDirectory = Path.Combine(projectRoot, "evidence", "CODEX-H12-005");
                Directory.CreateDirectory(evidenceDirectory);
                File.WriteAllText(Path.Combine(evidenceDirectory,
                    "Keyboard-metrics-example.synthetic.json"), json + "\n");
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(board);
            }
        }

        [Test]
        public void KeyboardMetricsExposeTypedUnavailableDenominators()
        {
            var root = new GameObject("CODEXH12005_KeyboardUnavailableMetricsTest");
            try
            {
                DexterousInputLabBridge bridge = root.AddComponent<DexterousInputLabBridge>();
                string missing = bridge.ExportTrace(null, string.Empty, double.NaN);
                Assert.That(missing, Does.Contain("\"cer\":null"));
                Assert.That(missing, Does.Contain("\"cer_status\":\"unavailable_missing_reference\""));
                Assert.That(missing, Does.Contain("\"wpm\":null"));
                Assert.That(missing, Does.Contain("\"wpm_status\":\"unavailable_invalid_clock\""));
                Assert.That(missing, Does.Contain("\"kspc\":null"));
                Assert.That(missing, Does.Contain("\"kspc_status\":\"unavailable_zero_committed_characters\""));
                Assert.That(missing, Does.Contain("\"kspc_numerator_key_activations\":0"));
                Assert.That(missing, Does.Contain("\"kspc_denominator_committed_characters\":0"));

                string empty = bridge.ExportTrace(string.Empty, string.Empty, 0d);
                Assert.That(empty, Does.Contain("\"cer_status\":\"unavailable_empty_reference\""));
                Assert.That(empty, Does.Contain("\"wpm_status\":\"unavailable_nonpositive_clock\""));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void KeyboardRejectsNonFiniteContactAndKeepsExportValidJson()
        {
            var root = new GameObject("CODEXH12005_NonFiniteKeyboardEventTest");
            var board = new GameObject("Board");
            try
            {
                FingertipFrameIngress ingress = root.AddComponent<FingertipFrameIngress>();
                ingress.board = board.transform;
                DexterousInputLabBridge bridge = root.AddComponent<DexterousInputLabBridge>();
                bridge.frameIngress = ingress;
                bridge.board = board.transform;
                var contact = new FingerContactEvent
                {
                    Type = FingerContactEventType.Down,
                    Hand = FingerContactHand.Left,
                    Finger = FingerContactFinger.Index,
                    ObjectId = 1001,
                    Point = new Vector3(float.NaN, 0f, 0f),
                    Normal = Vector3.up,
                    Time = 1d,
                    Sequence = 1,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                };
                var target = Letter('A', 1001);
                bridge.ConsumeHostEvent(contact, target, new FingertipEventContext
                {
                    HasFrameContext = true,
                    Timestamp = 1d,
                    Epoch = 2,
                    Revision = 3,
                    InputSource = "fixture\tinput",
                    PoseControlSource = "fixture_pose",
                    IsMeasured = true,
                });

                Assert.That(bridge.Text, Is.Empty);
                Assert.That(bridge.RefusedCount, Is.EqualTo(1));
                Assert.That(bridge.LastRefusal, Is.EqualTo("non_finite_contact_point"));
                string json = bridge.ExportTrace("r\n\u0001", bridge.Text, double.NaN);
                Assert.That(json, Does.Contain("\"point\":[null,0,0]"));
                Assert.That(json, Does.Contain("\"reference_text\":\"r\\n\\u0001\""));
                Assert.That(json, Does.Contain("\"input_source\":\"fixture\\tinput\""));
                Assert.That(json, Does.Not.Contain("NaN"));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(board);
            }
        }

        [Test]
        public void KeyboardRejectsMalformedAndRepeatedHostEventsWithoutPoisoningRecovery()
        {
            var root = new GameObject("CODEXH12005_KeyboardRejectionBoundaryTest");
            var board = new GameObject("Board");
            try
            {
                FingertipFrameIngress ingress = root.AddComponent<FingertipFrameIngress>();
                ingress.board = board.transform;
                DexterousInputLabBridge bridge = root.AddComponent<DexterousInputLabBridge>();
                bridge.frameIngress = ingress;
                bridge.board = board.transform;

                KeyboardTargetDescriptor a = Letter('A', 1001);
                KeyboardTargetDescriptor invalidKind = a;
                invalidKind.Kind = (KeyboardTargetKind)99;
                KeyboardTargetDescriptor invalidLetter = Letter('?', 1002);
                KeyboardTargetDescriptor invalidFunction = Function(1099,
                    "InvalidFunction", (FunctionKey)99);
                KeyboardTargetDescriptor b = Letter('B', 1002);

                bridge.ConsumeHostEvent(Contact((FingerContactEventType)99,
                    FingerContactHand.Left, FingerContactFinger.Index, 1001, 1, 1.00d),
                    a, Context(1.00d, 1));
                bridge.ConsumeHostEvent(Contact(FingerContactEventType.Down,
                    (FingerContactHand)99, FingerContactFinger.Index, 1001, 1, 1.00d),
                    a, Context(1.00d, 1));
                bridge.ConsumeHostEvent(Contact(FingerContactEventType.Down,
                    FingerContactHand.Left, (FingerContactFinger)99, 1001, 1, 1.00d),
                    a, Context(1.00d, 1));
                bridge.ConsumeHostEvent(Contact(FingerContactEventType.Down,
                    FingerContactHand.Left, FingerContactFinger.Index, 1001, 1, 1.00d),
                    invalidKind, Context(1.00d, 1));
                bridge.ConsumeHostEvent(Contact(FingerContactEventType.Down,
                    FingerContactHand.Left, FingerContactFinger.Index, 1002, 2, 1.01d),
                    invalidLetter, Context(1.01d, 2));
                bridge.ConsumeHostEvent(Contact(FingerContactEventType.Down,
                    FingerContactHand.Left, FingerContactFinger.Index, 1099, 3, 1.02d),
                    invalidFunction, Context(1.02d, 3));

                Assert.That(bridge.Text, Is.Empty);
                Assert.That(bridge.AcceptedDownCount, Is.Zero);
                Assert.That(bridge.ActiveEpisodeCount, Is.Zero);

                var validA = Contact(FingerContactEventType.Down,
                    FingerContactHand.Left, FingerContactFinger.Index, 1001, 4, 1.03d);
                validA.Point = LetterPoint(board.transform, 'A');
                bridge.ConsumeHostEvent(validA, a, Context(1.03d, 4));
                bridge.ConsumeHostEvent(Contact(FingerContactEventType.Down,
                    FingerContactHand.Right, FingerContactFinger.Middle, 1001, 4, 1.04d),
                    a, Context(1.04d, 4));
                bridge.ConsumeHostEvent(Contact(FingerContactEventType.Down,
                    FingerContactHand.Right, FingerContactFinger.Middle, 1002, 5, 1.02d),
                    b, Context(1.02d, 5));

                Assert.That(bridge.Text, Is.EqualTo("a"),
                    "duplicate and non-monotonic events must not append text");
                Assert.That(bridge.AcceptedDownCount, Is.EqualTo(1));
                Assert.That(bridge.ActiveEpisodeCount, Is.EqualTo(1));

                var validB = Contact(FingerContactEventType.Down,
                    FingerContactHand.Right, FingerContactFinger.Middle, 1002, 5, 1.04d);
                validB.Point = LetterPoint(board.transform, 'B');
                bridge.ConsumeHostEvent(validB, b, Context(1.04d, 5));
                Assert.That(bridge.Text, Is.EqualTo("ab"),
                    "a valid higher sequence after rejection must still be accepted");
                Assert.That(bridge.AcceptedDownCount, Is.EqualTo(2));
                Assert.That(bridge.ActiveEpisodeCount, Is.EqualTo(2));

                bridge.ConsumeHostEvent(Contact(FingerContactEventType.Up,
                    FingerContactHand.Left, FingerContactFinger.Index, 1001, 6, 1.05d),
                    a, Context(1.05d, 6));
                bridge.ConsumeHostEvent(Contact(FingerContactEventType.Up,
                    FingerContactHand.Right, FingerContactFinger.Middle, 1002, 7, 1.06d),
                    b, Context(1.06d, 7));

                Assert.That(bridge.RefusedCount, Is.EqualTo(8));
                Assert.That(bridge.ActiveEpisodeCount, Is.Zero);
                Assert.That(bridge.Trace.Any(x => x.RefusalReason == "invalid_event_type"), Is.True);
                Assert.That(bridge.Trace.Any(x => x.RefusalReason == "invalid_hand"), Is.True);
                Assert.That(bridge.Trace.Any(x => x.RefusalReason == "invalid_finger"), Is.True);
                Assert.That(bridge.Trace.Any(x => x.RefusalReason == "invalid_keyboard_target_kind"), Is.True);
                Assert.That(bridge.Trace.Any(x => x.RefusalReason == "invalid_letter_target"), Is.True);
                Assert.That(bridge.Trace.Any(x => x.RefusalReason == "invalid_function_key"), Is.True);
                Assert.That(bridge.Trace.Any(x => x.RefusalReason == "duplicate_or_stale_sequence"), Is.True);
                Assert.That(bridge.Trace.Any(x => x.RefusalReason == "invalid_or_non_monotonic_time"), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(board);
            }
        }

        [Test]
        public void PianoRecordsMultiFingerChordTimingAndHoldDuration()
        {
            var piano = new VirtualPianoLabDriver(acceptsInferredContacts: true);
            var events = new List<FingerContactEvent>
            {
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 1, 1.000d),
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Thumb, 2002, 2, 1.035d),
                NoteEvent(FingerContactEventType.Held, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 3, 1.200d),
                NoteEvent(FingerContactEventType.Up, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 4, 1.500d),
                NoteEvent(FingerContactEventType.Up, FingerContactHand.Right,
                    FingerContactFinger.Thumb, 2002, 5, 1.735d),
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 6, 1.800d),
                NoteEvent(FingerContactEventType.Up, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 7, 1.850d),
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Ring, 2000, 8, 1.920d),
                NoteEvent(FingerContactEventType.Up, FingerContactHand.Right,
                    FingerContactFinger.Ring, 2000, 9, 2.000d),
            };
            var contexts = new List<FingertipEventContext>();
            foreach (FingerContactEvent e in events)
                contexts.Add(new FingertipEventContext
                {
                    HasFrameContext = true,
                    Timestamp = e.Time,
                    Epoch = 7,
                    Revision = (long)e.Sequence,
                    InputSource = "replay",
                    PoseControlSource = "test_software_replay",
                    IsMeasured = false,
                    AssistanceActive = false,
                });

            piano.ConsumeAuthorizedEvents(events, contexts);

            Assert.That(piano.Player.OnsetCount, Is.EqualTo(4));
            Assert.That(piano.Player.TerminalCount, Is.EqualTo(4));
            Assert.That(piano.Player.Ledger[0].Finger, Is.EqualTo(FingerContactFinger.Index));
            Assert.That(piano.Player.Ledger[1].Finger, Is.EqualTo(FingerContactFinger.Thumb));
            Assert.That(piano.Player.Ledger[1].DeltaFromPreviousOnset, Is.EqualTo(0.035d).Within(1e-9));
            Assert.That(piano.Player.Ledger[1].OverlapsHeldNote, Is.True);
            Assert.That(piano.Player.Ledger[1].OffsetFromEarliestHeldOnsetSeconds,
                Is.EqualTo(0.035d).Within(1e-9));
            Assert.That(piano.Player.Ledger[1].HasPreviousSameNoteOnset, Is.False);
            Assert.That(piano.Player.Ledger[2].DurationSeconds, Is.EqualTo(0.5d).Within(1e-9));
            Assert.That(piano.Player.Ledger[2].HasFrameContext, Is.True);
            Assert.That(piano.Player.Ledger[2].Epoch, Is.EqualTo(7));
            Assert.That(piano.Player.Ledger[3].DurationSeconds, Is.EqualTo(0.7d).Within(1e-9));
            Assert.That(piano.Player.Ledger[4].HasPreviousSameNoteOnset, Is.True);
            Assert.That(piano.Player.Ledger[4].RepeatIntervalSeconds, Is.EqualTo(0.8d).Within(1e-9));
            Assert.That(piano.Player.Ledger[4].OverlapsHeldNote, Is.False);
            Assert.That(piano.Player.Ledger[6].RepeatIntervalSeconds, Is.EqualTo(0.12d).Within(1e-9));
            Assert.That(piano.Player.IsNoteActive("C4"), Is.False);
            Assert.That(piano.Player.IsNoteActive("D4"), Is.False);
            string trace = piano.ExportTrace();
            Assert.That(trace, Does.Contain("\"pose_source\":\"test_software_replay\""));
            Assert.That(trace, Does.Contain("\"repeat_interval_s\":0.8"));
            Assert.That(trace, Does.Contain("\"offset_from_earliest_held_onset_s\":"));
        }

        [Test]
        public void PianoRejectsCrossFingerNonMonotonicOnsetWithoutCreatingGhostNote()
        {
            var piano = new VirtualPianoLabDriver(acceptsInferredContacts: true);
            var events = new List<FingerContactEvent>
            {
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 1, 2.000d),
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Thumb, 2002, 2, 1.999d),
            };

            piano.ConsumeAuthorizedEvents(events);

            Assert.That(piano.Player.OnsetCount, Is.EqualTo(1));
            Assert.That(piano.Player.TerminalCount, Is.Zero);
            Assert.That(piano.Player.IsNoteActive("C4"), Is.True);
            Assert.That(piano.Player.IsNoteActive("D4"), Is.False);
            Assert.That(piano.Player.Refusals.Count, Is.EqualTo(1));
            Assert.That(piano.Player.Refusals[0].Reason,
                Is.EqualTo("non-monotonic-onset-time"));
        }

        [Test]
        public void PianoCancelReleasesOnlyItsFingerWhenAnotherFingerHoldsSameNote()
        {
            var piano = new VirtualPianoLabDriver(acceptsInferredContacts: true);
            var events = new List<FingerContactEvent>
            {
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 1, 3.000d),
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Thumb, 2000, 2, 3.020d),
                NoteEvent(FingerContactEventType.Cancel, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 3, 3.100d),
            };

            piano.ConsumeAuthorizedEvents(events);

            Assert.That(piano.Player.Ledger[2].Kind,
                Is.EqualTo(PianoContactPlayer.TerminalKind.Cancelled));
            Assert.That(piano.Player.IsNoteActive("C4"), Is.True);
            piano.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                NoteEvent(FingerContactEventType.Up, FingerContactHand.Right,
                    FingerContactFinger.Thumb, 2000, 4, 3.250d),
            });

            Assert.That(piano.Player.Ledger[3].Kind,
                Is.EqualTo(PianoContactPlayer.TerminalKind.NoteOff));
            Assert.That(piano.Player.TerminalCount, Is.EqualTo(2));
            Assert.That(piano.Player.IsNoteActive("C4"), Is.False);
            Assert.That(piano.Player.Refusals, Is.Empty);
        }

        [Test]
        public void PianoTracePreservesEveryHostEventAndItsDecisionContext()
        {
            var piano = new VirtualPianoLabDriver(acceptsInferredContacts: true);
            var events = new List<FingerContactEvent>
            {
                NoteEvent(FingerContactEventType.Contact, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 1, 0.990d),
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 2, 1.000d),
                NoteEvent(FingerContactEventType.Held, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 3, 1.100d),
                NoteEvent(FingerContactEventType.Up, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 4, 1.200d),
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Little, 2999, 5, 1.210d),
                new FingerContactEvent
                {
                    Type = FingerContactEventType.Down,
                    Hand = FingerContactHand.Left,
                    Finger = FingerContactFinger.Middle,
                    ObjectId = 2000,
                    Point = Vector3.zero,
                    Normal = Vector3.up,
                    Time = double.NaN,
                    Sequence = 6,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                },
            };
            var contexts = new List<FingertipEventContext>();
            foreach (FingerContactEvent e in events)
                contexts.Add(new FingertipEventContext
                {
                    HasFrameContext = true,
                    Timestamp = e.Time,
                    Epoch = 4,
                    Revision = 100 + (long)e.Sequence,
                    InputSource = "replay",
                    PoseControlSource = e.Sequence == 6
                        ? "raw\ttrace_fixture" : "raw_trace_fixture",
                    IsMeasured = false,
                    AssistanceActive = e.Type == FingerContactEventType.Held,
                    SourceChanged = e.Sequence == 5,
                });

            piano.ConsumeAuthorizedEvents(events, contexts);

            Assert.That(piano.Player.RawInput.Count, Is.EqualTo(events.Count));
            Assert.That(piano.Player.RawInput[0].Decision, Is.EqualTo("candidate"));
            Assert.That(piano.Player.RawInput[0].Applied, Is.False);
            Assert.That(piano.Player.RawInput[0].EventValid, Is.True);
            Assert.That(piano.Player.RawInput[1].Decision, Is.EqualTo("accepted"));
            Assert.That(piano.Player.RawInput[1].Applied, Is.True);
            Assert.That(piano.Player.RawInput[1].EpisodeId, Is.EqualTo(2));
            Assert.That(piano.Player.RawInput[2].Decision, Is.EqualTo("accepted"));
            Assert.That(piano.Player.RawInput[2].Applied, Is.False);
            Assert.That(piano.Player.RawInput[2].EpisodeId, Is.EqualTo(2));
            Assert.That(piano.Player.RawInput[2].AssistanceActive, Is.True);
            Assert.That(piano.Player.RawInput[3].EpisodeId, Is.EqualTo(2));
            Assert.That(piano.Player.RawInput[3].Epoch, Is.EqualTo(4));
            Assert.That(piano.Player.RawInput[3].Revision, Is.EqualTo(104));
            Assert.That(piano.Player.RawInput[4].Decision, Is.EqualTo("rejected"));
            Assert.That(piano.Player.RawInput[4].RefusalReason, Is.EqualTo("unknown-key-object"));
            Assert.That(piano.Player.RawInput[4].SourceChanged, Is.True);
            Assert.That(piano.Player.RawInput[5].Decision, Is.EqualTo("rejected"));
            Assert.That(piano.Player.RawInput[5].EventValid, Is.False);
            Assert.That(piano.Player.RawInput[5].RefusalReason, Is.EqualTo("invalid-host-event"));
            Assert.That(piano.Player.OnsetCount, Is.EqualTo(1));
            Assert.That(piano.Player.TerminalCount, Is.EqualTo(1));

            string trace = piano.ExportTrace();
            Assert.That(trace, Does.Contain("\"raw_input_sequence\""));
            Assert.That(trace, Does.Contain("\"decision\":\"candidate\""));
            Assert.That(trace, Does.Contain("\"type\":\"Held\""));
            Assert.That(trace, Does.Contain("\"episode_id\":2"));
            Assert.That(trace, Does.Contain("\"revision\":104"));
            Assert.That(trace, Does.Contain("\"refusal\":\"unknown-key-object\""));
            Assert.That(trace, Does.Contain("\"source_changed\":true"));
            Assert.That(trace, Does.Contain("\"refusal\":\"invalid-host-event\""));
            Assert.That(trace, Does.Contain("\"pose_source\":\"raw\\ttrace_fixture\""));
            Assert.That(trace, Does.Not.Contain("NaN"));
        }

        [Test]
        public void PianoSyntheticExportExampleIsWrittenByRuntimeExporter()
        {
            var piano = new VirtualPianoLabDriver(acceptsInferredContacts: true);
            var events = new List<FingerContactEvent>
            {
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 1, 12.000d),
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Right,
                    FingerContactFinger.Thumb, 2002, 2, 12.025d),
                NoteEvent(FingerContactEventType.Up, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 3, 12.500d),
                NoteEvent(FingerContactEventType.Up, FingerContactHand.Right,
                    FingerContactFinger.Thumb, 2002, 4, 12.525d),
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 5, 12.600d),
                NoteEvent(FingerContactEventType.Up, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 6, 12.650d),
            };
            var contexts = new List<FingertipEventContext>();
            foreach (FingerContactEvent e in events)
                contexts.Add(new FingertipEventContext
                {
                    HasFrameContext = true,
                    Timestamp = e.Time,
                    Epoch = 1,
                    Revision = (long)e.Sequence,
                    InputSource = "replay",
                    PoseControlSource = "synthetic_test_fixture",
                    IsMeasured = false,
                    AssistanceActive = false,
                });

            piano.ConsumeAuthorizedEvents(events, contexts);
            string json = piano.ExportTrace();

            Assert.That(piano.Player.OnsetCount, Is.EqualTo(3));
            Assert.That(piano.Player.TerminalCount, Is.EqualTo(3));
            Assert.That(json, Does.Contain("\"schema_version\":2"));
            Assert.That(json, Does.Contain("\"has_previous_same_note_onset\":true"));
            Assert.That(json, Does.Contain("\"overlaps_held_note\":true"));
            Assert.That(json, Does.Contain("\"measured\":false"));
            Assert.That(json, Does.Contain("\"raw_input_sequence\""));
            Assert.That(json, Does.Contain("\"type\":\"Down\""));
            Assert.That(json, Does.Contain("\"pose_source\":\"synthetic_test_fixture\""));

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string evidenceDirectory = Path.Combine(projectRoot, "evidence", "CODEX-H12-005");
            Directory.CreateDirectory(evidenceDirectory);
            File.WriteAllText(Path.Combine(evidenceDirectory, "Piano-export-example.synthetic.json"), json + "\n");
        }

        [Test]
        public void PianoSceneExportKeepsRejectedNonFiniteEventsValidJson()
        {
            var pianoObject = new GameObject("CODEXH12005_PianoExportSerializationTest");
            pianoObject.SetActive(false);
            try
            {
                var key = new GameObject("Key_C4_2000");
                key.transform.SetParent(pianoObject.transform, false);
                PianoLabSceneDriver sceneDriver = pianoObject.AddComponent<PianoLabSceneDriver>();
                sceneDriver.keysRoot = pianoObject.transform;
                pianoObject.SetActive(true);
                sceneDriver.Initialize();

                string inputSource = "source\tquote\"\u0001";
                var malformed = new FingerContactEvent
                {
                    Type = (FingerContactEventType)99,
                    Hand = FingerContactHand.Left,
                    Finger = FingerContactFinger.Index,
                    ObjectId = 2000,
                    Point = new Vector3(float.NaN, float.PositiveInfinity, 0f),
                    Normal = Vector3.up,
                    Time = double.NaN,
                    Sequence = 1,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                    CancelReason = (FingerContactCancelReason)99,
                };
                var context = new FingertipEventContext
                {
                    HasFrameContext = true,
                    Timestamp = double.NegativeInfinity,
                    Epoch = 2,
                    Revision = 1,
                    InputSource = inputSource,
                    PoseControlSource = "manual\nfixture",
                    IsMeasured = false,
                };
                sceneDriver.ConsumeAuthorizedBatch(
                    new[] { malformed }, new[] { context });

                string json = sceneDriver.ExportTrace();
                Assert.That(json, Does.Contain("\"t\":null"));
                Assert.That(json, Does.Contain("\"frame_t\":null"));
                Assert.That(json, Does.Contain("\"point\":[null,null,0]"));
                Assert.That(json, Does.Contain("\"cancel_reason\":\"InvalidEnum\""));
                Assert.That(json, Does.Contain("source\\tquote\\\"\\u0001"));
                Assert.That(json, Does.Not.Contain("NaN"));
                Assert.That(json, Does.Not.Contain("Infinity"));

                PianoSceneExportProbe parsed = JsonUtility.FromJson<PianoSceneExportProbe>(json);
                Assert.That(parsed, Is.Not.Null);
                Assert.That(parsed.raw_events, Has.Length.EqualTo(1));
                Assert.That(parsed.raw_events[0].cancel_reason, Is.EqualTo("InvalidEnum"));
                Assert.That(parsed.raw_events[0].input_source, Is.EqualTo(inputSource));
                Assert.That(sceneDriver.Player.OnsetCount, Is.Zero);
                Assert.That(sceneDriver.Player.Refusals, Has.Count.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(pianoObject);
            }
        }

        [Test]
        public void PianoRefusesInferredAndMalformedEventsWithoutCreatingNotes()
        {
            var piano = new VirtualPianoLabDriver(acceptsInferredContacts: false);
            var events = new List<FingerContactEvent>
            {
                NoteEvent(FingerContactEventType.Down, FingerContactHand.Left,
                    FingerContactFinger.Index, 2000, 1, 1d),
                new FingerContactEvent
                {
                    Type = (FingerContactEventType)99,
                    Hand = FingerContactHand.Right,
                    Finger = FingerContactFinger.Middle,
                    ObjectId = 2002,
                    Sequence = 2,
                    Time = 2d,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                },
            };
            piano.ConsumeAuthorizedEvents(events);

            Assert.That(piano.Player.OnsetCount, Is.Zero);
            Assert.That(piano.Player.Refusals.Count, Is.EqualTo(2));
            Assert.That(piano.Player.Refusals[0].Reason, Is.EqualTo("unauthorized-source"));
            Assert.That(piano.Player.Refusals[1].Reason, Is.EqualTo("invalid-host-event"));
            Assert.That(piano.Player.IsNoteActive("C4"), Is.False);
        }

        private static KeyboardTargetDescriptor Function(int id, string label, FunctionKey key) =>
            new KeyboardTargetDescriptor
            {
                ObjectId = id,
                Label = label,
                Kind = KeyboardTargetKind.Function,
                Function = key,
            };

        private static KeyboardTargetDescriptor Letter(char key, int id) =>
            new KeyboardTargetDescriptor
            {
                ObjectId = id,
                Label = key.ToString(),
                Kind = KeyboardTargetKind.Letter,
                Letter = key,
            };

        private static Vector3 LetterPoint(Transform board, char key)
        {
            Vector2 center = KeyboardLab.KeyCenterMeters(key);
            return board.TransformPoint(new Vector3(center.x, 0f, center.y));
        }

        private static void Send(DexterousInputLabBridge bridge, ulong sequence, double time,
            FingerContactEventType type, FingerContactHand hand, FingerContactFinger finger,
            KeyboardTargetDescriptor target, Vector3 point)
        {
            var contact = new FingerContactEvent
            {
                Type = type,
                Hand = hand,
                Finger = finger,
                ObjectId = target.ObjectId,
                Point = point,
                Normal = Vector3.up,
                Time = time,
                Sequence = sequence,
                TruthSource = FingerContactTruthSource.InferredContact,
            };
            bridge.ConsumeHostEvent(contact, target, new FingertipEventContext
            {
                HasFrameContext = true,
                Timestamp = time,
                Epoch = 3,
                Revision = (long)sequence,
                InputSource = "replay",
                PoseControlSource = "test_software_replay",
                IsMeasured = false,
                AssistanceActive = false,
            });
        }

        private static FingerContactEvent Contact(FingerContactEventType type,
            FingerContactHand hand, FingerContactFinger finger, int objectId,
            ulong sequence, double time) => new FingerContactEvent
            {
                Type = type,
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                Point = Vector3.zero,
                Normal = Vector3.up,
                Time = time,
                Sequence = sequence,
                TruthSource = FingerContactTruthSource.InferredContact,
            };

        private static FingertipEventContext Context(double time, long revision) =>
            new FingertipEventContext
            {
                HasFrameContext = true,
                Timestamp = time,
                Epoch = 3,
                Revision = revision,
                InputSource = "replay",
                PoseControlSource = "test_software_replay",
                IsMeasured = false,
                AssistanceActive = false,
            };

        private static FingerContactEvent NoteEvent(FingerContactEventType type,
            FingerContactHand hand, FingerContactFinger finger, int objectId,
            ulong sequence, double time) => new FingerContactEvent
            {
                Type = type,
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                Point = Vector3.zero,
                Normal = Vector3.up,
                Time = time,
                Sequence = sequence,
                TruthSource = FingerContactTruthSource.InferredContact,
            };

        [System.Serializable]
        public sealed class PianoSceneExportProbe
        {
            public PianoSceneRawEventProbe[] raw_events;
        }

        [System.Serializable]
        public sealed class PianoSceneRawEventProbe
        {
            public string cancel_reason;
            public string input_source;
        }
    }
}
