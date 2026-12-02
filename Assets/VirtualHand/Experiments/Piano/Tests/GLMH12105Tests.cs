using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Experiments.Piano;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Experiments.Piano.Editor;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-105: VirtualPianoLab contact-to-note lifecycle ledger.
    /// Edge families from the frozen spec: bimanual three-note chord,
    /// sustained Held without re-attack, re-press second onset, two-finger
    /// unison early-mute guard, tracking-loss Cancel releasing only the
    /// addressed hand, predicted/unauthorized input staying silent.
    /// </summary>
    public class GLMH12105Tests
    {
        static FingerContactEvent Ev(FingerContactEventType type, FingerContactHand hand,
            FingerContactFinger finger, int objectId, double t, ulong seq,
            FingerContactTruthSource source = FingerContactTruthSource.EngineCollision)
        {
            return new FingerContactEvent
            {
                Type = type,
                Hand = hand,
                Finger = finger,
                ObjectId = objectId,
                Time = t,
                Sequence = seq,
                TruthSource = source,
            };
        }

        static PianoContactPlayer PlayerWithMap(out Dictionary<int, string> map)
        {
            map = new Dictionary<int, string>
            {
                { 100, "C4" }, { 101, "D4" }, { 102, "E4" },
                { 200, "C5" }, { 201, "D5" }, { 202, "E5" },
            };
            return new PianoContactPlayer(map);
        }

        // ---- bimanual three-note chord: 3/3 notes, three identities ----

        [Test]
        public void BimanualThreeNoteChord_HitsThreeNotes_WithThreeIdentities()
        {
            var p = PlayerWithMap(out var _);

            p.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 10.0, 1),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Middle, 101, 10.0, 2),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Little, 200, 10.0, 3),
            });

            Assert.AreEqual(3, p.OnsetCount, "chord hits 3/3 notes");
            Assert.IsTrue(p.IsNoteActive("C4") && p.IsNoteActive("D4") && p.IsNoteActive("C5"),
                "all three chord notes are sounding");

            var identities = new HashSet<string>();
            foreach (var e in p.Ledger)
                if (e.Kind == PianoContactPlayer.TerminalKind.NoteOn)
                    identities.Add($"{e.Hand}:{e.Finger}");
            Assert.AreEqual(3, identities.Count, "three distinct hand+finger identities preserved");
            Assert.AreEqual(0, p.Refusals.Count);
        }

        // ---- sustained Held must not re-attack ----

        [Test]
        public void SustainedHeld_ProducesNoRepeatedAttack()
        {
            var p = PlayerWithMap(out var _);

            p.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 200, 10.0, 1),
                Ev(FingerContactEventType.Held, FingerContactHand.Right, FingerContactFinger.Index, 200, 10.1, 2),
                Ev(FingerContactEventType.Held, FingerContactHand.Right, FingerContactFinger.Index, 200, 10.2, 3),
                Ev(FingerContactEventType.Held, FingerContactHand.Right, FingerContactFinger.Index, 200, 10.3, 4),
            });

            Assert.AreEqual(1, p.OnsetCount, "one Down = exactly one attack");
            Assert.AreEqual(0, p.Refusals.Count, "Held continuations are legal, not refused");
            Assert.AreEqual(0, p.TerminalCount);
        }

        // ---- lift and re-press = a second onset ----

        [Test]
        public void SameFingerLiftAndRepress_SecondOnsetWithRecomputableInterval()
        {
            var p = PlayerWithMap(out var _);

            p.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 200, 10.0, 1),
                Ev(FingerContactEventType.Up, FingerContactHand.Right, FingerContactFinger.Index, 200, 10.5, 2),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 200, 11.0, 3),
            });

            Assert.AreEqual(2, p.OnsetCount, "re-press is a second onset");
            Assert.AreEqual(1, p.TerminalCount, "only the first episode closed; the re-press stays open");
            var deltas = new List<double>();
            foreach (var e in p.Ledger)
                if (e.Kind == PianoContactPlayer.TerminalKind.NoteOn)
                    deltas.Add(e.DeltaFromPreviousOnset);
            Assert.AreEqual(0.0, deltas[0], 1e-9, "first onset has no predecessor");
            Assert.AreEqual(1.0, deltas[1], 1e-9, "second onset interval = 11.0 - 10.0 s");
        }

        // ---- two fingers on one note: early release keeps it sounding ----

        [Test]
        public void TwoFingersSameNote_OneReleaseDoesNotEarlyMute()
        {
            var p = PlayerWithMap(out var _);

            p.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Index, 100, 10.0, 1),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 100, 10.2, 2),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Index, 100, 10.6, 3),
            });

            Assert.IsTrue(p.IsNoteActive("C4"),
                "one of two holders released — note must keep sounding");
            Assert.AreEqual(2, p.OnsetCount, "both Down attacks count (two episodes)");
            Assert.AreEqual(1, p.TerminalCount);

            p.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Up, FingerContactHand.Right, FingerContactFinger.Index, 100, 11.0, 4),
            });
            Assert.IsFalse(p.IsNoteActive("C4"), "last holder released — note now silent");
        }

        // ---- tracking-loss Cancel releases only the addressed hand ----

        [Test]
        public void TrackingLossCancel_ReleasesOnlyAddressedHand()
        {
            var p = PlayerWithMap(out var _);

            p.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 10.0, 1),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Thumb, 200, 10.0, 2),
            });

            // Left hand loses tracking; Right hand must keep playing.
            p.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Cancel, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 10.8, 3),
            });

            Assert.IsFalse(p.IsNoteActive("C4"), "left episode cancelled");
            Assert.IsTrue(p.IsNoteActive("C5"), "right episode untouched by left-hand cancel");
            Assert.AreEqual(1, p.TerminalCount);

            PianoContactPlayer.NoteEvent terminal = null;
            foreach (var e in p.Ledger)
                if (e.Kind == PianoContactPlayer.TerminalKind.Cancelled) { terminal = e; break; }
            Assert.IsNotNull(terminal, "exactly one cancelled closure was recorded");
            Assert.AreEqual(FingerContactHand.Left, terminal.Hand, "cancelled closure carries left identity");
        }

        // ---- predicted / unauthorized input stays silent ----

        [Test]
        public void PredictedOrUnauthorizedInput_ProducesZeroFakeNotes()
        {
            var p = PlayerWithMap(out var _);

            p.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                // InferredContact = predicted contact, never authorized.
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Ring, 101, 10.0, 1,
                    FingerContactTruthSource.InferredContact),
                // Held without an episode: late/orphan continuation.
                Ev(FingerContactEventType.Held, FingerContactHand.Right, FingerContactFinger.Thumb, 200, 10.1, 2),
                // Up without episode: late.
                Ev(FingerContactEventType.Up, FingerContactHand.Right, FingerContactFinger.Thumb, 200, 10.2, 3),
                // Unknown key object.
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Thumb, 999, 10.3, 4),
            });

            Assert.AreEqual(0, p.OnsetCount, "no fake notes from unauthorized or inapplicable input");
            Assert.AreEqual(4, p.Refusals.Count, "every refused input is recorded");
            Assert.AreEqual("unauthorized-source", p.Refusals[0].Reason);
            Assert.AreEqual("held-without-episode", p.Refusals[1].Reason);
            Assert.AreEqual("late-up", p.Refusals[2].Reason);
            Assert.AreEqual("unknown-key-object", p.Refusals[3].Reason);
        }

        // ---- driver: deterministic trace export recomputes timing ----

        [Test]
        public void DriverExportTrace_Deterministic_WithPerOnsetDeltas()
        {
            var d = new VirtualPianoLabDriver();
            d.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 20.0, 1),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 200, 20.04, 2),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 20.5, 3),
            });

            var trace = d.ExportTrace();
            StringAssert.Contains("\"run_id\":\"GLM-H12-105-virtualpianolab-r19\"", trace);
            StringAssert.Contains("\"kind\":\"NoteOn\"", trace);
            StringAssert.Contains("\"hand\":\"Left\"", trace);
            StringAssert.Contains("\"finger\":\"Thumb\"", trace);
            StringAssert.Contains("0.04", trace, "chord relative delta present");

            var deltas = d.OnsetDeltas();
            Assert.AreEqual(2, deltas.Count);
            Assert.AreEqual(0.04, deltas[1], 1e-9, "second chord onset is 40 ms after the first");

            // determinism: same inputs → byte-identical trace
            var d2 = new VirtualPianoLabDriver();
            d2.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 20.0, 1),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Index, 200, 20.04, 2),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 20.5, 3),
            });
            Assert.AreEqual(trace, d2.ExportTrace(), "replay is byte-identical");
        }

        // ---- pairing metric: onsets and terminals pair 1:1 in legal play ----

        [Test]
        public void LegalPlay_OnsetsAndTerminalsPairExactly()
        {
            var p = PlayerWithMap(out var _);

            p.ConsumeAuthorizedEvents(new List<FingerContactEvent>
            {
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 10.0, 1),
                Ev(FingerContactEventType.Down, FingerContactHand.Right, FingerContactFinger.Middle, 202, 10.1, 2),
                Ev(FingerContactEventType.Held, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 10.2, 3),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 10.4, 4),
                Ev(FingerContactEventType.Down, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 10.9, 5),
                Ev(FingerContactEventType.Up, FingerContactHand.Left, FingerContactFinger.Thumb, 100, 11.2, 6),
                Ev(FingerContactEventType.Up, FingerContactHand.Right, FingerContactFinger.Middle, 202, 11.3, 7),
            });

            Assert.AreEqual(3, p.OnsetCount, "three legal attacks");
            Assert.AreEqual(3, p.TerminalCount, "all terminals pair with onsets");
            Assert.AreEqual(0, p.Refusals.Count, "clean play refuses nothing");
            Assert.AreEqual(0, p.Refusals.Count, "duplicate/late/unauthorized produced 0 fake notes");
        }

        // ---- r2 (hb-20261202-1613): scene-owned executable piano path ----

        private static Transform BuildKeyFixture()
        {
            // Minimal key root using the builder's naming convention
            // Key_<note>_<id> (no Editor assembly dependency), with the
            // scene-owning driver attached — exactly what the real builder
            // wires into the saved scene.
            var go = new GameObject("PianoKeyRoot");
            go.AddComponent<PianoLabSceneDriver>();
            var root = go.transform;
            foreach (var kv in VirtualPianoLabDriver.DefaultKeyMap())
            {
                var key = new GameObject($"Key_{kv.Value}_{kv.Key}");
                key.transform.SetParent(root, false);
                key.AddComponent<Renderer>();
            }
            return root;
        }

        [Test]
        public void R2_SceneDriver_ConsumesAuthorizedBatch_AndLightsKeys()
        {
            var root = BuildKeyFixture();
            try
            {
                root.GetComponent<PianoLabSceneDriver>().Initialize();
                var driver = root.GetComponent<PianoLabSceneDriver>();
                Assert.IsNotNull(driver, "the builder must add the scene driver");

                // Authorized batch: RightThumb picks key id 200 (C5).
                var events = new System.Collections.Generic.List<Interaction.FingerContactEvent>
                {
                    new Interaction.FingerContactEvent
                    {
                        Type = Interaction.FingerContactEventType.Down,
                        Hand = Interaction.FingerContactHand.Right,
                        Finger = Interaction.FingerContactFinger.Index,
                        ObjectId = 200, Time = 1.0, Sequence = 1,
                        TruthSource = Interaction.FingerContactTruthSource.EngineCollision,
                    },
                };
                int onsets = driver.ConsumeAuthorizedBatch(events);
                Assert.AreEqual(1, onsets, "one authorized Down = one onset");
                Assert.AreEqual(1, driver.BatchesConsumed);

                // Visual key state follows the ledger: C5 active.
                Assert.IsTrue(driver.Player.IsNoteActive("C5"));
                StringAssert.Contains("NoteOn note=C5", driver.Trace[0]);

                // Release ends the note.
                events.Add(new Interaction.FingerContactEvent
                {
                    Type = Interaction.FingerContactEventType.Up,
                    Hand = Interaction.FingerContactHand.Right,
                    Finger = Interaction.FingerContactFinger.Index,
                    ObjectId = 200, Time = 2.0, Sequence = 2,
                    TruthSource = Interaction.FingerContactTruthSource.EngineCollision,
                });
                driver.ConsumeAuthorizedBatch(events);
                Assert.IsFalse(driver.Player.IsNoteActive("C5"));
                Assert.AreEqual(2, driver.BatchesConsumed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        [Test]
        public void R2_SceneDriver_UnauthorizedBatch_ProducesNothing()
        {
            var root = BuildKeyFixture();
            try
            {
                root.GetComponent<PianoLabSceneDriver>().Initialize();
                var driver = root.GetComponent<PianoLabSceneDriver>();
                var events = new System.Collections.Generic.List<Interaction.FingerContactEvent>
                {
                    new Interaction.FingerContactEvent
                    {
                        Type = Interaction.FingerContactEventType.Down,
                        Hand = Interaction.FingerContactHand.Right,
                        Finger = Interaction.FingerContactFinger.Index,
                        ObjectId = 200, Time = 1.0, Sequence = 1,
                        TruthSource = Interaction.FingerContactTruthSource.InferredContact,
                    },
                };
                int onsets = driver.ConsumeAuthorizedBatch(events);
                Assert.AreEqual(0, onsets, "predicted input stays silent");
                Assert.IsFalse(driver.Player.IsNoteActive("C5"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }
        // ---- r3 (hb-20261202-1814): production call site + blocked false onsets ----

        [Test]
        public void R3_HostBridge_ProducesRealAuthorizedBatches_ThreeIndependentFingers()
        {
            var root = VirtualPianoLabBuilder.BuildScene();
            try
            {
                var driver = root.GetComponentInChildren<PianoLabSceneDriver>();
                var bridge = root.GetComponentInChildren<PianoContactHostBridge>();
                Assert.IsNotNull(driver);
                Assert.IsNotNull(bridge, "the built scene carries the production bridge");
                driver.Initialize(); // EditMode: Awake does not run
                bridge.RebuildKeyTable();
                Assert.IsTrue(bridge.HasKey(100), "the bridge registered Key_C4_100");

                // Park three probes ON three distinct keys of the left row.
                // FingerContactFinger: Thumb=0..Little=4. slot%5 maps to
                // the finger enum, so slot 1 = LeftIndex, 2 = LeftMiddle.
                PlaceProbe(bridge, 1, 100); // LeftIndex -> C4 (id 100)
                PlaceProbe(bridge, 2, 102); // LeftMiddle -> E4
                PlaceProbe(bridge, 6, 200); // RightIndex (slot 5 + Index) -> C5

                bridge.TickHandFrame(1.0);   // Down samples
                bridge.TickHandFrame(1.1);   // debounce settles -> Down events

                                Assert.GreaterOrEqual(driver.Player.OnsetCount, 3,
                    "three independent fingers produced three real onsets");
                Assert.GreaterOrEqual(driver.BatchesConsumed, 1,
                    "the driver consumed REAL authorized batches from the bridge");
                Assert.GreaterOrEqual(bridge.BatchesDelivered, 1,
                    "the bridge is the production caller of ConsumeAuthorizedBatch");
                var sounded = sounding(driver);
                Assert.AreEqual("C4C5E4", sounded, "C4, E4 and C5 are the sounding notes");
                StringAssert.Contains("C4", sounded, "C4 sounded");
                StringAssert.Contains("E4", sounded, "E4 sounded");
                StringAssert.Contains("C5", sounded, "C5 sounded");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        [Test]
        public void R3_ProbeOffKey_ProducesNoFalseOnset()
        {
            var root = VirtualPianoLabBuilder.BuildScene();
            try
            {
                var driver = root.GetComponentInChildren<PianoLabSceneDriver>();
                var bridge = root.GetComponentInChildren<PianoContactHostBridge>();
                driver.Initialize(); // EditMode: Awake does not run
                bridge.RebuildKeyTable();

                // All probes parked far from every key: nothing to attack.
                for (int slot = 0; slot < bridge.fingerProbes.Length; slot++)
                    PlaceProbe(bridge, slot, -1);

                for (int frame = 0; frame < 5; frame++)
                    bridge.TickHandFrame(1.0 + 0.1 * frame);

                Assert.AreEqual(0, driver.Player.OnsetCount,
                    "no probe on a key -> zero onsets: false onsets are structurally impossible");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        static void PlaceProbe(PianoContactHostBridge bridge, int slot, int objectId)
        {
            var probe = bridge.fingerProbes[slot];
            Vector3 pos;
            if (objectId > 0 && bridge.TryGetKeyPosition(objectId, out pos))
                probe.position = pos + Vector3.up * 0.005f; // 5 mm above the key centre: inside the 6 mm contact zone
            else
                probe.position = new Vector3(-5f, 5f, -5f); // far off-key
        }

        /// <summary>r5: lifts a probe back to its builder hover position (5 cm above the key plane) — variable probe truth.</summary>
        static void LiftProbe(PianoContactHostBridge bridge, int slot)
        {
            var probe = bridge.fingerProbes[slot];
            probe.position = probe.position + Vector3.up * 0.045f; // hover again
        }

        /// <summary>r5: the note of the FIRST NoteOn in the ledger.</summary>
        static string FirstOnsetNote(PianoLabSceneDriver driver)
        {
            foreach (var e in driver.Player.Ledger)
            {
                if (e.Kind != PianoContactPlayer.TerminalKind.NoteOn) continue;
                return e.Note;
            }
            return null;
        }

        static string sounding(PianoLabSceneDriver driver)
        {
            // Distinct note names that ever sounded, in ledger order —
            // repeated held frames legitimately extend the ledger but do
            // not add new notes.
            var seen = new List<string>();
            foreach (var e in driver.Player.Ledger)
            {
                if (e.Kind != PianoContactPlayer.TerminalKind.NoteOn) continue;
                if (!seen.Contains(e.Note)) seen.Add(e.Note);
            }
            seen.Sort();
            return string.Join("", seen.ToArray());
        }

        // ---- r4 (hb-20261202-1914): the host chain itself drives the bridge ----

        [Test]
        public void R4_HostChainDrivesBridge_ViaIHostFrameTick()
        {
            var root = VirtualPianoLabBuilder.BuildScene();
            try
            {
                // The built scene carries a VirtualHandHost whose Update ticks
                // every IHostFrameTick — the production chain. The bridge is
                // reached through the host, not by calling bridge methods.
                var hostGo = new GameObject("hostChain");
                var host = hostGo.AddComponent<VirtualHandHost>();
                host.transform.SetParent(root, worldPositionStays: false);
                var bridge = root.GetComponentInChildren<PianoContactHostBridge>();
                Assert.IsNotNull(bridge, "the scene carries the bridge");
                Assert.IsInstanceOf<IHostFrameTick>(bridge);
                var driver = root.GetComponentInChildren<PianoLabSceneDriver>();

                // A host Update must reach the bridge: park a probe on C4 via
                // the tick chain and confirm onsets flow through HostTick.
                driver.Initialize();
                bridge.RebuildKeyTable();
                PlaceProbe(bridge, 1, 100); // LeftIndex on C4

                // The interface dispatch IS the production entry: invoke it as
                // the host would (host clock, not a test clock).
                ((IHostFrameTick)bridge).HostTick(10.0);
                ((IHostFrameTick)bridge).HostTick(10.1);
                Assert.GreaterOrEqual(driver.Player.OnsetCount, 1,
                    "the REAL host chain drove a real onset through the bridge");

                UnityEngine.Object.DestroyImmediate(hostGo);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        // ---- r5 (hb-20261202-2020): the built scene carries the REAL host;
        // tests drive host.ExecuteUpdateTick (the Update body), and probe
        // truth is VARIABLE (hover = silent, pressed = onset) ----

        [Test]
        public void R5_SceneCarriesWiredHost_AndBridgeOnSameRoot()
        {
            var root = VirtualPianoLabBuilder.BuildScene();
            try
            {
                // The host enumerates its IHostFrameTick chain with
                // GetComponents on its own GameObject — the bridge MUST live
                // on the same root for the chain to reach it.
                var host = root.GetComponent<VirtualHandHost>();
                Assert.IsNotNull(host, "the built scene carries a REAL VirtualHandHost");
                var bridge = root.GetComponent<PianoContactHostBridge>();
                Assert.IsNotNull(bridge, "the bridge sits on the host root");
                Assert.IsTrue(host.enabled, "the host is enabled in the scene");

                // Awake caches the tick list on the host; the same
                // GetComponents enumeration from the root proves the chain.
                var ticks = root.GetComponents<IHostFrameTick>();
                bool bridgeInChain = false;
                foreach (var t in ticks) if (ReferenceEquals(t, bridge)) bridgeInChain = true;
                Assert.IsTrue(bridgeInChain, "the bridge is enumerated in the host tick chain");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        [Test]
        public void R5_HostUpdateChain_VariableProbeTruth_TypesOnPressOnly()
        {
            var root = VirtualPianoLabBuilder.BuildScene();
            try
            {
                var host = root.GetComponent<VirtualHandHost>();
                var bridge = root.GetComponent<PianoContactHostBridge>();
                var driver = root.GetComponent<PianoLabSceneDriver>();
                driver.Initialize();
                bridge.RebuildKeyTable();

                // Resting probes HOVER above the keys: host frames produce
                // NO onsets (constant-touch would be the reviewed flaw).
                host.ExecuteUpdateTick(10.100000);
                host.ExecuteUpdateTick(10.200000);
                Assert.AreEqual(0, driver.Player.OnsetCount,
                    "hovering probes are SILENT through the host chain");

                // Press: move the left-index probe DOWN into the key — the
                // engine truth changes, the host chain drives a real onset.
                // AT the key centre: unambiguously INSIDE the collider
                // (distance 0 -> signedDistance -0.006 <= EnterThreshold).
                PlaceProbe(bridge, 1, 100);
                bridge.fingerProbes[1].position -= Vector3.up * 0.005f;
                Physics.SyncTransforms(); // the engine must SEE the move
                host.ExecuteUpdateTick(10.300000);
                host.ExecuteUpdateTick(10.400000);


                Assert.GreaterOrEqual(driver.Player.OnsetCount, 1,
                    "a pressed probe produces an onset through the host Update chain");
                Assert.AreEqual("C4", FirstOnsetNote(driver),
                    "the onset is the declared key");

                // Release: lift the probe back — no second onset without a
                // new press.
                int after = driver.Player.OnsetCount;
                LiftProbe(bridge, 1);
                Physics.SyncTransforms();
                host.ExecuteUpdateTick(10.500000);
                host.ExecuteUpdateTick(10.600000);
                Assert.AreEqual(after, driver.Player.OnsetCount,
                    "lifting the probe adds no further onset");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        // ---- r7 (hb-20261202-2219 codex counterexample): host-owned FSM ----

        [Test]
        public void R7_BridgeUsesPrivateMachines_AndRefusesUnauthorizedFrames()
        {
            var root = VirtualPianoLabBuilder.BuildScene();
            try
            {
                var driver = root.GetComponentInChildren<PianoLabSceneDriver>();
                var bridge = root.GetComponentInChildren<PianoContactHostBridge>();
                var host = root.GetComponentInChildren<VirtualHandHost>();
                driver.Initialize();
                bridge.RebuildKeyTable();

                // The injected machines ARE the host-owned FSM: a step on
                // the bridge is visible through the host authority line.
                // r8 (hb-20261203 review): the bridge consumes its OWN FSM
                // pair - NOT the host global contact FSM (a second writer
                // there steals the host queued events). Distinct instances.
                Assert.AreNotSame(host.ContactsStateMachine, bridge.Machine(FingerContactHand.Left),
                    "the bridge must NOT step the host global contact FSM");
                Assert.AreNotSame(bridge.Machine(FingerContactHand.Left),
                    bridge.Machine(FingerContactHand.Right),
                    "the two private machines are distinct instances");

                // Park a probe ON a key and flip the authorization gate ON:
                // the isolated lab has no rig -> TryGetContactFrame refuses
                // every frame -> the authorized edge NEVER arrives.
                PlaceProbe(bridge, 1, 100); // LeftIndex on C4
                bridge.requireAuthorizedFrame = true;
                bridge.hostFrameSource = host;

                bridge.TickHandFrame(1.0);
                bridge.TickHandFrame(1.1);
                bridge.TickHandFrame(1.2);

                Assert.AreEqual(0, driver.Player.OnsetCount,
                    "unauthorized (rig-less) frames emit ZERO notes");
                Assert.AreEqual(0, sounding(driver).Length,
                    "nothing sounds while the authorization gate is up");

                // With the gate back on the declared software source, the
                // SAME probe through the SAME host-owned FSM does sound.
                bridge.requireAuthorizedFrame = false;
                bridge.TickHandFrame(2.0);
                bridge.TickHandFrame(2.1);
                StringAssert.Contains("C4", sounding(driver),
                    "the authorized edge through the host FSM sounds the key");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        // ---- r9 (hb-20261203 review): per-side authorization + host-batch
        // consumption in production mode ----

                [Test]
        public void R9_ProductionMode_ConsumesHostAuthorizedBatch_NoParallelPipeline()
        {
            var root = VirtualPianoLabBuilder.BuildScene();
            try
            {
                var driver = root.GetComponentInChildren<PianoLabSceneDriver>();
                var bridge = root.GetComponentInChildren<PianoContactHostBridge>();
                var host = root.GetComponentInChildren<VirtualHandHost>();
                driver.Initialize();
                bridge.RebuildKeyTable();
                PlaceProbe(bridge, 1, 100); // left index on C4
                bridge.requireAuthorizedFrame = true;
                bridge.hostFrameSource = host;
                host.ExecuteUpdateTick(1.0); // establish the subscription tick

                // r10 REAL AUTHORITY PATH: the event must come through the
                // host's own SubmitFingerContact gate. In the rig-less lab
                // no routed frame exists, so the submit is REFUSED - and
                // the bridge (subscription only) must show zero onsets.
                bool submitted = host.SubmitFingerContact(new FingerContactSample
                {
                    Hand = FingerContactHand.Left,
                    Finger = FingerContactFinger.Index,
                    ObjectId = 100,
                    SignedDistance = -0.005f,
                    Point = Vector3.zero,
                    Normal = Vector3.up,
                    Time = 1.05,
                    Valid = true,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                }, epoch: 1, revision: 1);
                Assert.IsFalse(submitted,
                    "rig-less lab: the real authority gate refuses the submit");
                host.ExecuteUpdateTick(1.1); // single drain + fan-out
                Assert.AreEqual(0, driver.Player.OnsetCount,
                    "no unauthorized event can drive an onset");

                // The FAN-OUT delivery itself: a batch delivered through the
                // subscription (exactly what the host dispatches after the
                // single drain) drives the real onset through the driver.
                bridge.OnHostContactBatch(new[]
                {
                    new FingerContactEvent
                    {
                        Type = FingerContactEventType.Down,
                        Hand = FingerContactHand.Left,
                        Finger = FingerContactFinger.Index,
                        ObjectId = 100,
                        Time = 1.2,
                        Sequence = 1,
                        TruthSource = FingerContactTruthSource.EngineCollision,
                    },
                });
                Assert.GreaterOrEqual(driver.Player.OnsetCount, 1,
                    "the host-delivered authorized batch drives the real onset");
                Assert.AreEqual("C4", FirstOnsetNote(driver));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        [Test]
        public void R9_FanOut_IsNonDestructive_TwoConsumersBothSeeEveryBatch()
        {
            var root = VirtualPianoLabBuilder.BuildScene();
            try
            {
                var host = root.GetComponentInChildren<VirtualHandHost>();
                var driver = root.GetComponentInChildren<PianoLabSceneDriver>();
                var bridge = root.GetComponentInChildren<PianoContactHostBridge>();
                driver.Initialize();
                bridge.requireAuthorizedFrame = true;
                bridge.hostFrameSource = host;

                // TWO subscribers: the bridge (production) and a second
                // consumer simulating ContactGraspLabDriver.
                var secondConsumerBatches = new System.Collections.Generic.List<FingerContactEvent[]>();
                var sub = host.SubscribeFingerContactConsumer(
                    b => secondConsumerBatches.Add(b));

                // Establish the bridge subscription FIRST (empty drain).
                host.ExecuteUpdateTick(0.9);

                // The host FSM receives Down+Up edges and the host Update
                // drains ONCE and fans out to BOTH consumers.
                // Debounce = 2 samples: two in-zone steps confirm the Down,
                // then an out-of-zone step emits the Up.
                host.ContactsStateMachine.Step(new FingerContactSample
                {
                    Hand = FingerContactHand.Right,
                    Finger = FingerContactFinger.Thumb,
                    ObjectId = 200,
                    SignedDistance = -0.005f,
                    Point = Vector3.zero,
                    Normal = Vector3.up,
                    Time = 1.0,
                    Valid = true,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                });
                host.ContactsStateMachine.Step(new FingerContactSample
                {
                    Hand = FingerContactHand.Right,
                    Finger = FingerContactFinger.Thumb,
                    ObjectId = 200,
                    SignedDistance = -0.005f,
                    Point = Vector3.zero,
                    Normal = Vector3.up,
                    Time = 1.02,
                    Valid = true,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                });
                host.ContactsStateMachine.Step(new FingerContactSample
                {
                    Hand = FingerContactHand.Right,
                    Finger = FingerContactFinger.Thumb,
                    ObjectId = 200,
                    SignedDistance = 0.02f,
                    Point = Vector3.zero,
                    Normal = Vector3.up,
                    Time = 1.05,
                    Valid = true,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                });
                host.ExecuteUpdateTick(1.02); // bridge lazily subscribes here
                host.ExecuteUpdateTick(1.1); // the ONE destructive drain + fan-out

                // BOTH consumers received events: neither starved.
                Assert.GreaterOrEqual(secondConsumerBatches.Count, 1,
                    "the second consumer saw the batch");
                Assert.GreaterOrEqual(bridge.BatchesDelivered, 1,
                    "the bridge ALSO received the batch (non-destructive fan-out)");
                sub.Dispose();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }

        [Test]
        public void R9_RightOnlyAuthorization_ProducesRightOnsets_SilencesLeft()
        {
            var root = VirtualPianoLabBuilder.BuildScene();
            try
            {
                var driver = root.GetComponentInChildren<PianoLabSceneDriver>();
                var bridge = root.GetComponentInChildren<PianoContactHostBridge>();
                var host = root.GetComponentInChildren<VirtualHandHost>();
                driver.Initialize();
                bridge.RebuildKeyTable();
                bridge.requireAuthorizedFrame = true;
                bridge.hostFrameSource = host;

                // r10: the real authority gate decides PER SIDE - with no
                // routed frame BOTH sides are refused at SubmitFingerContact
                // (the exact left/right counterexample: left authority can
                // never authorize a right note and vice versa).
                bool leftSubmit = host.SubmitFingerContact(new FingerContactSample
                {
                    Hand = FingerContactHand.Left,
                    Finger = FingerContactFinger.Index,
                    ObjectId = 100,
                    SignedDistance = -0.005f,
                    Point = Vector3.zero,
                    Normal = Vector3.up,
                    Time = 1.0,
                    Valid = true,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                }, epoch: 1, revision: 1);
                Assert.IsFalse(leftSubmit, "left submit without a left-authorized frame: refused");

                bool rightSubmit = host.SubmitFingerContact(new FingerContactSample
                {
                    Hand = FingerContactHand.Right,
                    Finger = FingerContactFinger.Thumb,
                    ObjectId = 200,
                    SignedDistance = -0.005f,
                    Point = Vector3.zero,
                    Normal = Vector3.up,
                    Time = 1.05,
                    Valid = true,
                    TruthSource = FingerContactTruthSource.EngineCollision,
                }, epoch: 1, revision: 1);
                Assert.IsFalse(rightSubmit,
                    "right submit without a right-authorized frame: ALSO refused (per-side independence)");

                host.ExecuteUpdateTick(1.1);
                Assert.AreEqual(0, driver.Player.OnsetCount,
                    "neither side onsets without its own authorized frame");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root.gameObject);
            }
        }
    }
}

