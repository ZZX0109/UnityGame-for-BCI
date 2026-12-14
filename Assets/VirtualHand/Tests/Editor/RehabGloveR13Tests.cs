// Rehab glove module r13 acceptance: the intent gate. Debounced
// arming, corroboration, fail-safe on invalid input — pure EditMode
// with constructed signal timelines.
using System;
using NUnit.Framework;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.Tests
{
    public class RehabGloveR13Tests
    {
        [Test]
        public void Arm_RequiresSustainedIntent()
        {
            var gate = new GloveIntentGate(intentThreshold: 0.7f,
                armSeconds: 1.0f);
            // strong intent from t=0; permit only after 1.0s
            Assert.IsFalse(gate.Update(0.0, 0.9f, 0f, true));
            Assert.AreEqual(GloveIntentState.Arming, gate.State);
            Assert.IsFalse(gate.Update(0.5, 0.9f, 0f, true));
            Assert.IsFalse(gate.Permit, "debounce not yet elapsed");
            Assert.IsTrue(gate.Update(1.0, 0.9f, 0f, true));
            Assert.IsTrue(gate.Permit);
            Assert.AreEqual(GloveIntentState.Engaged, gate.State);
        }

        [Test]
        public void Arm_BrokenCondition_RestartsDebounce()
        {
            var gate = new GloveIntentGate(intentThreshold: 0.7f,
                armSeconds: 1.0f);
            gate.Update(0.0, 0.9f, 0f, true);
            gate.Update(0.5, 0.9f, 0f, true);
            // intent dips below threshold: arming restarts
            gate.Update(0.75, 0.4f, 0f, true);
            Assert.AreEqual(GloveIntentState.Idle, gate.State);
            gate.Update(1.0, 0.9f, 0f, true);
            Assert.IsFalse(gate.Permit,
                "a fresh arming window starts from zero");
            Assert.IsTrue(gate.Update(2.0, 0.9f, 0f, true));
            Assert.IsTrue(gate.Permit);
        }

        [Test]
        public void Engaged_BriefDip_DoesNotStall_Session()
        {
            var gate = new GloveIntentGate(intentThreshold: 0.7f,
                armSeconds: 0.5f, releaseSeconds: 0.5f);
            gate.Update(0.0, 0.9f, 0f, true);
            gate.Update(0.5, 0.9f, 0f, true);
            Assert.IsTrue(gate.Permit);
            // a brief classifier dip within the release debounce
            Assert.IsTrue(gate.Update(0.7, 0.3f, 0f, true),
                "assist holds through a short dip");
            Assert.AreEqual(GloveIntentState.Engaged, gate.State);
            // sustained loss revokes
            Assert.IsFalse(gate.Update(1.3, 0.3f, 0f, true));
            Assert.AreEqual(GloveIntentState.Released, gate.State);
        }

        [Test]
        public void EmgCorroboration_WhenRequired_BlocksArming()
        {
            var gate = new GloveIntentGate(intentThreshold: 0.7f,
                emgThreshold: 0.3f, armSeconds: 0.5f, requireEmg: true);
            // intent alone does not arm when EMG corroboration is on
            gate.Update(0.0, 0.9f, 0.1f, true);
            gate.Update(0.6, 0.9f, 0.1f, true);
            Assert.IsFalse(gate.Permit,
                "weak EMG blocks the gate in corroborated mode");
            // EMG rises above its threshold: the gate arms, then
            // completes its own 0.5s debounce
            Assert.IsFalse(gate.Update(1.2, 0.9f, 0.5f, true));
            Assert.IsTrue(gate.Update(1.7, 0.9f, 0.5f, true));
            Assert.IsTrue(gate.Permit);
        }

        [Test]
        public void InvalidInputs_FailSafe()
        {
            var gate = new GloveIntentGate(intentThreshold: 0.7f,
                armSeconds: 0.5f);
            gate.Update(0.0, 0.9f, 0f, true);
            gate.Update(0.6, 0.9f, 0f, true);
            Assert.IsTrue(gate.Permit);

            // NaN confidence revokes immediately
            Assert.IsFalse(gate.Update(0.7, float.NaN, 0f, true));
            Assert.IsFalse(gate.Permit, "NaN intent is fail-safe");

            // re-arm (full debounce), then out-of-range EMG revokes
            Assert.IsFalse(gate.Update(1.4, 0.9f, 0f, true),
                "a fresh arming window starts after the revoke");
            Assert.IsTrue(gate.Update(2.0, 0.9f, 0f, true));
            Assert.IsFalse(gate.Update(2.1, 0.9f, 1.7f, true),
                "EMG proxy outside 0..1 is fail-safe");
            Assert.IsFalse(gate.Permit);

            // re-arm again, then a rewound clock revokes immediately
            Assert.IsFalse(gate.Update(2.6, 0.9f, 0f, true));
            Assert.IsTrue(gate.Update(3.2, 0.9f, 0f, true));
            Assert.IsFalse(gate.Update(1.0, 0.9f, 0f, true),
                "a rewound clock is treated as invalid input");
            Assert.IsFalse(gate.Permit);

            Assert.Throws<ArgumentException>(() =>
                new GloveIntentGate(intentThreshold: 1.7f));
            Assert.Throws<ArgumentException>(() =>
                new GloveIntentGate(armSeconds: 0f));
        }
    }
}
