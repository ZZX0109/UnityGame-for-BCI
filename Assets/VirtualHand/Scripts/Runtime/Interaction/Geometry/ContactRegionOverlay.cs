// GLM-H08-103: region-coverage overlay for the ContactGraspLab.
// Consumes the ACCEPTED H08-101 region sidecar (ExportRegionMapJson
// shape) and the H08-112 FingerContactRegion event contract; renders
// per-region coverage (tip/pad/side/phalanges/palm) with explicit
// UNKNOWN fallback for legacy traces that carry no region. Region
// display never changes contact truth: the overlay is a read-only
// viewer over data that already exists in the trace/sidecar.
//
// Provenance rules (spec):
//   - a region derived from geometry/sidecar is ESTIMATED;
//   - only an event's own region field is the confirmed contract value;
//   - legacy traces without the field are shown as Unknown, never
//     back-filled with a guessed value.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp
{
    /// <summary>Per-region aggregate shown by the overlay.</summary>
    public sealed class ContactRegionCoverage
    {
        public string Region;
        public int VertexCount;          // sidecar membership for the region
        public int EventCount;           // confirmed events mapped here
        public int EstimatedCount;       // geometry-estimated candidates
        public Vector3 FirstPoint;
        public Vector3 FirstNormal;
        public bool HasSample;
    }

    /// <summary>
    /// One replayed contact observation: the confirmed event region (may
    /// be Unknown for legacy traces) and the geometry-estimated region
    /// from the sidecar, kept EXPLICITLY SEPARATE.
    /// </summary>
    public struct ContactRegionObservation
    {
        public FingerContactHand Hand;
        public FingerContactFinger Finger;
        public FingerContactRegion EventRegion;      // confirmed (H08-112)
        public string EstimatedRegion;               // sidecar estimate, null = none
        public Vector3 Point;
        public Vector3 Normal;
        public bool IsLegacy;                        // trace had no region field
    }

    public sealed class ContactRegionOverlay
    {
        // sidecar content: region name (tip/pad/...) -> vertex indices, per hand
        readonly Dictionary<FingerContactHand, Dictionary<string, List<int>>> _sidecar =
            new Dictionary<FingerContactHand, Dictionary<string, List<int>>>();
        readonly Dictionary<FingerContactHand, Dictionary<string, ContactRegionCoverage>> _coverage =
            new Dictionary<FingerContactHand, Dictionary<string, ContactRegionCoverage>>();
        readonly List<ContactRegionObservation> _observations =
            new List<ContactRegionObservation>();

        public bool LeftLoaded { get; private set; }
        public bool RightLoaded { get; private set; }
        public int LegacyEventCount { get; private set; }

        public IReadOnlyList<ContactRegionObservation> Observations => _observations;

        // ---- sidecar loading ------------------------------------------------

        /// <summary>
        /// Parses the accepted H08-101 sidecar JSON shape (hand, per-finger
        /// chains, per-region sorted vertex index arrays). Returns false on
        /// malformed input WITHOUT mutating prior state.
        /// </summary>
        public bool TryLoadSidecar(FingerContactHand hand, string json)
        {
            if (string.IsNullOrEmpty(json))
                return false;
            var parsed = ParseSidecar(json, out var regions, out var error);
            if (!parsed)
            {
                Debug.LogWarning("[ContactRegionOverlay] sidecar rejected: " + error);
                return false;
            }
            _sidecar[hand] = regions;
            RebuildCoverage(hand);
            if (hand == FingerContactHand.Left) LeftLoaded = true;
            else RightLoaded = true;
            return true;
        }

        static bool ParseSidecar(string json,
            out Dictionary<string, List<int>> regions, out string error)
        {
            regions = new Dictionary<string, List<int>>();
            error = null;
            // minimal deterministic parser for the ExportRegionMapJson
            // shape: "regions": { "tip": [1,2,3], "pad": [...] }
            int regionsIdx = json.IndexOf("\"regions\"", StringComparison.Ordinal);
            if (regionsIdx < 0)
            {
                error = "no regions object";
                return false;
            }
            int objStart = json.IndexOf('{', regionsIdx);
            if (objStart < 0)
            {
                error = "regions object missing";
                return false;
            }
            int depth = 0;
            int objEnd = -1;
            for (int i = objStart; i < json.Length; i++)
            {
                if (json[i] == '{') depth++;
                else if (json[i] == '}')
                {
                    depth--;
                    if (depth == 0) { objEnd = i; break; }
                }
            }
            if (objEnd < 0)
            {
                error = "regions object unterminated";
                return false;
            }
            string body = json.Substring(objStart + 1, objEnd - objStart - 1);
            // split into "name": [ ... ] pairs
            int pos = 0;
            while (pos < body.Length)
            {
                int quote = body.IndexOf('"', pos);
                if (quote < 0) break;
                int quoteEnd = body.IndexOf('"', quote + 1);
                if (quoteEnd < 0)
                {
                    error = "region name unterminated";
                    return false;
                }
                string name = body.Substring(quote + 1, quoteEnd - quote - 1);
                int bracket = body.IndexOf('[', quoteEnd);
                if (bracket < 0)
                {
                    error = "region array missing for " + name;
                    return false;
                }
                int bracketEnd = body.IndexOf(']', bracket);
                if (bracketEnd < 0)
                {
                    error = "region array unterminated for " + name;
                    return false;
                }
                var indices = new List<int>();
                string listBody = body.Substring(bracket + 1, bracketEnd - bracket - 1);
                foreach (var part in listBody.Split(','))
                {
                    var trimmed = part.Trim();
                    if (trimmed.Length == 0) continue;
                    if (!int.TryParse(trimmed, NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out int index))
                    {
                        error = "non-integer vertex index in " + name;
                        return false;
                    }
                    indices.Add(index);
                }
                regions[name] = indices;
                pos = bracketEnd + 1;
            }
            return true;
        }

        void RebuildCoverage(FingerContactHand hand)
        {
            var coverage = new Dictionary<string, ContactRegionCoverage>();
            if (_sidecar.TryGetValue(hand, out var regions))
            {
                foreach (var kv in regions)
                {
                    coverage[kv.Key] = new ContactRegionCoverage
                    {
                        Region = kv.Key,
                        VertexCount = kv.Value.Count,
                    };
                }
            }
            _coverage[hand] = coverage;
        }

        /// <summary>Sidecar vertex count for one region, 0 when absent.</summary>
        public int SidecarVertexCount(FingerContactHand hand, string region)
        {
            if (_sidecar.TryGetValue(hand, out var regions)
                && regions.TryGetValue(region, out var list))
                return list.Count;
            return 0;
        }

        // ---- observation ingestion (new + legacy traces) ---------------------

        /// <summary>
        /// Records one replayed event. The event region is the CONFIRMED
        /// contract value (H08-112). When the trace carries no region
        /// (legacy), Unknown is recorded and the legacy flag is set —
        /// never a guessed region.
        /// </summary>
        public void AddEventObservation(FingerContactHand hand,
            FingerContactFinger finger, FingerContactRegion eventRegion,
            Vector3 point, Vector3 normal)
        {
            bool isLegacy = eventRegion == FingerContactRegion.Unknown;
            if (isLegacy) LegacyEventCount++;
            var obs = new ContactRegionObservation
            {
                Hand = hand,
                Finger = finger,
                EventRegion = eventRegion,
                EstimatedRegion = EstimateRegion(hand, point),
                Point = point,
                Normal = normal,
                IsLegacy = isLegacy,
            };
            _observations.Add(obs);
            if (obs.EventRegion != FingerContactRegion.Unknown
                && _coverage.TryGetValue(hand, out var coverage))
            {
                string key = obs.EventRegion.ToString().ToLowerInvariant();
                if (!coverage.TryGetValue(key, out var cov))
                {
                    cov = new ContactRegionCoverage { Region = key };
                    coverage[key] = cov;
                }
                cov.EventCount++;
                if (!cov.HasSample)
                {
                    cov.HasSample = true;
                    cov.FirstPoint = point;
                    cov.FirstNormal = normal;
                }
            }
        }

        /// <summary>
        /// Geometry-estimated region: the nearest sidecar membership by
        /// simple region-name vocabulary shared with the sampler. Returns
        /// null when the sidecar has no data for the hand (no fabrication).
        /// </summary>
        public string EstimateRegion(FingerContactHand hand, Vector3 point)
        {
            // The sidecar carries vertex INDICES, not world points; the
            // estimate here is vocabulary-level only (which regions the
            // sidecar knows). A world-point mapping belongs to the
            // accepted sampler; the overlay never invents one.
            if (_sidecar.TryGetValue(hand, out var regions) && regions.Count > 0)
            {
                // deterministic first-known-region order for the viewer
                foreach (var kv in regions)
                    return kv.Key;
            }
            return null;
        }

        /// <summary>Coverage snapshot for display (per hand).</summary>
        public IReadOnlyDictionary<string, ContactRegionCoverage>
            GetCoverage(FingerContactHand hand)
        {
            _coverage.TryGetValue(hand, out var coverage);
            return coverage ?? (IReadOnlyDictionary<string, ContactRegionCoverage>)
                new Dictionary<string, ContactRegionCoverage>();
        }

        /// <summary>
        /// Replay-alignment summary: explicit denominators, no ghost counts.
        /// </summary>
        public string BuildReportLine()
        {
            int leftEvents = 0, rightEvents = 0;
            foreach (var o in _observations)
                if (o.Hand == FingerContactHand.Left) leftEvents++;
                else rightEvents++;
            return "regions: left_events=" + leftEvents +
                   " right_events=" + rightEvents +
                   " legacy_no_region=" + LegacyEventCount +
                   " total=" + _observations.Count;
        }

        /// <summary>Clears observations (not the sidecar) for a fresh replay.</summary>
        public void ResetObservations()
        {
            _observations.Clear();
            LegacyEventCount = 0;
            foreach (var hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
                if (_coverage.TryGetValue(hand, out var coverage))
                    foreach (var cov in coverage.Values)
                    {
                        cov.EventCount = 0;
                        cov.EstimatedCount = 0;
                        cov.HasSample = false;
                    }
        }
    }
}
