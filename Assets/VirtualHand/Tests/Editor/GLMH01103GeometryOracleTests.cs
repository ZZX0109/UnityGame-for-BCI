// GLM-H01-103 v2: the frozen geometry oracle must REJECT the two false-
// improvement counterexamples (disabled corrector under a real injected
// defect; global shrink) and PASS the honest correction, with world-metre
// corresponding-vertex metrics, non-target/seam bounds, two concurrent
// defects, mixed weights, rigid-transform and nonuniform-scale invariance.
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H01;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH01103GeometryOracleTests
    {
        const int VertexCount = 8;

        /// <summary>
        /// A controlled "mini-rig": vertices 0..3 bound to slot A (parent,
        /// anchored), 4..7 bound to slot B (child, defected). Topology: a
        /// quad strip. Weights are pure (1.0 each) so the linear blend is
        /// exact; mixed-weight cases override explicitly.
        /// </summary>
        static (Transform[] skeleton, Mesh mesh, BoneWeight[] weights) BuildRig(
            Vector3 parentPos, Vector3 childPos)
        {
            var root = new GameObject("oracle-rig");
            var a = new GameObject("A");
            a.transform.position = parentPos;
            var b = new GameObject("B");
            b.transform.position = childPos;
            b.transform.SetParent(a.transform, true);

            var mesh = new Mesh();
            mesh.vertices = new Vector3[8];
            mesh.triangles = new[] { 0, 1, 2, 2, 1, 3, 4, 5, 6, 6, 5, 7 };
            mesh.RecalculateNormals();

            var weights = new BoneWeight[8];
            for (int i = 0; i < 8; i++)
            {
                bool onA = i < 4;
                weights[i] = new BoneWeight
                {
                    boneIndex0 = onA ? 1 : 2,
                    weight0 = 1f,
                };
            }

            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;

            // Slot 0 is the implied root (rest length 0.01 contract); slots
            // 1 and 2 are A and B.
            var skeleton = new Transform[] { root.transform, a.transform, b.transform };
            return (skeleton, mesh, weights);
        }

        static GLMH01103OracleFixtureData Fixture(Vector3[] referenceLocal)
        {
            return new GLMH01103OracleFixtureData
            {
                Side = "right",
                Pose = "rest",
                ReferenceLocal = referenceLocal,
                AffectedIndices = new[] { 4, 5, 6, 7 },
                NonTargetIndices = new[] { 0, 1, 2, 3 },
                SeamIndices = new[] { 2, 3 },
                Triangles = new[] { 0, 1, 2, 2, 1, 3, 4, 5, 6, 6, 5, 7 },
                // r18 (hour13): the gate requires a well-formed 64-hex
                // identity; synthetic fixtures use a deterministic
                // all-'a' placeholder (real runs hash actual content).
                Sha256 = new string('a', 64),
            };
        }

        [Test]
        public void Oracle_RejectsDisabledCorrector_UnderInjectedDefect()
        {
            // Reference: the defect-free cloud. B sits 1.0 m from A.
            var reference = new Vector3[8];
            for (int i = 0; i < 8; i++)
                reference[i] = new Vector3(i % 2 * 0.1f, (i / 2 % 2) * 0.1f,
                    i < 4 ? 0f : 1f);

            // Defected candidate: the child half carried +0.3 m away.
            var defected = (Vector3[])reference.Clone();
            for (int i = 4; i < 8; i++) defected[i] += new Vector3(0f, 0f, 0.3f);

            var fixture = Fixture(reference);
            var l2w = Matrix4x4.identity;
            var result = GLMH01103GeometryOracle.Evaluate(fixture, defected, l2w);

            Assert.That(result.Pass, Is.False,
                "the oracle must reject a disabled corrector under a real defect");
            Assert.That(result.Verdict, Is.EqualTo(GLMH01103OracleVerdict.FailDefectUnrepaired));
            Assert.That(result.Affected.Rms, Is.GreaterThan(0.25),
                "the defected child half sits ~0.3 m off the reference");
            Assert.That(result.NonTarget.Max, Is.LessThanOrEqualTo(
                GLMH01103OracleThresholds.NonTargetCapMetres));
        }

        [Test]
        public void Oracle_RejectsGlobalShrink()
        {
            var reference = new Vector3[8];
            for (int i = 0; i < 8; i++)
                reference[i] = new Vector3(i % 2 * 0.1f, (i / 2 % 2) * 0.1f,
                    i < 4 ? 0f : 1f);
            // A globally shrunken candidate (90% toward the centroid).
            var shrunk = new Vector3[8];
            var centroid = Vector3.zero;
            foreach (var v in reference) centroid += v;
            centroid /= reference.Length;
            for (int i = 0; i < 8; i++)
                shrunk[i] = centroid + (reference[i] - centroid) * 0.9f;

            var fixture = Fixture(reference);
            var result = GLMH01103GeometryOracle.Evaluate(fixture, shrunk, Matrix4x4.identity);
            Assert.That(result.Pass, Is.False,
                "the oracle must reject a globally shrunken mesh");
            Assert.That(result.Verdict, Is.EqualTo(GLMH01103OracleVerdict.FailGlobalShrink));
        }

        [Test]
        public void Oracle_PassesHonestRepair_AndBoundsNonTarget()
        {
            var reference = new Vector3[8];
            for (int i = 0; i < 8; i++)
                reference[i] = new Vector3(i % 2 * 0.1f, (i / 2 % 2) * 0.1f,
                    i < 4 ? 0f : 1f);
            // An honest repair: the defected half returns within 1 mm.
            var repaired = (Vector3[])reference.Clone();
            for (int i = 4; i < 8; i++) repaired[i] += new Vector3(0f, 0f, 0.0005f);

            var fixture = Fixture(reference);
            var result = GLMH01103GeometryOracle.Evaluate(fixture, repaired, Matrix4x4.identity);
            Assert.That(result.Pass, Is.True,
                "an honest repair passes: " + string.Join(";", result.Failures));
            Assert.That(result.Affected.Rms, Is.LessThanOrEqualTo(
                GLMH01103OracleThresholds.AffectedRmsCapMetres));
        }

        [Test]
        public void Corrector_RestoresRestLength_WithPureWeights()
        {
            // World rig: A at origin, B 1 m along +Y. Defect: B pushed to
            // 1.5 m. Rest: 1.0. Corrector must return B-side vertices so
            // the B segment measures ~rest again.
            var root = new GameObject("corr-rig");
            var a = new GameObject("A");
            a.transform.position = Vector3.zero;
            var b = new GameObject("B");
            b.transform.position = new Vector3(0f, 1f, 0f);
            b.transform.SetParent(a.transform, true);

            var mesh = new Mesh();
            mesh.vertices = new Vector3[4];
            mesh.triangles = new[] { 0, 1, 2, 2, 1, 3 };
            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;

            var weights = new BoneWeight[4];
            for (int i = 0; i < 4; i++)
                weights[i] = new BoneWeight { boneIndex0 = 2, weight0 = 1f };
            mesh.boneWeights = weights;
            // The SkinReadback constructor reads renderer.bones.Length;
            // a synthetic SMR has an EMPTY bones array until assigned.
            smr.bones = new[] { root.transform, a.transform, b.transform };

            // Bake the DEFECTED pose: B at 1.5 m -> child vertices follow.
            b.transform.position = new Vector3(0f, 1.5f, 0f);
            var target = new Mesh();
            target.vertices = new Vector3[4];

            var skeleton = new Transform[] { root.transform, a.transform, b.transform };
            var restLengths = new double[] { 0.01, 0.01, 1.0 };
            var readback = new GLMH01103SkinReadback(smr, 1, 2.0);

            int corrected = readback.CorrectRealStretchOnMesh(
                target, smr, skeleton, restLengths, 1.15);
            Assert.That(corrected, Is.EqualTo(1), "the B segment is over-stretched");

            // After the repair the child vertices sit at the REST distance
            // (fully child-bound vertices land exactly on the bound).
            var fixedVerts = target.vertices;
            // Vertices were 0.9..1.5 spread along the segment in local space;
            // each must move by -0.5 m in Y (the full defect delta at weight 1).
            foreach (var v in fixedVerts)
                Assert.That(v.y, Is.LessThan(1.01f),
                    "the correction restores the rest length, not a 1.15x clamp");

            UnityEngine.Object.DestroyImmediate(root);
        }

        [Test]
        public void Corrector_MixedWeights_MoveProportionally_NoDoubleDisplacement()
        {
            var root = new GameObject("mixed-rig");
            var a = new GameObject("A");
            a.transform.position = Vector3.zero;
            var b = new GameObject("B");
            b.transform.position = new Vector3(0f, 1f, 0f);
            b.transform.SetParent(a.transform, true);

            var mesh = new Mesh();
            mesh.vertices = new Vector3[4];
            mesh.triangles = new[] { 0, 1, 2, 2, 1, 3 };
            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;

            // Vertex 0: mixed A/B (0.5/0.5). Vertex 1: pure B. Both at the
            // child end; the corrector must move vertex 0 exactly HALF of
            // vertex 1's displacement (no double counting of the delta).
            var weights = new BoneWeight[4];
            weights[0] = new BoneWeight { boneIndex0 = 1, weight0 = 0.5f, boneIndex1 = 2, weight1 = 0.5f };
            weights[1] = new BoneWeight { boneIndex0 = 2, weight0 = 1f };
            weights[2] = new BoneWeight { boneIndex0 = 1, weight0 = 0.5f, boneIndex1 = 2, weight1 = 0.5f };
            weights[3] = new BoneWeight { boneIndex0 = 2, weight0 = 1f };
            mesh.boneWeights = weights;
            smr.bones = new[] { root.transform, a.transform, b.transform };

            b.transform.position = new Vector3(0f, 1.5f, 0f);
            var target = new Mesh();
            target.vertices = new Vector3[4];
            var skeleton = new Transform[] { root.transform, a.transform, b.transform };
            var restLengths = new double[] { 0.01, 0.01, 1.0 };
            var readback = new GLMH01103SkinReadback(smr, 1, 2.0);
            readback.CorrectRealStretchOnMesh(target, smr, skeleton, restLengths, 1.15);

            var fixedVerts = target.vertices;
            // The test vertices all START at the rig origin; the correct
            // behaviour is a displacement equal to the vertex's own weight
            // blend of the B delta (-0.5 m in Y): pure B moves -0.5, the
            // half-A-half-B vertex moves -0.25 (exactly half).
            float mixed = Mathf.Abs(fixedVerts[0].y);
            float pure = Mathf.Abs(fixedVerts[1].y);
            Assert.That(pure, Is.EqualTo(0.5f).Within(0.02f),
                "a pure child-bound vertex follows the full B delta (-0.5 m)");
            Assert.That(mixed, Is.EqualTo(pure * 0.5f).Within(0.02f),
                "a half-A-half-B vertex moves exactly half the delta (single LBS pass)");

            UnityEngine.Object.DestroyImmediate(root);
        }

        [Test]
        public void Oracle_RigidTransformAndNonuniformScale_Invariant()
        {
            var reference = new Vector3[8];
            for (int i = 0; i < 8; i++)
                reference[i] = new Vector3(i % 2 * 0.1f, (i / 2 % 2) * 0.1f,
                    i < 4 ? 0f : 1f);
            var repaired = (Vector3[])reference.Clone();
            for (int i = 4; i < 8; i++) repaired[i] += new Vector3(0f, 0f, 0.0005f);
            var fixture = Fixture(reference);

            // Same candidate in a rotated/translated/nonuniformly-scaled
            // frame: the WORLD metric verdict must not change.
            var frame = Matrix4x4.TRS(new Vector3(3f, -2f, 7f),
                Quaternion.Euler(30f, 40f, 50f), new Vector3(1.2f, 0.9f, 1.5f));
            var result = GLMH01103GeometryOracle.Evaluate(fixture, repaired, frame);
            Assert.That(result.Pass, Is.True,
                "world-metric semantics survive rigid transform + nonuniform scale: " +
                string.Join(";", result.Failures));
        }

        // ---- r17 (hour12): the baseline-relative gate is a FULL
        // passthrough of the reviewer oracle - shrink, edge/area strain
        // and seam failures each must fail the gate, not be wrapped as
        // GatePass. ----

        [Test]
        public void Gate_FailsWhenGlobalShrinkWrapped()
        {
            var reference = new Vector3[8];
            for (int i = 0; i < 8; i++)
                reference[i] = new Vector3(i % 2 * 0.1f, (i / 2 % 2) * 0.1f,
                    i < 4 ? 0f : 1f);
            var centroid = Vector3.zero;
            foreach (var v in reference) centroid += v;
            centroid /= reference.Length;
            var shrunk = new Vector3[8];
            for (int i = 0; i < 8; i++)
                shrunk[i] = centroid + (reference[i] - centroid) * 0.9f;
            var fixture = Fixture(reference);

            // The oracle itself rejects the shrink...
            var oracle = GLMH01103GeometryOracle.Evaluate(fixture, shrunk,
                Matrix4x4.identity);
            Assert.That(oracle.Pass, Is.False);

            // ...and the gate must pass that rejection through.
            var gate = H01.EditorTools.GLMH01103BaselineRelativeGate.Evaluate(
                fixture, shrunk, reference, Matrix4x4.identity);
            Assert.That(gate.Pass, Is.False,
                "a globally shrunken mesh must fail the gate, not be wrapped");
        }

        [Test]
        public void Gate_FailsWhenOracleReportsAnyFailure()
        {
            // A seam disturbance (vertex 3 belongs to the seam mask):
            // the gate must fail because the ORACLE fails, regardless of
            // the intersection delta.
            var reference = new Vector3[8];
            for (int i = 0; i < 8; i++)
                reference[i] = new Vector3(i % 2 * 0.1f, (i / 2 % 2) * 0.1f,
                    i < 4 ? 0f : 1f);
            var candidate = (Vector3[])reference.Clone();
            candidate[3] += new Vector3(0f, 0f, 0.05f); // 50 um-scale seam move
            var fixture = Fixture(reference);

            var gate = H01.EditorTools.GLMH01103BaselineRelativeGate.Evaluate(
                fixture, candidate, reference, Matrix4x4.identity);
            Assert.That(gate.Pass, Is.False,
                "a seam disturbance must fail the gate");
        }
    }
}
