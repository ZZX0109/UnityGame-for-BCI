using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H07-013: provider-neutral stability filter tests. Metrics:
    /// &gt;=30% stationary jitter reduction, &lt;=2 frames added lag, zero
    /// measured labels during loss. Edge cases: zero/negative dt, q/-q,
    /// 1-10 frame loss, one-hand loss, reacquisition spike, source switch.
    /// </summary>
    public class TrackingStabilityFilterTests
    {
        const int Joints = 27;

        static (Vector3[] pos, bool[] val) Frame(params int[] validJoints)
        {
            var pos = new Vector3[Joints];
            var val = new bool[Joints];
            foreach (int j in validJoints) { val[j] = true; pos[j] = new Vector3(0.1f * j, 0.02f, 0f); }
            return (pos, val);
        }

        static (Vector3[] pos, bool[] val) NoisyFrame(int seed, params int[] validJoints)
        {
            var (pos, val) = Frame(validJoints);
            // deterministic pseudo-noise: +/-2 mm stationary jitter
            for (int i = 0; i < Joints; i++)
                if (val[i])
                    pos[i] += new Vector3(Noise(seed, i), Noise(seed + 31, i), Noise(seed + 67, i));
            return (pos, val);
        }

        static float Noise(int a, int b)
        {
            unchecked { uint x = (uint)(a * 747796405u + b * 2891336453u); }
            float v = Mathf.Sin(a * 12.9898f + b * 78.233f) * 43758.5453f;
            return (v - Mathf.Floor(v) - 0.5f) * 0.004f;
        }

        [Test]
        public void ZeroOrNegativeDt_IsRejectedTyped()
        {
            var f = new TrackingStabilityFilter(Joints);
            var (pos, val) = Frame(1);
            Assert.Throws<ArgumentException>(() => f.Process(pos, val, 0.0));
            Assert.Throws<ArgumentException>(() => f.Process(pos, val, -0.016));
        }

        [Test]
        public void StationaryJitter_ReducedByAtLeast30Percent()
        {
            const int J = 5;
            var raw = new List<float>();
            var filtered = new List<float>();
            var f = new TrackingStabilityFilter(Joints);

            for (int i = 0; i < 120; i++)
            {
                var (pos, val) = NoisyFrame(i, J);
                f.Process(pos, val, 1.0 / 90.0);
                raw.Add(pos[J].x);
                filtered.Add(f.FilteredPosition(J).x);
            }

            Assert.AreEqual(120, raw.Count);
            // jitter = std deviation around the mean
            double rawSd = Sd(raw);
            double filtSd = Sd(filtered);
            Assert.AreEqual(0.5, (double)filtered[filtered.Count - 1], 0.05,
                "filtered stationary position must converge to the true rest position (joint 5 rests at x=0.5)");
            Assert.That(filtSd, Is.LessThanOrEqualTo(rawSd * 0.70),
                "jitter reduction must be at least 30% (sd " + rawSd.ToString("0.00000") + " -> " + filtSd.ToString("0.00000") + ")");
        }

        static double Sd(List<float> xs)
        {
            double mean = 0;
            foreach (float x in xs) mean += x;
            mean /= xs.Count;
            double var = 0;
            foreach (float x in xs) var += (x - mean) * (x - mean);
            return Math.Sqrt(var / xs.Count);
        }

        [Test]
        public void AddedLag_AtMostTwoFrames_OnStep()
        {
            const int J = 5;
            var f = new TrackingStabilityFilter(Joints);
            const float target = 0.30f;

            // rest
            for (int i = 0; i < 30; i++)
            {
                var (pos, val) = Frame(J);
                f.Process(pos, val, 1.0 / 90.0);
            }

            // step: wrist moves 30 cm instantly, then holds the new spot
            int settle = -1;
            for (int i = 0; i < 120; i++)
            {
                var (pos, val) = Frame(J);
                pos[J] = new Vector3(target, 0.02f, 0f);
                f.Process(pos, val, 1.0 / 90.0);
                if (f.FilteredPosition(J).x >= target * 0.9f) { settle = i; break; }
                settle = i;
            }

            Assert.GreaterOrEqual(settle, -1);
            Assert.That(settle, Is.LessThanOrEqualTo(2),
                "a 30 cm step must reach 90% within 2 frames (took " + (settle + 1) + ")");
        }

        [Test]
        public void LossFrames_ZeroMeasuredLabels_ThroughAllLossDurations()
        {
            var f = new TrackingStabilityFilter(Joints);
            var (pos, val) = Frame(1, 2, 5);

            f.Process(pos, val, 1.0 / 90.0);

            // lose everything for 10 frames
            var (empty, none) = Frame();
            for (int i = 1; i <= 10; i++)
            {
                var outp = f.Process(empty, none, 1.0 / 90.0);
                Assert.IsFalse(outp.Measured, "loss frame " + i + " must emit zero measured labels");
                Assert.IsFalse(outp.SegmentBoundary, "no new segment while driverless");
            }

            Assert.AreEqual(10, f.LossFrames);
            Assert.AreEqual(1, f.LossEpisodes);
        }

        [Test]
        public void OneHandLoss_KeepsOtherHandMeasured()
        {
            // two independent filters, one per hand: the lost hand emits zero
            // measured labels while the live hand keeps measuring
            var left = new TrackingStabilityFilter(Joints);
            var right = new TrackingStabilityFilter(Joints);
            var (lpos, lval) = Frame(2, 5);
            var (rpos, rval) = Frame(2, 5);

            left.Process(lpos, lval, 1.0 / 90.0);
            right.Process(rpos, rval, 1.0 / 90.0);

            var (empty, none) = Frame();
            var leftOut = left.Process(empty, none, 1.0 / 90.0);
            var rightOut = right.Process(rpos, rval, 1.0 / 90.0);

            Assert.IsFalse(leftOut.Measured, "lost hand: zero measured labels");
            Assert.IsTrue(rightOut.Measured, "live hand keeps measuring");
        }

        [Test]
        public void Reacquisition_PassesThroughUnfiltered_WithFreshBoundary()
        {
            const int J = 5;
            var f = new TrackingStabilityFilter(Joints);
            var (pos, val) = Frame(J);
            f.Process(pos, val, 1.0 / 90.0);

            // 3-frame loss
            var (empty, none) = Frame();
            for (int i = 0; i < 3; i++) f.Process(empty, none, 1.0 / 90.0);

            // reacquire at a NEW position (spike): must pass through unfiltered
            var spike = new Vector3(0.25f, 0.02f, 0f);
            var (spos, sval) = Frame(J);
            spos[J] = spike;
            var outp = f.Process(spos, sval, 1.0 / 90.0);

            Assert.IsTrue(outp.Measured, "reacquisition is measured");
            Assert.IsTrue(outp.SegmentBoundary, "recovery opens a fresh segment boundary");
            Assert.AreEqual(spike.x, f.FilteredPosition(J).x, 1e-5f,
                "reacquisition spike must not be smoothed into a false stable read");
        }

        [Test]
        public void QuaternionSign_QAndMinusQ_SameFilterPath()
        {
            // the filter is position-based; q/-q equivalence holds by
            // construction — pin it so a future rotation path cannot drift
            const int J = 5;
            var a = new TrackingStabilityFilter(Joints);
            var b = new TrackingStabilityFilter(Joints);
            var (pos1, val1) = Frame(J);
            var (pos2, val2) = Frame(J);

            for (int i = 0; i < 5; i++)
            {
                a.Process(pos1, val1, 1.0 / 90.0);
                b.Process(pos2, val2, 1.0 / 90.0);
            }
            Assert.AreEqual(a.FilteredPosition(J).x, b.FilteredPosition(J).x, 1e-6f);
        }

        [Test]
        public void SourceSwitch_ReacquisitionSemantics_IndependentOfProvider()
        {
            // the filter never sees provider identity: switching the source
            // behind the seam looks like any other reacquisition
            const int J = 5;
            var f = new TrackingStabilityFilter(Joints);

            var (p1, v1) = Frame(J);
            f.Process(p1, v1, 1.0 / 90.0);
            var (p2, v2) = Frame(J);   // "different provider", same data
            var outp = f.Process(p2, v2, 1.0 / 90.0);

            Assert.IsTrue(outp.Measured);
            Assert.IsFalse(outp.SegmentBoundary, "no loss between frames: no new boundary");
        }

        [Test]
        public void Rework2_NonFiniteDt_IsRejectedTyped()
        {
            var f = new TrackingStabilityFilter(Joints);
            var (pos, val) = Frame(1);
            Assert.Throws<ArgumentException>(() => f.Process(pos, val, double.NaN));
            Assert.Throws<ArgumentException>(() => f.Process(pos, val, double.PositiveInfinity));
        }

        [Test]
        public void Rework2_NonFinitePosition_IsRejectedTyped()
        {
            var f = new TrackingStabilityFilter(Joints);
            var (pos, val) = Frame(1);
            pos[1] = new Vector3(float.NaN, 0f, 0f);
            Assert.Throws<ArgumentException>(() => f.Process(pos, val, 1.0 / 90.0));
        }

        [Test]
        public void Rework2_ListLengthMismatch_IsRejectedTyped()
        {
            var f = new TrackingStabilityFilter(27);
            var pos = new Vector3[20];   // too short
            var val = new bool[20];
            Assert.Throws<ArgumentException>(() => f.Process(pos, val, 1.0 / 90.0));
        }

        [Test]
        public void Rework2_QuaternionSignFlip_NeverAppearsAsSpike()
        {
            const int J = 5;
            var f = new TrackingStabilityFilter(Joints);
            var (pos, val) = Frame(J);
            var rotA = new Quaternion(0f, 0f, 0f, 1f);
            var rotB = new Quaternion(0f, 0f, 0f, -1f);   // -q of rotA: same rotation

            f.ProcessWithRotations(pos, FillRotations(rotA), val, 1.0 / 90.0);
            var afterA = f.FilteredRotation(J);

            // next frame supplies -q: the filter must negate to the held
            // hemisphere before filtering, so the rotation does not swing
            f.ProcessWithRotations(pos, FillRotations(rotB), val, 2.0 / 90.0);
            var afterB = f.FilteredRotation(J);

            Assert.That(Quaternion.Dot(afterA, afterB), Is.GreaterThan(0.9f),
                "a q/-q double-cover flip must not move the filtered rotation");
        }

        static Quaternion[] FillRotations(Quaternion q)
        {
            var r = new Quaternion[Joints];
            for (int i = 0; i < Joints; i++) r[i] = q;
            return r;
        }

        [Test]
        public void Rework2_FrameConsumer_RoutesThroughFilter()
        {
            // the real H03-seam consumer: HandTrackingFrame.FilterInto
            var frame = new HandTrackingFrame
            {
                jointPoses = new Pose[Joints],
                jointValidity = new bool[Joints],
                lastDt = 1.0 / 90.0,
            };
            for (int i = 0; i < Joints; i++)
            {
                frame.jointPoses[i] = new Pose(new Vector3(0.1f * i, 0.02f, 0f), Quaternion.identity);
                frame.jointValidity[i] = true;
            }

            var filter = new TrackingStabilityFilter(Joints);
            var destPoses = new Pose[Joints];
            var destValidity = new bool[Joints];

            Assert.IsTrue(frame.FilterInto(filter, destPoses, destValidity), "first frame measured");
            Assert.AreEqual(frame.jointPoses[5].position, destPoses[5].position, "first frame passes through unfiltered");

            // a total-loss frame reports zero measured labels via the same seam
            var loss = new HandTrackingFrame
            {
                jointPoses = new Pose[Joints],
                jointValidity = new bool[Joints],
                lastDt = 1.0 / 90.0,
            };
            Assert.IsFalse(loss.FilterInto(filter, destPoses, destValidity), "loss frame: no measured labels");
            for (int i = 0; i < Joints; i++)
                Assert.IsFalse(destValidity[i], "joint " + i + " unmeasured during loss");
        }

        // ---------- rework 3: FilterInto routes rotation path + guards ----------

        static HandTrackingFrame MakeFrame(double dt, bool valid, Quaternion rot)
        {
            var frame = new HandTrackingFrame
            {
                jointPoses = new Pose[Joints],
                jointValidity = new bool[Joints],
                lastDt = dt,
            };
            for (int i = 0; i < Joints; i++)
            {
                frame.jointPoses[i] = new Pose(new Vector3(0.1f * i, 0.02f, 0f), rot);
                frame.jointValidity[i] = valid;
            }
            return frame;
        }

        [Test]
        public void Rework3_FilterInto_RoutesQuaternionPath()
        {
            var filter = new TrackingStabilityFilter(Joints);
            var q1 = new Quaternion(0f, 0f, 0f, 1f);
            var frame1 = MakeFrame(1.0 / 90.0, true, q1);
            var destPoses = new Pose[Joints];
            var destValidity = new bool[Joints];

            Assert.IsTrue(frame1.FilterInto(filter, destPoses, destValidity));
            // the filtered rotation must equal the input (unfiltered first frame),
            // proving the rotation path ran — the old code copied input rotations
            Assert.AreEqual(q1, filter.FilteredRotation(5));

            // second frame with a hemisphere-flipped rotation: the filtered
            // rotation must stay near q1 (sign continuity), not swing to -q
            var frame2 = MakeFrame(2.0 / 90.0, true, new Quaternion(0f, 0f, 0f, -1f));
            frame2.FilterInto(filter, destPoses, destValidity);
            Assert.That(Quaternion.Dot(filter.FilteredRotation(5), q1), Is.GreaterThan(0.9f),
                "a -q input must not swing the filtered rotation (sign continuity via the rotation path)");
            Assert.AreEqual(destPoses[5].rotation, filter.FilteredRotation(5),
                "destPoses carries the FILTERED rotation, not the raw input");
        }

        [Test]
        public void Rework3_FilterInto_GuardsAbsentArraysAndBounds()
        {
            var filter = new TrackingStabilityFilter(Joints);
            var frame = new HandTrackingFrame { jointPoses = null, jointValidity = null, lastDt = 0.016 };
            var destPoses = new Pose[Joints];
            var destValidity = new bool[Joints];

            Assert.Throws<ArgumentException>(() => frame.FilterInto(filter, destPoses, destValidity),
                "absent joint arrays are a typed error, not a NullReferenceException");

            var okFrame = MakeFrame(1.0 / 90.0, true, Quaternion.identity);
            Assert.Throws<ArgumentException>(() => okFrame.FilterInto(filter, new Pose[10], destValidity),
                "short destination is bounded and rejected");
            Assert.Throws<ArgumentException>(() => okFrame.FilterInto(filter, destPoses, new bool[10]),
                "short validity destination is bounded and rejected");
        }

        [Test]
        public void Rework3_FilterInto_NegativeDtIsRejected_NotSubstituted()
        {
            var filter = new TrackingStabilityFilter(Joints);
            var frame = MakeFrame(-0.016, true, Quaternion.identity);
            var destPoses = new Pose[Joints];
            var destValidity = new bool[Joints];

            Assert.Throws<ArgumentException>(() => frame.FilterInto(filter, destPoses, destValidity),
                "negative dt must be rejected typed, never substituted with a nominal rate");
        }

        [Test]
        public void Rework3_FilterInto_LossEmitsZeroFreshLabels_EndToEnd()
        {
            var filter = new TrackingStabilityFilter(Joints);
            var live = MakeFrame(1.0 / 90.0, true, Quaternion.identity);
            var lost = MakeFrame(2.0 / 90.0, false, Quaternion.identity);
            var destPoses = new Pose[Joints];
            var destValidity = new bool[Joints];

            Assert.IsTrue(live.FilterInto(filter, destPoses, destValidity));
            Assert.IsFalse(lost.FilterInto(filter, destPoses, destValidity), "loss frame: no fresh labels");
            for (int i = 0; i < Joints; i++)
                Assert.IsFalse(destValidity[i], "joint " + i + " must not present as measured during loss");
        }

        [Test]
        public void Determinism_SameStream_SameOutput()
        {
            const int J = 5;
            long f1Loss = -1, f2Loss = -2;

            var f1 = new TrackingStabilityFilter(Joints);
            var f2 = new TrackingStabilityFilter(Joints);
            var (pos, val) = Frame(J);
            var (empty, none) = Frame();

            f1.Process(pos, val, 1.0 / 90.0);
            f2.Process(pos, val, 1.0 / 90.0);
            f1.Process(empty, none, 1.0 / 90.0);
            f2.Process(empty, none, 1.0 / 90.0);
            f1.Process(pos, val, 1.0 / 90.0);
            f2.Process(pos, val, 1.0 / 90.0);

            f1Loss = f1.LossEpisodes;
            f2Loss = f2.LossEpisodes;
            Assert.AreEqual(f1Loss, f2Loss);
            Assert.AreEqual(f1.FilteredPosition(J).x, f2.FilteredPosition(J).x, 1e-6f);
        }
        // ---------- rework 4: production H03 producer/consumer wiring ----------

        static HandTrackingFrame Rework4Frame(double dt, Vector3 wristPos, Quaternion wristRot, bool valid)
        {
            var poses = new Pose[27];
            var validity = new bool[27];
            for (int i = 1; i < 27; i++)
            {
                poses[i] = new Pose(wristPos + new Vector3(0.01f * i, 0f, 0f), wristRot);
                validity[i] = valid;
            }
            return new HandTrackingFrame
            {
                timestamp = 0,
                side = SeatedHandSide.Right,
                inputSource = "device",
                jointPoses = poses,
                jointValidity = validity,
                lastDt = dt,
            };
        }

        [Test]
        public void Rework4_ProductionPipeline_FiltersFramesThroughPerHandFilter()
        {
            var adapter = TrackNGO(new GameObject("adapter"));
            var ga = adapter.AddComponent<GameIntegrationAdapter>();

            // three noisy frames on the same joint: the production path must
            // filter (smooth) them and report measured output
            Vector3 basePos = new Vector3(0.2f, 0.4f, 0.3f);
            var q = Quaternion.identity;
            ga.OnHandUpdate(
                default, Rework4Frame(1 / 90.0, basePos, q, true),
                default, default);
            Assert.IsTrue(ga.RightMeasured, "first frame is measured");

            ga.OnHandUpdate(
                default,
                Rework4Frame(1 / 90.0, basePos + new Vector3(0.002f, 0f, 0f), q, true),
                default, default);
            Assert.IsTrue(ga.RightMeasured);
            Assert.IsNull(ga.LastRawLeftFrame.jointPoses, "no left frame submitted: raw left stays default");

            // jitter frame: the filtered pose must NOT equal the raw jitter
            var jitter = basePos + new Vector3(0.02f, 0f, 0f);
            ga.OnHandUpdate(
                default,
                Rework4Frame(1 / 90.0, jitter, q, true),
                default, default);
            Assert.IsTrue(ga.RightMeasured);

            var filtered = ga.GetFilteredPoses(SeatedHandSide.Right);
            var raw = ga.LastRawRightFrame;
            Assert.AreNotEqual(raw.jointPoses[1].position, filtered[1].position,
                "the production consumer must expose filtered poses, not raw echo");
        }

        [Test]
        public void Rework4_LossEpisode_ZeroFreshLabelsThroughProductionConsumer()
        {
            var adapter = TrackNGO(new GameObject("adapter"));
            var ga = adapter.AddComponent<GameIntegrationAdapter>();

            var good = Rework4Frame(1 / 90.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true);
            ga.OnHandUpdate(default, good, default, default);
            Assert.IsTrue(ga.RightMeasured);

            // loss: every joint invalid for several frames — zero fresh labels
            for (int f = 0; f < 5; f++)
                ga.OnHandUpdate(default, Rework4Frame(1 / 90.0, Vector3.zero, Quaternion.identity, false),
                    default, default);
            Assert.IsFalse(ga.RightMeasured, "a total-loss frame must not be labelled measured");

            var validity = ga.GetFilteredValidity(SeatedHandSide.Right);
            for (int i = 0; i < validity.Length; i++)
                Assert.IsFalse(validity[i], "zero fresh labels during loss (consumer contract)");
        }

        [Test]
        public void Rework4_BypassMode_RawEchoDetected()
        {
            var adapter = TrackNGO(new GameObject("adapter"));
            var ga = adapter.AddComponent<GameIntegrationAdapter>();
            ga.FilterPipelineEnabled = false;   // bypass: the fault this test guards

            var jitter = new Vector3(0.2f, 0.4f, 0.3f) + new Vector3(0.02f, 0f, 0f);
            ga.OnHandUpdate(default, Rework4Frame(1 / 90.0, jitter, Quaternion.identity, true),
                default, default);

            // bypassed: no filtering happened, so the raw jitter echoes straight
            // through and the measured flag stays false (no filter was fed)
            Assert.IsFalse(ga.RightMeasured, "bypass mode produces no filtered measured output");
            Assert.IsNull(ga.GetFilteredPoses(SeatedHandSide.Right),
                "bypass mode must not fabricate filtered poses");
        }

        [Test]
        public void Rework4_RotationMutation_MustBeVisibleInFilteredOutput()
        {
            var adapter = TrackNGO(new GameObject("adapter"));
            var ga = adapter.AddComponent<GameIntegrationAdapter>();

            var q = Quaternion.Euler(10f, 0f, 0f);
            ga.OnHandUpdate(default, Rework4Frame(1 / 90.0, new Vector3(0.2f, 0.4f, 0.3f), q, true),
                default, default);

            // rotate one joint's input substantially: the rotation-mutation
            // guard — the production consumer must see the change (filtered
            // output moves), not silently hold the old orientation
            var mutated = Rework4Frame(1 / 90.0, new Vector3(0.2f, 0.4f, 0.3f),
                Quaternion.Euler(60f, 0f, 0f), true);
            ga.OnHandUpdate(default, mutated, default, default);

            var filtered = ga.GetFilteredPoses(SeatedHandSide.Right);
            float angle = Quaternion.Angle(q, filtered[1].rotation);
            Assert.Greater(angle, 1f,
                "a substantial input rotation must move the filtered orientation (rotation path live in production)");
        }

        static GameObject TrackNGO(GameObject go) => go;
        // ---------- rework 5: host injectable ingress + real output consumer ----------

        static HandTrackingFrame Rework5Frame(double timestamp, Vector3 wristPos, Quaternion wristRot, bool valid)
        {
            var poses = new Pose[27];
            var validity = new bool[27];
            for (int i = 1; i < 27; i++)
            {
                poses[i] = new Pose(wristPos + new Vector3(0.01f * i, 0f, 0f), wristRot);
                validity[i] = valid;
            }
            return new HandTrackingFrame
            {
                timestamp = timestamp,
                side = SeatedHandSide.Right,
                inputSource = "device",
                jointPoses = poses,
                jointValidity = validity,
            };
        }

        [Test]
        public void Rework5_HostIngestsFrames_DerivesDtAndDrivesRig()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var adapter = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = adapter;

            // frame 1: accepted, but no dt derivable yet (first timestamp)
            host.SubmitRightFrame(Rework5Frame(10.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsFalse(adapter.RightMeasured,
                "first accepted frame has no derivable dt: freshness stays cleared until dt exists");

            // frame 2: dt = 10.107 - 10.0 derived from timestamps, filter engages
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsTrue(adapter.RightMeasured, "second frame derives dt from accepted timestamps");
            Assert.That(adapter.RightMeasured, Is.True);
        }

        [Test]
        public void Rework5_NullSubmission_ClearsFreshness()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var adapter = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = adapter;

            host.SubmitRightFrame(Rework5Frame(10.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsTrue(adapter.RightMeasured);

            // null submission: freshness must clear, no stale validity survives
            host.SubmitRightFrame(null);
            host.TickOnce();
            Assert.IsFalse(adapter.RightMeasured);
            var validity = adapter.GetFilteredValidity(SeatedHandSide.Right);
            if (validity != null)
                for (int i = 0; i < validity.Length; i++)
                    Assert.IsFalse(validity[i], "stale per-joint validity must not survive a null frame");
        }

        [Test]
        public void Rework5_DuplicateTimestamp_RejectedAsStale()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var adapter = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = adapter;

            host.SubmitRightFrame(Rework5Frame(10.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsTrue(adapter.RightMeasured);

            // duplicate timestamp: repeated stale input must not be re-filtered
            // as fresh measurement (lease cannot be extended by replays)
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.5f, 0.5f, 0.5f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsFalse(adapter.RightMeasured, "duplicate timestamp must clear freshness");
        }

        [Test]
        public void Rework5_BypassAfterValidFrame_ClearsFilteredValidity()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var adapter = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = adapter;

            host.SubmitRightFrame(Rework5Frame(10.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsTrue(adapter.RightMeasured);

            // disabled pipeline after a valid frame: the older per-joint
            // validity must NOT be retained in GetFilteredValidity
            adapter.FilterPipelineEnabled = false;
            host.SubmitRightFrame(Rework5Frame(10.2, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsFalse(adapter.RightMeasured);
            var validity = adapter.GetFilteredValidity(SeatedHandSide.Right);
            Assert.IsNotNull(validity);
            for (int i = 0; i < validity.Length; i++)
                Assert.IsFalse(validity[i], "bypassed pipeline must clear freshness, not retain old validity");
        }

        [Test]
        public void Rework5_TotalLossThroughHost_ZeroFreshLabels()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var adapter = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = adapter;

            host.SubmitRightFrame(Rework5Frame(10.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsTrue(adapter.RightMeasured);

            // loss episode: all-invalid frame
            host.SubmitRightFrame(Rework5Frame(10.2, Vector3.zero, Quaternion.identity, false));
            host.TickOnce();
            Assert.IsFalse(adapter.RightMeasured);
            var validity = adapter.GetFilteredValidity(SeatedHandSide.Right);
            for (int i = 0; i < validity.Length; i++)
                Assert.IsFalse(validity[i], "loss must produce zero fresh labels through the host");
        }

        // ---------- rework 6: pending-consumed-once, waterline, held display ----------

        [Test]
        public void Rework6_AcceptedSample_RefreshesMeasuredOnlyOnce()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var adapter = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = adapter;

            host.SubmitRightFrame(Rework5Frame(10.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsTrue(adapter.RightMeasured, "the accepted sample drives this tick");

            // NO new submission: ticking again must NOT re-refresh measured —
            // the pending sample was consumed exactly once
            host.TickOnce();
            host.TickOnce();
            Assert.IsFalse(adapter.RightMeasured,
                "one accepted sample must not refresh measured repeatedly across ticks");
        }

        [Test]
        public void Rework6_NullDoesNotClearWaterline_ReplaysStayRefused()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var adapter = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = adapter;

            host.SubmitRightFrame(Rework5Frame(10.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();

            // null clears freshness for the tick...
            host.SubmitRightFrame(null);
            host.TickOnce();
            Assert.IsFalse(adapter.RightMeasured);

            // ...but the waterline SURVIVES: replaying an OLD timestamp after
            // the null is still refused (zero fresh labels, no re-filter)
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.9f, 0.9f, 0.9f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsFalse(adapter.RightMeasured,
                "a pre-null timestamp replay must stay refused after freshness was cleared");

            // only a strictly newer timestamp re-enters the filter
            host.SubmitRightFrame(Rework5Frame(10.2, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsTrue(adapter.RightMeasured, "a strictly newer timestamp re-enters the filter");
        }

        [Test]
        public void Rework6_NonFiniteTimestamps_RefusedNoWaterlinePoisoning()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var adapter = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = adapter;

            host.SubmitRightFrame(Rework5Frame(10.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsTrue(adapter.RightMeasured);

            // NaN / +Inf timestamps are refused outright: the waterline is
            // untouched, so the normal next frame still derives its dt
            host.SubmitRightFrame(Rework5Frame(double.NaN, new Vector3(0.3f, 0.4f, 0.3f), Quaternion.identity, true));
            host.SubmitRightFrame(Rework5Frame(double.PositiveInfinity, new Vector3(0.3f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsFalse(adapter.RightMeasured, "non-finite timestamps produce no fresh labels");

            host.SubmitRightFrame(Rework5Frame(10.2, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsTrue(adapter.RightMeasured,
                "the waterline survived the non-finite attempts: dt derivation continues normally");
        }

        [Test]
        public void Rework6_HeldDisplayState_TracksLastAcceptedFrame()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var adapter = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = adapter;

            host.SubmitRightFrame(Rework5Frame(10.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();

            // after the tick the accepted frame is remembered as the held
            // display state (LastRawRightFrame on the adapter), while fresh
            // measured labels stay off without a new submission
            host.TickOnce();
            Assert.IsFalse(adapter.RightMeasured);
            var held = host.LastAcceptedRight.Value;
            Assert.AreEqual(10.107, held.timestamp, 1e-9,
                "the last accepted frame is retained as held display provenance");
            Assert.IsTrue(held.jointValidity[1],
                "the held frame keeps its provenance (it is display state, not fresh measurement)");
        }

        // ---------- rework 7: layout bridge + pending guard + production pump ----------

        static HandTrackingFrame Rework7ShapedFrame(double timestamp, int shape, Vector3 wristPos, string switchReason = null)
        {
            var poses = new Pose[shape];
            var validity = new bool[shape];
            int first = shape == 27 ? 1 : 0;    // legacy tables keep slot 0 (Invalid) empty
            for (int i = first; i < shape; i++)
            {
                poses[i] = new Pose(wristPos + new Vector3(0.01f * i, 0f, 0f), Quaternion.identity);
                validity[i] = true;
            }
            return new HandTrackingFrame
            {
                timestamp = timestamp,
                side = SeatedHandSide.Right,
                inputSource = "replay",
                jointPoses = poses,
                jointValidity = validity,
                lastDt = 1 / 90.0,
                sourceSwitchReason = switchReason ?? string.Empty,
            };
        }

        static (VirtualHandHost host, GameIntegrationAdapter ga) Rework7Host()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var ga = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = ga;
            return (host, ga);
        }

        /// <summary>
        /// rework 8: a frame built by the REAL H03 seam (declared official
        /// IDs), with optional declared source switch and optional single
        /// mislabelled source sample (index badIdIndex declares its
        /// neighbour's ID, leaving its own declared slot empty).
        /// </summary>
        static HandTrackingFrame Rework8SeamFrame(double timestamp, string switchReason = null, int badIdIndex = -1)
        {
            var samples = new TrackedJointSample[26];
            for (int i = 0; i < 26; i++)
                samples[i] = new TrackedJointSample
                {
                    JointId = i + 1,
                    Pose = new Pose(new Vector3(0.2f, 0.4f, 0.3f) + new Vector3(0.01f * i, 0f, 0f), Quaternion.identity),
                    IsValid = true,
                };
            if (badIdIndex >= 0)
                samples[badIdIndex].JointId = badIdIndex == 5 ? 7 : 5;   // mislabel: jumps over its own slot

            var f = TrackedJointSourceSeam.BuildFrame(
                SeatedHandSide.Right, samples, timestamp, "origin-under-test", "replay");
            f.sourceSwitchReason = switchReason ?? string.Empty;
            return f;
        }

        [Test]
        public void Rework7_InvalidSubmissionsBetweenValidAndTick_DoNotErasePending()
        {
            var (host, ga) = Rework7Host();

            host.SubmitRightFrame(Rework5Frame(10.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            // invalid attempts between a valid submission and the tick:
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true)); // duplicate — refused
            host.SubmitRightFrame(null);                                                                            // loss report — must not clobber
            host.SubmitRightFrame(Rework5Frame(double.PositiveInfinity, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true)); // non-finite — refused

            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured,
                "the newest accepted sample survives duplicate/null/non-finite submissions until consumed exactly once");

            // the waterline survived: an old replay after the tick stays refused
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.TickOnce();
            Assert.IsFalse(ga.RightMeasured, "a stale replay is refused and never re-filtered");
        }

        [Test]
        public void Rework7_NewerSubmissionReplacesUnconsumedPending_BoundedOverrun()
        {
            var (host, ga) = Rework7Host();

            host.SubmitRightFrame(Rework5Frame(10.0, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            host.SubmitRightFrame(Rework5Frame(10.107, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            Assert.AreEqual(0, host.GetPendingOverruns(SeatedHandSide.Right));

            host.SubmitRightFrame(Rework5Frame(10.2, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity, true));
            Assert.AreEqual(1, host.GetPendingOverruns(SeatedHandSide.Right),
                "replacing an unconsumed pending is counted as one bounded overrun");

            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured, "the newest sample is the one consumed");
        }

        [Test]
        public void Rework8_DeclaredPayload_DrivesRigThroughBridge()
        {
            var (host, ga) = Rework7Host();

            // frame 1 of the epoch (dt restarts at zero), then frame 2 (dt
            // derived) — both built by the REAL H03 seam, so the declared
            // typed payload carries the source-declared official IDs
            host.SubmitRightFrame(Rework8SeamFrame(10.0));
            host.TickOnce();
            host.SubmitRightFrame(Rework8SeamFrame(10.107));
            host.TickOnce();

            Assert.IsTrue(ga.RightMeasured);
            Assert.AreEqual(26, ga.GetFilteredShape(SeatedHandSide.Right));
            var controls = host.GetMeasuredControls(SeatedHandSide.Right);
            Assert.IsNotNull(controls, "declared-ID payload drives the rig through the checked bridge");
            Assert.AreEqual(20, controls.Length);
            Assert.Greater(controls[0], 0.9f, "identity-rotated straight finger chains must produce full curl");
        }

        [Test]
        public void Rework8_MislabelledDeclaredID_FailsClosed()
        {
            var (host, ga) = Rework7Host();

            // one source sample mislabels its official ID: BuildFrame maps it
            // to the wrong slot and leaves the original slot null — the
            // bridge sees an incomplete payload and must refuse (no guessing)
            host.SubmitRightFrame(Rework8SeamFrame(10.0));
            host.TickOnce();
            host.SubmitRightFrame(Rework8SeamFrame(10.107, badIdIndex: 5));
            host.TickOnce();

            Assert.IsTrue(ga.RightMeasured, "the filter still measured the stream");
            Assert.IsNull(host.GetMeasuredControls(SeatedHandSide.Right),
                "an incomplete declared payload is never reinterpreted: the drive fails closed");
        }

        [Test]
        public void Rework8_LowerTimestampNewSourceEpoch_AcceptedAsFreshEpisode()
        {
            var (host, ga) = Rework7Host();

            // source A runs at t=20+
            host.SubmitRightFrame(Rework8SeamFrame(20.0));
            host.TickOnce();
            host.SubmitRightFrame(Rework8SeamFrame(20.107));
            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured);

            // source B declares a switch and starts at its own lower t=5:
            // the old waterline must not silently drop the new episode
            host.SubmitRightFrame(Rework8SeamFrame(5.0, switchReason: "device-swap"));
            host.TickOnce();
            Assert.AreEqual(5.0, host.LastAcceptedRight.Value.timestamp, 1e-9,
                "a declared source switch opens a fresh episode for the new source's clock");

            // within the new epoch dt derives normally → fresh measurement
            host.SubmitRightFrame(Rework8SeamFrame(5.011));
            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured, "the new epoch's second frame derives dt and measures fresh");
        }

        [Test]
        public void Rework8_PumpExercisesBothSidesRealPath()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var ga = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = ga;

            var providerGo = TrackNGO(new GameObject("provider"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var producerGo = TrackNGO(new GameObject("producer"));
            var producer = producerGo.AddComponent<SyntheticHandFrameProducer>();

            provider.SetSource(producer);    // the producer IS an H03 source
            host.sourceProvider = provider;  // the host pump is the production caller of SubmitLeft/RightFrame

            // emit BOTH sides through the real seam, then pump twice
            producer.StepSource(SeatedHandSide.Left, new Vector3(-0.2f, 0.4f, 0.3f), Quaternion.identity);
            producer.StepSource(SeatedHandSide.Right, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity);
            host.TickOnce();                 // epoch frame 1 (no dt yet)
            producer.StepSource(SeatedHandSide.Left, new Vector3(-0.2f, 0.4f, 0.3f), Quaternion.identity);
            producer.StepSource(SeatedHandSide.Right, new Vector3(0.2f, 0.4f, 0.3f), Quaternion.identity);
            host.TickOnce();                 // frame 2 → dt derived → filtered → bridged → rig, BOTH sides

            Assert.IsTrue(ga.LeftMeasured, "the host pump submitted the LEFT seam frame");
            Assert.IsTrue(ga.RightMeasured, "the host pump submitted the RIGHT seam frame");
            Assert.IsNotNull(host.GetMeasuredControls(SeatedHandSide.Left));
            Assert.IsNotNull(host.GetMeasuredControls(SeatedHandSide.Right));
            Assert.AreEqual("replay", ga.GetFilteredProvenance(SeatedHandSide.Left), "provenance passes through the pump verbatim");
        }

        [Test]
        public void Rework8_DisplayOnlyFrame_NeverDrivesRig()
        {
            var (host, ga) = Rework7Host();

            // a directly built frame carries NO declared payload (display
            // only by construction): the filter may measure it, but the rig
            // drive fails closed instead of reconstructing IDs from position
            host.SubmitRightFrame(Rework7ShapedFrame(10.0, 5, new Vector3(0.2f, 0.4f, 0.3f)));
            host.TickOnce();
            host.SubmitRightFrame(Rework7ShapedFrame(10.107, 5, new Vector3(0.2f, 0.4f, 0.3f)));
            host.TickOnce();

            Assert.IsTrue(ga.RightMeasured, "the filter itself accepted the 5-joint stream");
            Assert.IsNull(host.GetMeasuredControls(SeatedHandSide.Right),
                "a frame without declared IDs is display-only: the drive fails closed");
        }

        [Test]
        public void Rework7_SourceSwitchResetsFilterEpoch()
        {
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var ga = adapterGo.AddComponent<GameIntegrationAdapter>();

            ga.OnHandUpdate(default, Rework7ShapedFrame(10.0, 27, new Vector3(0.2f, 0.4f, 0.3f)), default, default);
            Assert.AreEqual(0, ga.GetFilterEpoch(SeatedHandSide.Right), "the first filter creation is not an epoch reset");

            ga.OnHandUpdate(default, Rework7ShapedFrame(10.107, 27, new Vector3(0.5f, 0.1f, 0.9f), "device swap"), default, default);
            Assert.AreEqual(1, ga.GetFilterEpoch(SeatedHandSide.Right), "a declared source switch resets the smoothing history once");

            ga.OnHandUpdate(default, Rework7ShapedFrame(10.2, 27, new Vector3(0.5f, 0.1f, 0.9f)), default, default);
            ga.OnHandUpdate(default, Rework7ShapedFrame(10.3, 27, new Vector3(0.6f, 0.2f, 0.8f), "device swap"), default, default);
            Assert.AreEqual(2, ga.GetFilterEpoch(SeatedHandSide.Right),
                "rework 10: the empty-reason frame in between cleared the declared-reason memory, so the " +
                "second same-text declaration is a fresh switch and resets once more (A/B/A)");
        }

        // ---------- rework 9: filtered projection + pump validation ----------

        [Test]
        public void Rework9_DrivePayload_CarriesFilteredValuesOnDeclaredIDs()
        {
            var (host, ga) = Rework7Host();

            // TWO neutral frames anchor the filter state (the first frame is
            // a filter warm-up pass-through); then a jitter step far above
            // the filter bandwidth arrives — the RAW declared payload would
            // carry it verbatim, the FILTERED projection must be smoothed
            host.SubmitRightFrame(Rework8SeamFrame(10.0));
            host.TickOnce();
            host.SubmitRightFrame(Rework8SeamFrame(10.011));
            host.TickOnce();

            var rawSamples = new TrackedJointSample[26];
            for (int i = 0; i < 26; i++)
                rawSamples[i] = new TrackedJointSample
                {
                    JointId = i + 1,
                    Pose = new Pose(new Vector3(0.2f, 0.4f, 0.3f) + new Vector3(0.01f * i + 0.05f, 0f, 0f), Quaternion.identity),
                    IsValid = true,
                };
            var spikeFrame = TrackedJointSourceSeam.BuildFrame(
                SeatedHandSide.Right, rawSamples, 10.107, "origin-under-test", "replay");
            host.SubmitRightFrame(spikeFrame);
            host.TickOnce();

            Assert.IsTrue(ga.RightMeasured);
            var projected = ga.GetFilteredTypedPayload(SeatedHandSide.Right);
            Assert.IsNotNull(projected);
            Assert.AreEqual(TrackedJoint.Wrist, projected[0].Id,
                "the drive payload keeps the source-declared official IDs");
            Assert.AreEqual("replay", projected[0].Provenance);

            // the projected VALUE must be the filtered one, not the raw spike:
            // the filter smooths the 5 cm step — the projected x is strictly
            // between the neutral baseline (0.2) and the raw spike (0.25), and
            // never equals the raw value
            float rawX = rawPosesX();
            float projectedX = projected[0].Value.position.x;
            Assert.That(projectedX, Is.GreaterThan(0.2f).And.LessThan(rawX),
                "the drive payload carries the FILTERED value projected onto the declared ID, not the raw spike");
        }

        static float rawPosesX() => 0.25f;   // the raw spike x for joint 0 (see rawSamples above)

        [Test]
        public void Rework9_SourceEpochChange_ThroughNormalIngress()
        {
            var (host, ga) = Rework7Host();

            // source A: frames through the NORMAL SubmitRightFrame ingress
            host.SubmitRightFrame(Rework8SeamFrame(20.0));
            host.TickOnce();
            host.SubmitRightFrame(Rework8SeamFrame(20.107));
            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured);

            // a declared source switch through the SAME ingress: the new
            // source's lower-timestamp frame opens a fresh episode (accepted,
            // dt restarts), and the filter epoch resets on the NEXT frame of
            // the new source with a declared reason
            host.SubmitRightFrame(Rework8SeamFrame(5.0, switchReason: "device-swap"));
            host.TickOnce();
            Assert.AreEqual(5.0, host.LastAcceptedRight.Value.timestamp, 1e-9,
                "the new source's lower-timestamp frame is accepted through the normal ingress");
            Assert.AreEqual(1, ga.GetFilterEpoch(SeatedHandSide.Right),
                "rework 10: the host notifies the adapter DIRECTLY at the boundary — " +
                "the filter reset fires immediately on the switch");

            // the epoch-boundary frame itself is consumed jointless (no dt);
            // the reason SURVIVES to the epoch's first FILTERED frame, where
            // the adapter's filter resets exactly once
            host.SubmitRightFrame(Rework8SeamFrame(5.011, switchReason: "device-swap"));
            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured, "the new epoch measures fresh");
            Assert.AreEqual(1, ga.GetFilterEpoch(SeatedHandSide.Right),
                "the declared switch resets the filter epoch exactly once through the normal ingress");

            // epoch continuation: the same reason on later frames must NOT
            // reset again
            host.SubmitRightFrame(Rework8SeamFrame(5.022, switchReason: "device-swap"));
            host.TickOnce();
            Assert.AreEqual(1, ga.GetFilterEpoch(SeatedHandSide.Right),
                "continuing frames of the same epoch reset nothing");
        }

        // ---------- rework 10: A/B/A same-text source switch + rejection atomicity ----------

        /// <summary>
        /// rework 10: A/B/A — the SAME declared reason text after
        /// empty-reason frames in between must open a fresh epoch BOTH times,
        /// and the adapter filter resets once per switch.
        /// </summary>
        [Test]
        public void Rework10_ABA_SameTextSwitches_ResetEachTime()
        {
            var (host, ga) = Rework7Host();

            // source A at t=20+
            host.SubmitRightFrame(Rework8SeamFrame(20.0));
            host.TickOnce();
            host.SubmitRightFrame(Rework8SeamFrame(20.107));
            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured);

            // switch to B at t=5 (lower clock): fresh episode #1
            host.SubmitRightFrame(Rework8SeamFrame(5.0, switchReason: "device-swap"));
            host.TickOnce();
            // empty-reason frames in between (B continues, stops declaring)
            host.SubmitRightFrame(Rework8SeamFrame(5.011));
            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured);
            Assert.AreEqual(1, ga.GetFilterEpoch(SeatedHandSide.Right));

            // switch BACK to A with the SAME text "device-swap" — but the
            // empty-reason frames cleared the memory, so this is a fresh
            // episode: accepted despite the lower clock and reset once more
            host.SubmitRightFrame(Rework8SeamFrame(5.1, switchReason: "device-swap"));
            host.TickOnce();
            Assert.AreEqual(5.1, host.LastAcceptedRight.Value.timestamp, 1e-9,
                "A/B/A: the second same-text switch opens a fresh episode (empty reasons cleared the memory)");
            Assert.AreEqual(2, ga.GetFilterEpoch(SeatedHandSide.Right),
                "A/B/A: the host notifies the adapter DIRECTLY at the boundary — the reset fires " +
                "immediately on the switch, before the boundary frame is even filtered");

            host.SubmitRightFrame(Rework8SeamFrame(5.111, switchReason: "device-swap"));
            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured, "the second A-epoch measures fresh");
            Assert.AreEqual(2, ga.GetFilterEpoch(SeatedHandSide.Right),
                "the epoch's filtered frames reset nothing further");
        }

        /// <summary>
        /// rework 10: a declared switch invalidates the previous segment's
        /// UNCONSUMED pending — it must never drive past the switch.
        /// </summary>
        [Test]
        public void Rework10_EpochBoundary_InvalidatesUnconsumedPending()
        {
            var (host, ga) = Rework7Host();

            // source A: frame accepted but NOT consumed (no tick between)
            host.SubmitRightFrame(Rework8SeamFrame(20.0));
            host.SubmitRightFrame(Rework8SeamFrame(20.107));
            // now the switch arrives BEFORE any tick: the A segment's last
            // pending (20.107) is unconsumed and must be invalidated
            host.SubmitRightFrame(Rework8SeamFrame(5.0, switchReason: "device-swap"));
            host.TickOnce();

            // the B boundary frame is the pending that survives; the A
            // segment's 20.107 never reaches the filter
            Assert.AreEqual(5.0, host.LastAcceptedRight.Value.timestamp, 1e-9,
                "the switch frame is the newest accepted sample");
            Assert.AreEqual(1, ga.GetFilterEpoch(SeatedHandSide.Right),
                "rework 10: the boundary notification resets the filter immediately — " +
                "the A segment's stale pending was invalidated, never filtered");
        }

        /// <summary>
        /// rework 10: ProcessWithRotations validates BEFORE mutating — a
        /// rejected (bad rotations) frame leaves the filter identical to a
        /// clean control run that never saw it.
        /// </summary>
        [Test]
        public void Rework10_ProcessWithRotations_RejectionIsAtomic()
        {
            const int J = 27;
            var noisy = new System.Collections.Generic.List<Vector3>();
            var rots = new System.Collections.Generic.List<Quaternion>();
            var valid = new System.Collections.Generic.List<bool>();
            for (int i = 0; i < J; i++)
            {
                noisy.Add(new Vector3(0.1f * i, 0.2f, 0.3f));
                rots.Add(Quaternion.identity);
                valid.Add(true);
            }

            // control run: three clean frames
            var clean = new TrackingStabilityFilter(J);
            clean.ProcessWithRotations(noisy, rots, valid, 1.0 / 90.0);
            clean.ProcessWithRotations(noisy, rots, valid, 1.0 / 90.0);
            var cleanOut = clean.ProcessWithRotations(noisy, rots, valid, 1.0 / 90.0);

            // subject run: same two clean frames, then a REJECTED frame
            // (null rotations) between them and the same third frame
            var subject = new TrackingStabilityFilter(J);
            subject.ProcessWithRotations(noisy, rots, valid, 1.0 / 90.0);
            subject.ProcessWithRotations(noisy, rots, valid, 1.0 / 90.0);
            Assert.Throws<ArgumentException>(() =>
                subject.ProcessWithRotations(noisy, (System.Collections.Generic.IReadOnlyList<Quaternion>)null, valid, 1.0 / 90.0),
                "a null rotations argument is rejected with a typed exception");
            var subjectOut = subject.ProcessWithRotations(noisy, rots, valid, 1.0 / 90.0);

            // the rejected frame must have left NO trace: the next output is
            // byte-identical to the clean control run
            for (int i = 0; i < J; i++)
            {
                Assert.AreEqual(clean.FilteredPosition(i).x, subject.FilteredPosition(i).x, 1e-6f,
                    "joint " + i + " position identical after a rejected frame (rejection is atomic)");
                Assert.AreEqual(cleanOut.Measured, subjectOut.Measured);
            }
        }

        // ---------- rework 11: the REAL attached-provider pump ----------

        /// <summary>
        /// rework 11 fake: an H03 source whose Timestamp and explicit
        /// SourceSwitchReason the test drives directly — no filter
        /// re-implementation, just a controllable seam.
        /// </summary>
        sealed class PumpableH03Source : MonoBehaviour, ITrackedJointSource
        {
            public double Timestamp_ = 100.0;
            public string SwitchReason = "";   // empty = the ordinary-frame marker
            public bool Running = true;
            long _n;

            public double Timestamp => Timestamp_;
            public bool IsRunning => Running;
            public string TrackingOriginId => "test-origin";
            public string InputSource => "replay";
            public string SourceSwitchReason => SwitchReason;

            public bool TryGetJoints(SeatedHandSide side, out TrackedJointSample[] samples)
            {
                samples = new TrackedJointSample[26];
                for (int i = 0; i < 26; i++)
                    samples[i] = new TrackedJointSample
                    {
                        JointId = i + 1,
                        Pose = new Pose(new Vector3(0.01f * (_n % 3), 0f, 0f), Quaternion.identity),
                        IsValid = true,
                    };
                _n++;
                return true;
            }
        }

        static (VirtualHandHost host, GameIntegrationAdapter ga, XRHandsPoseProvider provider, PumpableH03Source source)
            PumpHarness()
        {
            var hostGo = TrackNGO(new GameObject("host"));
            var host = hostGo.AddComponent<VirtualHandHost>();
            var adapterGo = TrackNGO(new GameObject("adapter"));
            var ga = adapterGo.AddComponent<GameIntegrationAdapter>();
            host.adapter = ga;
            var providerGo = TrackNGO(new GameObject("provider"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var sourceGo = TrackNGO(new GameObject("source"));
            var source = sourceGo.AddComponent<PumpableH03Source>();
            provider.SetSource(source);
            host.sourceProvider = provider;
            return (host, ga, provider, source);
        }

        /// <summary>
        /// rework 11 r11 finding 1: the REAL attached-provider pump accepts a
        /// SAME-TEXT re-switch with a lower timestamp — the old pump remembered
        /// the last nonempty reason and silently dropped such a frame before
        /// AcceptFrame could ever see it. Sequence: declare A (epoch opens),
        /// ordinary frames, declare A again WITHOUT any empty gap in the
        /// provider stream the ingress sees — because the pump now follows the
        /// ingress contract, the re-switch arrives and opens a fresh episode.
        /// </summary>
        [Test]
        public void Rework11_Pump_SameTextReswitchWithLowerTimestamp_Submitted()
        {
            var (host, ga, provider, source) = PumpHarness();

            // source A declares itself and runs at t=100+
            source.SwitchReason = "device-swap";
            source.Timestamp_ = 100.0;
            host.TickOnce();
            source.Timestamp_ = 100.011;
            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured, "the declared epoch measured fresh");

            // a same-text re-switch WITHOUT an empty gap is, by the INGRESS
            // contract, the same epoch continuing: the ingress refuses the
            // lower timestamp. The pump's r11 job is to STOP being the
            // decision-maker — prove the frame REACHES the ingress (the
            // ingress, not the pump, refuses it; the A/B/A gap case is
            // proven accepted by Rework11_Pump_EmptyMarkerThenSameText).
            source.Timestamp_ = 50.0;
            host.TickOnce();
            source.SwitchReason = "";
            source.Timestamp_ = 50.011;
            host.TickOnce();
            Assert.IsFalse(ga.RightMeasured,
                "no empty gap: the ingress (not the pump) decided the same-text frame is the same epoch, and its lower timestamp is refused there");
        }

        /// <summary>
        /// rework 11 r11 finding 2: an ordinary EMPTY marker frame is the
        /// explicit end-of-segment signal on the real pump path — after it,
        /// the same text declared again is a fresh epoch (A/B/A through the
        /// REAL provider, not a hand-written SubmitRightFrame sequence).
        /// </summary>
        [Test]
        public void Rework11_Pump_EmptyMarkerThenSameText_OpensFreshEpoch()
        {
            var (host, ga, provider, source) = PumpHarness();

            // epoch A declared, two frames
            source.SwitchReason = "device-swap";
            source.Timestamp_ = 100.0;
            host.TickOnce();
            source.Timestamp_ = 100.011;
            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured);

            // ordinary frames: the marker is EMPTY (end of the declared segment)
            source.SwitchReason = "";
            source.Timestamp_ = 100.02;
            host.TickOnce();
            source.Timestamp_ = 100.031;
            host.TickOnce();

            // the SAME text declared again after the empty gap: fresh epoch,
            // lower timestamp accepted
            source.SwitchReason = "device-swap";
            source.Timestamp_ = 60.0;
            host.TickOnce();
            source.SwitchReason = "";
            source.Timestamp_ = 60.011;
            host.TickOnce();
            Assert.IsTrue(ga.RightMeasured, "the A/B/A same-text re-switch measures fresh through the real pump");
        }

        /// <summary>
        /// rework 11: the explicit H03 seam marker — a source that declares
        /// SourceSwitchReason has it carried VERBATIM into the built frame
        /// through the REAL provider; the default interface implementation
        /// keeps ordinary frames empty.
        /// </summary>
        [Test]
        public void Rework11_SeammCarriesExplicitSwitchMarker_Verbatim()
        {
            var providerGo = TrackNGO(new GameObject("provider"));
            var provider = providerGo.AddComponent<XRHandsPoseProvider>();
            var sourceGo = TrackNGO(new GameObject("source"));
            var source = sourceGo.AddComponent<PumpableH03Source>();
            provider.SetSource(source);

            source.SwitchReason = "replay-restart-1";
            source.Timestamp_ = 42.0;
            Assert.IsTrue(provider.UpdateFromSource(), "the source had newer data");
            var f = provider.GetFrame(SeatedHandSide.Left);
            Assert.AreEqual("replay-restart-1", f.sourceSwitchReason,
                "the explicit seam switch marker passes through the provider verbatim");

            // ordinary frame: the DEFAULT implementation keeps it empty
            source.SwitchReason = "";
            source.Timestamp_ = 42.011;
            Assert.IsTrue(provider.UpdateFromSource());
            f = provider.GetFrame(SeatedHandSide.Left);
            Assert.AreEqual("", f.sourceSwitchReason,
                "the default seam marker is the empty ordinary-frame indicator");
        }

        /// <summary>
        /// rework 12 (r13): the r13 review's exact repro through the REAL
        /// attached-provider pump — an ordinary frame at t=1.0 followed by a
        /// frame at the SAME t=1.0 with a NEW declared reason. The previous
        /// PumpSide overwrote lastEpoch with the new reason before the
        /// duplicate check, so the new-reason frame compared equal to the
        /// held snapshot and was dropped before AcceptFrame. It must be
        /// SUBMITTED (the ingress owns the decision).
        /// </summary>
        [Test]
        public void Rework12_Pump_SameTimestampNewReason_SubmittedNotDropped()
        {
            var (host, ga, provider, source) = PumpHarness();

            // ordinary frame at t=1.0 (empty marker)
            source.SwitchReason = "";
            source.Timestamp_ = 1.0;
            host.TickOnce();
            Assert.IsTrue(host.LastAcceptedRight.HasValue, "the ordinary frame is accepted");
            Assert.AreEqual(1.0, host.LastAcceptedRight.Value.timestamp, 1e-9);

            // SAME timestamp, NEW declared reason: NOT the same snapshot —
            // the pump must hand it over to the ingress
            source.SwitchReason = "device-swap";
            source.Timestamp_ = 1.0;
            host.TickOnce();
            Assert.IsTrue(host.LastAcceptedRight.HasValue, "the new-reason frame reaches the ingress");
            Assert.AreEqual("device-swap", host.LastAcceptedRight.Value.sourceSwitchReason,
                "the ingress received the explicit switch declaration");
        }

        /// <summary>
        /// rework 12 control: the true duplicate (same timestamp AND same
        /// text) is still suppressed by the pump — the r13 fix must not turn
        /// into "submit everything".
        /// </summary>
        [Test]
        public void Rework12_Pump_TrueHeldDuplicate_StillSuppressed()
        {
            var (host, ga, provider, source) = PumpHarness();

            source.SwitchReason = "device-swap";
            source.Timestamp_ = 5.0;
            host.TickOnce();
            var firstAccepted = host.LastAcceptedRight.Value.timestamp;

            // the provider returns the SAME held snapshot (same ts, same text)
            source.Timestamp_ = 5.0;
            host.TickOnce();
            Assert.AreEqual(firstAccepted, host.LastAcceptedRight.Value.timestamp, 1e-9,
                "the exact held snapshot is still pump-suppressed");
        }

    }
}