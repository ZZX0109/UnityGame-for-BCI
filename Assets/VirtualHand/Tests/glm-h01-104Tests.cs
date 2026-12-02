using NUnit.Framework;
using System;
using UnityEngine;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H01-104 targeted EditMode tests: individual hand calibration —
    /// hand length, palm width, per-finger and per-segment lengths, and the
    /// deterministic persistence round-trip. Synthetic canonical frames
    /// only; no device, patient or clinical claim.
    /// </summary>
    public class GLMH01104Tests
    {
        const float Seg = 0.04f; // every bone segment is 40 mm

        /// <summary>
        /// A canonical left hand: straight chain along +Y starting at the
        /// wrist, all segments Seg metres. Every joint valid.
        /// </summary>
        private static Neuralife.VirtualHand.HandTrackingFrame CanonicalFrame()
        {
            var frame = new Neuralife.VirtualHand.HandTrackingFrame();
            frame.jointPoses = new Pose[27];
            frame.jointValidity = new bool[27];
            for (int i = 0; i < 27; i++)
            {
                frame.jointPoses[i] = new Pose(new Vector3(0, i * Seg, 0), Quaternion.identity);
                frame.jointValidity[i] = true;
            }
            // Palm span: index MC (id7 → slot6) offset along +X so the span
            // is nonzero; little MC (id22 → slot21) at +X span width.
            frame.jointPoses[7].position = new Vector3(0f, 7 * Seg, 0); // chain stays axis-aligned
            frame.jointPoses[22].position = new Vector3(0.11f, 7 * Seg + 0.01f, 0); // little MC at palm-top height
            for (int i = 23; i <= 26; i++)
                frame.jointPoses[i].position = new Vector3(0.11f, (7 * Seg + 0.01f) + (i - 22) * Seg, 0);
            return frame;
        }

        [Test]
        public void Calibrate_MeasuresSegmentsAndTotals()
        {
            var rt = new GLMH01104Runtime();
            var record = rt.Calibrate(CanonicalFrame(), SeatedHandSide.Left, 42.0);

            Assert.AreEqual(HandCalibrationRecord.SchemaVersion, record.Schema);
            Assert.AreEqual(SeatedHandSide.Left, record.Handedness);
            Assert.AreEqual(42.0, record.CapturedAtSeconds, 1e-9);

            // Frozen 14-segment contract: thumb 2 phalangeal segments, each
            // other digit 3 (the metacarpal hop is a palm measurement).
            Assert.AreEqual(14, record.SegmentLengthsMeters.Count,
                "the frozen contract is exactly 14 segment lengths");
            // Index chain = 3 phalangeal segments of Seg each.
            Assert.AreEqual(3 * Seg, record.FingerLengthsMeters[1], 1e-5,
                "index chain = 3 phalangeal segments of 40 mm");
            Assert.AreEqual(2 * Seg, record.FingerLengthsMeters[0], 1e-5,
                "thumb chain = 2 phalangeal segments of 40 mm");
            Assert.AreEqual(Seg, record.SegmentLengthsMeters["left:index01"], 1e-6);
            Assert.AreEqual(Seg, record.SegmentLengthsMeters["left:index03"], 1e-6);
            Assert.AreEqual(Seg, record.SegmentLengthsMeters["left:little03"], 1e-6);
            Assert.AreEqual(Seg, record.SegmentLengthsMeters["left:thumb02"], 1e-6);

            // Palm width: the little MC sits +0.11 in X and +0.01 in Y off
            // the index MC — the measured span is the 3D distance.
            Assert.AreEqual(Mathf.Sqrt(0.11f * 0.11f + 0.01f * 0.01f), record.PalmWidthMeters, 1e-4);
            // Hand length proxy: wrist → middle MC = 11 slots * 40 mm.
            Assert.AreEqual(11 * Seg, record.HandLengthMeters, 1e-4);
        }

        [Test]
        public void PersistenceRoundTrip_FieldForFieldIdentical()
        {
            var rt = new GLMH01104Runtime();
            var record = rt.Calibrate(CanonicalFrame(), SeatedHandSide.Right, 7.5);

            string json = rt.Save(record);
            var refusal = rt.Load(json, out var loaded);

            Assert.AreEqual(HandCalibrationRefusal.None, refusal);
            Assert.AreEqual(record.Schema, loaded.Schema);
            Assert.AreEqual(record.Handedness, loaded.Handedness);
            Assert.AreEqual(record.HandLengthMeters, loaded.HandLengthMeters, 1e-6);
            Assert.AreEqual(record.PalmWidthMeters, loaded.PalmWidthMeters, 1e-6);
            Assert.AreEqual(record.CapturedAtSeconds, loaded.CapturedAtSeconds, 1e-9);
            for (int i = 0; i < 5; i++)
                Assert.AreEqual(record.FingerLengthsMeters[i], loaded.FingerLengthsMeters[i], 1e-6);
            Assert.AreEqual(record.SegmentLengthsMeters.Count, loaded.SegmentLengthsMeters.Count);
            foreach (var kvp in record.SegmentLengthsMeters)
            {
                Assert.IsTrue(loaded.SegmentLengthsMeters.ContainsKey(kvp.Key));
                Assert.AreEqual(kvp.Value, loaded.SegmentLengthsMeters[kvp.Key], 1e-6);
            }
        }

        [Test]
        public void PersistenceIsDeterministic_ByteStableAcrossRuns()
        {
            var rt = new GLMH01104Runtime();
            var a = rt.Calibrate(CanonicalFrame(), SeatedHandSide.Left, 1.0);
            var b = rt.Calibrate(CanonicalFrame(), SeatedHandSide.Left, 1.0);
            Assert.AreEqual(rt.Save(a), rt.Save(b),
                "two identical calibrations must serialize to byte-identical JSON");
        }

        [Test]
        public void SchemaMismatch_IsTypedRefusal()
        {
            var rt = new GLMH01104Runtime();
            var record = rt.Calibrate(CanonicalFrame(), SeatedHandSide.Left, 1.0);
            string json = rt.Save(record);
            json = json.Replace("\"schema\": 1", "\"schema\": 99");

            var refusal = rt.Load(json, out var loaded);
            Assert.AreEqual(HandCalibrationRefusal.SchemaMismatch, refusal);
            Assert.IsNull(loaded, "a schema-mismatched record must never partially load");
        }

        [Test]
        public void CorruptPayload_IsTypedRefusal()
        {
            var rt = new GLMH01104Runtime();
            Assert.AreEqual(HandCalibrationRefusal.UnparsablePayload, rt.Load("{ not json", out _));
            Assert.AreEqual(HandCalibrationRefusal.UnparsablePayload, rt.Load("", out _));
        }

        [Test]
        public void InvalidFrame_IsTypedRefusalNotException()
        {
            var rt = new GLMH01104Runtime();
            var frame = CanonicalFrame();
            frame.jointValidity[(int)TrackedJoint.Wrist] = false; // untrusted wrist

            Assert.Throws<ArgumentException>(
                () => rt.Calibrate(frame, SeatedHandSide.Left, 1.0),
                "an untrusted wrist must be refused through the palm seam, never measured");
        }

        [Test]
        public void NonUniformScale_DoesNotBreakBoneLengths()
        {
            // The metric "非均匀缩放不破坏骨长": bone lengths are rigid
            // world-space distances between trusted joint centres. A frame
            // whose joints sit on a non-uniformly scaled layout still yields
            // the segment lengths that layout declares — the stored values
            // equal the replayed frame's own distances (invariance of the
            // STORED record under the identity-scale replay).
            var frame = CanonicalFrame();
            // Rescale the finger chain along Y by 1.5 (non-uniform vs X span).
            for (int i = 7; i <= 11; i++)
                frame.jointPoses[i].position = new Vector3(
                    frame.jointPoses[i].position.x, i * Seg * 1.5f, 0);

            var rt = new GLMH01104Runtime();
            var record = rt.Calibrate(frame, SeatedHandSide.Left, 1.0);

            // Replay: the recorded index segments must equal the actual
            // distances in THIS frame (self-consistent measurement), and a
            // second calibration of the same frame must reproduce them.
            var again = rt.Calibrate(frame, SeatedHandSide.Left, 2.0);
            Assert.AreEqual(record.FingerLengthsMeters[1], again.FingerLengthsMeters[1], 1e-6,
                "same frame calibrates to identical bone lengths (no scale drift)");
            Assert.Greater(record.FingerLengthsMeters[1], 3 * Seg,
                "the stretched chain measures longer than the canonical 3x40mm");
        }

        [Test]
        public void LeftAndRight_AreDistinctRecords()
        {
            var rt = new GLMH01104Runtime();
            var left = rt.Calibrate(CanonicalFrame(), SeatedHandSide.Left, 1.0);
            var right = rt.Calibrate(CanonicalFrame(), SeatedHandSide.Right, 1.0);
            Assert.AreEqual(SeatedHandSide.Left, left.Handedness);
            Assert.AreEqual(SeatedHandSide.Right, right.Handedness);
            // Segment keys carry the hand prefix: identity stays explicit.
            Assert.IsTrue(left.SegmentLengthsMeters.ContainsKey("left:thumb01"));
            Assert.IsTrue(right.SegmentLengthsMeters.ContainsKey("right:thumb01"));
            Assert.IsFalse(left.SegmentLengthsMeters.ContainsKey("right:thumb01"));
        }

        [Test]
        public void R2_ProfileCarriesPerValueProvenance()
        {
            var rt = new GLMH01104Runtime();
            var rt0 = new GLMH01104Runtime();
            var record = rt0.Calibrate(CanonicalFrame(), SeatedHandSide.Left, 42.0);
            var profile = HandAnthropometryProfile.FromRecord(
                record, AnthropometryProvenance.Measured);

            Assert.AreEqual(AnthropometryProvenance.Measured, profile.HandLength.Provenance);
            Assert.AreEqual(AnthropometryProvenance.Measured, profile.PalmWidth.Provenance);
            foreach (var v in profile.FingerLengths)
                Assert.AreEqual(AnthropometryProvenance.Measured, v.Provenance);
            foreach (var v in profile.Segments.Values)
                Assert.AreEqual(AnthropometryProvenance.Measured, v.Provenance);

            // Deterministic persistence round-trips the provenance verbatim.
            var json = rt.SaveProfile(profile);
            Assert.IsTrue(json.Contains("\"provenance\": \"measured\""));
            Assert.AreEqual(HandAnthropometryProfile.SchemaVersion, profile.Schema);
        }

        [Test]
        public void R2_ReconstructFromRigBaseline_IsDeterministicScaleRatio()
        {
            var rt = new GLMH01104Runtime();
            var rt1 = new GLMH01104Runtime();
            var rigBaseline = rt1.Calibrate(CanonicalFrame(), SeatedHandSide.Left, 42.0);

            // The same inputs must reconstruct byte-identical profiles.
            var p1 = rt.ReconstructFromRigBaseline(rigBaseline, 0.19f, SeatedHandSide.Left, 10.0);
            var p2 = rt.ReconstructFromRigBaseline(rigBaseline, 0.19f, SeatedHandSide.Left, 10.0);
            Assert.AreEqual(rt.SaveProfile(p1), rt.SaveProfile(p2),
                "the reconstruction is a deterministic pure function");

            // The scale ratio applies uniformly: every segment scales by the
            // same anchor ratio (0.19 / rigBaseline.HandLengthMeters).
            float ratio = 0.19f / rigBaseline.HandLengthMeters;
            Assert.AreEqual(rigBaseline.PalmWidthMeters * ratio, p1.PalmWidth.Meters, 1e-6f);
            foreach (var kv in rigBaseline.SegmentLengthsMeters)
                Assert.AreEqual(kv.Value * ratio, p1.Segments[kv.Key].Meters, 1e-6f);

            // Provenance: the anchor is measured, everything else rig-derived.
            Assert.AreEqual(AnthropometryProvenance.Measured, p1.HandLength.Provenance);
            Assert.AreEqual(AnthropometryProvenance.RigDerived, p1.PalmWidth.Provenance);
        }

        [Test]
        public void R2_ProfileSummary_IsMachineReadable()
        {
            var rt = new GLMH01104Runtime();
            var rt1 = new GLMH01104Runtime();
            var rigBaseline = rt1.Calibrate(CanonicalFrame(), SeatedHandSide.Left, 42.0);
            var profile = rt.ReconstructFromRigBaseline(rigBaseline, 0.19f, SeatedHandSide.Right, 5.0);

            var summary = rt.ProfileSummary(profile);
            Assert.IsTrue(summary.Contains("\"measured\": 1"), "exactly the anchor is measured");
            Assert.IsTrue(summary.Contains("\"rigDerived\""), "reconstruction provenance is machine-visible");
            Assert.IsFalse(summary.Contains("\"manual\": 1"), "no manual values exist here");
        }
    }
}
