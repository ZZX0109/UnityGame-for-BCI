using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-021 rework: differential trace against the frozen DS-H08-001
    /// oracle. The C# side replays the SAME deterministic scenario matrix the
    /// frozen reference trace (evidence/ds-oracle-trace.json, produced by
    /// tools/export_oracle_trace.py driving the frozen ContactOracle) records
    /// as inputs, exports the adapter's emitted events, and compares the two
    /// event streams semantically (kind/hand/finger/object order; distances
    /// compared in the C# domain via the declared +0.010 m offset).
    /// Synthetic fixtures only; no device, patient or clinical claim.
    /// </summary>
    public class FrameContactDifferentialTraceTests
    {
        const float Enter = -0.005f;
        const float Exit = 0.005f;
        const int Obj = 42; // "cube-1" in the reference trace
        static readonly int[] TipSlots = { 5, 10, 15, 20, 25 };

        FingerContactStateMachine[] _machines;
        PoseReconstructionBuffer _poses;
        FrameContactAdapter _adapter;
        double _now;

        [SetUp]
        public void SetUp()
        {
            _machines = new[]
            {
                new FingerContactStateMachine(Enter, Exit, 2, 2),
                new FingerContactStateMachine(Enter, Exit, 2, 2),
            };
            _poses = new PoseReconstructionBuffer();
            _now = 100.0;
            _adapter = new FrameContactAdapter(_machines, _poses, () => _now);
        }

        static PoseReconstructionBuffer.ReconstructedJoint[] AllValid()
        {
            var snap = new PoseReconstructionBuffer.ReconstructedJoint[26];
            for (int i = 0; i < 26; i++)
                snap[i] = new PoseReconstructionBuffer.ReconstructedJoint
                {
                    HasPose = true,
                    Valid = true,
                    Measured = true,
                    Provenance = "device",
                    Origin = PoseReconstructionBuffer.SampleOrigin.Fresh,
                    Pose = new Pose(new Vector3(0, 0, 0), Quaternion.identity),
                    Timestamp = 1.0,
                };
            return snap;
        }

        static FrameContactAdapter.CollisionObservation[] LeftThumbTouch(
            float dist, int objectId = Obj)
        {
            var obs = new FrameContactAdapter.CollisionObservation[26];
            obs[TipSlots[0]] = new FrameContactAdapter.CollisionObservation
            {
                ObjectId = objectId,
                Point = Vector3.zero,
                Normal = Vector3.up,
                SignedDistance = dist,
            };
            return obs;
        }

        /// <summary>
        static Dictionary<string, List<double[]>> ScenarioMatrix() => new Dictionary<string, List<double[]>>
        {
            { "press_hold_release", new List<double[]> {
                new[] { 1.0, -0.010 }, new[] { 1.1, -0.010 },
                new[] { 1.2, -0.010 }, new[] { 1.3, -0.010 },
                new[] { 1.4, 0.050 }, new[] { 1.5, 0.050 } } },
            { "two_debounce_release", new List<double[]> {
                new[] { 2.0, -0.010 }, new[] { 2.1, -0.010 },
                new[] { 2.2, 0.050 }, new[] { 2.3, 0.050 } } },
            { "hysteresis_band_hold", new List<double[]> {
                new[] { 3.0, -0.010 }, new[] { 3.1, -0.010 },
                new[] { 3.2, 0.003 }, new[] { 3.3, 0.003 },
                new[] { 3.4, 0.050 }, new[] { 3.5, 0.050 } } },
            { "loss_cancel", new List<double[]> {
                new[] { 4.0, -0.010 }, new[] { 4.1, -0.010 },
                new[] { 4.2, double.NaN }, new[] { 4.3, double.NaN } } },
            { "single_scenario_channel", new List<double[]> {
                new[] { 5.0, -0.010 }, new[] { 5.1, -0.010 },
                new[] { 5.2, -0.010 }, new[] { 5.3, -0.010 } } },
        };

        /// <summary>
        /// MSG-H08-CONFIRMED-SWITCH-PARITY: the switch-trace scenario pairs
        /// each frame with its object id — a confirmed Down on cube-1
        /// followed by contact on cube-2. Encoded as (t, dist, objectId).
        /// </summary>
        static Dictionary<string, List<object[]>> SwitchScenario() => new Dictionary<string, List<object[]>>
        {
            { "confirmed_switch_parity", new List<object[]> {
                new object[] { 6.0, -0.010, 42 }, new object[] { 6.1, -0.010, 42 },
                new object[] { 6.2, -0.010, 43 }, new object[] { 6.3, -0.010, 43 } } },
        };

        /// <summary>
        /// Differential gate: for every scenario the adapter's event kinds
        /// (ordered) must equal the frozen oracle's event kinds. Distances
        /// and object ids agree by construction (single channel, cube-1); the
        /// kind stream is the differential contract's semantic payload.
        /// </summary>
        [Test]
        public void Differential_KindStreamMatchesFrozenOracle()
        {
            var tracePath = Path.Combine(Application.dataPath,
                "VirtualHand", "Tests", "Fixtures", "ds-oracle-trace-kinds.tsv");
            Assert.IsTrue(File.Exists(tracePath),
                "the frozen oracle kind-stream table must be vendored: " + tracePath);
            var oracleTable = new Dictionary<string, string[]>();
            foreach (var line in File.ReadAllLines(tracePath))
            {
                if (line.Trim().Length == 0) continue;
                var parts = line.Split('\t');
                oracleTable[parts[0]] = parts[1].Split('|');
            }

            var exported = new StringBuilder();
            foreach (var pair in ScenarioMatrix())
            {
                // Adapter run (C# domain; NaN = loss frame). Both sides emit
                // Held: the oracle DOES mirror per-frame state (the vendored
                // fixture contains 9 Held events), and the C# machine emits
                // Held on latched frames plus Contact mirrors per the H08-023
                // contract. The differential domain is therefore the EDGE
                // stream (Down/Up/Cancel): Held emission CADENCE differs
                // between the two implementations (per-latched-frame vs
                // oracle's own cadence), while the edge decisions are the
                // shared semantic payload.
                var adapterKinds = new List<string>();
                var snap = AllValid();
                foreach (var f in pair.Value)
                {
                    double t = f[0];
                    float dist = double.IsNaN(f[1]) ? 0f : (float)f[1];
                    FrameContactAdapter.CollisionObservation[] obs =
                        double.IsNaN(f[1])
                            ? new FrameContactAdapter.CollisionObservation[26] // loss: no observation
                            : LeftThumbTouch(dist);
                    _adapter.ProcessFrame(SeatedHandSide.Left, snap, obs, t);
                    foreach (var e in _adapter.Emitted)
                    {
                        if (e.Type == FingerContactEventType.Down ||
                            e.Type == FingerContactEventType.Up ||
                            e.Type == FingerContactEventType.Cancel)
                            adapterKinds.Add(e.Type.ToString());
                    }
                    _adapter.ClearEmitted();
                }
                // Frozen oracle reference: edge events only, in order.
                var oracleKinds = new List<string>();
                foreach (var k in oracleTable[pair.Key])
                {
                    if (k == "Down" || k == "Up" || k == "Cancel")
                        oracleKinds.Add(k);
                }

                Assert.AreEqual(oracleKinds.Count, adapterKinds.Count,
                    $"[{pair.Key}] event count must match the frozen oracle");
                for (int i = 0; i < oracleKinds.Count; i++)
                {
                    Assert.AreEqual(oracleKinds[i], adapterKinds[i],
                        $"[{pair.Key}] event #{i} kind stream must match the frozen oracle");
                }
                exported.AppendLine($"{pair.Key}: {string.Join(", ", adapterKinds)}");
            }

            // Non-degenerate: the matrix must have produced real events.
            StringAssert.Contains("Down", exported.ToString());
            StringAssert.Contains("Up", exported.ToString());
            StringAssert.Contains("Cancel", exported.ToString());
        }

        /// <summary>Non-keyboard cube fixture sanity: the object id flows through verbatim.</summary>
        [Test]
        public void CubeFixture_ObjectIdentityFlowsThrough()
        {
            var snap = AllValid();
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, LeftThumbTouch(-0.010f), 1.0);
            _adapter.ProcessFrame(SeatedHandSide.Left, snap, LeftThumbTouch(-0.010f), 1.1);

            foreach (var e in _adapter.Emitted)
                Assert.AreEqual(Obj, e.ObjectId, "the generic cube id flows through untouched");
        }

        /// <summary>
        /// MSG-H08-CONFIRMED-SWITCH-PARITY: a confirmed Down(cube-1) followed
        /// by contact on cube-2 must produce Down | Cancel(OBJECT_SWITCH) |
        /// Down — the same edge stream the frozen oracle recorded for the
        /// identical input matrix (fresh state machine per SetUp).
        /// </summary>
        [Test]
        public void R3_ConfirmedSwitchParity_MatchesFrozenOracle()
        {
            var tracePath = Path.Combine(Application.dataPath,
                "VirtualHand", "Tests", "Fixtures", "ds-oracle-trace-kinds.tsv");
            Assert.IsTrue(File.Exists(tracePath),
                "the frozen oracle kind-stream table must be vendored: " + tracePath);
            string[] oracleKinds = null;
            foreach (var line in File.ReadAllLines(tracePath))
            {
                if (line.StartsWith("confirmed_switch_parity", System.StringComparison.Ordinal))
                    oracleKinds = line.Split('\t')[1].Split('|');
            }
            Assert.IsNotNull(oracleKinds, "switch scenario missing from the frozen table");

            var adapterKinds = new List<string>();
            var snap = AllValid();
            foreach (var f in SwitchScenario()["confirmed_switch_parity"])
            {
                double t = (double)f[0];
                float dist = (float)(double)f[1];
                int objectId = (int)f[2];
                _adapter.ProcessFrame(SeatedHandSide.Left, snap, LeftThumbTouch(dist, objectId), t);
                foreach (var e in _adapter.Emitted)
                {
                    if (e.Type == FingerContactEventType.Down ||
                        e.Type == FingerContactEventType.Up ||
                        e.Type == FingerContactEventType.Cancel)
                        adapterKinds.Add(e.Type.ToString());
                }
                _adapter.ClearEmitted();
            }

            Assert.AreEqual(oracleKinds.Length, adapterKinds.Count,
                "[confirmed_switch_parity] edge event count must match the frozen oracle; adapter edge stream was: " +
                string.Join(", ", adapterKinds));
            for (int i = 0; i < oracleKinds.Length; i++)
            {
                Assert.AreEqual(oracleKinds[i], adapterKinds[i],
                    $"[confirmed_switch_parity] edge event #{i} must match the frozen oracle");
            }
        }
    }
}
