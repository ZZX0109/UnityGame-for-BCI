// GLM-H18-101 targeted EditMode tests: ordered recording with typed
// source/authority/error metadata, deterministic sealing, and a
// bounded replay. Deterministic, synthetic evidence only.
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Neuralife.VirtualHand.H18;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH18101RuntimeTests
    {
        static bool[] AllValid() => System.Linq.Enumerable.Repeat(true, 26).ToArray();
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
        public void R2_MutationAfterSeal_CannotChangeDigestOrServedFrames()
        {
            var rt = new GLMH18101Runtime();
            var mask = AllValid();
            var errors = new List<GLMH18101FrameError>
            { new GLMH18101FrameError(5, "non-finite") };
            rt.Record(1.0, GLMH18101Provenance.Device,
                GLMH18101Authority.Authoritative, mask, errors);
            var rec = rt.Seal();
            string digestBefore = rec.Digest;

            // MUTATE the caller's original references after the seal...
            mask[0] = false;                                  // the recorded mask was cloned IN
            errors[0] = new GLMH18101FrameError(26, "stale"); // the error list was copied IN

            // ...and MUTATE the served snapshot accessors too.
            rec.Frames[0].Validity[1] = false;                // getter returns a copy
            // The digest is unchanged and the served content is unchanged.
            Assert.AreEqual(digestBefore, rec.Digest,
                "external mutation after seal cannot change the digest");
            Assert.IsTrue(rec.Frames[0].Validity[0],
                "the stored mask survives the caller's mutation");
            Assert.AreEqual(5, rec.Frames[0].Errors[0].JointId,
                "the stored error list survives the caller's mutation");
            Assert.AreEqual("non-finite", rec.Frames[0].Errors[0].Code);
            Assert.IsTrue(rec.Frames[0].Validity[1],
                "mutating one served copy must not corrupt the next read");
        }

        [Test]
        public void R2_ReplayHandsOutCopies_StoredFramesUnmutable()
        {
            var rt = new GLMH18101Runtime();
            rt.Record(1.0, GLMH18101Provenance.Device,
                GLMH18101Authority.Authoritative, AllValid(),
                new[] { new GLMH18101FrameError(5, "non-finite") });
            var rec = rt.Seal();
            string digestBefore = rec.Digest;

            var servedMasks = new List<bool[]>();
            rt.Replay(f =>
            {
                f.Validity[2] = false;   // mutate the HANDED-OUT copy
                servedMasks.Add(f.Validity);
            });
            // The replayed copies are independent; the stored artefact is intact.
            Assert.AreEqual(digestBefore, rec.Digest,
                "replay-side mutation cannot change the sealed digest");
            Assert.IsTrue(rec.Frames[0].Validity[2],
                "the stored mask survives replay-callback mutation");
            // Undefined enum casts are refused at Record (on a FRESH,
            // unsealed recorder - the sealed one is covered above).
            var fresh = new GLMH18101Runtime();
            Assert.Throws<ArgumentException>(() => fresh.Record(1.0,
                GLMH18101Provenance.Device, (GLMH18101Authority)42, AllValid(), null),
                "an undefined authority cast is refused");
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

        // ------------------------------------------------------------------
        // Rework 3 (backlog review): replayable, recomputable motion payload
        // recorded independently as raw / derived / assist.
        // ------------------------------------------------------------------

        static float[] Ramp(float seed) => Enumerable.Range(0, 26).Select(i => seed + i * 0.5f).ToArray();

        [Test]
        public void R3_RawDerivedAssist_AreRecordedIndependentlyAndReplayedVerbatim()
        {
            var rt = new GLMH18101Runtime();
            rt.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), null, GLMH18101ControlClass.Raw, Ramp(0f));
            rt.AddPayload(GLMH18101ControlClass.Derived, Ramp(1f));
            rt.AddPayload(GLMH18101ControlClass.Assist, Ramp(2f));

            var rec = rt.Seal();
            Assert.IsTrue(rec.Frames[0].HasMotionPayload);
            Assert.AreEqual(3, rec.Frames[0].PayloadClasses.Count);

            // Copy-out: mutating a served payload cannot touch the artefact.
            var served = rec.Frames[0].Payload(GLMH18101ControlClass.Raw);
            served[0] = 999f;
            Assert.AreEqual(0f, rec.Frames[0].Payload(GLMH18101ControlClass.Raw)[0]);

            // Replay serves the SAME values verbatim under replay provenance.
            var rt2 = new GLMH18101Runtime();
            int replayed = rt2.ReplayVia(rec, out var served2);
            Assert.AreEqual(1, replayed);
            Assert.AreEqual(GLMH18101Provenance.Replay, served2.Source);
            float[] raw2 = served2.Payload(GLMH18101ControlClass.Raw);
            float[] derived2 = served2.Payload(GLMH18101ControlClass.Derived);
            float[] assist2 = served2.Payload(GLMH18101ControlClass.Assist);
            Assert.AreEqual(rec.Frames[0].Payload(GLMH18101ControlClass.Raw), raw2);
            Assert.AreEqual(rec.Frames[0].Payload(GLMH18101ControlClass.Derived), derived2);
            Assert.AreEqual(rec.Frames[0].Payload(GLMH18101ControlClass.Assist), assist2);
        }

        [Test]
        public void R3_PayloadIsPartOfTheArtefactIdentity()
        {
            var a = new GLMH18101Runtime();
            a.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), null, GLMH18101ControlClass.Raw, Ramp(0f));
            var b = new GLMH18101Runtime();
            b.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), null, GLMH18101ControlClass.Raw, Ramp(0f));
            var c = new GLMH18101Runtime();
            c.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), null, GLMH18101ControlClass.Raw, Ramp(9f));

            string da = a.Seal().Digest, db = b.Seal().Digest, dc = c.Seal().Digest;
            Assert.AreEqual(da, db, "same payload = same digest");
            Assert.AreNotEqual(da, dc, "a different payload changes the digest");
        }

        [Test]
        public void R3_PayloadValidation_TypedAndTransactional()
        {
            var rt = new GLMH18101Runtime();
            Assert.Throws<ArgumentException>(() => rt.Record(1.0,
                GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), null, GLMH18101ControlClass.Raw, new float[25]),
                "wrong slot count");
            var bad = Ramp(0f); bad[3] = float.NaN;
            Assert.Throws<ArgumentException>(() => rt.Record(1.0,
                GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), null, GLMH18101ControlClass.Raw, bad),
                "non-finite control value");
            Assert.Throws<ArgumentException>(() => rt.Record(1.0,
                GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                AllValid(), null, (GLMH18101ControlClass)42, Ramp(0f)),
                "undefined class");
            Assert.Throws<InvalidOperationException>(() => rt.AddPayload(
                GLMH18101ControlClass.Raw, Ramp(0f)), "no frame yet");
            Assert.AreEqual(0, rt.SealableFrameCount, "failed records consumed nothing");

            // A metadata-only frame stays legal (back-compat).
            rt.Record(1.0, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative, AllValid(), null);
            Assert.IsFalse(rt.Seal().Frames[0].HasMotionPayload);
            Assert.Throws<InvalidOperationException>(() => rt.AddPayload(
                GLMH18101ControlClass.Derived, Ramp(0f)), "sealed: no attach");
        }

        // ------------------------------------------------------------------
        // Rework 4 (hour-review): the digest is culture-invariant — an
        // identical session seals to the SAME digest under a decimal-comma
        // culture, and replay stays identical across the switch.
        // ------------------------------------------------------------------

        [Test]
        public void R4_DigestIsStableAcrossLocaleSwitch_AndReplayIdentical()
        {
            // Build + seal under the invariant culture (the reference).
            GLMH18101Recording reference;
            var saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    System.Globalization.CultureInfo.InvariantCulture;
                var rt = new GLMH18101Runtime();
                rt.Record(1.25, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                    AllValid(), null, GLMH18101ControlClass.Raw, Ramp(0f));
                reference = rt.Seal();

                // Decimal-comma culture: the exact counterexample culture.
                var comma = (System.Globalization.CultureInfo)
                    System.Globalization.CultureInfo.InvariantCulture.Clone();
                comma.NumberFormat.NumberDecimalSeparator = ",";
                System.Threading.Thread.CurrentThread.CurrentCulture = comma;

                var rt2 = new GLMH18101Runtime();
                rt2.Record(1.25, GLMH18101Provenance.Device, GLMH18101Authority.Authoritative,
                    AllValid(), null, GLMH18101ControlClass.Raw, Ramp(0f));
                var resealed = rt2.Seal();
                Assert.AreEqual(reference.Digest, resealed.Digest,
                    "decimal-comma culture must not change the artefact identity");

                // Replay of the reference under the comma culture is verbatim.
                var rt3 = new GLMH18101Runtime();
                int n = rt3.ReplayVia(reference, out var first);
                Assert.AreEqual(1, n);
                Assert.AreEqual(reference.Frames[0].TimestampSeconds, first.TimestampSeconds);
                Assert.AreEqual(reference.Frames[0].Payload(GLMH18101ControlClass.Raw),
                    first.Payload(GLMH18101ControlClass.Raw));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }
}
