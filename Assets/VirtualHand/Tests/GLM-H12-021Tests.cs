using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H12-021: offline HID truth contract — press/release/repeat/chord
    /// with clock and provenance; unsupported finger attribution refused.
    /// Edge families: bounce, repeat, Shift chord, Backspace, IME event,
    /// clock mismatch.
    /// </summary>
    public class GLM_H12_021Tests
    {
        static HidRawEvent Raw(HidTruthKind kind, string key, double t,
            HidTruthProvenance provenance = HidTruthProvenance.Measurement,
            string finger = null)
        {
            return new HidRawEvent
            {
                Kind = kind,
                Key = key,
                TimeSeconds = t,
                Provenance = provenance,
                AttributedFinger = finger,
            };
        }

        // ---- baseline truth: press/release/repeat ----

        [Test]
        public void PressReleaseRepeat_AdmittedInOrder()
        {
            var a = new HidTruthReplayAdapter();

            Assert.IsNotNull(a.Feed(Raw(HidTruthKind.Press, "Q", 10.0), 10.0));
            Assert.IsNotNull(a.Feed(Raw(HidTruthKind.Repeat, "Q", 10.5), 10.5));
            Assert.IsNotNull(a.Feed(Raw(HidTruthKind.Release, "Q", 11.0), 11.0));

            Assert.AreEqual(3, a.TruthEvents.Count);
            Assert.AreEqual(HidTruthKind.Press, a.TruthEvents[0].Kind);
            Assert.AreEqual(HidTruthKind.Repeat, a.TruthEvents[1].Kind);
            Assert.AreEqual(HidTruthKind.Release, a.TruthEvents[2].Kind);
            Assert.AreEqual(0, a.Refusals.Count);
        }

        [Test]
        public void RepeatWithoutPress_OrphanRefused()
        {
            var a = new HidTruthReplayAdapter();
            Assert.IsNull(a.Feed(Raw(HidTruthKind.Repeat, "Q", 10.0), 10.0));
            Assert.AreEqual(HidTruthRefusal.OrphanRelease, a.Refusals[0].Reason);
        }

        // ---- edge family: bounce ----

        [Test]
        public void Bounce_DuplicatePressRefused_ReleaseStillMatches()
        {
            var a = new HidTruthReplayAdapter();
            Assert.IsNotNull(a.Feed(Raw(HidTruthKind.Press, "Q", 10.0), 10.0));

            // mechanical bounce: a second press while already down
            Assert.IsNull(a.Feed(Raw(HidTruthKind.Press, "Q", 10.02), 10.02));
            Assert.AreEqual(HidTruthRefusal.DuplicatePress, a.Refusals[0].Reason);

            // the release still matches the ORIGINAL press
            Assert.IsNotNull(a.Feed(Raw(HidTruthKind.Release, "Q", 10.6), 10.6));
            Assert.AreEqual(2, a.TruthEvents.Count, "press + release admitted, bounce refused");
        }

        // ---- edge family: Shift chord ----

        [Test]
        public void ShiftChord_AdmittedWithBothMembers()
        {
            // r2: Q must be a CONFIGURED chord member for LeftShift+Q
            var a = new HidTruthReplayAdapter(supportedChordKeys: new[] { "LeftShift", "Q" });
            Assert.IsNotNull(a.Feed(Raw(HidTruthKind.Press, "LeftShift", 10.0), 10.0));
            Assert.IsNotNull(a.Feed(Raw(HidTruthKind.Press, "Q", 10.1), 10.1));

            var chord = a.Feed(Raw(HidTruthKind.Chord, "LeftShift", 10.2), 10.2);
            Assert.IsNotNull(chord);
            Assert.AreEqual(HidTruthKind.Chord, chord.Value.Kind);
            Assert.AreEqual(2, chord.Value.ChordKeys.Length, "modifier + member recorded");
            Assert.Contains("LeftShift", chord.Value.ChordKeys);
            Assert.Contains("Q", chord.Value.ChordKeys,
                "the chord records the modifier and the co-held member key (LeftShift+Q)");
        }

        [Test]
        public void ChordWithoutBothMembers_Refused()
        {
            var a = new HidTruthReplayAdapter();
            Assert.IsNull(a.Feed(Raw(HidTruthKind.Chord, "LeftShift", 10.0), 10.0));
            Assert.AreEqual(HidTruthRefusal.ChordIncomplete, a.Refusals[0].Reason);
        }

        // ---- edge family: Backspace ----

        [Test]
        public void Backspace_FullCycleLikeAnyKey()
        {
            var a = new HidTruthReplayAdapter();
            Assert.IsNotNull(a.Feed(Raw(HidTruthKind.Press, "Backspace", 5.0), 5.0));
            Assert.IsNotNull(a.Feed(Raw(HidTruthKind.Release, "Backspace", 5.3), 5.3));
            Assert.AreEqual("Backspace", a.TruthEvents[0].Key);
            Assert.AreEqual(2, a.TruthEvents.Count);
        }

        // ---- edge family: IME event ----

        [Test]
        public void ImeEvent_ProvenancePreserved_FinalOutputSeparate()
        {
            var a = new HidTruthReplayAdapter();
            var ime = a.Feed(Raw(HidTruthKind.Press, "IMEConfirm", 7.0,
                HidTruthProvenance.Assistance), 7.0);
            Assert.IsNotNull(ime);
            Assert.AreEqual(HidTruthProvenance.Assistance, ime.Value.Provenance,
                "assistance provenance stays on its own lattice rung");
            Assert.AreNotEqual(HidTruthProvenance.FinalOutput, ime.Value.Provenance,
                "admission does not promote provenance to final output");
        }

        // ---- edge family: clock mismatch ----

        [Test]
        public void ClockMismatch_BeyondSkewRefused()
        {
            var a = new HidTruthReplayAdapter(maxClockSkewSeconds: 0.25);
            Assert.IsNull(a.Feed(Raw(HidTruthKind.Press, "Q", 10.0), 10.5));
            Assert.AreEqual(HidTruthRefusal.ClockMismatch, a.Refusals[0].Reason);

            // within the window is fine
            Assert.IsNotNull(a.Feed(Raw(HidTruthKind.Press, "Q", 10.0), 10.2));
        }

        // ---- the core separation: finger attribution refused ----

        [Test]
        public void FingerAttribution_Refused_NeverPropagated()
        {
            var a = new HidTruthReplayAdapter();
            Assert.IsNull(a.Feed(Raw(HidTruthKind.Press, "Q", 10.0,
                finger: "index"), 10.0));
            Assert.AreEqual(HidTruthRefusal.FingerAttributionRefused, a.Refusals[0].Reason);
            Assert.AreEqual(0, a.TruthEvents.Count, "attribution events never become truth");

            // the same event WITHOUT attribution is fine
            Assert.IsNotNull(a.Feed(Raw(HidTruthKind.Press, "Q", 10.0), 10.0));
        }

        [Test]
        public void TruthEvents_CarryNoFingerAndNoContact()
        {
            var a = new HidTruthReplayAdapter();
            a.Feed(Raw(HidTruthKind.Press, "Q", 10.0), 10.0);
            a.Feed(Raw(HidTruthKind.Release, "Q", 10.4), 10.4);

            foreach (var e in a.TruthEvents)
            {
                // structurally: no finger field exists on HidTruthEvent, and
                // no contact field exists either — the type system is the wall
                Assert.IsFalse(string.IsNullOrEmpty(e.Key));
                Assert.IsTrue(IsFinite(e.TimeSeconds));
            }
        }

        // ---- malformed family ----

        [Test]
        public void Malformed_EmptyKeyAndNonFiniteTime_Refused()
        {
            var a = new HidTruthReplayAdapter();
            Assert.IsNull(a.Feed(Raw(HidTruthKind.Press, "", 10.0), 10.0));
            Assert.IsNull(a.Feed(Raw(HidTruthKind.Press, "Q", double.NaN), 10.0));
            Assert.AreEqual(HidTruthRefusal.Malformed, a.Refusals[0].Reason);
            Assert.AreEqual(HidTruthRefusal.Malformed, a.Refusals[1].Reason);
        }

        // ---- determinism: same replay → same truth ----

        [Test]
        public void Replay_IsDeterministic()
        {
            HidTruthReplayAdapter Run()
            {
                var a = new HidTruthReplayAdapter();
                a.Feed(Raw(HidTruthKind.Press, "LeftShift", 10.0), 10.0);
                a.Feed(Raw(HidTruthKind.Press, "Q", 10.1), 10.1);
                a.Feed(Raw(HidTruthKind.Chord, "LeftShift", 10.2), 10.2);
                a.Feed(Raw(HidTruthKind.Release, "Q", 10.3), 10.3);
                a.Feed(Raw(HidTruthKind.Release, "LeftShift", 10.4), 10.4);
                a.Feed(Raw(HidTruthKind.Press, "Q", 10.02), 10.02); // bounce
                return a;
            }

            var x = Run();
            var y = Run();
            Assert.AreEqual(x.TruthEvents.Count, y.TruthEvents.Count);
            Assert.AreEqual(x.Refusals.Count, y.Refusals.Count);
            for (int i = 0; i < x.TruthEvents.Count; i++)
            {
                Assert.AreEqual(x.TruthEvents[i].Kind, y.TruthEvents[i].Kind);
                Assert.AreEqual(x.TruthEvents[i].Key, y.TruthEvents[i].Key);
                Assert.AreEqual(x.TruthEvents[i].TimeSeconds, y.TruthEvents[i].TimeSeconds);
            }
        }

        // ---- r2 rework: chord membership enforced, provenance whitelist ----

        /// <summary>
        /// r2 review: a lone LeftShift must NOT be admitted as a
        /// LeftShift+RightShift chord — RightShift was never pressed. The
        /// fabricated partner is gone; the chord is refused as incomplete.
        /// </summary>
        [Test]
        public void Rework2_LoneModifier_DoesNotFabricatePartner()
        {
            var a = new HidTruthReplayAdapter();
            a.Feed(Raw(HidTruthKind.Press, "LeftShift", 10.0), 10.0);

            Assert.IsNull(a.Feed(Raw(HidTruthKind.Chord, "LeftShift", 10.2), 10.2));
            Assert.AreEqual(HidTruthRefusal.ChordIncomplete, a.Refusals[0].Reason,
                "no chord member was ever pressed - fabricating RightShift is gone");
        }

        /// <summary>
        /// r2 review: chord membership enforced against the CONFIGURED
        /// supported set — an unsupported co-held key is not a member.
        /// </summary>
        [Test]
        public void Rework2_ChordKeys_ConfigurationEnforced()
        {
            // default configuration: only LeftShift/RightShift are chord keys
            var a = new HidTruthReplayAdapter();
            a.Feed(Raw(HidTruthKind.Press, "LeftShift", 10.0), 10.0);
            a.Feed(Raw(HidTruthKind.Press, "Q", 10.1), 10.1);

            // Q is held but NOT in the default supported chord set
            Assert.IsNull(a.Feed(Raw(HidTruthKind.Chord, "LeftShift", 10.2), 10.2));
            Assert.AreEqual(HidTruthRefusal.ChordIncomplete, a.Refusals[0].Reason);

            // a custom configuration that DOES support Q admits the chord
            var b = new HidTruthReplayAdapter(supportedChordKeys: new[] { "LeftShift", "Q" });
            b.Feed(Raw(HidTruthKind.Press, "LeftShift", 10.0), 10.0);
            b.Feed(Raw(HidTruthKind.Press, "Q", 10.1), 10.1);
            var chord = b.Feed(Raw(HidTruthKind.Chord, "LeftShift", 10.2), 10.2);
            Assert.IsNotNull(chord, "the configured member pair is admitted");
            Assert.Contains("Q", chord.Value.ChordKeys);
        }

        /// <summary>
        /// r2 review: unsupported provenance values are refused at the
        /// boundary — the lattice has exactly five rungs.
        /// </summary>
        [Test]
        public void Rework2_UnsupportedProvenance_Refused()
        {
            var a = new HidTruthReplayAdapter();
            Assert.IsNull(a.Feed(Raw(HidTruthKind.Press, "Q", 10.0,
                (HidTruthProvenance)999), 10.0));
            Assert.AreEqual(HidTruthRefusal.Malformed, a.Refusals[0].Reason);
            Assert.AreEqual(0, a.TruthEvents.Count);
        }

        /// <summary>
        /// r2: the modifier pair chord (Left+Right Shift both held) remains
        /// legal — both members genuinely held.
        /// </summary>
        [Test]
        public void Rework2_ModifierPairChord_StillLegalWhenBothHeld()
        {
            var a = new HidTruthReplayAdapter();
            a.Feed(Raw(HidTruthKind.Press, "LeftShift", 10.0), 10.0);
            a.Feed(Raw(HidTruthKind.Press, "RightShift", 10.1), 10.1);

            var chord = a.Feed(Raw(HidTruthKind.Chord, "LeftShift", 10.2), 10.2);
            Assert.IsNotNull(chord, "both modifiers genuinely held: pair chord legal");
            Assert.Contains("RightShift", chord.Value.ChordKeys);
        }


        // ---- r3 rework: modifier fast path + NaN config ----

        /// <summary>
        /// r3 review: the modifier-pair fast path must enforce configured
        /// membership too — a pressed RightShift outside supportedChordKeys
        /// is not a legal partner.
        /// </summary>
        [Test]
        public void Rework3_ModifierPairFastPath_EnforcesConfiguredMembership()
        {
            // custom config: ONLY LeftShift is a chord key
            var a = new HidTruthReplayAdapter(supportedChordKeys: new[] { "LeftShift" });
            a.Feed(Raw(HidTruthKind.Press, "LeftShift", 10.0), 10.0);
            a.Feed(Raw(HidTruthKind.Press, "RightShift", 10.1), 10.1); // pressed but unsupported

            Assert.IsNull(a.Feed(Raw(HidTruthKind.Chord, "LeftShift", 10.2), 10.2),
                "pressed-but-unsupported partner is not a legal chord member");
            Assert.AreEqual(HidTruthRefusal.ChordIncomplete, a.Refusals[0].Reason);
        }

        /// <summary>
        /// r3 review: a NaN maxClockSkewSeconds makes the clock comparison
        /// always false — the constructor refuses it.
        /// </summary>
        [Test]
        public void Rework3_NaNClockSkew_RefusedInConstructor()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                new HidTruthReplayAdapter(maxClockSkewSeconds: double.NaN));
            Assert.Throws<System.ArgumentOutOfRangeException>(() =>
                new HidTruthReplayAdapter(maxClockSkewSeconds: -1.0));

            // finite non-negative configuration keeps working: the clock
            // gate stays ACTIVE (10.0 vs 10.5 exceeds a 0.25 window)
            var a = new HidTruthReplayAdapter(maxClockSkewSeconds: 0.25);
            Assert.IsNull(a.Feed(Raw(HidTruthKind.Press, "Q", 10.0), 10.5),
                "the clock gate is still enforcing after a validated constructor");
        }

        /// <summary>
        /// r3: with BOTH shifts configured, the modifier-pair chord is
        /// admitted — the fast path is intact for legal configurations.
        /// </summary>
        [Test]
        public void Rework3_ModifierPairChord_LegalWhenBothConfigured()
        {
            var a = new HidTruthReplayAdapter(); // default config has both shifts
            a.Feed(Raw(HidTruthKind.Press, "LeftShift", 10.0), 10.0);
            a.Feed(Raw(HidTruthKind.Press, "RightShift", 10.1), 10.1);

            var chord = a.Feed(Raw(HidTruthKind.Chord, "LeftShift", 10.2), 10.2);
            Assert.IsNotNull(chord, "both shifts configured AND held: pair chord admitted");
            Assert.Contains("RightShift", chord.Value.ChordKeys);
        }

        static bool IsFinite(double d) => !double.IsNaN(d) && !double.IsInfinity(d);
    }
}
