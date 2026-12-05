// GLM-H08-103: deterministic tests for the ContactGraspLab region
// overlay — sidecar parsing (accept/reject), coverage aggregation,
// legacy-trace Unknown handling (never fabricated), explicit
// denominators in the report, and the estimated-vs-confirmed separation.
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Experiments.ContactGrasp;

namespace Neuralife.VirtualHand.Tests
{
    public class ContactRegionLabTests
    {
        const string SidecarJson =
            "{ \"hand\": \"Right\", \"chains\": {}, \"regions\": {\n" +
            "  \"tip\": [4, 9, 2],\n" +
            "  \"pad\": [7, 1],\n" +
            "  \"palm\": [3]\n" +
            "} }";

        [Test]
        public void Sidecar_ParsesDeterministically_AndCounts()
        {
            var overlay = new ContactRegionOverlay();
            Assert.That(overlay.TryLoadSidecar(FingerContactHand.Right, SidecarJson),
                Is.True, "the accepted H08-101 sidecar shape parses");
            Assert.That(overlay.RightLoaded, Is.True);
            Assert.That(overlay.LeftLoaded, Is.False,
                "hands load independently");

            Assert.That(overlay.SidecarVertexCount(FingerContactHand.Right, "tip"),
                Is.EqualTo(3));
            Assert.That(overlay.SidecarVertexCount(FingerContactHand.Right, "pad"),
                Is.EqualTo(2));
            Assert.That(overlay.SidecarVertexCount(FingerContactHand.Right, "missing"),
                Is.EqualTo(0), "absent regions report 0, not an error");
            Assert.That(overlay.SidecarVertexCount(FingerContactHand.Left, "tip"),
                Is.EqualTo(0), "the other hand has no sidecar yet");
        }

        [Test]
        public void Sidecar_Malformed_IsRejectedWithoutMutation()
        {
            var overlay = new ContactRegionOverlay();
            Assert.That(overlay.TryLoadSidecar(FingerContactHand.Right,
                "{ \"regions\": broken"), Is.False,
                "unterminated content is rejected");
            Assert.That(overlay.TryLoadSidecar(FingerContactHand.Right,
                "{ \"no_regions_key\": 1 }"), Is.False);
            Assert.That(overlay.TryLoadSidecar(FingerContactHand.Right,
                "{ \"regions\": { \"tip\": [not_a_number] } }"), Is.False,
                "non-integer indices are rejected");
            Assert.That(overlay.RightLoaded, Is.False,
                "a rejected sidecar leaves no state");
            Assert.That(overlay.SidecarVertexCount(FingerContactHand.Right, "tip"),
                Is.EqualTo(0));
        }

        [Test]
        public void ConfirmedEvents_AggregatePerRegion_WithExplicitDenominators()
        {
            var overlay = new ContactRegionOverlay();
            overlay.TryLoadSidecar(FingerContactHand.Right, SidecarJson);

            overlay.AddEventObservation(FingerContactHand.Right,
                FingerContactFinger.Index, FingerContactRegion.Tip,
                new Vector3(1f, 2f, 3f), Vector3.up);
            overlay.AddEventObservation(FingerContactHand.Right,
                FingerContactFinger.Index, FingerContactRegion.Tip,
                new Vector3(1.1f, 2f, 3f), Vector3.up);
            overlay.AddEventObservation(FingerContactHand.Right,
                FingerContactFinger.Thumb, FingerContactRegion.Pad,
                new Vector3(0f, 0f, 0f), Vector3.forward);

            var coverage = overlay.GetCoverage(FingerContactHand.Right);
            Assert.That(coverage["tip"].EventCount, Is.EqualTo(2));
            Assert.That(coverage["tip"].VertexCount, Is.EqualTo(3),
                "the sidecar membership stays visible next to the events");
            Assert.That(coverage["tip"].HasSample, Is.True);
            Assert.That(coverage["tip"].FirstPoint, Is.EqualTo(new Vector3(1f, 2f, 3f)),
                "the FIRST sample is kept (deterministic, not an average)");
            Assert.That(coverage["pad"].EventCount, Is.EqualTo(1));

            // explicit denominators: the report line carries raw counts
            string report = overlay.BuildReportLine();
            Assert.That(report, Does.Contain("left_events=0"));
            Assert.That(report, Does.Contain("right_events=3"));
            Assert.That(report, Does.Contain("legacy_no_region=0"));
            Assert.That(report, Does.Contain("total=3"));
        }

        [Test]
        public void LegacyEventsWithoutRegion_ShowUnknown_NeverFabricated()
        {
            var overlay = new ContactRegionOverlay();
            overlay.TryLoadSidecar(FingerContactHand.Left, SidecarJson);

            // a legacy trace event: no region field => Unknown
            overlay.AddEventObservation(FingerContactHand.Left,
                FingerContactFinger.Middle, FingerContactRegion.Unknown,
                new Vector3(0f, 1f, 0f), Vector3.up);

            Assert.That(overlay.LegacyEventCount, Is.EqualTo(1),
                "legacy events are COUNTED, not hidden");
            var coverage = overlay.GetCoverage(FingerContactHand.Left);
            Assert.That(coverage.ContainsKey("unknown"), Is.False,
                "Unknown is displayed as Unknown — no synthetic region bucket");
            foreach (var cov in coverage.Values)
                Assert.That(cov.EventCount, Is.EqualTo(0),
                    "no confirmed event may be attributed to a guessed region");

            // the observation still exists for review, flagged legacy
            Assert.That(overlay.Observations.Count, Is.EqualTo(1));
            Assert.That(overlay.Observations[0].IsLegacy, Is.True);
            Assert.That(overlay.Observations[0].EventRegion,
                Is.EqualTo(FingerContactRegion.Unknown));
        }

        [Test]
        public void EstimatedAndConfirmedStayExplicitlySeparate()
        {
            var overlay = new ContactRegionOverlay();
            overlay.TryLoadSidecar(FingerContactHand.Right, SidecarJson);

            overlay.AddEventObservation(FingerContactHand.Right,
                FingerContactFinger.Index, FingerContactRegion.Side,
                new Vector3(0.5f, 0.5f, 0.5f), Vector3.right);

            var obs = overlay.Observations[0];
            Assert.That(obs.EventRegion, Is.EqualTo(FingerContactRegion.Side),
                "the confirmed contract value is kept verbatim");
            // the estimate is a SEPARATE field from the confirmed region
            Assert.That(obs.EstimatedRegion, Is.Null.Or.Not.EqualTo("Side"),
                "the estimate never overwrites the confirmed event region");
        }

        [Test]
        public void ResetObservations_ClearsCounts_KeepsSidecar()
        {
            var overlay = new ContactRegionOverlay();
            overlay.TryLoadSidecar(FingerContactHand.Right, SidecarJson);
            overlay.AddEventObservation(FingerContactHand.Right,
                FingerContactFinger.Index, FingerContactRegion.Tip,
                Vector3.zero, Vector3.up);

            overlay.ResetObservations();
            Assert.That(overlay.Observations.Count, Is.EqualTo(0));
            Assert.That(overlay.LegacyEventCount, Is.EqualTo(0));
            Assert.That(overlay.SidecarVertexCount(FingerContactHand.Right, "tip"),
                Is.EqualTo(3), "the sidecar survives a replay reset");
            Assert.That(overlay.GetCoverage(FingerContactHand.Right)["tip"].EventCount,
                Is.EqualTo(0), "event counts reset for the next replay");
        }
    }
}
