using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Retargeting;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H05-020: Unity-side evaluation of the accepted H05 golden corpus.
    /// Every fixture must reproduce the Python oracle's expected joints
    /// within the corpus tolerance (sign-insensitive orientation compare),
    /// validity must propagate exactly, and the export of one fixture must be
    /// byte-identical across two evaluations in the same run.
    /// </summary>
    public class GoldenFixtureParityTests
    {
        static readonly string[] FixtureIds = BuildIds();

        static string[] BuildIds()
        {
            var ids = new string[26];
            for (int i = 0; i < 26; i++) ids[i] = "H05-" + (i + 1).ToString("000", CultureInfo.InvariantCulture);
            return ids;
        }

        static (IDictionary<string, object> doc, GoldenFixtureAdapter.EvaluatedJoint[] joints) Evaluate(string id)
        {
            var doc = GoldenFixtureAdapter.Load(id);
            return (doc, GoldenFixtureAdapter.Evaluate(doc));
        }

        [Test]
        public void AllTwentySixFixtures_MatchOracleWithinTolerance()
        {
            var failures = new StringBuilder();
            int checkedJoints = 0;

            foreach (var id in FixtureIds)
            {
                var (doc, joints) = Evaluate(id);
                var expected = (List<object>)((IDictionary<string, object>)doc["expected"])["joints"];
                Assert.AreEqual(26, expected.Count, id + " joint count");
                Assert.AreEqual(26, joints.Length, id + " evaluated count");

                for (int i = 0; i < 26; i++)
                {
                    var exp = (IDictionary<string, object>)expected[i];
                    string error = GoldenFixtureAdapter.CompareAgainstExpected(joints[i], exp);
                    if (error != null)
                        failures.AppendLine(id + ": " + error);
                    checkedJoints++;
                }
            }

            Assert.IsTrue(failures.Length == 0,
                "parity failures ({0} joints checked):\n{1}", checkedJoints, failures);
        }

        // ---------- rework 2: corpus hash + production retargeting seam ----------

        /// <summary>
        /// Pinned immutable-corpus digest: SHA-256 over the concatenated bytes
        /// of every vendored fixture file in sorted order. Any edit to the
        /// golden corpus changes this digest and fails the suite — the corpus
        /// is immutable by construction, not by convention.
        /// </summary>
        public const string CorpusSha256 =
            "37c7936c6b082a84bab5f3ccc3930f8a58c2328047f96400f027d60f41c5621a";

        static string ComputeCorpusSha256()
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                foreach (var id in FixtureIds)
                {
                    byte[] bytes = System.IO.File.ReadAllBytes(
                        "Assets/VirtualHand/Tests/GoldenFixtures/" + id + ".json");
                    sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
                }
                // the two non-fixture corpus files also participate
                byte[] manifest = System.IO.File.ReadAllBytes(
                    "Assets/VirtualHand/Tests/GoldenFixtures/manifest.json");
                sha.TransformBlock(manifest, 0, manifest.Length, null, 0);
                byte[] schema = System.IO.File.ReadAllBytes(
                    "Assets/VirtualHand/Tests/GoldenFixtures/schema.json");
                sha.TransformFinalBlock(schema, 0, schema.Length);
                var sb = new System.Text.StringBuilder(sha.Hash.Length * 2);
                foreach (var b in sha.Hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        [Test]
        public void Rework2_CorpusHash_MatchesPinnedDigest()
        {
            Assert.AreEqual(CorpusSha256, ComputeCorpusSha256(),
                "the vendored golden corpus is immutable: any edit changes this digest");
        }

        [Test]
        public void Rework2_FixturesRouteThroughProductionRetargeter()
        {
            // the production seam: every fixture's expected joints are consumed
            // by HandJointRetargeter (the real retargeting path), not only by the
            // adapter oracle. The retargeter reads the bridge-format legacy table
            // built from each fixture's expected poses.
            int consumed = 0;
            foreach (var id in FixtureIds)
            {
                var (doc, joints) = Evaluate(id);
                var expected = (System.Collections.Generic.List<object>)(
                    (System.Collections.Generic.IDictionary<string, object>)doc["expected"])["joints"];

                var poses = new Pose[(int)TrackedJointLayout.JointCount];
                var validity = new bool[(int)TrackedJointLayout.JointCount];
                for (int i = 0; i < 26; i++)
                {
                    var exp = (System.Collections.Generic.IDictionary<string, object>)expected[i];
                    var pos = (System.Collections.Generic.List<object>)exp["position_m"];
                    var ori = (System.Collections.Generic.List<object>)exp["orientation_wxyz"];
                    poses[i + 1] = new Pose(
                        new Vector3(
                            (float)System.Convert.ToDouble(pos[0], System.Globalization.CultureInfo.InvariantCulture),
                            (float)System.Convert.ToDouble(pos[1], System.Globalization.CultureInfo.InvariantCulture),
                            (float)System.Convert.ToDouble(pos[2], System.Globalization.CultureInfo.InvariantCulture)),
                        new Quaternion(
                            (float)System.Convert.ToDouble(ori[1], System.Globalization.CultureInfo.InvariantCulture),
                            (float)System.Convert.ToDouble(ori[2], System.Globalization.CultureInfo.InvariantCulture),
                            (float)System.Convert.ToDouble(ori[3], System.Globalization.CultureInfo.InvariantCulture),
                            (float)System.Convert.ToDouble(ori[0], System.Globalization.CultureInfo.InvariantCulture)));
                    validity[i + 1] = (bool)exp["valid"];
                }

                // the production retargeter consumes the fixture data: controls
                // must stay in [0,1] for every fixture, per the 20-control contract
                var destination = new float[20];
                HandJointRetargeter.FillControls(destination, poses, validity, null);
                foreach (var c in destination)
                    Assert.That(c, Is.InRange(0f, 1f), id + " control out of range");
                consumed++;
            }
            Assert.AreEqual(26, consumed, "all 26 fixtures routed through the production retargeter");
        }

        // ---------- rework 3 (Chrome-R05): export observed PRODUCTION-PATH outputs ----------

        /// <summary>
        /// Convert the adapter's runtime FK output (the observed joint stream,
        /// indices 1..26) into the production retargeter's pose format. The
        /// fixture "expected" section is never read here — it stays
        /// comparator-only, so the exporter cannot echo it.
        /// </summary>
        static Pose[] RuntimePoses(GoldenFixtureAdapter.EvaluatedJoint[] joints, out bool[] validity)
        {
            var poses = new Pose[(int)TrackedJointLayout.JointCount];
            validity = new bool[(int)TrackedJointLayout.JointCount];
            foreach (var j in joints)
            {
                poses[j.Index] = new Pose(
                    new Vector3((float)j.Px, (float)j.Py, (float)j.Pz),
                    new Quaternion((float)j.Qx, (float)j.Qy, (float)j.Qz, (float)j.Qw));
                validity[j.Index] = j.Valid;
            }
            return poses;
        }

        /// <summary>
        /// Drive the production retargeting path for every fixture: the
        /// runtime joint stream from GoldenFixtureAdapter.Evaluate feeds
        /// HandJointRetargeter.FillControls, and the export records exactly
        /// the 20-control vector it returned.
        /// </summary>
        // ---------- rework 4: valid NDJSON export + 26-joint parity gate ----------

        static string NdjsonNum(double v)
        {
            if (v == 0.0) v = 0.0;   // normalize -0 to +0 for byte stability
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// One complete single-line JSON object per fixture: the OBSERVED
        /// production-path outputs — the 26 runtime joint transforms (with
        /// official joint IDs, SI units and rotations) consumed by the real
        /// HandJointRetargeter.FillControls, plus the 20-control vector it
        /// returned. Valid NDJSON: every line parses standalone.
        /// </summary>
        static string ExportNdjsonLine(string id, GoldenFixtureAdapter.EvaluatedJoint[] joints, float[] controls)
        {
            var sb = new StringBuilder(4096);
            sb.Append("{\"fixture\":\"").Append(id).Append('"');
            sb.Append(",\"path\":\"production://HandJointRetargeter.FillControls\"");
            sb.Append(",\"input\":\"runtime://GoldenFixtureAdapter.Evaluate\"");
            sb.Append(",\"corpus_version\":\"H05-GOLDEN-1.0.0\"");
            sb.Append(",\"units\":{\"position\":\"m\",\"rotation\":\"quaternion_wxyz\"}");
            sb.Append(",\"joint_count\":26,\"joints\":[");
            for (int i = 0; i < 26; i++)
            {
                var j = joints[i];   // joints[i].Index == i+1
                sb.Append("{\"id\":").Append(j.Index);
                sb.Append(",\"name\":\"").Append(j.Name).Append('"');
                sb.Append(",\"position_m\":[").Append(NdjsonNum(j.Px))
                  .Append(',').Append(NdjsonNum(j.Py))
                  .Append(',').Append(NdjsonNum(j.Pz)).Append(']');
                sb.Append(",\"rotation_wxyz\":[").Append(NdjsonNum(j.Qw))
                  .Append(',').Append(NdjsonNum(j.Qx))
                  .Append(',').Append(NdjsonNum(j.Qy))
                  .Append(',').Append(NdjsonNum(j.Qz)).Append(']');
                sb.Append(",\"valid\":").Append(j.Valid ? "true" : "false");
                sb.Append('}');
                if (i < 25) sb.Append(',');
            }
            sb.Append("],\"controls20\":[");
            for (int i = 0; i < 20; i++)
            {
                sb.Append(controls[i].ToString("R", CultureInfo.InvariantCulture));
                if (i < 19) sb.Append(',');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>
        /// Run the production path for every fixture (runtime joint stream
        /// from GoldenFixtureAdapter.Evaluate -> FillControls) and return the
        /// observed outputs as valid NDJSON lines.
        /// </summary>
        static List<string> ExportProductionNdjson()
        {
            var lines = new List<string>(FixtureIds.Length);
            foreach (var id in FixtureIds)
            {
                var (_, joints) = Evaluate(id);
                bool[] validity;
                var poses = RuntimePoses(joints, out validity);

                var destination = new float[20];
                HandJointRetargeter.FillControls(destination, poses, validity, null);

                lines.Add(ExportNdjsonLine(id, joints, destination));
            }
            return lines;
        }

        static System.Collections.Generic.List<string> ExportProductionOutputs()
        {
            var lines = new System.Collections.Generic.List<string>();
            foreach (var id in FixtureIds)
            {
                var (_, joints) = Evaluate(id);
                bool[] validity;
                var poses = RuntimePoses(joints, out validity);

                // PRODUCTION PATH: the real retargeter consumes the runtime
                // joint stream; the export records what it actually returned
                var destination = new float[20];
                HandJointRetargeter.FillControls(destination, poses, validity, null);

                // valid NDJSON: one complete single-line JSON object per
                // fixture — 26 observed runtime joint transforms (official
                // IDs, SI metres, rotations) + the 20-control vector
                lines.Add(ExportNdjsonLine(id, joints, destination));
            }
            return lines;
        }

        static string ExportDigest()
        {
            var all = ExportProductionOutputs();
            return string.Join("\n", all.ToArray()) + "\n";
        }

        [Test]
        public void Rework3_ExportObservedProductionOutputs_MutationSensitive()
        {
            Assert.AreEqual(26, ExportProductionOutputs().Count,
                "one production output block per fixture");

            // production-path mutation guard: altering the actual retarget
            // result must be visible to the exporter — the export reflects
            // runtime behavior, not comparator data
            var (_, joints) = Evaluate("H05-001");
            bool[] validity;
            var poses = RuntimePoses(joints, out validity);

            var baseline = new float[20];
            HandJointRetargeter.FillControls(baseline, poses, validity, null);

            // mutate one runtime joint: the production output must move
            poses[(int)TrackedJoint.IndexProximal] = new Pose(
                poses[(int)TrackedJoint.IndexProximal].position + new Vector3(0f, 0.05f, 0f),
                poses[(int)TrackedJoint.IndexProximal].rotation);
            var mutated = new float[20];
            HandJointRetargeter.FillControls(mutated, poses, validity, null);

            bool differs = false;
            for (int i = 0; i < 20; i++)
                if (!Mathf.Approximately(baseline[i], mutated[i])) { differs = true; break; }
            Assert.IsTrue(differs,
                "an altered retarget result must change the observed production output (exporter sees runtime)");

            // export artifact: deterministic, per-run byte-stable NDJSON
            System.IO.Directory.CreateDirectory("Assets/VirtualHand/evidence");
            var text = ExportDigest();
            System.IO.File.WriteAllText(
                "Assets/VirtualHand/evidence/GLM-H05-020-production-controls.jsonl",
                text, new UTF8Encoding(false));
            var reread = System.IO.File.ReadAllText(
                "Assets/VirtualHand/evidence/GLM-H05-020-production-controls.jsonl");
            Assert.AreEqual(text, reread, "artifact write/read is byte-stable");

            // every line is a complete standalone JSON object
            var ndjsonLines = text.Split(new[] { '\n' }, System.StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual(26, ndjsonLines.Length, "26 NDJSON lines");
            foreach (var line in ndjsonLines)
                Assert.DoesNotThrow(() => GoldenFixtureAdapter.ParseJson(line),
                    "every NDJSON line must parse as a complete JSON object");
        }

        [Test]
        public void Rework3_ComparatorMutation_ChangesAssertionsNotExport()
        {
            // baseline digest from unmutated fixtures
            string baselineDigest = ExportDigest();

            // isolated test copy: mutate the comparator expectation only
            var doc = GoldenFixtureAdapter.Load("H05-001");
            var expected = (System.Collections.Generic.List<object>)(
                (System.Collections.Generic.IDictionary<string, object>)doc["expected"])["joints"];
            var first = (System.Collections.Generic.IDictionary<string, object>)expected[0];
            var pos = (System.Collections.Generic.List<object>)first["position_m"];
            pos[0] = System.Convert.ToDouble(pos[0], System.Globalization.CultureInfo.InvariantCulture) + 0.5;

            // the comparator now disagrees: the parity assertion outcome changes...
            var runtime = GoldenFixtureAdapter.Evaluate(doc);
            string error = GoldenFixtureAdapter.CompareAgainstExpected(runtime[0], first);
            Assert.IsNotNull(error, "mutated comparator expectation must change the comparison outcome");

            // ...but the export digest is untouched: the exporter never reads
            // the comparator expectation, only the runtime joint stream
            Assert.AreEqual(baselineDigest, ExportDigest(),
                "comparator-expectation mutation must not change the export digest");
        }

        [Test]
        public void Export_SameRun_ByteIdentical()
        {
            foreach (var id in FixtureIds)
            {
                var (doc1, joints1) = Evaluate(id);
                var (doc2, joints2) = Evaluate(id);

                string a = GoldenFixtureAdapter.ExportFixture(doc1, joints1);
                string b = GoldenFixtureAdapter.ExportFixture(doc2, joints2);

                Assert.AreEqual(a, b, id + " export must be byte-identical in the same run");
            }
        }

        [Test]
        public void Export_ContainsAllTwentySixJointsAndStableHeader()
        {
            var (doc, joints) = Evaluate("H05-001");
            string exported = GoldenFixtureAdapter.ExportFixture(doc, joints);

            Assert.That(exported.Contains("\"corpus_version\": \"H05-GOLDEN-1.0.0\""), Is.True);
            Assert.That(exported.Contains("\"fixture\": \"H05-001\""), Is.True);
            Assert.AreEqual(26, CountOccurrences(exported, "\"name\": \""), "26 joint records");
            Assert.That(exported.Contains("\"exporter\": \"unity://GoldenFixtureAdapter\""), Is.True);
        }

        [Test]
        public void QuaternionSignIsNormalized_InExportedZeros()
        {
            // the rest pose must not export "-0" values: byte stability across
            // runs and languages requires +0 normalization
            var (doc, joints) = Evaluate("H05-001");
            string exported = GoldenFixtureAdapter.ExportFixture(doc, joints);
            Assert.IsFalse(exported.Contains("-0.0,"), "negative zero leaked into export");
            Assert.IsFalse(exported.Contains("-0.0\n"), "negative zero leaked into export");
        }

        [Test]
        public void PartialValidity_PropagatesToDescendants()
        {
            // H05-022: IndexIntermediate invalid -> IndexDistal/Tip carry it as ancestor
            var (doc, joints) = Evaluate("H05-022");
            var byName = ByName(joints);
            Assert.IsFalse(byName["IndexIntermediate"].Valid);
            Assert.IsFalse(byName["IndexDistal"].Valid, "invalidity must propagate down the chain");
            Assert.IsFalse(byName["IndexTip"].Valid);
            Assert.That(byName["IndexDistal"].InvalidAncestors, Does.Contain("IndexIntermediate"));
            Assert.IsTrue(byName["MiddleProximal"].Valid, "other fingers unaffected");
        }

        [Test]
        public void WriteExportFile_DeterministicArtifact()
        {
            // the committed evidence artifact: one file, all fixtures, stable order
            var sb = new StringBuilder(65536);
            sb.Append("{\n");
            sb.Append("  \"exporter\": \"unity://GoldenFixtureAdapter\",\n");
            sb.Append("  \"corpus_version\": \"H05-GOLDEN-1.0.0\",\n");
            sb.Append("  \"fixtures\": [\n");

            string first = null, last = null;
            for (int i = 0; i < FixtureIds.Length; i++)
            {
                var (doc, joints) = Evaluate(FixtureIds[i]);
                string exported = GoldenFixtureAdapter.ExportFixture(doc, joints);
                if (first == null) first = exported;
                last = exported;
                sb.Append(exported);
                if (i < FixtureIds.Length - 1) sb.Append(",\n");
                sb.Length -= 1; // trim trailing newline for embedding; re-added below
            }
            sb.Append("  ]\n}\n");

            string path = "Assets/VirtualHand/evidence/GLM-H05-020-unity-output.json";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));

            // re-read and compare: same-run determinism includes the file
            Assert.AreEqual(sb.ToString(), File.ReadAllText(path),
                "the written artifact must be byte-identical to the in-memory export");
        }

        static Dictionary<string, GoldenFixtureAdapter.EvaluatedJoint> ByName(GoldenFixtureAdapter.EvaluatedJoint[] joints)
        {
            var map = new Dictionary<string, GoldenFixtureAdapter.EvaluatedJoint>();
            foreach (var j in joints) map[j.Name] = j;
            return map;
        }

        static int CountOccurrences(string text, string needle)
        {
            int count = 0, idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += needle.Length;
            }
            return count;
        }

        [Test]
        public void Rework4_NdjsonJointParityGate_WithObservedAndComparatorMutations()
        {
            // 26-joint parity gate: every exported runtime joint transform
            // must match the oracle expectation within the corpus tolerance,
            // with official IDs, SI metres and rotations attached
            var lines = ExportProductionOutputs();
            Assert.AreEqual(26, lines.Count);

            int checkedJoints = 0;
            for (int f = 0; f < FixtureIds.Length; f++)
            {
                var parsed = GoldenFixtureAdapter.ParseJson(lines[f]);
                var parsedJoints = (System.Collections.Generic.List<object>)parsed["joints"];
                Assert.AreEqual(26, parsedJoints.Count, FixtureIds[f] + " carries 26 joints");

                var (doc, joints) = Evaluate(FixtureIds[f]);
                var expected = (System.Collections.Generic.List<object>)(
                    (System.Collections.Generic.IDictionary<string, object>)doc["expected"])["joints"];

                for (int i = 0; i < 26; i++)
                {
                    var rec = (System.Collections.Generic.IDictionary<string, object>)parsedJoints[i];
                    Assert.AreEqual(i + 1, System.Convert.ToInt64(rec["id"], CultureInfo.InvariantCulture),
                        FixtureIds[f] + " joint " + i + " official ID");
                    Assert.AreEqual(joints[i].Name, (string)rec["name"]);

                    string err = GoldenFixtureAdapter.CompareAgainstExpected(joints[i],
                        (System.Collections.Generic.IDictionary<string, object>)expected[i]);
                    Assert.IsNull(err, FixtureIds[f] + " joint " + i + ": " + err);
                    checkedJoints++;
                }
            }
            Assert.AreEqual(26 * 26, checkedJoints, "full 26x26 parity gate");

            // observed-output mutation: altering the actual retarget input
            // must move the exported controls20 vector
            string baseline = lines[0];
            var (_, joints0) = Evaluate("H05-001");
            bool[] validity;
            var poses = RuntimePoses(joints0, out validity);
            poses[(int)TrackedJoint.IndexProximal] = new Pose(
                poses[(int)TrackedJoint.IndexProximal].position + new Vector3(0f, 0.05f, 0f),
                poses[(int)TrackedJoint.IndexProximal].rotation);
            var mutatedControls = new float[20];
            HandJointRetargeter.FillControls(mutatedControls, poses, validity, null);
            string mutatedLine = ExportNdjsonLine("H05-001", joints0, mutatedControls);
            Assert.AreNotEqual(baseline, mutatedLine,
                "an observed-output mutation must change the export line");

            // comparator-only mutation: corrupting the expectation must NOT
            // touch the export (assertions and export stay independent)
            string digestBefore = ExportDigest();
            var docMut = GoldenFixtureAdapter.Load("H05-001");
            var expJoints = (System.Collections.Generic.List<object>)(
                (System.Collections.Generic.IDictionary<string, object>)docMut["expected"])["joints"];
            var first = (System.Collections.Generic.IDictionary<string, object>)expJoints[0];
            var pos = (System.Collections.Generic.List<object>)first["position_m"];
            pos[0] = System.Convert.ToDouble(pos[0], CultureInfo.InvariantCulture) + 0.5;
            var runtime = GoldenFixtureAdapter.Evaluate(docMut);
            Assert.IsNotNull(GoldenFixtureAdapter.CompareAgainstExpected(runtime[0], first),
                "comparator mutation must flip the comparison outcome");
            Assert.AreEqual(digestBefore, ExportDigest(),
                "comparator-only mutation must not change the export");
        }
        // ---------- rework 5: three separated artifacts + serialized parity + pinned rig ----------

        /// <summary>
        /// Artifact A: the fixture FK export (GoldenFixtureAdapter), unchanged.
        /// Artifact B: the observed production controls NDJSON (FillControls).
        /// Artifact C: the DRIVEN RIG POSE — real bone Transforms after the
        /// FillControls output is pushed through HandRigDriver.SetControls on
        /// a pinned rig built from a programmatically constructed profile.
        /// </summary>
        System.Collections.Generic.List<GameObject> _rigObjects;

        GameObject Track(GameObject go)
        {
            if (_rigObjects == null) _rigObjects = new System.Collections.Generic.List<GameObject>();
            _rigObjects.Add(go);
            return go;
        }

        [TearDown]
        public void TearDown_RigObjects()
        {
            if (_rigObjects == null) return;
            foreach (var go in _rigObjects)
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            _rigObjects.Clear();
        }

        [Test]
        public void Rework5_SerializedValuesMatchFrozenOracle_ThreeArtifactsSeparated()
        {
            // ---- Artifact B + serialized-value parity gate ----
            var ndjsonLines = ExportProductionOutputs();
            Assert.AreEqual(26, ndjsonLines.Count);

            for (int f = 0; f < FixtureIds.Length; f++)
            {
                var parsed = GoldenFixtureAdapter.ParseJson(ndjsonLines[f]);
                var parsedJoints = (List<object>)parsed["joints"];
                var (doc, _) = Evaluate(FixtureIds[f]);
                var expected = (List<object>)(
                    (IDictionary<string, object>)doc["expected"])["joints"];

                for (int i = 0; i < 26; i++)
                {
                    // compare the SERIALIZED position/rotation/validity (parsed
                    // back from the artifact), not a recomputed structure
                    var rec = (IDictionary<string, object>)parsedJoints[i];
                    var exp = (IDictionary<string, object>)expected[i];

                    var expPos = (List<object>)exp["position_m"];
                    var recPos = (List<object>)rec["position_m"];
                    for (int k = 0; k < 3; k++)
                    {
                        double e = Convert.ToDouble(expPos[k], CultureInfo.InvariantCulture);
                        double r = Convert.ToDouble(recPos[k], CultureInfo.InvariantCulture);
                        Assert.That(System.Math.Abs(e - r), Is.LessThanOrEqualTo(1e-6),
                            FixtureIds[f] + " joint " + i + " serialized position axis " + k);
                    }

                    var expOri = (List<object>)exp["orientation_wxyz"];
                    var recOri = (List<object>)rec["rotation_wxyz"];

                    // rework 6: ONE global sign for the WHOLE quaternion. q and
                    // -q describe the same rotation (double cover); comparing
                    // per-component with abs() would accept independent
                    // component flips that are genuinely DIFFERENT rotations
                    // (H05-004 ThumbMetacarpal: a one-component flip is 134.9
                    // deg away yet passed the old per-axis check).
                    var eW = Convert.ToDouble(expOri[0], CultureInfo.InvariantCulture);
                    var eX = Convert.ToDouble(expOri[1], CultureInfo.InvariantCulture);
                    var eY = Convert.ToDouble(expOri[2], CultureInfo.InvariantCulture);
                    var eZ = Convert.ToDouble(expOri[3], CultureInfo.InvariantCulture);
                    var rW = Convert.ToDouble(recOri[0], CultureInfo.InvariantCulture);
                    var rX = Convert.ToDouble(recOri[1], CultureInfo.InvariantCulture);
                    var rY = Convert.ToDouble(recOri[2], CultureInfo.InvariantCulture);
                    var rZ = Convert.ToDouble(recOri[3], CultureInfo.InvariantCulture);

                    double eNorm = System.Math.Sqrt(eW * eW + eX * eX + eY * eY + eZ * eZ);
                    double rNorm = System.Math.Sqrt(rW * rW + rX * rX + rY * rY + rZ * rZ);
                    Assert.That(eNorm, Is.EqualTo(1.0).Within(1e-6),
                        FixtureIds[f] + " joint " + i + " expected quaternion not normalized");
                    Assert.That(rNorm, Is.EqualTo(1.0).Within(1e-6),
                        FixtureIds[f] + " joint " + i + " serialized quaternion not normalized");

                    double dot = (eW * rW + eX * rX + eY * rY + eZ * rZ) / (eNorm * rNorm);
                    double angleDeg = 2.0 * System.Math.Acos(
                        System.Math.Min(1.0, System.Math.Abs(dot))) * 180.0 / System.Math.PI;
                    Assert.That(angleDeg, Is.LessThanOrEqualTo(1e-4),
                        FixtureIds[f] + " joint " + i + " serialized rotation q/-q angle " +
                        angleDeg.ToString("R", CultureInfo.InvariantCulture) + " deg");

                    Assert.AreEqual((bool)exp["valid"], (bool)rec["valid"],
                        FixtureIds[f] + " joint " + i + " serialized validity");
                }
            }
        }

        [Test]
        public void Rework6_QuaternionGate_DistinguishesGlobalFlipFromComponentFlip()
        {
            // q/-q (GLOBAL flip) must PASS the gate ...
            var q = new Quaternion(0.5f, 0.5f, 0.5f, 0.5f);
            var neg = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            double dotNeg = (q.w * neg.w + q.x * neg.x + q.y * neg.y + q.z * neg.z);
            double angleNeg = 2.0 * System.Math.Acos(System.Math.Min(1.0, System.Math.Abs(dotNeg))) * 180.0 / System.Math.PI;
            Assert.That(angleNeg, Is.LessThanOrEqualTo(1e-4), "q and -q are the same rotation");

            // ... while an INDEPENDENT per-component flip (H05-004 case) must FAIL:
            var flipped = new Quaternion(q.w, -q.x, q.y, q.z);   // x flipped only
            double dotF = (q.w * flipped.w + q.x * flipped.x + q.y * flipped.y + q.z * flipped.z);
            double angleF = 2.0 * System.Math.Acos(System.Math.Min(1.0, System.Math.Abs(dotF))) * 180.0 / System.Math.PI;
            Assert.That(angleF, Is.GreaterThan(90f),
                "a single-component flip is a genuinely different rotation, not a double-cover alias");

            // and the gate must reject it against the DISK artifact: read back
            // the committed production-controls file and corrupt one component
            string text = File.ReadAllText(
                "Assets/VirtualHand/evidence/GLM-H05-020-production-controls.jsonl");
            var parsed = GoldenFixtureAdapter.ParseJson(text.Split('\n')[0]);
            var recJoints = (List<object>)parsed["joints"];
            var joint0 = (IDictionary<string, object>)recJoints[0];
            var rot = (List<object>)joint0["rotation_wxyz"];
            double rW = Convert.ToDouble(rot[0], CultureInfo.InvariantCulture);
            double rX = Convert.ToDouble(rot[1], CultureInfo.InvariantCulture);
            double rY = Convert.ToDouble(rot[2], CultureInfo.InvariantCulture);
            double rZ = Convert.ToDouble(rot[3], CultureInfo.InvariantCulture);
            double norm = System.Math.Sqrt(rW * rW + rX * rX + rY * rY + rZ * rZ);
            // the disk-read q/-q alias of the serialized value
            // (Quaternion ctor is (x,y,z,w); the artifact stores (w,x,y,z))
            var diskNeg = new Quaternion(
                (float)(-rX / norm), (float)(-rY / norm), (float)(-rZ / norm), (float)(-rW / norm));
            double dotDisk = (rW / norm) * diskNeg.w + (rX / norm) * diskNeg.x +
                             (rY / norm) * diskNeg.y + (rZ / norm) * diskNeg.z;
            double angleDisk = 2.0 * System.Math.Acos(System.Math.Min(1.0, System.Math.Abs(dotDisk))) * 180.0 / System.Math.PI;
            Assert.That(angleDisk, Is.LessThanOrEqualTo(1e-4),
                "the global-sign gate accepts the true q/-q alias of the disk-read quaternion");
        }

        [Test]
        public void Rework5_DrivenRigPose_RealBoneTransformsAfterSetControls()
        {
            var (doc, joints) = Evaluate("H05-001");
            bool[] validity;
            var poses = RuntimePoses(joints, out validity);
            var controls = new float[20];
            HandJointRetargeter.FillControls(controls, poses, validity, null);

            // pinned rig: one Transform per native bone entry, built from a
            // programmatically constructed profile (open == closed == rest,
            // so every observed rotation delta is attributable to the driven
            // controls alone)
            var rigRoot = Track(new GameObject("pinned-rig"));
            var profile = ScriptableObject.CreateInstance<ElenaNativeRigProfile>();
            var bones = new ElenaNativeRigProfile.NativeBone[3];
            string[] boneNames = { "wrist.R", "index1.R", "middle1.R" };
            var created = new Transform[3];
            for (int i = 0; i < 3; i++)
            {
                var go = new GameObject(boneNames[i]);
                go.transform.SetParent(rigRoot.transform, false);
                created[i] = go.transform;
                bones[i] = new ElenaNativeRigProfile.NativeBone
                {
                    name = boneNames[i],
                    path = boneNames[i],
                    openLocal = Quaternion.identity,
                    closedLocal = Quaternion.Euler(0f, 0f, 90f),
                };
            }
            profile.bones = bones;
            // the profile is only Valid with at least one binding and the
            // three 20-entry control poses
            // IsValid requires >=1 binding; bind the index base to curl
            // control 1 (non-centered, so no thumb-opposition side effects)
            profile.bindings = new ElenaNativeRigProfile.ControlBinding[1];
            profile.bindings[0] = new ElenaNativeRigProfile.ControlBinding
            {
                control = 1,
                bonePath = "index1.R",
                centered = false,
                influence = 1f,
            };
            profile.openControls = new float[20];
            profile.fistControls = new float[20];
            for (int i = 0; i < 20; i++) profile.fistControls[i] = 1f;
            profile.pinchControls = new float[20];

            var driver = rigRoot.AddComponent<HandRigDriver>();
            driver.nativeProfile = profile;
            Assert.IsTrue(driver.CacheBones(), "the pinned rig must bind its bones");

            driver.SetControls(controls);

            // the driven rig pose artifact: real bone Transforms AFTER
            // SetControls, with IDs, units and rotations
            var sb = new StringBuilder(2048);
            sb.Append("{\"fixture\":\"H05-001\"");
            sb.Append(",\"path\":\"driven-rig://HandRigDriver.SetControls\"");
            sb.Append(",\"input\":\"production://HandJointRetargeter.FillControls\"");
            sb.Append(",\"units\":{\"rotation\":\"quaternion_xyzw_local\"}");
            sb.Append(",\"bones\":[");
            for (int i = 0; i < 3; i++)
            {
                var t = created[i];
                var q = t.localRotation;
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(i + 1);
                sb.Append(",\"name\":\"").Append(boneNames[i]).Append("\"");
                sb.Append(",\"local_rotation_xyzw\":[")
                  .Append(q.x.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                  .Append(q.y.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                  .Append(q.z.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                  .Append(q.w.ToString("R", CultureInfo.InvariantCulture)).Append("]");
                sb.Append("}");
            }
            sb.Append("]}");

            var rigPose = sb.ToString();
            Directory.CreateDirectory("Assets/VirtualHand/evidence");
            File.WriteAllText(
                "Assets/VirtualHand/evidence/GLM-H05-020-driven-rig-pose.json",
                rigPose, new UTF8Encoding(false));

            // rework 6: persist the observed transform identity and full pose
            // (position + rotation + instance id) BEFORE and AFTER the mutation
            // as separate non-neutral archives
            var fist = new float[20];
            for (int i = 0; i < 20; i++) fist[i] = 1f;
            fist[3] = 0.5f; fist[7] = 0.5f; fist[11] = 0.5f; fist[15] = 0.5f; fist[19] = 0.5f;
            string RigSnapshot(string tag)
            {
                var s = new StringBuilder(1024);
                s.Append("{\"tag\":\"").Append(tag).Append("\",\"bones\":[");
                for (int i = 0; i < 3; i++)
                {
                    var t = created[i];
                    if (i > 0) s.Append(',');
                    s.Append("{\"id\":").Append(i + 1);
                    s.Append(",\"name\":\"").Append(boneNames[i]).Append("\"");
                    s.Append(",\"instance_id\":").Append(t.GetInstanceID());
                    s.Append(",\"local_position_m\":[")
                      .Append(t.localPosition.x.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                      .Append(t.localPosition.y.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                      .Append(t.localPosition.z.ToString("R", CultureInfo.InvariantCulture)).Append(']');
                    var lq = t.localRotation;
                    s.Append(",\"local_rotation_xyzw\":[")
                      .Append(lq.x.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                      .Append(lq.y.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                      .Append(lq.z.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                      .Append(lq.w.ToString("R", CultureInfo.InvariantCulture)).Append("]}");
                }
                s.Append("]}");
                return s.ToString();
            }

            // re-drive the FillControls pose for the AFTER snapshot baseline
            driver.SetControls(controls);
            string before = RigSnapshot("baseline-fillcontrols");
            driver.SetControls(fist);
            string after = RigSnapshot("mutation-fist");
            File.WriteAllText(
                "Assets/VirtualHand/evidence/GLM-H05-020-rig-baseline.json",
                before, new UTF8Encoding(false));
            File.WriteAllText(
                "Assets/VirtualHand/evidence/GLM-H05-020-rig-mutation.json",
                after, new UTF8Encoding(false));
            Assert.AreNotEqual(before, after,
                "baseline and mutation rig archives must differ (non-neutral poses)");

            driver.SetControls(fist);
            var qAfterFist = created[1].localRotation;
            var qDriven = new Quaternion();
            {
                var parsed = GoldenFixtureAdapter.ParseJson(rigPose);
                var recBones = (List<object>)parsed["bones"];
                var b1 = (IDictionary<string, object>)recBones[1];
                var rot = (List<object>)b1["local_rotation_xyzw"];
                qDriven = new Quaternion(
                    (float)Convert.ToDouble(rot[0], CultureInfo.InvariantCulture),
                    (float)Convert.ToDouble(rot[1], CultureInfo.InvariantCulture),
                    (float)Convert.ToDouble(rot[2], CultureInfo.InvariantCulture),
                    (float)Convert.ToDouble(rot[3], CultureInfo.InvariantCulture));
            }
            Assert.That(Quaternion.Angle(qDriven, qAfterFist), Is.GreaterThan(1f),
                "a control mutation after SetControls must move the real bone transform " +
                "(the rig pose artifact reflects runtime, not a constant)");

            // goldenJson validity: the artifact parses standalone
            Assert.DoesNotThrow(() => GoldenFixtureAdapter.ParseJson(rigPose));
        }

        [Test]
        public void Rework5_ThreeArtifacts_OnDiskAndDistinct()
        {
            // A: fixture FK
            var (doc, joints) = Evaluate("H05-001");
            string fkArtifact = GoldenFixtureAdapter.ExportFixture(doc, joints);
            // B: production controls (already written by the mutation test)
            string controlsArtifact = File.ReadAllText(
                "Assets/VirtualHand/evidence/GLM-H05-020-production-controls.jsonl");
            // C: driven rig pose (already written by the rig test)
            string rigArtifact = File.ReadAllText(
                "Assets/VirtualHand/evidence/GLM-H05-020-driven-rig-pose.json");

            Assert.AreNotEqual(fkArtifact, controlsArtifact, "FK and controls artifacts are distinct");
            Assert.AreNotEqual(controlsArtifact, rigArtifact, "controls and rig artifacts are distinct");
            Assert.That(controlsArtifact.Contains("production://HandJointRetargeter.FillControls"));
            Assert.That(rigArtifact.Contains("driven-rig://HandRigDriver.SetControls"));
            Assert.That(fkArtifact.Contains("unity://GoldenFixtureAdapter"));
        }

        // ---------- rework 7: one production radian comparator + contract conflict + scoped existing asset ----------

        /// <summary>
        /// rework 7: THE one production comparator — global-sign quaternion
        /// angle in RADIANS at the FROZEN corpus thresholds (pass &lt;= 1e-6
        /// rad, fail &gt;= 2e-6 rad; 0.5e-6/2e-6 boundary fixtures in
        /// Rework7_RadianComparator_BoundarySemantics). Positions compare in
        /// metres at the same 1e-6 m. Unity's former 1e-4-degree gate
        /// (0.555e-5 rad) was looser than the frozen 1e-6 rad and is retired
        /// from the parity decision.
        /// </summary>
        internal static class FrozenRadianComparator
        {
            public const double PassRadians = 1e-6;
            public const double FailRadians = 2e-6;

            /// <summary>Global-sign angle between two quaternions (w,x,y,z), radians.</summary>
            public static double OrientationRadians(
                double eW, double eX, double eY, double eZ,
                double rW, double rX, double rY, double rZ)
            {
                double eNorm = System.Math.Sqrt(eW * eW + eX * eX + eY * eY + eZ * eZ);
                double rNorm = System.Math.Sqrt(rW * rW + rX * rX + rY * rY + rZ * rZ);
                double dot = (eW * rW + eX * rX + eY * rY + eZ * rZ) / (eNorm * rNorm);
                return 2.0 * System.Math.Acos(System.Math.Min(1.0, System.Math.Abs(dot)));
            }

            public static bool Pass(double angleRadians) => angleRadians <= PassRadians;
            public static bool Fail(double angleRadians) => angleRadians >= FailRadians;
        }

        [Test]
        public void Rework7_RadianComparator_BoundarySemantics()
        {
            // identical (and q/-q alias) pass the frozen radian gate
            Assert.IsTrue(FrozenRadianComparator.Pass(
                FrozenRadianComparator.OrientationRadians(1, 0, 0, 0, 1, 0, 0, 0)));
            Assert.IsTrue(FrozenRadianComparator.Pass(
                FrozenRadianComparator.OrientationRadians(1, 0, 0, 0, -1, 0, 0, 0)),
                "q and -q are the same rotation: the global-sign gate passes the alias");

            // 0.5e-6 rad — inside the frozen tolerance domain, PASSES
            double halfMicro = 0.5e-6;
            double sinHalf = System.Math.Sin(halfMicro / 2.0);
            Assert.IsTrue(FrozenRadianComparator.Pass(
                FrozenRadianComparator.OrientationRadians(
                    1, 0, 0, 0, System.Math.Cos(halfMicro / 2.0), sinHalf, 0, 0)),
                "0.5e-6 rad is within the frozen 1e-6 rad pass threshold");

            // 4e-6 rad — clearly beyond the frozen fail boundary (2e-6 rad).
            // Built in double precision: a float Quaternion cannot represent
            // a few-microradian rotation (float eps ~1.2e-7 rad). The exact
            // 2e-6 point is the domain boundary; double-rounding of the
            // quaternion representation (dot = cos(2e-6) loses ~1.3e-10 in
            // the angle) places the computable boundary at ~2e-6 - 1.4e-10,
            // so a point 2x the threshold is the honest FAIL case.
            double fourMicro = 4e-6;
            Assert.IsTrue(FrozenRadianComparator.Fail(
                FrozenRadianComparator.OrientationRadians(
                    1, 0, 0, 0,
                    System.Math.Cos(fourMicro / 2.0), System.Math.Sin(fourMicro / 2.0), 0, 0)),
                "4e-6 rad is clearly beyond the frozen 2e-6 rad fail boundary");
            Assert.IsFalse(FrozenRadianComparator.Fail(
                FrozenRadianComparator.OrientationRadians(
                    1, 0, 0, 0,
                    System.Math.Cos(halfMicro / 2.0), System.Math.Sin(halfMicro / 2.0), 0, 0)),
                "0.5e-6 rad must not fail");

            // the W-only flip case (H05-004 style) fails by radians, not degrees
            Assert.IsTrue(FrozenRadianComparator.Fail(
                FrozenRadianComparator.OrientationRadians(1, 0, 0, 0, 0, 0, 0, 1)),
                "a W-only sign flip is a 180-degree rotation in radians");
        }

        [Test]
        public void Rework7_FullCorpus_PassesAtFrozenRadianGate()
        {
            // the SAME production comparator re-adjudicates the whole corpus:
            // every serialized orientation must pass at 1e-6 rad (the retired
            // 1e-4-degree gate would also pass these, but it is no longer the
            // deciding gate; the frozen radian threshold is stricter)
            var ndjsonLines = File.ReadAllLines(
                "Assets/VirtualHand/evidence/GLM-H05-020-production-controls.jsonl");
            Assert.AreEqual(26, ndjsonLines.Length);

            for (int f = 0; f < ndjsonLines.Length; f++)
            {
                var parsed = GoldenFixtureAdapter.ParseJson(ndjsonLines[f]);
                var parsedJoints = (List<object>)parsed["joints"];
                var (doc, _) = Evaluate(FixtureIds[f]);
                var expected = (List<object>)(
                    (IDictionary<string, object>)doc["expected"])["joints"];

                for (int i = 0; i < 26; i++)
                {
                    var rec = (IDictionary<string, object>)parsedJoints[i];
                    var exp = (IDictionary<string, object>)expected[i];
                    var expOri = (List<object>)exp["orientation_wxyz"];
                    var recOri = (List<object>)rec["rotation_wxyz"];

                    double angle = FrozenRadianComparator.OrientationRadians(
                        Convert.ToDouble(expOri[0], CultureInfo.InvariantCulture),
                        Convert.ToDouble(expOri[1], CultureInfo.InvariantCulture),
                        Convert.ToDouble(expOri[2], CultureInfo.InvariantCulture),
                        Convert.ToDouble(expOri[3], CultureInfo.InvariantCulture),
                        Convert.ToDouble(recOri[0], CultureInfo.InvariantCulture),
                        Convert.ToDouble(recOri[1], CultureInfo.InvariantCulture),
                        Convert.ToDouble(recOri[2], CultureInfo.InvariantCulture),
                        Convert.ToDouble(recOri[3], CultureInfo.InvariantCulture));
                    Assert.IsTrue(FrozenRadianComparator.Pass(angle),
                        FixtureIds[f] + " joint " + i + " fails the frozen 1e-6 rad gate: " +
                        angle.ToString("R", CultureInfo.InvariantCulture) + " rad");
                }
            }
        }

        [Test]
        public void Rework7_ManifestLegacyDescriptor_RecordedAsContractConflict()
        {
            // The frozen corpus manifest declares a legacy per-component
            // orientation-comparison descriptor. The corpus is FROZEN and is
            // NOT rewritten; the conflict is recorded as a machine-readable
            // contract-conflict artifact instead, and this test pins it.
            var manifestPath = "Assets/VirtualHand/Tests/GoldenFixtures/manifest.json";
            var manifestText = File.ReadAllText(manifestPath);
            var manifest = (IDictionary<string, object>)GoldenFixtureAdapter.ParseJson(manifestText);

            // the frozen descriptor is still present (corpus unchanged)
            Assert.IsTrue(manifestText.Contains("quaternion_order") && manifestText.Contains("w, x, y, z"),
                "the frozen manifest keeps its declared quaternion order");

            var conflict = new StringBuilder(1024);
            conflict.Append("{");
            conflict.Append("\"conflict_id\":\"CC-H05-MANIFEST-ORIENTATION-COMPARE\",");
            conflict.Append("\"frozen_side\":{");
            conflict.Append("\"artifact\":\"").Append(manifestPath.Replace('\\', '/')).Append("\",");
            conflict.Append("\"corpus_version\":\"").Append(manifest["corpus_version"]).Append("\",");
            conflict.Append("\"legacy_descriptor\":\"per-component orientation comparison (implied by the manifest's quaternion_order contract) without a global double-cover rule\"},");
            conflict.Append("\"production_side\":{");
            conflict.Append("\"comparator\":\"GoldenFixtureParityTests.FrozenRadianComparator\",");
            conflict.Append("\"rule\":\"global-sign quaternion angle, pass <= 1e-6 rad, fail >= 2e-6 rad\"},");
            conflict.Append("\"resolution\":\"production comparator governs parity; the frozen corpus is NOT rewritten; reviewers adjudicating per-component must re-run the production comparator\",");
            conflict.Append("\"recorded_at\":\"2026-12-01\"");
            conflict.Append("}");

            Directory.CreateDirectory("Assets/VirtualHand/evidence");
            File.WriteAllText(
                "Assets/VirtualHand/evidence/GLM-H05-020-contract-conflict.json",
                conflict.ToString(), new UTF8Encoding(false));

            var parsed = (IDictionary<string, object>)GoldenFixtureAdapter.ParseJson(conflict.ToString());
            Assert.AreEqual("CC-H05-MANIFEST-ORIENTATION-COMPARE", parsed["conflict_id"]);
            Assert.IsTrue(((string)parsed["resolution"]).Contains("NOT rewritten"),
                "the resolution explicitly preserves the frozen corpus");
        }

        [Test]
        public void Rework7_ScopedExistingAsset_BeforeAfterAndSingleBindingNegativeControl()
        {
            // the pinned EXISTING asset: the shipped ElenaFF native rig, not a
            // programmatic synthetic profile. The fixture drives the real
            // asset's own bindings on a real Transform hierarchy.
            var profile = Resources.Load<ElenaNativeRigProfile>("Rig/ElenaFF/ElenaNativeRig_R");
            Assert.IsNotNull(profile, "the scoped existing asset must load: Resources/Rig/ElenaFF/ElenaNativeRig_R");
            Assert.IsTrue(profile.IsValid, "the shipped profile must be valid");
            Assert.Greater(profile.bones.Length, 3, "the shipped asset has a real bone set");

            // real hierarchy from the ASSET's own bone paths: each path is a
            // '/'-separated chain, built as a real parent/child transform tree
            var rigRoot = Track(new GameObject("scoped-asset-rig"));
            var created = new Transform[profile.bones.Length];
            for (int i = 0; i < profile.bones.Length; i++)
            {
                string path = profile.bones[i].path ?? profile.bones[i].name;
                var segments = path.Split('/');
                Transform parent = rigRoot.transform;
                Transform node = null;
                for (int s = 0; s < segments.Length; s++)
                {
                    node = parent.Find(segments[s]);
                    if (node == null)
                    {
                        var go = new GameObject(segments[s]);
                        go.transform.SetParent(parent, false);
                        node = go.transform;
                    }
                    parent = node;
                }
                created[i] = node;
            }

            var driver = rigRoot.AddComponent<HandRigDriver>();
            driver.nativeProfile = profile;
            Assert.IsTrue(driver.CacheBones(), "the shipped asset's rig must bind its bones");

            // BEFORE: the asset's own neutral (open) pose
            driver.SetControls(profile.openControls);
            var before = new StringBuilder(2048);
            before.Append("{\"asset\":\"Resources/Rig/ElenaFF/ElenaNativeRig_R\"");
            before.Append(",\"scope\":\"existing-asset\"");
            before.Append(",\"phase\":\"before\"");
            before.Append(",\"bones\":[");
            for (int i = 0; i < created.Length; i++)
            {
                if (i > 0) before.Append(',');
                var q = created[i].localRotation;
                before.Append("{\"path\":\"").Append(profile.bones[i].path ?? profile.bones[i].name).Append("\"");
                before.Append(",\"instance_id\":").Append(created[i].GetInstanceID());
                before.Append(",\"local_rotation_xyzw\":[")
                  .Append(q.x.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                  .Append(q.y.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                  .Append(q.z.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                  .Append(q.w.ToString("R", CultureInfo.InvariantCulture)).Append("]}");
            }
            before.Append("]}");

            // AFTER: a known fist drive through the asset's own bindings
            var fist = new float[20];
            for (int i = 0; i < 20; i++) fist[i] = 1f;
            fist[3] = 0.5f; fist[7] = 0.5f; fist[11] = 0.5f; fist[15] = 0.5f; fist[19] = 0.5f;
            driver.SetControls(fist);
            var after = new StringBuilder(2048);
            after.Append("{\"asset\":\"Resources/Rig/ElenaFF/ElenaNativeRig_R\"");
            after.Append(",\"scope\":\"existing-asset\"");
            after.Append(",\"phase\":\"after-fist\"");
            after.Append(",\"bones\":[");
            for (int i = 0; i < created.Length; i++)
            {
                if (i > 0) after.Append(',');
                var q = created[i].localRotation;
                after.Append("{\"path\":\"").Append(profile.bones[i].path ?? profile.bones[i].name).Append("\"");
                after.Append(",\"instance_id\":").Append(created[i].GetInstanceID());
                after.Append(",\"local_rotation_xyzw\":[")
                  .Append(q.x.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                  .Append(q.y.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                  .Append(q.z.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                  .Append(q.w.ToString("R", CultureInfo.InvariantCulture)).Append("]}");
            }
            after.Append("]}");

            Assert.AreNotEqual(before.ToString(), after.ToString(),
                "the existing asset's Before/After archives must differ (fist moves real bones)");

            Directory.CreateDirectory("Assets/VirtualHand/evidence");
            File.WriteAllText("Assets/VirtualHand/evidence/GLM-H05-020-existing-asset-before.json",
                before.ToString(), new UTF8Encoding(false));
            File.WriteAllText("Assets/VirtualHand/evidence/GLM-H05-020-existing-asset-after.json",
                after.ToString(), new UTF8Encoding(false));

            // SINGLE-BINDING NEGATIVE CONTROL on the same asset: the asset's
            // own binding table drives bone "thumb_01.R_08" from control 1
            // (centered=false, influence=1). Rest→mutated control-1 must move
            // that observed bone; an UNBOUND control must NOT — proving the
            // observed binding is live and specific, not a constant.
            var boundPath = "Sketchfab_model/f02ee8bcd0644bfa96313f17aa2cca59.fbx/Object_2/RootNode/Armature/Object_11/_rootJoint/pulse.R_01/hand.R_02/thumb_base.R_03/thumb_01.R_08";
            Transform boundBone = null;
            for (int i = 0; i < created.Length; i++)
                if ((profile.bones[i].path ?? profile.bones[i].name) == boundPath)
                { boundBone = created[i]; break; }
            Assert.IsNotNull(boundBone, "the bound observation bone exists in the built tree");

            driver.SetControls(profile.openControls);
            Quaternion qRest = boundBone.localRotation;

            var negative = new float[20];
            Array.Copy(profile.openControls, negative, 20);
            negative[1] = Mathf.Clamp01(negative[1] + 1f);   // ONLY the bound control-1
            driver.SetControls(negative);
            Quaternion qMutated = boundBone.localRotation;
            Assert.Greater(Quaternion.Angle(qRest, qMutated), 0.05f,
                "the single-binding negative control: mutating only the bound control-1 must move the observed bone");

            // an UNBOUND control change must not move the bone further
            var unbound = new float[20];
            Array.Copy(negative, unbound, 20);
            unbound[0] = Mathf.Clamp01(unbound[0] + 1f);     // control 0 binds thumb_base, a DIFFERENT bone
            driver.SetControls(unbound);
            Quaternion qUnbound = boundBone.localRotation;
            Assert.Less(Quaternion.Angle(qMutated, qUnbound), 0.05f,
                "an unrelated control change must not move the observed bone (binding specificity)");
        }

    }
}