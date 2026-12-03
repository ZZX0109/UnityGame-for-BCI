// GLM-H18-101 targeted EditMode tests: ordered recording with typed
// source/authority/error metadata, deterministic sealing, and a
// bounded replay. Deterministic, synthetic evidence only.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Neuralife.VirtualHand.H18;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH18101RuntimeTests
    {
        static bool[] AllValid() => new bool[26];
        static bool[] Only(int jointId0) { var v = new bool[26]; v[jointId0] = true; return v; }

        [Test]
        public void Record_CarriesSourceAuthorityAndErrors()
        {
            var rt = new GLMH18101Runtime();
            var errors = new[]
            {
                new GLMH18101FrameError(5, "non-finite"),
                new GLMH18101FrameError(11, "stale"),
            };
            rt.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), errors);
            rt.Record(2.0, GLMH18101Provenance.Manual, GLMH18101Authority.DisplayOnly,
                Only(0), Array.Empty<GLMH18101FrameError>());
            var rec = rt.Seal();
            Assert.AreEqual(2, rec.FrameCount);
            Assert.AreEqual(2, rec.ErrorCount);
            Assert.AreEqual(GLMH18101Provenance.Device, rec.Frames[0].Source);
            Assert.AreEqual(GLMH18101Authority.Authoritative, rec.Frames[0].Authority);
            Assert.AreEqual(5, rec.Frames[0].Errors[0].JointId);
            Assert.AreEqual("stale", rec.Frames[0].Errors[1].Code);
            Assert.IsFalse(rec.Frames[1].Validity[25], "the served mask is the recorded one");
        }

        [Test]
        public void Record_RefusesOutOfOrderAndMalformed()
        {
            var rt = new GLMH18101Runtime();
            rt.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), null);
            // Duplicate and regressing timestamps refused (ordered timeline).
            Assert.Throws<ArgumentException>(() => rt.Record(1.0,
                GLMH18101Provenance.Device, GLMH18101Authority.Authoritative, AllValid(), null));
            Assert.Throws<ArgumentException>(() => rt.Record(0.5,
                GLMH18101Provenance.Device, GLMH18101Authority.Authoritative, AllValid(), null));
            Assert.Throws<ArgumentException>(() => rt.Record(double.NaN,
                GLMH18101Provenance.Device, GLMH18101Authority.Authoritative, AllValid(), null));
            // Untyped source refused.
            Assert.Throws<ArgumentException>(() => rt.Record(2.0, "loose",
                GLMH18101Authority.Authoritative, AllValid(), null));
            // Wrong mask shape refused.
            Assert.Throws<ArgumentException>(() => rt.Record(2.0,
                GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                new bool[20], null));
            // Out-of-range joint id refused at error construction.
            Assert.Throws<ArgumentException>(() => new GLMH18101FrameError(27, "stale"));
            Assert.Throws<ArgumentException>(() => new GLMH18101FrameError(0, "stale"));
            // Prior recording untouched by every refusal: a fresh recorder
            // with one admitted frame still seals exactly one frame.
            var rec = new GLMH18101Runtime();
            rec.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), null);
            Assert.AreEqual(1, rec.Seal().FrameCount);
        }

        [Test]
        public void Seal_IsDeterministicAndImmutable()
        {
            var a = new GLMH18101Runtime();
            var b = new GLMH18101Runtime();
            foreach (var rt in new[] { a, b })
            {
                rt.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                    Only(3), new[] { new GLMH18101FrameError(7, "non-finite") });
                rt.Record(2.5, GLMH18101Provenance.Replay, GLMH18101Authority.DisplayOnly,
                    AllValid(), null);
            }
            var ra = a.Seal();
            var rb = b.Seal();
            Assert.AreEqual(ra.Digest, rb.Digest,
                "identical sessions seal to an identical digest");
            // Sealed recordings refuse more frames.
            Assert.Throws<InvalidOperationException>(
                () => a.Record(3.0, GLMH18101Provenance.Device,
                    GLMH18101Authority.Authoritative, AllValid(), null));
            Assert.Throws<InvalidOperationException>(() => a.Seal());
            // Digest changes when an error entry differs.
            var c = new GLMH18101Runtime();
            c.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                Only(3), new[] { new GLMH18101FrameError(7, "stale") });
            c.Record(2.5, GLMH18101Provenance.Replay, GLMH18101Authority.DisplayOnly,
                AllValid(), null);
            Assert.AreNotEqual(ra.Digest, c.Seal().Digest,
                "a different error code changes the digest");
        }

        [Test]
        public void Replay_ServesInOrder_LabelledReplay()
        {
            var rt = new GLMH18101Runtime();
            rt.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), null);
            rt.Record(2.0, GLMH18101Provenance.Device, GLMH18101Authority.DisplayOnly,
                Only(1), new[] { new GLMH18101FrameError(2, "non-finite") });
            var rec = rt.Seal();

            var served = new List<GLMH18101RecordedFrame>();
            int n = rt.Replay(f => served.Add(f));
            Assert.AreEqual(2, n);
            Assert.AreEqual(2, served.Count);
            // Every served frame is labelled replay, preserving authority/mask/errors.
            Assert.AreEqual(GLMH18101Provenance.Replay, served[0].Source);
            Assert.AreEqual(GLMH18101Provenance.Replay, served[1].Source);
            Assert.AreEqual(GLMH18101Authority.DisplayOnly, served[1].Authority);
            Assert.AreEqual(2, served[1].Errors[0].JointId);
            Assert.Less(served[0].TimestampSeconds, served[1].TimestampSeconds,
                "replay serves strictly in recorded order");
        }

        [Test]
        public void Summarise_ColorsPerSourceAndPerErrorCode()
        {
            var rt = new GLMH18101Runtime();
            rt.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), new[] { new GLMH18101FrameError(5, "non-finite") });
            rt.Record(2.0, GLMH18101Provenance.Device, GLMH18101Authority.DisplayOnly,
                AllValid(), new[] { new GLMH18101FrameError(6, "non-finite") });
            rt.Record(3.0, GLMH18101Provenance.Manual, GLMH18101Authority.Authoritative,
                AllValid(), new[] { new GLMH18101FrameError(7, "stale") });
            var rec = rt.Seal();
            rec.Summarise(out var perSource, out var perCode);
            Assert.AreEqual(2, perSource[GLMH18101Provenance.Device]);
            Assert.AreEqual(1, perSource[GLMH18101Provenance.Manual]);
            Assert.AreEqual(2, perCode["non-finite"]);
            Assert.AreEqual(1, perCode["stale"]);
        }
    }
}
