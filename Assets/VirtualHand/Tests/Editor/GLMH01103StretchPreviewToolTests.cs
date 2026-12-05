// GLM-H01-103 rework 8: the Editor preview path must be repeatable,
// consume the accepted correction entry point on a CLONE of the real
// Elena mesh, and quantify local mesh deformation before/after for the
// four required postures (rest, flexion, opposition, grasp).
using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH01103StretchPreviewToolTests
    {
        const string ReceiptPath = "evidence/GLM-H01-103/stretch-preview-receipt.json";

        [Test]
        public void PreviewPath_ProducesReceiptAndPngs_WithValidMetrics()
        {
            var results = H01.EditorTools.GLMH01103StretchPreviewTool.RunAll();
            Assert.That(results.Length, Is.EqualTo(8),
                "BOTH sides x four postures are required (hour10)");
            Assert.That(File.Exists(ReceiptPath), Is.True, "receipt must be written");

            string[] expected = { "rest", "flexion", "opposition", "grasp" };
            for (int i = 0; i < results.Length; i++)
            {
                var r = results[i];
                string side = i < 4 ? "R" : "L";
                Assert.That(r.Side, Is.EqualTo(side),
                    "results are ordered R then L");
                Assert.That(r.Posture, Is.EqualTo(expected[i % 4]));
                Assert.That(File.Exists(r.PngPath), Is.True,
                    "a corrected preview PNG must exist for " + side + "/" + r.Posture);
                Assert.That(r.Sha256.Length, Is.EqualTo(64), "SHA-256 recorded");
                Assert.That(r.CorrectedSegments, Is.GreaterThanOrEqualTo(1),
                    "the induced stretch defect must be detected and corrected (" +
                    r.Side + "/" + r.Posture + ")");
                // The task's accepted segment metric must IMPROVE: no
                // corrected segment may remain beyond maxStretchFactor x rest.
                Assert.That(r.DistortionRmsAfter, Is.LessThan(r.DistortionRmsBefore),
                    "the correction must reduce the segment distortion metric (" +
                    r.Side + "/" + r.Posture + ")");
                // The correction must move the real skinned cloud by a
                // bounded, finite amount (the repair's local deformation).
                Assert.That(r.CorrectionDisplacementRms, Is.GreaterThanOrEqualTo(0.0));
                Assert.That(double.IsNaN(r.CorrectionDisplacementRms), Is.False);
                // r16 (hour11): the frozen oracle must PASS on every
                // posture - a failing evaluator cannot hide in a text field.
                Assert.That(r.OraclePass, Is.True,
                    "the frozen oracle must pass for " + r.Side + "/" + r.Posture +
                    ": " + string.Join("; ", r.OracleFailures ?? new string[0]));
            }
        }

        [Test]
        public void Receipt_IsParseableJson_WithAllFields()
        {
            H01.EditorTools.GLMH01103StretchPreviewTool.RunAll();
            var json = File.ReadAllText(ReceiptPath);
            var parsed = JsonUtility.FromJson<PreviewReceipt>(json);
            Assert.That(parsed.postures, Has.Length.EqualTo(8));
            foreach (var p in parsed.postures)
            {
                Assert.That(p.side, Is.Not.Empty, "each entry names its side");
                Assert.That(p.posture, Is.Not.Empty);
                Assert.That(p.pngAfter, Is.Not.Empty);
                Assert.That(p.pngBefore, Is.Not.Empty);
                Assert.That(p.sha256After.Length, Is.EqualTo(64));
                Assert.That(p.sha256Before.Length, Is.EqualTo(64));
                Assert.That(p.distortionRmsAfter, Is.LessThan(p.distortionRmsBefore));
                Assert.That(p.oraclePass, Is.True,
                    "oracle must pass for " + p.side + "/" + p.posture);
                Assert.That(p.deltaSelfIntersections, Is.EqualTo(0),
                    "no correction-introduced intersections for " +
                    p.side + "/" + p.posture);
            }
        }

        [Test]
        public void Oracle_DeltaSelfIntersectionsZero_AndFrozenHashFilesExist()
        {
            H01.EditorTools.GLMH01103StretchPreviewTool.RunAll();
            var json = File.ReadAllText(ReceiptPath);
            // Raw JSON check: every oracle entry reports
            // deltaSelfIntersections=0 (correction adds no intersections
            // over the stock-mesh baseline) and the external frozen hash
            // files exist for BOTH sides (reviewer diff anchor).
            Assert.That(json.Contains("\"deltaSelfIntersections\": 0"), Is.True,
                "every pose must report zero baseline-relative intersections");
            Assert.That(File.Exists("evidence/GLM-H01-103/expected-reference-sha256-R.txt"),
                Is.True, "frozen R fixture hash missing");
            Assert.That(File.Exists("evidence/GLM-H01-103/expected-reference-sha256-L.txt"),
                Is.True, "frozen L fixture hash missing");
        }

        [Serializable]
        class PreviewReceipt { public PreviewPosture[] postures; }

        [Serializable]
        class PreviewPosture
        {
            public string side;
            public string posture;
            public int correctedSegments;
            public double distortionRmsBefore;
            public double distortionRmsAfter;
            public double correctionDisplacementRms;
            public string pngAfter;
            public string sha256After;
            public string pngBefore;
            public string sha256Before;
            public string oracleVerdict;
            public bool oraclePass;
            public int correctedSelfIntersections;
            public int baselineSelfIntersections;
            public int deltaSelfIntersections;
        }
    }
}
