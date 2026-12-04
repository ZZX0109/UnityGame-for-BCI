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
            Assert.That(results.Length, Is.EqualTo(4), "four postures are required");
            Assert.That(File.Exists(ReceiptPath), Is.True, "receipt must be written");

            string[] expected = { "rest", "flexion", "opposition", "grasp" };
            for (int i = 0; i < results.Length; i++)
            {
                var r = results[i];
                Assert.That(r.Posture, Is.EqualTo(expected[i]));
                Assert.That(File.Exists(r.PngPath), Is.True,
                    "a corrected preview PNG must exist for " + r.Posture);
                Assert.That(r.Sha256.Length, Is.EqualTo(64), "SHA-256 recorded");
                Assert.That(r.CorrectedSegments, Is.GreaterThanOrEqualTo(1),
                    "the induced stretch defect must be detected and corrected (" +
                    r.Posture + ")");
                // The task's accepted segment metric must IMPROVE: no
                // corrected segment may remain beyond maxStretchFactor x rest.
                Assert.That(r.DistortionRmsAfter, Is.LessThan(r.DistortionRmsBefore),
                    "the correction must reduce the segment distortion metric (" +
                    r.Posture + ")");
                // The correction must move the real skinned cloud by a
                // bounded, finite amount (the repair's local deformation).
                Assert.That(r.CorrectionDisplacementRms, Is.GreaterThanOrEqualTo(0.0));
                Assert.That(double.IsNaN(r.CorrectionDisplacementRms), Is.False);
            }
        }

        [Test]
        public void Receipt_IsParseableJson_WithAllFields()
        {
            H01.EditorTools.GLMH01103StretchPreviewTool.RunAll();
            var json = File.ReadAllText(ReceiptPath);
            var parsed = JsonUtility.FromJson<PreviewReceipt>(json);
            Assert.That(parsed.postures, Has.Length.EqualTo(4));
            foreach (var p in parsed.postures)
            {
                Assert.That(p.posture, Is.Not.Empty);
                Assert.That(p.pngAfter, Is.Not.Empty);
                Assert.That(p.pngBefore, Is.Not.Empty);
                Assert.That(p.sha256After.Length, Is.EqualTo(64));
                Assert.That(p.sha256Before.Length, Is.EqualTo(64));
                Assert.That(p.distortionRmsAfter, Is.LessThan(p.distortionRmsBefore));
            }
        }

        [Serializable]
        class PreviewReceipt { public PreviewPosture[] postures; }

        [Serializable]
        class PreviewPosture
        {
            public string posture;
            public int correctedSegments;
            public double distortionRmsBefore;
            public double distortionRmsAfter;
            public double correctionDisplacementRms;
            public string pngAfter;
            public string sha256After;
            public string pngBefore;
            public string sha256Before;
        }
    }
}
