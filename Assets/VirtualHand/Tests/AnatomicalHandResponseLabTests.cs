using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Tests
{
    public sealed class AnatomicalHandResponseLabTests
    {
        static readonly int[] Triangle = { 0, 1, 2 };

        [Test]
        public void CompareMeshPoints_ReportsVertexMotionAndBoundaryStrain()
        {
            Vector3[] rest =
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
            };
            Vector3[] posed =
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1.1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
            };

            var result = AnatomicalHandResponseLab.CompareMeshPoints(rest, posed, Triangle);

            Assert.That(result.Valid, Is.True, result.Failure);
            Assert.That(result.OpenBoundaryEdgeCount, Is.EqualTo(3));
            Assert.That(result.OpenBoundaryVertexCount, Is.EqualTo(3));
            Assert.That(result.DisplacementMaxM, Is.EqualTo(0.1f).Within(1e-5f));
            Assert.That(result.EdgeStrainAbsMax, Is.EqualTo(0.1f).Within(1e-4f));
            Assert.That(result.AreaStrainAbsMax, Is.EqualTo(0.1f).Within(1e-4f));
            Assert.That(result.BoundaryEdgeStrainAbsMax, Is.EqualTo(result.EdgeStrainAbsMax).Within(1e-6f));
        }

        [Test]
        public void CompareMeshPoints_RigidTranslationDoesNotInventEdgeOrAreaStrain()
        {
            Vector3[] rest =
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
            };
            Vector3 shift = new Vector3(0.1f, -0.2f, 0.3f);
            Vector3[] moved = { rest[0] + shift, rest[1] + shift, rest[2] + shift };

            var result = AnatomicalHandResponseLab.CompareMeshPoints(rest, moved, Triangle);

            Assert.That(result.Valid, Is.True, result.Failure);
            Assert.That(result.DisplacementRmsM, Is.EqualTo(shift.magnitude).Within(1e-5f));
            Assert.That(result.EdgeStrainAbsMax, Is.LessThan(1e-6f));
            Assert.That(result.AreaStrainAbsMax, Is.LessThan(1e-6f));
        }

        [TestCase(2)]
        [TestCase(3)]
        public void CompareMeshPoints_RejectsMismatchedOrOutOfRangeTopology(int badIndex)
        {
            Vector3[] points =
            {
                Vector3.zero,
                Vector3.right,
                Vector3.up,
            };
            int[] triangles = badIndex == 2 ? new[] { 0, 1, 0, 2 } : new[] { 0, 1, 3 };

            var result = AnatomicalHandResponseLab.CompareMeshPoints(points, points, triangles);

            Assert.That(result.Valid, Is.False);
            Assert.That(result.Failure, Is.Not.Empty);
        }
    }
}
