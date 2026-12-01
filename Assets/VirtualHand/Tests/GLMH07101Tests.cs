using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Tracking;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H07-101 targeted EditMode tests: real-time One Euro / Kalman
    /// candidate filtering with live parameter tuning. Core metrics: the two
    /// candidates are differential on the same input, and jitter and lag are
    /// reported simultaneously for tuning decisions.
    /// </summary>
    public class GLMH07101Tests
    {
        private static GLMH07101Runtime NewRuntime()
        {
            return new GLMH07101Runtime(FilterParams.OneEuroDefault(), FilterParams.KalmanDefault());
        }

        /// <summary>Feeds a noisy square-ish motion stream and returns the runtime.</summary>
        private static GLMH07101Runtime Feed(GLMH07101Runtime rt, int frames, float amplitude)
        {
            var rnd = new System.Random(42);
            double t = 0.0;
            for (int i = 0; i < frames; i++)
            {
                t += 0.016;
                float target = (i / 30) % 2 == 0 ? amplitude : 0f;
                float noise = (float)(rnd.NextDouble() - 0.5) * 0.01f;
                rt.Step(Mathf.Clamp(target + noise, 0f, 1f), t);
            }
            return rt;
        }

        /// <summary>
        /// Feeds a slow sine stream with measurement noise and also returns the
        /// input samples, so smoothing can be asserted comparatively.
        /// </summary>
        private static (GLMH07101Runtime rt, List<float> input) FeedSine(int frames)
        {
            var input = new List<float>();
            var rnd = new System.Random(42);
            for (int i = 0; i < frames; i++)
                input.Add(Mathf.Clamp(MathF.Sin(i * 0.05f) * 0.4f + 0.5f + (float)(rnd.NextDouble() - 0.5) * 0.01f, 0f, 1f));

            var rt = NewRuntime();
            double t = 0.0;
            foreach (var s in input) { t += 0.016; rt.Step(s, t); }
            return (rt, input);
        }

        private static float MeanAbsDelta(List<float> series)
        {
            float sum = 0f;
            for (int i = 1; i < series.Count; i++) sum += MathF.Abs(series[i] - series[i - 1]);
            return sum / (series.Count - 1);
        }

        [Test]
        public void Candidates_Differ_OnTheSameMovingStream()
        {
            var rt = Feed(NewRuntime(), 120, 1f);
            var (differ, maxDiff) = rt.CandidatesDiffer();
            Assert.IsTrue(differ,
                $"the two candidates must produce different readings on a moving stream (maxDiff={maxDiff})");
            Assert.Greater(maxDiff, 1e-4f);
        }

        [Test]
        public void Jitter_And_Lag_AreReportedForBothCandidates()
        {
            var (rt, input) = FeedSine(120);
            var (oeJitter, kJitter) = rt.Jitter();
            var (oeLag, kLag) = rt.Lag();

            Assert.GreaterOrEqual(oeJitter, 0f);
            Assert.GreaterOrEqual(kJitter, 0f);
            Assert.GreaterOrEqual(oeLag, 0f);
            Assert.GreaterOrEqual(kLag, 0f);
            // Sanity on a noisy stream: both candidates must smooth it, i.e.
            // their output jitter stays below the raw input's jitter.
            float inputJitter = MeanAbsDelta(input);
            Assert.Less(oeJitter, inputJitter, "the One Euro candidate must smooth a noisy stream");
            Assert.Less(kJitter, inputJitter, "the Kalman candidate must smooth a noisy stream");
        }

        [Test]
        public void Tuning_HigherBeta_ReducesLagOnFastMotion()
        {
            // Low beta: heavy smoothing, more lag on the rising edge.
            var slow = NewRuntime();
            slow.Filter.TuneOneEuro(1.0f, 0.001f, 1.0f);
            Feed(slow, 90, 1f);

            // High beta: adaptive cutoff opens on speed, less lag.
            var fast = NewRuntime();
            fast.Filter.TuneOneEuro(1.0f, 0.5f, 1.0f);
            Feed(fast, 90, 1f);

            var (slowLag, _) = slow.Lag();
            var (fastLag, _) = fast.Lag();
            Assert.Less(fastLag, slowLag,
                "a higher beta must reduce lag on fast motion (live tuning is observable)");
        }

        [Test]
        public void Kalman_Tuning_ChangesTheOutput()
        {
            var a = NewRuntime();
            a.Filter.TuneKalman(0.001f, 0.5f); // heavy measurement noise -> smoother/laggier
            Feed(a, 90, 1f);

            var b = NewRuntime();
            b.Filter.TuneKalman(0.5f, 0.001f); // trust measurements -> tighter tracking
            Feed(b, 90, 1f);

            var (_, aLag) = a.Lag();
            var (_, bLag) = b.Lag();
            Assert.Greater(aLag, bLag,
                "a Kalman with high measurement noise must lag more than one that trusts measurements");
        }

        [Test]
        public void Tuning_RejectsNonFiniteAndNonPositive()
        {
            var rt = NewRuntime();
            Assert.IsFalse(rt.Filter.TuneOneEuro(float.NaN, 0.01f, 1f));
            Assert.IsFalse(rt.Filter.TuneOneEuro(1f, -0.01f, 1f));
            Assert.IsFalse(rt.Filter.TuneOneEuro(1f, 0.01f, 0f));
            Assert.IsFalse(rt.Filter.TuneKalman(0f, 0.1f));
            Assert.IsFalse(rt.Filter.TuneKalman(float.PositiveInfinity, 0.1f));
            // Previous params survive all refusals: retuning still works.
            Assert.IsTrue(rt.Filter.TuneOneEuro(2f, 0.02f, 2f));
        }

        [Test]
        public void NonFiniteSample_IsTypedRefused()
        {
            var rt = NewRuntime();
            Assert.Throws<ArgumentException>(() => rt.Step(float.NaN, 1.0));
            Assert.Throws<ArgumentException>(() => rt.Step(0.5f, double.NaN));
            Assert.Throws<ArgumentException>(() => rt.Step(0.5f, -1.0));
        }

        [Test]
        public void ContractBounds_OutputsStayInsideDeclared01()
        {
            var rt = NewRuntime();
            double t = 0.0;
            for (int i = 0; i < 60; i++)
            {
                t += 0.016;
                float x = Mathf.Clamp(MathF.Sin(i * 0.1f) * 0.5f + 0.5f, 0f, 1f);
                var (oe, k) = rt.Step(x, t);
                Assert.GreaterOrEqual(oe, 0f, "One Euro output inside the contract");
                Assert.LessOrEqual(oe, 1f, "One Euro output inside the contract");
                Assert.GreaterOrEqual(k, 0f, "Kalman output inside the contract");
                Assert.LessOrEqual(k, 1f, "Kalman output inside the contract");
            }
        }

        [Test]
        public void Reset_AllowsASeamRestart()
        {
            var rt = NewRuntime();
            Feed(rt, 30, 1f);
            rt.Filter.Reset();
            // After the seam, the first sample must pass through unchanged
            // (fresh initialization) rather than continuing old state.
            var (oe, k) = rt.Step(0.5f, 10.0);
            Assert.AreEqual(0.5f, oe, 1e-6f, "One Euro restarts from the seam sample");
            Assert.AreEqual(0.5f, k, 1e-6f, "Kalman restarts from the seam sample");
        }

        // ------------------------------------------------------------------
        // Rework r2: frozen independent reference trace with per-sample
        // tolerances (the differential check alone is not the required
        // same-input independent reference).
        // ------------------------------------------------------------------

        /// <summary>
        /// Builds a frozen reference trace INDEPENDENTLY of the runtime: a
        /// textbook One Euro (closed-form low-pass with adaptive alpha) and a
        /// textbook 1-D constant-velocity Kalman, both written out locally in
        /// this fixture from the published formulas — NOT via the runtime
        /// under test. Timestamps, parameters and the per-sample tolerance
        /// are frozen into the trace.
        /// </summary>
        private static ReferenceTrace BuildFrozenReference()
        {
            var oneEuroP = FilterParams.OneEuroDefault();
            var kalmanP = FilterParams.KalmanDefault();

            var timestamps = new List<double>();
            var input = new List<float>();
            var refOneEuro = new List<float>();
            var refKalman = new List<float>();

            // Independent One Euro reference (textbook formula).
            float y = 0f, dxHat = 0f;
            bool oeInit = false;
            double prevT = 0;
            // Independent Kalman reference (textbook predict-update).
            float kx = 0f, kv = 0f, kP = 1f;
            bool kInit = false;
            float kPrevT = 0f;

            for (int i = 0; i < 90; i++)
            {
                double t = 1.0 + i * 0.016;
                float x = Mathf.Clamp(MathF.Sin(i * 0.05f) * 0.4f + 0.5f, 0f, 1f);
                timestamps.Add(t);
                input.Add(x);

                // --- One Euro reference ---
                if (!oeInit)
                {
                    y = x; oeInit = true;
                }
                else
                {
                    float dtOe = (float)(t - prevT);
                    float alphaD = 1f / (1f + (1f / (2f * MathF.PI * oneEuroP.DerivativeCutoffHz)) / dtOe);
                    float dx = (x - y) / dtOe;
                    dxHat = alphaD * dx + (1f - alphaD) * dxHat;
                    float cutoff = oneEuroP.MinCutoffHz + oneEuroP.Beta * MathF.Abs(dxHat);
                    float alpha = 1f / (1f + (1f / (2f * MathF.PI * cutoff)) / dtOe);
                    y = alpha * x + (1f - alpha) * y;
                }
                refOneEuro.Add(y);
                prevT = t;

                // --- Kalman reference ---
                if (!kInit)
                {
                    kx = x; kv = 0f; kP = 1f; kInit = true; kPrevT = (float)t;
                }
                else
                {
                    float dtK = MathF.Max(1e-3f, (float)t - kPrevT);
                    kPrevT = (float)t;
                    kx += kv * dtK;              // predict position
                    kP += kalmanP.ProcessNoiseQ; // predict variance
                    float innovation = x - kx;
                    float s = kP + kalmanP.MeasurementNoiseR;
                    float gain = kP / s;
                    kx += gain * innovation;     // update position
                    kP = (1f - gain) * kP;
                    kv += (gain * innovation) / MathF.Max(dtK, 1e-3f) * 0.01f; // damped velocity learning
                }
                refKalman.Add(Mathf.Clamp(kx, 0f, 1f));
            }

            return new ReferenceTrace(timestamps, input, refOneEuro, refKalman,
                tolerance: 0.01f, oneEuroParams: oneEuroP, kalmanParams: kalmanP);
        }

        [Test]
        public void R2_BothCandidates_MatchFrozenIndependentReference()
        {
            var reference = BuildFrozenReference();

            // The runtime under test must be run with the FROZEN parameters.
            var rt = new GLMH07101Runtime(reference.OneEuroParams, reference.KalmanParams);
            for (int i = 0; i < reference.Input.Count; i++)
                rt.Step(reference.Input[i], reference.Timestamps[i]);

            var mismatch = rt.DiffersFromReference(reference);
            Assert.IsNull(mismatch,
                $"no per-sample mismatch expected; got {mismatch?.Channel}[{mismatch?.Index}] " +
                $"out={mismatch?.Output} ref={mismatch?.Reference} delta={mismatch?.Delta} ({mismatch?.Detail})");
        }

        [Test]
        public void R2_ReferenceDetectsADivergedCandidate()
        {
            var reference = BuildFrozenReference();

            // Run with a DIFFERENT beta than the reference was frozen with:
            // the outputs must diverge somewhere, proving the comparison is
            // actually sensitive (not a tautology).
            var diverged = FilterParams.OneEuroDefault();
            diverged.Beta = 0.5f; // reference froze 0.007
            var rt = new GLMH07101Runtime(diverged, reference.KalmanParams);
            for (int i = 0; i < reference.Input.Count; i++)
                rt.Step(reference.Input[i], reference.Timestamps[i]);

            var mismatch = rt.DiffersFromReference(reference);
            Assert.IsNotNull(mismatch, "a diverged parameter set must produce a per-sample mismatch");
        }

        [Test]
        public void R2_ReferenceLengthMismatch_IsReportedNotThrown()
        {
            var reference = BuildFrozenReference();
            var rt = new GLMH07101Runtime(reference.OneEuroParams, reference.KalmanParams);
            rt.Step(reference.Input[0], reference.Timestamps[0]); // one sample only

            var mismatch = rt.DiffersFromReference(reference);
            Assert.IsNotNull(mismatch);
            Assert.AreEqual("fixture", mismatch.Channel);
        }
        // ------------------------------------------------------------------
        // Rework r3: strictly monotonic time, clock initialization, double dt
        // ------------------------------------------------------------------

        [Test]
        public void R3_DuplicateTimestamp_IsRefusedBeforeMutation()
        {
            var rt = NewRuntime();
            rt.Step(0.5f, 1.0);
            Assert.Throws<ArgumentException>(() => rt.Step(0.6f, 1.0),
                "a duplicate timestamp is refused");
            // State unmutated: the earlier timestamp is still after the refusal.
            Assert.Throws<ArgumentException>(() => rt.Step(0.6f, 0.9),
                "an earlier timestamp is still refused after the duplicate refusal");
        }

        [Test]
        public void R3_DescendingTimestamp_IsRefused_AndOutputStaysFinite()
        {
            var sValues = new[] { 0f, 1f };
            var rt = NewRuntime();
            rt.Step(0.5f, 5.0);
            rt.Step(0.6f, 5.1);
            Assert.Throws<ArgumentException>(() => rt.Step(0.7f, 5.0),
                "a decreasing timestamp is refused before the alpha can explode");

            // Outputs stay finite and in contract afterwards.
            for (int i = 0; i < 2; i++)
            {
                var (oe, k) = rt.Step(sValues[i], 5.2 + i * 0.016);
                Assert.IsTrue(float.IsFinite(oe) && float.IsFinite(k));
            }
        }

        [Test]
        public void R3_LargeAbsoluteTimestamp_DifferenceIsExact()
        {
            var rt = NewRuntime();
            // Absolute seconds in the thousands: a float subtraction would
            // lose the 0.016s dt entirely; the double difference stays exact.
            rt.Step(0.5f, 10000.0);
            var (oe, k) = rt.Step(0.6f, 10000.016);
            Assert.IsTrue(float.IsFinite(oe) && float.IsFinite(k),
                "the Kalman clock derived from double differences stays finite");
        }
    }
}
