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
    }
}
