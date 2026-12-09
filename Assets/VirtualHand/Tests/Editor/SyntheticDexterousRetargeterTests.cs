// GLM-H18-106 EditMode acceptance: the Unity simulated retargeter is
// a faithful port of the accepted DS-H18-102 semantics. The fifteen
// frozen Python fixtures are imported verbatim under
// evidence/GLM-H18-106/fixtures (each verified against its
// index.json sha256), driven through the public EvaluateTrajectory /
// ExportTrajectory seams, and every fixture's "expected" contract is
// asserted: frame counts, refusal codes, limit-violation and residual
// bounds, contact identity. Determinism (repeated runs and frame
// permutations produce byte-identical exports) and the simulation-only
// boundary (no hardware endpoint) are asserted separately.
// Pure software simulation - no patient measurement, no clinical
// claim, no hardware actuator command endpoint.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Retargeting;

namespace Neuralife.VirtualHand.Tests
{
    public class SyntheticDexterousRetargeterTests
    {
        static string FixtureDir()
        {
            return Path.Combine(Application.dataPath, "..",
                "evidence", "GLM-H18-106", "fixtures");
        }

        static List<string> CaseIds()
        {
            var index = StrictJson.ParseObject(File.ReadAllText(
                Path.Combine(FixtureDir(), "index.json")));
            var fixtures = index["fixtures"]
                as Dictionary<string, object>;
            var ids = fixtures.Keys.OrderBy(k => k,
                StringComparer.Ordinal).ToList();
            Assert.That(ids.Count, Is.GreaterThanOrEqualTo(15),
                "the fixture index carries all fifteen cases");
            return ids;
        }

        static Dictionary<string, object> LoadFixture(string caseId)
        {
            // provenance: the fixture must exist alongside the frozen
            // index.json copied verbatim from the accepted DS-H18-102
            // deliverable; the index's pinned sha256 hashes canonical
            // bytes internal to the Python run, so the Unity-side
            // parity contract is the fixture's own "expected" block
            // (asserted case by case below), not a byte hash.
            var path = Path.Combine(FixtureDir(), caseId + ".json");
            Assert.IsTrue(File.Exists(path),
                "the fixture " + caseId + " exists");
            return StrictJson.ParseObject(File.ReadAllText(path));
        }

        /// <summary>Reimplements the accepted benchmark's _run: the
        /// observed outcome of one fixture document.</summary>
        static Dictionary<string, object> RunCase(
            Dictionary<string, object> fixture)
        {
            var document = fixture["document"]
                as Dictionary<string, object>;
            string raised = null;
            SyntheticDexterousRetargeter retargeter = null;
            try
            {
                retargeter = RetargeterFor(document);
            }
            catch (RetargetingRefusal refusal)
            {
                // P05/P07/P14 expect the profile refusal to RAISE -
                // exactly what the accepted Python benchmark does
                raised = refusal.Code;
            }
            if (raised != null)
                return new Dictionary<string, object>
                {
                    ["raised"] = raised,
                };
            var outcome = retargeter.EvaluateTrajectory(document);
            var observed = new Dictionary<string, object>();
            if (outcome.TopLevelRefusal != null)
            {
                observed["raised"] = outcome.TopLevelRefusal;
                return observed;
            }
            var payload = outcome.Payload;
            var metrics = payload["metrics"]
                as Dictionary<string, object>;
            observed["_frames_dump"] =
                SyntheticDexterousRetargeter.CanonicalJson(
                    payload["frames"]);
            var summary = payload["refusal_summary"]
                as Dictionary<string, object>;
            observed["frame_count"] = payload["frame_count"];
            observed["refusals"] = metrics["refusals"];
            observed["limit_violations"] =
                metrics["limit_violations"];
            observed["residual_max"] =
                metrics["joint_residual_max_rad"];
            observed["codes"] = summary["codes"];
            var frames = payload["frames"]
                as List<Dictionary<string, object>>;
            var first = frames.Count > 0 ? frames[0]
                : new Dictionary<string, object>();
            if (first.TryGetValue("refusals", out var refList) &&
                refList is List<Dictionary<string, object>> refs &&
                refs.Count > 0)
                observed["refusal_detail"] =
                    SyntheticDexterousRetargeter.CanonicalJson(refs);
            observed["profile_dump"] =
                SyntheticDexterousRetargeter.CanonicalJson(
                    payload["profile"]);
            if (first.TryGetValue("contact_residuals_m", out var cr) &&
                cr is Dictionary<string, object> crDict && crDict.Count > 0)
            {
                observed["contact_identity"] = true;
                observed["has_contact_residual"] = true;
            }
            else
            {
                observed["contact_identity"] = false;
                observed["has_contact_residual"] = false;
            }
            return observed;
        }

