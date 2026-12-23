using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class ContactDifferentialTraceExportTests
    {
        [Serializable]
        private sealed class Trace
        {
            public string schema;
            public string source;
            public string scenario;
            public List<Event> events = new List<Event>();
        }

        [Serializable]
        private sealed class Event
        {
            public string kind;
            public string hand;
            public string finger;
            public string object_id;
            public double timestamp_s;
            public ulong sequence;
            public string truth_grade;
            public string reason;
        }

        private static FingerContactSample Sample(float distance, double time, int objectId = 101)
        {
            return new FingerContactSample
            {
                Hand = FingerContactHand.Right,
                Finger = FingerContactFinger.Index,
                ObjectId = objectId,
                SignedDistance = distance,
                Point = new Vector3(0.1f, 0.2f, 0.3f),
                Normal = Vector3.up,
                Time = time,
                Valid = true,
                TruthSource = FingerContactTruthSource.EngineCollision,
            };
        }

        [Test]
        public void ExportCanonicalComparatorTrace()
        {
            var machine = new FingerContactStateMachine(-0.005f, 0.005f, 2, 2);
            float[] distances = { -0.02f, -0.02f, -0.03f, 0.02f, 0.02f };
            for (int i = 0; i < distances.Length; i++)
                machine.Step(Sample(distances[i], i + 1.0));

            var trace = new Trace
            {
                schema = "neuralife.virtual-hand.contact-trace/1.0.0",
                source = "GLM-H08-014@3f7536e/Unity-2022.3.62f3c1",
                scenario = "right-index-press-hold-release-debounce2",
            };
            foreach (var item in machine.Events)
            {
                trace.events.Add(new Event
                {
                    kind = item.Type.ToString(),
                    hand = item.Hand.ToString().ToLowerInvariant(),
                    finger = item.Finger.ToString(),
                    object_id = item.ObjectId.ToString(),
                    timestamp_s = item.Time,
                    sequence = item.Sequence,
                    truth_grade = item.TruthSource.ToString(),
                    reason = null,
                });
            }

            string output = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "CODEX-H08-002-glm-trace.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, JsonUtility.ToJson(trace, true) + Environment.NewLine);
            Assert.That(trace.events.Count, Is.EqualTo(4));
            Assert.That(trace.events[0].kind, Is.EqualTo("Contact"));
            Assert.That(trace.events[1].kind, Is.EqualTo("Down"));
            Assert.That(trace.events[2].kind, Is.EqualTo("Held"));
            Assert.That(trace.events[3].kind, Is.EqualTo("Up"));
        }

        [Test]
        public void ExportObjectSwitchTrace()
        {
            var machine = new FingerContactStateMachine(-0.005f, 0.005f, 2, 1);
            machine.Step(Sample(-0.02f, 1.0, 101));
            machine.Step(Sample(-0.02f, 2.0, 101));
            machine.Step(Sample(-0.02f, 3.0, 202));

            var trace = new Trace
            {
                schema = "neuralife.virtual-hand.contact-trace/1.0.0",
                source = "GLM-H08-014@3f7536e/Unity-2022.3.62f3c1",
                scenario = "right-index-object-switch",
            };
            foreach (var item in machine.Events)
            {
                trace.events.Add(new Event
                {
                    kind = item.Type.ToString(),
                    hand = item.Hand.ToString().ToLowerInvariant(),
                    finger = item.Finger.ToString(),
                    object_id = item.ObjectId.ToString(),
                    timestamp_s = item.Time,
                    sequence = item.Sequence,
                    truth_grade = item.TruthSource.ToString(),
                    reason = null,
                });
            }

            string output = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "CODEX-H08-002-glm-object-switch.json"));
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.WriteAllText(output, JsonUtility.ToJson(trace, true) + Environment.NewLine);
            Assert.That(trace.events.Count, Is.EqualTo(4));
            Assert.That(trace.events[0].kind, Is.EqualTo("Contact"));
            Assert.That(trace.events[1].kind, Is.EqualTo("Down"));
            Assert.That(trace.events[2].kind, Is.EqualTo("Up"));
            Assert.That(trace.events[2].object_id, Is.EqualTo("101"));
            Assert.That(trace.events[3].kind, Is.EqualTo("Contact"));
            Assert.That(trace.events[3].object_id, Is.EqualTo("202"));
        }
    }
}
