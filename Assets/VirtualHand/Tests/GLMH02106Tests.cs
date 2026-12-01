using System;
using System.Collections.Generic;
using Neuralife.VirtualHand.Control;
using Neuralife.VirtualHand.H02;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H02-106 targeted EditMode tests: individual ROM, natural coupling,
    /// individually configurable velocity/acceleration limits and
    /// unreachable-target diagnosis over the accepted composer primitives.
    /// Core metric: limits are individually configurable; anomalous input
    /// produces no out-of-authority event; source identity is never lost.
    /// </summary>
    public class GLMH02106Tests
    {
        private static float[] Filled(float v)
        {
            var a = new float[GLMH02106Profile.ChannelCount];
            for (int i = 0; i < a.Length; i++) a[i] = v;
            return a;
        }

        private static T[] Filled<T>(T v)
        {
            var a = new T[GLMH02106Profile.ChannelCount];
            for (int i = 0; i < a.Length; i++) a[i] = v;
            return a;
        }

        private static GLMH02106Profile DefaultProfile()
        {
            return new GLMH02106Profile(Filled(0f), Filled(1f), Filled(1f), Filled(10f));
        }

        // ------------------------------------------------------------------
        // Individual ROM
        // ------------------------------------------------------------------

        [Test]
        public void IndividualRom_PerChannelClamp_IndependentBetweenFingers()
        {
            var profile = DefaultProfile();
            // Index (finger 1) gets a narrow whole-finger ROM; middle stays wide.
            Assert.IsTrue(profile.SetFingerRom(1, 0.2f, 0.6f));

            var composed = profile.ComposeTargets(
                new[] { 1f, 1f, 1f, 1f, 1f }, new List<ReachabilityVerdict>());

            Assert.AreEqual(1f, composed[0], 1e-6f, "thumb keeps the wide default ROM");
            Assert.AreEqual(0.6f, composed[4], 1e-6f,
                "index clamps to its own narrow ROM ceiling (target 1.0 clamps down to 0.6)");
            Assert.AreEqual(0.6f, composed[5], 1e-6f, "index channel 5 clamps to its own maximum");
            Assert.AreEqual(0.6f, composed[6], 1e-6f, "index channel 6 clamps to its own maximum");
            Assert.AreEqual(1f, composed[8], 1e-6f, "middle finger is unaffected by the index ROM");

            // A low index target clamps up to the ROM floor instead.
            var low = profile.ComposeTargets(new[] { 0f, 0f, 0f, 0f, 0f }, new List<ReachabilityVerdict>());
            Assert.AreEqual(0.2f, low[4], 1e-6f, "index clamps up to its own ROM floor");
            Assert.AreEqual(0f, low[8], 1e-6f, "middle stays at its own floor (0)");
        }

        [Test]
        public void SetChannelRom_NonFiniteOrContractViolating_IsRefusedAndPreservesPrevious()
        {
            var profile = DefaultProfile();
            Assert.IsTrue(profile.SetChannelRom(0, 0.1f, 0.9f));

            Assert.IsFalse(profile.SetChannelRom(0, float.NaN, 0.5f));
            Assert.IsFalse(profile.SetChannelRom(0, 0.2f, float.PositiveInfinity));
            Assert.IsFalse(profile.SetChannelRom(0, -0.1f, 0.5f), "below the 0..1 contract must be refused");
            Assert.IsFalse(profile.SetChannelRom(0, 0.2f, 1.1f), "above the 0..1 contract must be refused");
            Assert.IsFalse(profile.SetChannelRom(0, 0.6f, 0.4f), "min > max must be refused");

            // Previous configuration intact after every refusal.
            var romMin = new float[GLMH02106Profile.ChannelCount];
            var romMax = new float[GLMH02106Profile.ChannelCount];
            var vmax = new float[GLMH02106Profile.ChannelCount];
            var amax = new float[GLMH02106Profile.ChannelCount];
            profile.CopyLimitsTo(romMin, romMax, vmax, amax);
            Assert.AreEqual(0.1f, romMin[0], 1e-6f);
            Assert.AreEqual(0.9f, romMax[0], 1e-6f);
        }

        // ------------------------------------------------------------------
        // Natural coupling
        // ------------------------------------------------------------------

        [Test]
        public void NaturalCoupling_RoutesDeclaredFraction_NeverRelabelsSource()
        {
            var profile = DefaultProfile();
            // Full natural coupling between index and middle: half of each
            // neighbour's target reaches the other finger's channels.
            Assert.IsTrue(profile.SetNaturalCoupling(1, 2, 0.5f));
            Assert.AreEqual(0.5f, profile.GetNaturalCoupling(1, 2), 1e-6f, "coupling storage is symmetric");
            Assert.AreEqual(0.5f, profile.GetNaturalCoupling(2, 1), 1e-6f);

            // Index at 1.0, middle at 0.0: middle's channels receive the index
            // contribution; index's own channels are unchanged by the config.
            var composed = profile.ComposeTargets(new[] { 0f, 1f, 0f, 0f, 0f }, new List<ReachabilityVerdict>());

            Assert.AreEqual(1f, composed[4], 1e-6f, "index own channel keeps its clamped target");
            Assert.Greater(composed[8], 0f, "middle receives the declared coupled contribution");
            Assert.LessOrEqual(composed[8], 1f, "coupled contribution stays inside the 0..1 contract");
        }

        [Test]
        public void NaturalCoupling_ConfigurationRefusals_Typed()
        {
            var profile = DefaultProfile();
            Assert.IsFalse(profile.SetNaturalCoupling(0, 1, float.NaN));
            Assert.IsFalse(profile.SetNaturalCoupling(0, 1, -0.1f));
            Assert.IsFalse(profile.SetNaturalCoupling(0, 1, 1.1f));
            Assert.IsFalse(profile.SetNaturalCoupling(0, 5, 0.5f), "finger index must be range-checked");
            Assert.IsFalse(profile.SetNaturalCoupling(2, 2, 0.5f), "self-coupling is fixed at 1");
            Assert.AreEqual(0f, profile.GetNaturalCoupling(0, 1), "failed configuration leaves storage untouched");
        }

        // ------------------------------------------------------------------
        // Individually configurable velocity/acceleration limits
        // ------------------------------------------------------------------

        [Test]
        public void TimeLimits_IndividuallyConfigurable_PerFingerDiagnosisDiffers()
        {
            // Every channel of the index finger gets a fast limit; every
            // channel of the middle finger stays slow (worst channel decides).
            var romMin = Filled(0f);
            var romMax = Filled(1f);
            var vmax = Filled(0.2f);
            var amax = Filled(5f);
            foreach (int c in GLMH02106Profile.FingerChannels[1]) { vmax[c] = 10f; amax[c] = 100f; }
            var profile = new GLMH02106Profile(romMin, romMax, vmax, amax);

            // Same distance (0.5) and budget: index reaches, middle cannot.
            var indexVerdict = profile.DiagnoseReachability(1, 0.5f, 0f, 0.5);
            var middleVerdict = profile.DiagnoseReachability(2, 0.5f, 0f, 0.5);

            Assert.AreEqual(ReachabilityCode.Reached, indexVerdict.Code,
                "the individually fast finger reaches within the budget");
            Assert.AreEqual(ReachabilityCode.TimeBudgetExceeded, middleVerdict.Code,
                "the individually slow finger cannot");
        }

        // ------------------------------------------------------------------
        // Unreachable diagnosis
        // ------------------------------------------------------------------

        [Test]
        public void DiagnoseReachability_OutsideRomAndInvalidTarget_TypedVerdicts()
        {
            var romMin = Filled(0f);
            var romMax = Filled(1f);
            romMax[4] = 0.7f; // index MCP cannot go beyond 0.7
            var profile = new GLMH02106Profile(romMin, romMax, Filled(1f), Filled(10f));

            Assert.AreEqual(ReachabilityCode.OutsideRom,
                profile.DiagnoseReachability(1, 0.9f, 0f, 10.0).Code);
            Assert.AreEqual(ReachabilityCode.InvalidTarget,
                profile.DiagnoseReachability(1, float.NaN, 0f, 10.0).Code);
            Assert.AreEqual(ReachabilityCode.InvalidTarget,
                profile.DiagnoseReachability(1, 0.5f, 0f, -1.0).Code);
            Assert.AreEqual(ReachabilityCode.Reached,
                profile.DiagnoseReachability(1, 0.7f, 0f, 10.0).Code,
                "the ROM edge itself is reachable");
        }

        [Test]
        public void AnomalousInput_ProducesTypedVerdict_NoOutOfAuthorityEvent_SourceKept()
        {
            var profile = DefaultProfile();
            var verdicts = new List<ReachabilityVerdict>();

            // Middle finger (index 2) gets a NaN target; the anomalous source
            // must not move any channel and must keep its finger identity.
            var composed = profile.ComposeTargets(new[] { 0.5f, 0.5f, float.NaN, 0.5f, 0.5f }, verdicts);

            Assert.AreEqual(ReachabilityCode.InvalidTarget, verdicts[2].Code);
            Assert.AreEqual(2, verdicts[2].Finger, "the anomalous source keeps its identity");
            foreach (int channel in GLMH02106Profile.FingerChannels[2])
                Assert.IsTrue(float.IsNaN(composed[channel]),
                    "an anomalous target must not generate any channel event (mask sentinel in seedless mode)");

            // Neighbours are unaffected and diagnosed as reached.
            Assert.AreEqual(ReachabilityCode.Reached, verdicts[1].Code);
            Assert.AreEqual(ReachabilityCode.Reached, verdicts[3].Code);
        }

        // ------------------------------------------------------------------
        // Review r1: write-mask discipline + refused donors contribute nothing
        // ------------------------------------------------------------------

        [Test]
        public void WriteMask_NonOwnedAndOppositionChannels_KeepSeededValues()
        {
            var profile = DefaultProfile();
            // Seed carries the caller's existing controls, e.g. spread/opposition
            // channels (3,7,11,15,19) at 0.9 and owned channels at 0.1.
            var seed = Filled(0f);
            foreach (int c in new[] { 3, 7, 11, 15, 19 }) seed[c] = 0.9f;
            foreach (int c in new[] { 4, 5, 6 }) seed[c] = 0.1f;

            // Drive ONLY the index finger.
            var composed = profile.ComposeTargets(new[] { 0f, 1f, 0f, 0f, 0f },
                new List<ReachabilityVerdict>(), seed);

            Assert.AreEqual(1f, composed[4], 1e-6f, "the driven index channel writes");
            foreach (int c in new[] { 3, 7, 11, 15, 19 })
                Assert.AreEqual(0.9f, composed[c], 1e-6f,
                    $"opposition/spread channel {c} must keep the seeded value, never be overwritten by 0");
            foreach (int c in new[] { 0, 1, 2, 8, 9, 10, 12, 13, 14, 16, 17, 18 })
                Assert.AreEqual(0f, composed[c], 1e-6f,
                    $"un-driven owned channel {c} keeps its seed (0 here)");
        }

        [Test]
        public void RejectedFingerChannels_KeepSeededValues_IdentityInVerdict()
        {
            var profile = DefaultProfile();
            var seed = Filled(0f);
            foreach (int c in GLMH02106Profile.FingerChannels[2]) seed[c] = 0.55f; // middle seeded

            var composed = profile.ComposeTargets(new[] { 0.5f, 0.5f, float.NaN, 0.5f, 0.5f },
                new List<ReachabilityVerdict>(), seed);

            foreach (int c in GLMH02106Profile.FingerChannels[2])
                Assert.AreEqual(0.55f, composed[c], 1e-6f,
                    $"rejected finger channel {c} must keep its seed, not be zeroed");
        }

        [Test]
        public void OutOfContractDonor_ContributesNothingToNeighbours()
        {
            var profile = DefaultProfile();
            Assert.IsTrue(profile.SetNaturalCoupling(1, 2, 1f)); // full index->middle coupling

            // Index target is OUT of contract (1.5): a refused source must move
            // nobody — the middle finger's channels stay at their own target.
            var composed = profile.ComposeTargets(new[] { 0f, 1.5f, 0.3f, 0f, 0f },
                new List<ReachabilityVerdict>());

            Assert.AreEqual(0.3f, composed[8], 1e-6f,
                "an out-of-contract donor must not shift the neighbour's composed value");
        }

        // ------------------------------------------------------------------
        // Construction guards
        // ------------------------------------------------------------------

        [Test]
        public void Constructor_GuardsNonFiniteAndContractViolatingLimits()
        {
            Assert.Throws<ArgumentException>(() => new GLMH02106Profile(
                Filled(0f), Filled(1f), Filled(float.PositiveInfinity), Filled(10f)));
            Assert.Throws<ArgumentException>(() => new GLMH02106Profile(
                Filled(0f), Filled(1f), Filled(float.NaN), Filled(10f)));
            Assert.Throws<ArgumentException>(() => new GLMH02106Profile(
                Filled(0f), Filled(1f), Filled(-1f), Filled(10f)));
            Assert.Throws<ArgumentException>(() => new GLMH02106Profile(
                Filled(-0.1f), Filled(1f), Filled(1f), Filled(10f)));
            Assert.Throws<ArgumentException>(() => new GLMH02106Profile(
                Filled(0.5f), Filled(0.4f), Filled(1f), Filled(10f)));
        }

        // ------------------------------------------------------------------
        // Integration with the accepted composer: profile limits drive projection
        // ------------------------------------------------------------------

        [Test]
        public void ComposerIntegration_ProfileLimitsDriveProjection()
        {
            var romMin = Filled(0f);
            var romMax = Filled(1f);
            romMax[4] = 0.6f;                    // individual index ROM ceiling
            var profile = new GLMH02106Profile(romMin, romMax, Filled(5f), Filled(50f));

            var composerLimits = new JointCommandLimits(
                (float[])romMin.Clone(), (float[])romMax.Clone(), Filled(5f), Filled(50f),
                Filled(JointDofKind.Flexion));
            var composer = new JointCommandComposer(composerLimits);

            // Feed the profile-composed targets through the accepted composer
            // and settle the temporal projection before asserting the clamp.
            var composed = profile.ComposeTargets(new[] { 0f, 1f, 0f, 0f, 0f }, new List<ReachabilityVerdict>());
            var layer = new JointCommandLayer("profile", JointCommandProvenance.Assistance, 1,
                MaskFrom(new[] { 4, 5, 6 }), Slice(composed, new[] { 4, 5, 6 }),
                new JointDofKind[] { JointDofKind.Flexion, JointDofKind.Spread });

            JointCommandComposition result = null;
            for (int i = 0; i < 200; i++)
                result = composer.Compose(new[] { layer }, 0.02f);

            Assert.AreEqual(0.6f, result.Controls[4], 1e-4f,
                "the composer must clamp to the same individual ROM the profile diagnosed");
            Assert.AreEqual(0, result.Refusals.Count, "no refusals expected");
        }

        private static bool[] MaskFrom(int[] channels)
        {
            var m = new bool[GLMH02106Profile.ChannelCount];
            foreach (int c in channels) m[c] = true;
            return m;
        }


        // ------------------------------------------------------------------
        // r2 rework: donor validity + write boundary
        // ------------------------------------------------------------------

        /// <summary>
        /// r2 review: donor validity must be decided for ALL fingers before
        /// any composition. With validity computed inside the consume loop,
        /// finger 0 composed before finger 1's validity was known, so a
        /// mirrored impulse (only thumb and index driven) coupled
        /// asymmetrically: thumb saw no index donor, index saw the thumb.
        /// </summary>
        [Test]
        public void Rework2_ReciprocalMirroredImpulses_SymmetricCoupling()
        {
            var profile = DefaultProfile();
            profile.SetNaturalCoupling(0, 1, 0.4f); // thumb <-> index, symmetric by setter

            // impulse A: thumb driven high, index at 0
            var a = profile.ComposeTargets(new[] { 1f, 0f, float.NaN, float.NaN, float.NaN }, new List<ReachabilityVerdict>());
            // impulse B: the exact mirror — index driven high, thumb at 0
            var b = profile.ComposeTargets(new[] { 0f, 1f, float.NaN, float.NaN, float.NaN }, new List<ReachabilityVerdict>());

            // the coupling a finger RECEIVES is coupled*(1-own): with
            // identical ROM 0..1 across all channels, the lift thumb gives
            // index in A must equal the lift index gives thumb in B.
            // Lift = composed − own(clamped target).
            float liftIntoIndexInA = a[GLMH02106Profile.FingerChannels[1][0]] - 0f; // index own=0
            float liftIntoThumbInB = b[GLMH02106Profile.FingerChannels[0][0]] - 0f; // thumb own=0
            Assert.AreEqual(liftIntoIndexInA, liftIntoThumbInB, 1e-6f,
                "mirrored impulses must produce mirrored coupling contributions");
            Assert.Greater(liftIntoIndexInA, 0f, "the coupling actually engaged");

            // solo reference: driving only the thumb, with the other
            // fingers at a VALID 0 (so index still composes and receives
            // coupling) must give the SAME lift — donor validity of an
            // unrelated finger (middle/ring/little) must not alter the
            // thumb→index pair
            var soloThumb = profile.ComposeTargets(new[] { 1f, 0f, 0f, 0f, 0f }, new List<ReachabilityVerdict>());
            float liftIntoIndexSolo = soloThumb[GLMH02106Profile.FingerChannels[1][0]] - 0f;
            Assert.AreEqual(liftIntoIndexInA, liftIntoIndexSolo, 1e-6f,
                "an unrelated finger's validity must not alter the pair's coupling");
        }

        /// <summary>
        /// r2 review: a valid LATER finger's donor must contribute to an
        /// EARLIER finger's channels (the exact regression for the
        /// in-loop validity bug).
        /// </summary>
        [Test]
        public void Rework2_LaterFingerDonor_ReachesEarlierFinger()
        {
            var profile = DefaultProfile();
            profile.SetNaturalCoupling(0, 1, 0.4f);

            // thumb target 0 with a VALID index donor 1: thumb's composed
            // value must exceed its own clamped 0 — the index donor moved it
            var composed = profile.ComposeTargets(
                new[] { 0f, 1f, float.NaN, float.NaN, float.NaN }, new List<ReachabilityVerdict>());

            Assert.Greater(composed[0], 0f,
                "finger 0 must see finger 1's validity decided before composition");
        }

        /// <summary>
        /// r2 review: absent seed emits EXACT ZEROS for non-owned
        /// channels — the composed array is a complete command, never a
        /// partial patch; a seed preserves everything.
        /// </summary>
        [Test]
        public void Rework2_WriteBoundary_NoSeedZeros_NonOwnedChannels()
        {
            var profile = DefaultProfile();
            // r3: the complete zero-filled command is the EXPLICIT opt-in
            var composed = profile.ComposeTargets(
                new[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f }, new List<ReachabilityVerdict>(),
                null, zeroFillUnowned: true);

            // channels outside every finger trio (3,7,11,15,19 per the
            // frozen trios) must be exactly zero in the opted-in command
            foreach (int c in new[] { 3, 7, 11, 15, 19 })
                Assert.AreEqual(0f, composed[c], "non-owned channel {0} is exactly zero", c);

            // with a seed, those channels are preserved verbatim
            var seed = Filled(0.25f);
            var seeded = profile.ComposeTargets(
                new[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f }, new List<ReachabilityVerdict>(), seed);
            foreach (int c in new[] { 3, 7, 11, 15, 19 })
                Assert.AreEqual(0.25f, seeded[c], "seeded channel {0} preserved", c);
        }

        // ------------------------------------------------------------------
        // r3 rework: explicit write modes + NaN seed refusal
        // ------------------------------------------------------------------

        /// <summary>
        /// r3 review: the DEFAULT seedless call is now WRITE-MASKED —
        /// unowned channels are NaN sentinels, so a raw consumer cannot
        /// silently drive held opposition/spread with zeros. The explicit
        /// zero-fill opt-in remains available.
        /// </summary>
        [Test]
        public void Rework3_DefaultSeedless_IsWriteMasked_NotZeroFilled()
        {
            var profile = DefaultProfile();
            var composed = profile.ComposeTargets(
                new[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f }, new List<ReachabilityVerdict>());

            // owned channels are finite; unowned (opposition/spread etc.)
            // are NaN sentinels
            Assert.IsFalse(float.IsNaN(composed[0]), "owned channel written");
            foreach (int c in new[] { 3, 7, 11, 15, 19 })
                Assert.IsTrue(float.IsNaN(composed[c]),
                    "unowned channel " + c + " is a mask sentinel, not zero");

            // opt-in zero-fill produces the complete command
            var full = profile.ComposeTargets(
                new[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f }, new List<ReachabilityVerdict>(),
                null, zeroFillUnowned: true);
            foreach (int c in new[] { 3, 7, 11, 15, 19 })
                Assert.AreEqual(0f, full[c], "opt-in zero fill gives the complete command");
        }

        /// <summary>
        /// r3 review: a NaN in the seed is refused up front, never copied
        /// through.
        /// </summary>
        [Test]
        public void Rework3_NaNSeed_Refused()
        {
            var profile = DefaultProfile();
            var seed = Filled(0.25f);
            seed[9] = float.NaN;
            Assert.Throws<System.ArgumentException>(() =>
                profile.ComposeTargets(
                    new[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f },
                    new List<ReachabilityVerdict>(), seed));
        }

        /// <summary>
        /// r3 review: invalid targets leave prior values intact WITHOUT
        /// caller opt-in — in seeded mode a refused finger's channels keep
        /// the seed exactly, and no channel of any mode loses its prior.
        /// </summary>
        [Test]
        public void Rework3_InvalidTarget_LeavesPriorIntact()
        {
            var profile = DefaultProfile();
            var seed = Filled(0.25f);
            var composed = profile.ComposeTargets(
                new[] { 0.5f, float.NaN, 0.5f, 0.5f, 0.5f },
                new List<ReachabilityVerdict>(), seed);

            // index is refused: its trio keeps the seed verbatim
            foreach (int c in GLMH02106Profile.FingerChannels[1])
                Assert.AreEqual(0.25f, composed[c], "refused index channel " + c + " keeps the seed");

            // in mask mode the refused trio is a sentinel (not written),
            // never a silent zero
            var masked = profile.ComposeTargets(
                new[] { 0.5f, float.NaN, 0.5f, 0.5f, 0.5f }, new List<ReachabilityVerdict>());
            Assert.IsTrue(float.IsNaN(masked[GLMH02106Profile.FingerChannels[1][0]]),
                "refused finger channels are mask sentinels in mask mode");
        }

        private static float[] Slice(float[] composed, int[] channels)
        {
            var values = new float[GLMH02106Profile.ChannelCount];
            foreach (int c in channels) values[c] = composed[c];
            return values;
        }
    }
}
