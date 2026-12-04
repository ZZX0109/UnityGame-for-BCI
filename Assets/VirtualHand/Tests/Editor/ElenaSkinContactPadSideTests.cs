using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using System.Collections.Generic;
using System.Linq;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-101 rework 4 (backlog review): geometric pad/side
    /// refinement of the distal segment. A controlled synthetic five-chain
    /// rig (all chains resolve) with the index finger pointing +Y and the
    /// palm bone at -Z (volar side) places a single-weight vertex at known
    /// face positions and pins the four faces (tip / pad / distal_phalanx
    /// dorsal / side) plus the typed "unclassified" fallback.
    /// Geometry-derived only: without a baked snapshot no face
    /// classification happens (TryBuildRegionMap stays weight-pure).
    /// </summary>
    public class ElenaSkinContactPadSideTests
    {
        GameObject _rig;
        ElenaSkinContactSampler _sampler;
        SkinnedMeshRenderer _renderer;
        Transform _palm;

        [SetUp]
        public void SetUp()
        {
            _rig = new GameObject("rig");
            _sampler = _rig.AddComponent<ElenaSkinContactSampler>();
            _renderer = _rig.AddComponent<SkinnedMeshRenderer>();
            _sampler.skinRenderer = _renderer;
            _sampler.handDriver = _rig.AddComponent<HandRigDriver>();

            _palm = new GameObject("hand.R_02").transform;
            _palm.SetParent(_rig.transform);
            _palm.position = new Vector3(0f, 0.05f, -0.05f); // volar-ward of the finger
            _sampler.palmReference = _palm;

            // Five real-name chains (resolve requires every distal tip);
            // the INDEX chain is laid out pointing +Y from the origin, its
            // distal segment 2 cm long.
            string[] names = { "thumb", "index", "middle", "ring", "pinky" };
            var boneTable = new List<Transform> { _palm };
            for (int f = 0; f < 5; f++)
            {
                Transform prev = _rig.transform;
                for (int b = 0; b < 3; b++)
                {
                    var go = new GameObject(names[f] + "_0" + (b + 1)).transform;
                    go.SetParent(prev);
                    if (f == 1)
                        go.position = b == 0 ? Vector3.zero : new Vector3(0f, 0.02f * b, 0f);
                    boneTable.Add(go);
                    prev = go;
                }
                var end = new GameObject(names[f] + "_03.R_end").transform;
                end.SetParent(prev);
                if (f == 1)
                    end.position = new Vector3(0f, 0.06f, 0f); // index tip end: 2 cm distal segment
            }
            _renderer.bones = boneTable.ToArray();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_rig);
        }

        /// <summary>
        /// A mesh with one vertex per chain (weight to that chain's distal
        /// bone, parked at its joint) plus the CONTROLLED index vertex at
        /// index 0 of the vertex array.
        /// </summary>
        private Mesh ControlledMesh(Vector3 indexLocalPos)
        {
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                indexLocalPos, // vertex 0 = the controlled index-finger vertex
                new Vector3(0, 0, 0), // thumb distal joint
                new Vector3(0, 0, 0), // middle distal joint
                new Vector3(0, 0, 0), // ring distal joint
                new Vector3(0, 0, 0), // pinky distal joint
            };
            // Palm = bone 0; chain distals = bones 3,6,9,12,15.
            var w = new BoneWeight[5];
            w[0] = new BoneWeight { boneIndex0 = 6, weight0 = 1f };  // index_03
            w[1] = new BoneWeight { boneIndex0 = 3, weight0 = 1f };  // thumb_03
            w[2] = new BoneWeight { boneIndex0 = 9, weight0 = 1f };  // middle_03
            w[3] = new BoneWeight { boneIndex0 = 12, weight0 = 1f }; // ring_03
            w[4] = new BoneWeight { boneIndex0 = 15, weight0 = 1f }; // pinky_03
            mesh.boneWeights = w;
            // Identity bindposes: the baked vertex lands at bone position +
            // vertex offset — the controlled geometry the tests assert on.
            var bind = new Matrix4x4[16];
            for (int i = 0; i < bind.Length; i++) bind[i] = Matrix4x4.identity;
            mesh.bindposes = bind;
            mesh.RecalculateNormals();
            return mesh;
        }

        private ElenaSkinContactSampler.SkinContactCandidate ClassifyAt(Vector3 localPos)
        {
            _renderer.sharedMesh = ControlledMesh(localPos);
            Assert.IsTrue(_sampler.TryResolve(out var rr), "resolve failed: " + rr);
            Assert.IsTrue(_sampler.TryBuildRegionCandidates(
                out _, out _, out var candidates, out _, out var reason),
                "candidate build failed: " + reason);
            var c = candidates.First(x => x.VertexIndex == 0);
            return c;
        }

        [Test]
        public void DistalExtremity_IsTip()
        {
            // Baked world = local + index_03 origin (0,0.04,0): this vertex
            // lands at (0,0.058,0) = 90% along the (0,0.04)-(0,0.06)
            // segment, past the 70% longitudinal gate.
            var c = ClassifyAt(new Vector3(0f, 0.018f, 0f));
            Assert.AreEqual("tip", c.Region);
            Assert.AreEqual("classified", c.Status);
        }

        [Test]
        public void VolarFace_IsPad()
        {
            // Baked world (0,0.05,-0.003): mid-segment, palm-ward (-Z).
            var c = ClassifyAt(new Vector3(0f, 0.01f, -0.003f));
            Assert.AreEqual("pad", c.Region);
        }

        [Test]
        public void DorsalFace_IsDistalPhalanx()
        {
            // Baked world (0,0.05,0.003): mid-segment, dorsal (+Z).
            var c = ClassifyAt(new Vector3(0f, 0.01f, 0.003f));
            Assert.AreEqual("distal_phalanx", c.Region);
        }

        [Test]
        public void LateralBand_IsSide()
        {
            // Baked world (0.003,0.05,0): mid-segment, lateral (+X).
            var c = ClassifyAt(new Vector3(0.003f, 0.01f, 0f));
            Assert.AreEqual("side", c.Region);
        }

        [Test]
        public void OnAxisVertex_IsUnclassified()
        {
            // Baked world (0,0.05,0): mid-segment on the axis — no face.
            var c = ClassifyAt(new Vector3(0f, 0.01f, 0f));
            Assert.AreEqual("unclassified", c.Region);
            Assert.AreEqual("unclassified", c.Status);
        }

        [Test]
        public void WeightOnlyRegionMap_KeepsPureTipLabel()
        {
            // TryBuildRegionMap (no snapshot) stays weight-pure: distal -> tip.
            _renderer.sharedMesh = ControlledMesh(new Vector3(0f, 0.01f, -0.003f));
            Assert.IsTrue(_sampler.TryResolve(out var rr), "resolve failed: " + rr);
            Assert.IsTrue(_sampler.TryBuildRegionMap(out var perFinger, out var palm, out _));
            Assert.AreEqual(1, perFinger[1].Regions["tip"].Count,
                "weight-only classification keeps the tip label");
            Assert.IsFalse(perFinger[1].Regions.ContainsKey("pad"),
                "pad never appears without the geometric refinement");
        }
    }
}