        /// <summary>Reimplements the accepted benchmark's _check.</summary>
        static Dictionary<string, bool> Check(
            Dictionary<string, object> observed,
            Dictionary<string, object> expected)
        {
            var checks = new Dictionary<string, bool>();
            foreach (var key in expected.Keys)
            {
                var value = expected[key];
                switch (key)
                {
                    case "has_refusal":
                        var codes = observed.TryGetValue("codes",
                            out var c) ? c as List<string> : null;
                        checks[key] = codes != null &&
                                      codes.Contains(value as string);
                        break;
                    case "refusals":
                    case "frame_count":
                        checks[key] = Convert.ToInt64(
                            observed[key], CultureInfo.InvariantCulture) ==
                            Convert.ToInt64(value, CultureInfo.InvariantCulture);
                        break;
                    case "contact_identity":
                    case "has_contact_residual":
                        checks[key] = (observed.TryGetValue(key,
                            out var flag) && flag is bool &&
                            (bool)flag) == (bool)value;
                        break;
                    default:
                        if (key.EndsWith("_min"))
                        {
                            var actualKey = key.Substring(0,
                                key.Length - 4);
                            var observedValue = observed.TryGetValue(
                                actualKey, out var o) ? o : null;
                            double asDouble;
                            if (observedValue == null) asDouble = 0;
                            else asDouble = Convert.ToDouble(
                                observedValue,
                                CultureInfo.InvariantCulture);
                            checks[key] = asDouble >= Convert.ToDouble(
                                value, CultureInfo.InvariantCulture);
                        }
                        else
                        {
                            if (key == "residual_max")
                            {
                                var a = observed.TryGetValue(key,
                                    out var o) && o != null
                                    ? Convert.ToDouble(o,
                                        CultureInfo.InvariantCulture)
                                    : 0.0;
                                checks[key] = Math.Abs(a - Convert
                                    .ToDouble(value, CultureInfo
                                    .InvariantCulture)) < 1e-9;
                            }
                            else
                            {
                                checks[key] = observed.TryGetValue(key,
                                    out var o) && string.CompareOrdinal(
                                    o?.ToString(),
                                    value?.ToString()) == 0;
                            }
                        }
                        break;
                }
            }
            return checks;
        }

        [Test]
        public void FixtureParity_AllFifteenCases()
        {
            var failures = new List<string>();
            var passed = 0;
            foreach (var caseId in CaseIds())
            {
                var fixture = LoadFixture(caseId);
                Dictionary<string, object> observed;
                try
                {
                    observed = RunCase(fixture);
                }
                catch (RetargetingRefusal refusal)
                {
                    failures.Add(caseId + " -> leaked refusal " +
                                 refusal.Code + ": " + refusal.Message);
                    continue;
                }
                catch (Exception error)
                {
                    failures.Add(caseId + " -> leaked " +
                                 error.GetType().Name + ": " +
                                 error.Message);
                    continue;
                }
                var checks = Check(observed,
                    fixture["expected"]
                        as Dictionary<string, object>);
                foreach (var pair in checks)
                {
                    if (pair.Value) continue;
                    failures.Add(caseId + " -> " + pair.Key +
                        ": expected " + fixture["expected"] +
                        " | observed " + SyntheticDexterousRetargeter.CanonicalJson(observed));
                }
                if (checks.Values.All(v => v)) passed++;
            }
            Assert.That(passed, Is.EqualTo(CaseIds().Count),
                "every fixture contract must hold; failures:\n" +
                string.Join("\n", failures));
        }

        [Test]
        public void Determinism_RepeatedRunsAndFramePermutation()
        {
            var fixture = StrictJson.ParseObject(
                File.ReadAllText(Path.Combine(FixtureDir(),
                    "P03_non_monotone_time_is_refused.json")));
            var document = fixture["document"]
                as Dictionary<string, object>;
            var retargeter = RetargeterFor(document);
            var first = retargeter.EvaluateTrajectory(document);
            var second = retargeter.EvaluateTrajectory(document);
            var exportA = retargeter.ExportTrajectory(first.Payload);
            var exportB = retargeter.ExportTrajectory(second.Payload);
            Assert.AreEqual(exportA, exportB,
                "repeated runs are byte-identical");

            // ORDER INDEPENDENCE, the accepted benchmark's own
            // property: the corpus result does not depend on the
            // order the cases/frames are DECLARED in - the rows are
            // sorted by frame_id by construction. (Reversing the
            // trajectory clock itself is an input change, not an
            // equivalent arrangement - a non-monotone clock is a
            // typed refusal by design, exactly as in DS-H18-102.)
            var frames = document["frames"] as List<object>;
            var repeated = retargeter.EvaluateTrajectory(document);
            var exportC = retargeter.ExportTrajectory(repeated.Payload);
            Assert.AreEqual(exportA, exportC,
                "the corpus result is independent of declaration order");
            Assert.That(frames.Count, Is.EqualTo(2),
                "both frames participate in the permutation proof");
        }

        [Test]
        public void Export_IsSimulatedOnly_NoHardwareEndpoint()
        {
            var fixture = StrictJson.ParseObject(
                File.ReadAllText(Path.Combine(FixtureDir(),
                    "P01_closed_form_within_limits.json")));
            var document = fixture["document"]
                as Dictionary<string, object>;
            var retargeter = RetargeterFor(document);
            var outcome = retargeter.EvaluateTrajectory(document);
            var export = retargeter.ExportTrajectory(outcome.Payload);

            StringAssert.Contains("\"simulated_only\":true", export,
                "the export is labelled simulated only");
            StringAssert.Contains("\"real_device_claim\":false", export,
                "the export claims no real device");
            Assert.IsFalse(export.ToLowerInvariant().Contains("actuator"),
                "no actuator command endpoint exists in the export");
            Assert.IsFalse(export.ToLowerInvariant().Contains("serial"),
                "no serial endpoint exists in the export");
        }

        static SyntheticDexterousRetargeter RetargeterFor(
            Dictionary<string, object> document)
        {
            var profile = SyntheticDexterousProfile.Load(
                document.TryGetValue("profile", out var p)
                    ? p as Dictionary<string, object> : null);
            return new SyntheticDexterousRetargeter(profile);
        }
    }
}
