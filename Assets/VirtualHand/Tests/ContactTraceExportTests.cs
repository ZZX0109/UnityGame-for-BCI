using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-023 rework 3: ONE immutable input artifact (samples + debounce
    /// configuration per fixture) is consumed by BOTH real exporters and by
    /// the neutral comparator. The Unity trace is produced by driving the
    /// actual FingerContactStateMachine with exactly the frozen samples; the
    /// comparison runs against the frozen DS reference with full and
    /// edge-only gates, and fails on any fixture mismatch.
    /// </summary>
    public class ContactTraceExportTests
    {
        const string Schema = "neuralife.virtual-hand.contact-trace/1.0.0";

        static FingerContactSample S(FingerContactHand hand, FingerContactFinger finger, int obj,
            float distance, double time, bool valid = true)
        {
            return new FingerContactSample
            {
                Hand = hand,
                Finger = finger,
                ObjectId = obj,
                SignedDistance = distance,
                Point = new Vector3(0.1f, 0.2f, 0.3f),
                Normal = Vector3.up,
                Time = time,
                Valid = valid,
                TruthSource = FingerContactTruthSource.EngineCollision,
            };
        }

        // ------------------------------------------------------------------
        // The immutable input artifact: samples + debounce, parsed from the
        // vendored fixture file. Nothing in this class hardcodes the feed.
        // ------------------------------------------------------------------
        sealed class InputArtifact
        {
            public string Scenario;
            public int EnterSamples;
            public int ExitSamples;
            public List<FingerContactSample> Samples = new List<FingerContactSample>();

            public static InputArtifact Load(string fileName)
            {
                var doc = GoldenJson.Parse(System.IO.File.ReadAllText(
                    "Assets/VirtualHand/Tests/DifferentialFixtures/" + fileName,
                    System.Text.Encoding.UTF8));
                var a = new InputArtifact();
                a.Scenario = (string)doc["scenario"];
                var debounce = (IDictionary<string, object>)doc["debounce"];
                a.EnterSamples = (int)Convert.ToDouble(debounce["enterSamples"], CultureInfo.InvariantCulture);
                a.ExitSamples = (int)Convert.ToDouble(debounce["exitSamples"], CultureInfo.InvariantCulture);
                foreach (var raw in (List<object>)doc["samples"])
                {
                    var s = (IDictionary<string, object>)raw;
                    a.Samples.Add(S(
                        FingerContactHand.Right, FingerContactFinger.Index,
                        (int)Convert.ToDouble(s["object_id"], CultureInfo.InvariantCulture),
                        (float)Convert.ToDouble(s["signed_distance_m"], CultureInfo.InvariantCulture),
                        Convert.ToDouble(s["t"], CultureInfo.InvariantCulture),
                        (bool)s["valid"]));
                }
                return a;
            }
        }

        /// <summary>Minimal JSON reader ( delegates to the adapter-free parser used in H05 ).</summary>
        static class GoldenJson
        {
            public static IDictionary<string, object> Parse(string json)
            {
                // strip a UTF-8 BOM: File.ReadAllText can leave it at index 0
                // and it would fall through to the number parser
                if (json.Length > 0 && json[0] == '\uFEFF') json = json.Substring(1);
                int pos = 0;
                var value = ParseValue(json, ref pos);
                return (IDictionary<string, object>)value;
            }

            static object ParseValue(string s, ref int pos)
            {
                SkipWs(s, ref pos);
                char c = s[pos];
                if (c == '{') return ParseObject(s, ref pos);
                if (c == '[') return ParseArray(s, ref pos);
                if (c == '"') return ParseString(s, ref pos);
                if (pos + 4 <= s.Length && s.Substring(pos, 4) == "true") { pos += 4; return true; }
                if (pos + 5 <= s.Length && s.Substring(pos, 5) == "false") { pos += 5; return false; }
                if (pos + 4 <= s.Length && s.Substring(pos, 4) == "null") { pos += 4; return null; }
                return ParseNumber(s, ref pos);
            }

            static IDictionary<string, object> ParseObject(string s, ref int pos)
            {
                var d = new Dictionary<string, object>();
                pos++; // {
                SkipWs(s, ref pos);
                if (s[pos] == '}') { pos++; return d; }
                while (true)
                {
                    SkipWs(s, ref pos);
                    string key = ParseString(s, ref pos);
                    SkipWs(s, ref pos);
                    pos++; // :
                    d[key] = ParseValue(s, ref pos);
                    SkipWs(s, ref pos);
                    if (s[pos] == ',') { pos++; continue; }
                    pos++; // }
                    return d;
                }
            }

            static List<object> ParseArray(string s, ref int pos)
            {
                var l = new List<object>();
                pos++; // [
                SkipWs(s, ref pos);
                if (s[pos] == ']') { pos++; return l; }
                while (true)
                {
                    l.Add(ParseValue(s, ref pos));
                    SkipWs(s, ref pos);
                    if (s[pos] == ',') { pos++; continue; }
                    pos++; // ]
                    return l;
                }
            }

            static string ParseString(string s, ref int pos)
            {
                pos++; // opening quote
                var sb = new StringBuilder();
                while (s[pos] != '"')
                {
                    if (s[pos] == '\\') { pos++; sb.Append(s[pos]); }
                    else sb.Append(s[pos]);
                    pos++;
                }
                pos++; // closing quote
                return sb.ToString();
            }

            static object ParseNumber(string s, ref int pos)
            {
                int start = pos;
                while (pos < s.Length && "-+.eE0123456789".IndexOf(s[pos]) >= 0) pos++;
                string token = s.Substring(start, pos - start);
                double v;
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                    throw new FormatException("ParseNumber failed at offset " + start +
                        " token=[" + (token.Length == 0 ? "<empty>" : token) +
                        "] context=[" + s.Substring(Math.Max(0, start - 20), Math.Min(40, s.Length - Math.Max(0, start - 20))) + "]");
                return v;
            }

            static void SkipWs(string s, ref int pos)
            {
                while (pos < s.Length && (s[pos] == ' ' || s[pos] == '\n' || s[pos] == '\r' || s[pos] == '\t')) pos++;
            }
        }

        /// <summary>Drive the real state machine with exactly the frozen samples.</summary>
        static List<FingerContactEvent> Drive(InputArtifact input)
        {
            var m = new FingerContactStateMachine(
                -0.005f, 0.005f, input.EnterSamples, input.ExitSamples);
            foreach (var s in input.Samples) m.Step(s);
            return new List<FingerContactEvent>(m.Events);
        }

        static string Kind(FingerContactEventType t)
        {
            switch (t)
            {
                case FingerContactEventType.Down: return "Down";
                case FingerContactEventType.Contact: return "Contact";
                case FingerContactEventType.Held: return "Held";
                case FingerContactEventType.Up: return "Up";
                default: return "Cancel";
            }
        }

        /// <summary>Real Unity-trace exporter over driven events.</summary>
        static string ExportTrace(string scenario, List<FingerContactEvent> events)
        {
            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"schema\": \"").Append(Schema).Append("\",\n");
            sb.Append("  \"source\": \"unity://FingerContactStateMachine\",\n");
            sb.Append("  \"scenario\": \"").Append(scenario).Append("\",\n");
            sb.Append("  \"events\": [\n");
            ulong seq = 1;
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                sb.Append("    {\n");
                sb.Append("      \"kind\": \"").Append(Kind(e.Type)).Append("\",\n");
                sb.Append("      \"hand\": \"").Append(e.Hand == FingerContactHand.Left ? "left" : "right").Append("\",\n");
                sb.Append("      \"finger\": \"").Append(e.Finger).Append("\",\n");
                sb.Append("      \"object_id\": \"").Append(e.ObjectId).Append("\",\n");
                sb.Append("      \"timestamp_s\": ").Append(e.Time.ToString("0.0", CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("      \"sequence\": ").Append(seq).Append(",\n");
                sb.Append("      \"truth_grade\": \"SYNTHETIC\",\n");
                sb.Append("      \"reason\": ").Append(
                    e.Type == FingerContactEventType.Cancel && e.CancelReason == FingerContactCancelReason.ObjectSwitch
                        ? "\"OBJECT_SWITCH\"" : "null").Append("\n");
                sb.Append("    }");
                if (i < events.Count - 1) sb.Append(',');
                sb.Append('\n');
                seq++;
            }
            sb.Append("  ]\n}\n");
            return sb.ToString();
        }

        /// <summary>Frozen DS reference parsed from the vendored fixture.</summary>
        sealed class ReferenceEvent
        {
            public string Kind;
            public double Time;
            public string ObjectId;
            public string Reason;
        }

        static List<ReferenceEvent> LoadReference(string fileName, string scenario)
        {
            return LoadReference(fileName, scenario, requireSameScenario: true);
        }

        static List<ReferenceEvent> LoadReference(string fileName, string scenario, bool requireSameScenario)
        {
            var doc = GoldenJson.Parse(System.IO.File.ReadAllText(
                "Assets/VirtualHand/Tests/DifferentialFixtures/" + fileName,
                System.Text.Encoding.UTF8));
            if (requireSameScenario)
                Assert.AreEqual(scenario, (string)doc["scenario"], "fixture scenario mismatch");
            var list = new List<ReferenceEvent>();
            foreach (var raw in (List<object>)doc["events"])
            {
                var e = (IDictionary<string, object>)raw;
                list.Add(new ReferenceEvent
                {
                    Kind = (string)e["kind"],
                    Time = Convert.ToDouble(e["timestamp_s"], CultureInfo.InvariantCulture),
                    ObjectId = (string)e["object_id"],
                    Reason = e["reason"] == null ? null : (string)e["reason"],
                });
            }
            return list;
        }

        /// <summary>
        /// Neutral comparator with the two accepted gates. full = kinds, times,
        /// objects, reasons and counts must match; edge = kinds and objects
        /// only (per-event ordering, no time equality). Returns divergences.
        /// </summary>
        static List<string> Compare(List<FingerContactEvent> actual, List<ReferenceEvent> reference, bool fullGate)
        {
            var divergences = new List<string>();
            if (fullGate && actual.Count != reference.Count)
                divergences.Add("count " + actual.Count + " vs " + reference.Count);

            int n = Math.Min(actual.Count, reference.Count);
            for (int i = 0; i < n; i++)
            {
                var a = actual[i];
                var r = reference[i];
                if (Kind(a.Type) != r.Kind)
                    divergences.Add(i + " kind " + Kind(a.Type) + " vs " + r.Kind);
                if (a.ObjectId.ToString(CultureInfo.InvariantCulture) != r.ObjectId)
                    divergences.Add(i + " object " + a.ObjectId + " vs " + r.ObjectId);
                if (fullGate)
                {
                    if (Math.Abs(a.Time - r.Time) > 1e-9)
                        divergences.Add(i + " time " + a.Time + " vs " + r.Time);
                    string reason = a.Type == FingerContactEventType.Cancel
                        ? (a.CancelReason == FingerContactCancelReason.ObjectSwitch ? "OBJECT_SWITCH" : "?")
                        : null;
                    if (reason != r.Reason)
                        divergences.Add(i + " reason " + reason + " vs " + r.Reason);
                }
            }
            return divergences;
        }

        /// <summary>
        /// The frozen oracle output embedded in the input artifact: one
        /// artifact carries samples, debounce AND the canonical expected
        /// events, so the exporter and comparator can never drift apart.
        /// </summary>
        static List<ReferenceEvent> LoadReferenceEvents(InputArtifact input)
        {
            var doc = GoldenJson.Parse(System.IO.File.ReadAllText(
                "Assets/VirtualHand/Tests/DifferentialFixtures/" + ArtifactFileName(input.Scenario),
                System.Text.Encoding.UTF8));
            var list = new List<ReferenceEvent>();
            foreach (var raw in (List<object>)doc["expected_events"])
            {
                var e = (IDictionary<string, object>)raw;
                list.Add(new ReferenceEvent
                {
                    Kind = (string)e["kind"],
                    Time = Convert.ToDouble(e["timestamp_s"], CultureInfo.InvariantCulture),
                    ObjectId = (string)e["object_id"],
                    Reason = e["reason"] == null ? null : (string)e["reason"],
                });
            }
            return list;
        }

        static string ArtifactFileName(string scenario)
        {
            return scenario == "right-index-cross-object-drag"
                ? "H08-023-input-cross-object.json"
                : "H08-023-input-press-hold-release.json";
        }

                [Test]
        public void FrozenFixture1_PressHoldRelease_ZeroComparatorDivergences()
        {
            var input = InputArtifact.Load("H08-023-input-press-hold-release.json");
            var events = Drive(input);
            string exported = ExportTrace(input.Scenario, events);

            System.IO.File.WriteAllText(
                "Assets/VirtualHand/evidence/GLM-H08-023-unity-trace-press-hold-release.json",
                exported, new UTF8Encoding(false));

            // gate 1: full comparator against the frozen DS reference
            var reference = LoadReference("CODEX-H08-002-ds-trace.json", input.Scenario);
            var full = Compare(events, reference, fullGate: true);
            Assert.AreEqual(0, full.Count, "full-gate divergences: " + string.Join("; ", full.ToArray()));

            // gate 2: edge-only comparator
            var edge = Compare(events, reference, fullGate: false);
            Assert.AreEqual(0, edge.Count, "edge-gate divergences: " + string.Join("; ", edge.ToArray()));

            // input consistency: feeding the same immutable artifact again
            // yields a byte-identical trace (deterministic real exporter)
            var again = Drive(input);
            Assert.AreEqual(exported, ExportTrace(input.Scenario, again),
                "same-run export must be byte-identical for the same frozen input");
        }

        [Test]
        public void FrozenFixture2_CrossObjectSwitch_PreservesCancelReasonAndOrdering()
        {
            var input = InputArtifact.Load("H08-023-input-cross-object.json");
            var events = Drive(input);
            string exported = ExportTrace(input.Scenario, events);
            System.IO.File.WriteAllText(
                "Assets/VirtualHand/evidence/GLM-H08-023-unity-trace-cross-object.json",
                exported, new UTF8Encoding(false));

            // neutral comparator, both gates. The reference events are the
            // frozen DS-H08-001 oracle output for THESE three samples, embedded
            // in the immutable input artifact itself (expected_events) - the
            // same artifact is consumed by both exporters and the comparator
            var reference = LoadReferenceEvents(input);
            var full = Compare(events, reference, fullGate: true);
            Assert.AreEqual(0, full.Count, "full-gate divergences: " + string.Join("; ", full.ToArray()));
            var edge = Compare(events, reference, fullGate: false);
            Assert.AreEqual(0, edge.Count, "edge-gate divergences: " + string.Join("; ", edge.ToArray()));

            // terminal grammar on top (verified by executing the frozen
            // contact_oracle.py on these three samples): the switch is a
            // Cancel with its reason; the switch sample only OPENS the new
            // pending episode - it does not confirm a Down, and the old
            // object is never reported released
            Assert.AreEqual(FingerContactEventType.Cancel, events[2].Type);
            Assert.AreEqual(101, events[2].ObjectId);
            Assert.AreEqual(FingerContactCancelReason.ObjectSwitch, events[2].CancelReason);
            foreach (var e in events)
                Assert.IsFalse(e.Type == FingerContactEventType.Down && e.ObjectId == 202,
                    "the switch sample must not confirm a Down on the new object");

            // determinism on the same frozen input
            var again = Drive(input);
            Assert.AreEqual(exported, ExportTrace(input.Scenario, again),
                "same-run export must be byte-identical for the same frozen input");
        }

        [Test]
        public void Rework3_InputArtifactMismatch_FailsTheComparison()
        {
            // the comparator must FAIL on fixture mismatch: feed the
            // cross-object input while claiming the press-hold-release
            // scenario reference
            var wrongInput = InputArtifact.Load("H08-023-input-cross-object.json");
            var events = Drive(wrongInput);
            var reference = LoadReference("CODEX-H08-002-ds-trace.json",
                "right-index-press-hold-release-debounce2");
            var full = Compare(events, reference, fullGate: true);
            Assert.Greater(full.Count, 0,
                "a mismatched input artifact must produce comparator divergences");
        }
    }
}
