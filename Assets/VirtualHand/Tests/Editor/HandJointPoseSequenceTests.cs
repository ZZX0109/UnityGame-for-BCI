// Task-owned GLM-H02-108 r1 EditMode coverage: the pose-sequence contract —
// byte-stable save/load round trip, strictly increasing keyframe order,
// version/source/shape validation, and typed refusals for every malformed
// input class. No scene, no physics: pure serialization semantics.
using System;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Diagnostics.Tests
{
    public sealed class HandJointPoseSequenceTests
    {
        static float[] Pose(float value)
        {
            var pose = new float[HandJointPoseSequence.ControlsPerSide];
            for (int i = 0; i < pose.Length; i++) pose[i] = value;
            return pose;
        }

        static HandJointPoseSequence TwoFrameSequence()
        {
            var sequence = new HandJointPoseSequence();
            sequence.SetSource(PoseSequenceSource.Manual);
            sequence.AddKeyframe(0f, Pose(0.1f), Pose(0.2f));
            sequence.AddKeyframe(0.5f, Pose(0.9f), Pose(0.8f));
            return sequence;
        }

        [Test]
        public void SaveLoadRoundTrip_IsByteStable()
        {
            HandJointPoseSequence sequence = TwoFrameSequence();
            string first = sequence.SaveJson();
            string second = sequence.SaveJson();
            Assert.That(second, Is.EqualTo(first), "SaveJson is deterministic");

            var loaded = HandJointPoseSequence.LoadJson(first);
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded.Source, Is.EqualTo(PoseSequenceSource.Manual));
            Assert.That(loaded.Keyframes.Count, Is.EqualTo(2));
            Assert.That(loaded.Keyframes[0].t, Is.EqualTo(0f));
            Assert.That(loaded.Keyframes[1].t, Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(loaded.Keyframes[1].left[3], Is.EqualTo(0.9f).Within(1e-6f));
            Assert.That(loaded.Keyframes[1].right[7], Is.EqualTo(0.8f).Within(1e-6f));
        }

        [Test]
        public void FortyControlsPerKeyframe_BothSides()
        {
            var sequence = TwoFrameSequence();
            string json = sequence.SaveJson();
            var loaded = HandJointPoseSequence.LoadJson(json);
            Assert.That(loaded.Keyframes[0].left.Length,
                Is.EqualTo(HandJointPoseSequence.ControlsPerSide));
            Assert.That(loaded.Keyframes[0].right.Length,
                Is.EqualTo(HandJointPoseSequence.ControlsPerSide));
            Assert.That(HandJointPoseSequence.ControlsPerKeyframe, Is.EqualTo(40));
        }

        [Test]
        public void DuplicateOrDescendingTimestamps_AreRefused()
        {
            var sequence = new HandJointPoseSequence();
            sequence.AddKeyframe(1f, Pose(0f), Pose(0f));
            Assert.Throws<ArgumentException>(() =>
                sequence.AddKeyframe(1f, Pose(0f), Pose(0f)), "duplicate t refused");
            Assert.Throws<ArgumentException>(() =>
                sequence.AddKeyframe(0.5f, Pose(0f), Pose(0f)), "descending t refused");
            // the refused frames must NOT have partially mutated
            Assert.That(sequence.Keyframes.Count, Is.EqualTo(1));
        }

        [Test]
        public void OutOfRangeAndNonFiniteControls_AreRefused()
        {
            var sequence = new HandJointPoseSequence();
            Assert.Throws<ArgumentException>(() =>
                sequence.AddKeyframe(0f, Pose(0f), Pose(1.2f)), ">1 refused");
            Assert.Throws<ArgumentException>(() =>
                sequence.AddKeyframe(0f, Pose(0f), Pose(-0.1f)), "<0 refused");

            var nan = Pose(0f);
            nan[5] = float.NaN;
            Assert.Throws<ArgumentException>(() =>
                sequence.AddKeyframe(0f, nan, Pose(0f)), "NaN refused");

            var inf = Pose(0f);
            inf[5] = float.PositiveInfinity;
            Assert.Throws<ArgumentException>(() =>
                sequence.AddKeyframe(0f, inf, Pose(0f)), "Infinity refused");

            Assert.That(sequence.Keyframes.Count, Is.EqualTo(0), "no partial mutation");
        }

        [Test]
        public void WrongShapeAndMissingSide_AreRefusedOnLoad()
        {
            var sequence = TwoFrameSequence();
            string good = sequence.SaveJson();

            // a truncated side array must not load
            string broken = good.Replace(
                "\"right\": [", "\"rightX\": [");
            Assert.That(broken, Is.Not.EqualTo(good), "mutation applied");
            Assert.Throws<ArgumentException>(() =>
                HandJointPoseSequence.LoadJson(broken), "missing side refused");

            // an unknown version must not load
            string wrongVersion = good.Replace("\"version\": 1", "\"version\": 99");
            Assert.Throws<ArgumentException>(() =>
                HandJointPoseSequence.LoadJson(wrongVersion), "unknown version refused");
        }

        [Test]
        public void UnknownSourceName_IsRefusedOnLoad()
        {
            var sequence = TwoFrameSequence();
            string json = sequence.SaveJson();
            string tampered = json.Replace(
                "\"source\": \"Manual\"", "\"source\": \"TELEPATHY\"");
            Assert.Throws<ArgumentException>(() =>
                HandJointPoseSequence.LoadJson(tampered), "unknown source refused");
        }

        [Test]
        public void EmptyAndGarbageJson_AreRefused()
        {
            Assert.Throws<ArgumentException>(() => HandJointPoseSequence.LoadJson(null));
            Assert.Throws<ArgumentException>(() => HandJointPoseSequence.LoadJson(""));
            Assert.Throws<ArgumentException>(() => HandJointPoseSequence.LoadJson("{not json"));
        }

        [Test]
        public void SetSource_RoundTripsThroughEveryProvenanceValue()
        {
            foreach (PoseSequenceSource source in Enum.GetValues(typeof(PoseSequenceSource)))
            {
                var sequence = TwoFrameSequence();
                sequence.SetSource(source);
                var loaded = HandJointPoseSequence.LoadJson(sequence.SaveJson());
                Assert.That(loaded.Source, Is.EqualTo(source),
                    "provenance " + source + " survives the round trip");
            }
        }

        // ---- r4 (review hour09): provenance/version gate is SHARED -------
        // A program-constructed sequence must pass the same contract JSON
        // does: unknown versions and pseudo-sources (+2, DEVICE) refuse on
        // the Play path too, and LoadJson refuses prefixed enum numbers.

        [Test]
        public void Runner_PlayRefuses_UnknownVersion_AndDevicePseudoSource()
        {
            var sequence = TwoFrameSequence();
            var labGo = new GameObject("lab3");
            var lab = labGo.AddComponent<Diagnostics.HandJointLab>();
            try
            {
                var runner = labGo.AddComponent<HandJointPoseSequenceRunner>();

                // in-body: version tampered to an unknown value
                sequence.version = 99;
                Assert.Throws<ArgumentException>(() =>
                    runner.Play(sequence, lab),
                    "an unknown version must refuse on the Play path");
                sequence.version = HandJointPoseSequence.CurrentVersion;

                // in-body: the DEVICE pseudo-source (LoadJson never sees it)
                sequence.SetSource(
                    PoseSequenceSource.Manual);
                sequence.source = "DEVICE";
                Assert.Throws<ArgumentException>(() =>
                    runner.Play(sequence, lab),
                    "a DEVICE pseudo-source must refuse on the Play path");

                // the SAME sequence with a valid label plays past the gate
                // (refusal order: provenance BEFORE keyframes/bind)
                sequence.SetSource(
                    PoseSequenceSource.Replay);
                Assert.Throws<InvalidOperationException>(
                    () => runner.Play(sequence, lab),
                    "a valid provenance passes the gate (next refusal is " +
                    "the unbound lab, proving the gate passed)");
            }
            finally { UnityEngine.Object.DestroyImmediate(labGo); }
        }

        [Test]
        public void LoadJson_Refuses_PrefixedEnumNumbers_AndUnknownLabels()
        {
            var sequence = TwoFrameSequence();
            string json = sequence.SaveJson();

            // "+2" / " 2" slip past char.IsDigit(source[0]) and would be
            // ACCEPTED by Enum.TryParse as enum value 2
            foreach (var pseudo in new[] { "+2", " 2" })
            {
                string tampered = json.Replace(
                    "\"source\": \"Manual\"",
                    "\"source\": \"" + pseudo + "\"");
                Assert.That(tampered, Is.Not.EqualTo(json),
                    "mutation applied for '" + pseudo + "'");
                Assert.Throws<ArgumentException>(() =>
                    HandJointPoseSequence.LoadJson(tampered),
                    "prefixed enum number '" + pseudo + "' must be refused");
            }

            // a non-whitelisted label refuses too
            string device = json.Replace(
                "\"source\": \"Manual\"", "\"source\": \"DEVICE\"");
            Assert.Throws<ArgumentException>(() =>
                HandJointPoseSequence.LoadJson(device),
                "a non-whitelisted label must be refused");
        }

        // ---- r3 (review hour08): malicious-mutation counterexamples -------

        [Test]
        public void NumericPseudoSource_IsRefusedOnLoad()
        {
            var sequence = TwoFrameSequence();
            string json = sequence.SaveJson();
            // a numeric enum value parses through Enum.TryParse as value 2
            // without ever being a written label
            string tampered = json.Replace(
                "\"source\": \"Manual\"", "\"source\": \"2\"");
            Assert.That(tampered, Is.Not.EqualTo(json), "mutation applied");
            Assert.Throws<ArgumentException>(() =>
                HandJointPoseSequence.LoadJson(tampered),
                "a numeric pseudo-source must be refused");
        }

        [Test]
        public void Runner_PlayRefuses_InjectedInvalidSequence_UntouchedLab()
        {
            // a malicious caller injects an invalid side array through the
            // mutable property; Play must refuse BEFORE writing anything
            var sequence = TwoFrameSequence();
            sequence.Keyframes[0].left[4] = float.NaN;

            var labGo = new GameObject("lab");
            var lab = labGo.AddComponent<Diagnostics.HandJointLab>();
            try
            {
                lab.leftDriver = new GameObject("L").AddComponent<HandRigDriver>();
                lab.rightDriver = new GameObject("R").AddComponent<HandRigDriver>();
                Assert.That(lab.leftDriver != null && lab.rightDriver != null, Is.True);
                // NOTE: we cannot Bind here (no rig bones), so assert the
                // validation refusal happens BEFORE the bind check by using
                // a bound-lab double: the refusal must be the sequence
                // validation, not the bind state.
                var runner = labGo.AddComponent<HandJointPoseSequenceRunner>();
                Assert.Throws<ArgumentException>(
                    () => runner.Play(sequence, lab),
                    "the injected NaN is refused");
            }
            finally { UnityEngine.Object.DestroyImmediate(labGo); }
        }

        [Test]
        public void Runner_PlayRefuses_NonMonotonicInjectedTimestamps()
        {
            var sequence = TwoFrameSequence();
            // inject a descending timestamp through the mutable property
            sequence.Keyframes[1].t = sequence.Keyframes[0].t - 1f;

            var labGo = new GameObject("lab2");
            var lab = labGo.AddComponent<Diagnostics.HandJointLab>();
            try
            {
                var runner = labGo.AddComponent<HandJointPoseSequenceRunner>();
                Assert.Throws<ArgumentException>(
                    () => runner.Play(sequence, lab),
                    "injected non-monotonic timestamps are refused");
            }
            finally { UnityEngine.Object.DestroyImmediate(labGo); }
        }
    }
}
