using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using System.Collections.Generic;
using System.IO;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H08-101 rework 2: anatomical contact regions from the REAL
    /// skinned mesh. A synthetic five-chain skinned rig with controlled
    /// bone weights proves the weight-derived region classification, palm
    /// routing, exclusion of foreign bones, and the byte-deterministic
    /// sidecar export. The REAL Elena prefabs are exercised separately by
    /// the export test.
    /// </summary>
    public class ElenaSkinContactRegionTests
    {
        GameObject _rig;
        ElenaSkinContactSampler _sampler;
        SkinnedMeshRenderer _renderer;
        Transform _palm;
        /// <summary>chainBones[f][b] = finger f's phalanx bone transform (b 0..2).</summary>
        Transform[][] _chains;
        List<Transform> _boneTable;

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
            _sampler.palmReference = _palm;

            // Five real-name chains (thumb..pinky × 01/02/03) + a .R_end tip.
            string[] names = { "thumb", "index", "middle", "ring", "pinky" };
            _chains = new Transform[5][];
            _boneTable = new List<Transform> { _palm };
            for (int f = 0; f < 5; f++)
            {
                _chains[f] = new Transform[3];
                Transform prev = _rig.transform;
                for (int b = 0; b < 3; b++)
                {
                    var go = new GameObject(names[f] + "_0" + (b + 1));
                    go.transform.SetParent(prev);
                    _chains[f][b] = go.transform;
                    _boneTable.Add(go.transform);
                    prev = go.transform;
                }
                var end = new GameObject(names[f] + "_03.R_end");
                end.transform.SetParent(prev);
            }
            _renderer.bones = _boneTable.ToArray();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_rig);
        }

        private Mesh BuildMesh(int[] chainAndPalm)
        {
            var mesh = new Mesh();
            var vertices = new Vector3[chainAndPalm.Length];
            var weights = new BoneWeight[chainAndPalm.Length];
            for (int i = 0; i < chainAndPalm.Length; i++)
            {
                vertices[i] = new Vector3(chainAndPalm[i] * 0.01f, 0f, 0f);
                weights[i].boneIndex0 = chainAndPalm[i];
                weights[i].weight0 = 1f;
            }
            mesh.vertices = vertices;
            mesh.boneWeights = weights;
            mesh.RecalculateNormals();
            return mesh;
        }

        /// <summary>
        /// Builds a mesh whose vertices cover: the palm bone (table index 0),
        /// all three phalanx bones of every finger chain (table indices
        /// 1..15), and one foreign arm bone appended last (table index 16).
        /// Every finger therefore has distal coverage and passes resolve.
        /// </summary>
        private Mesh FullCoverageMesh()
        {
            var indices = new List<int> { 0 };
            for (int f = 0; f < 5; f++)
            {
                indices.Add(1 + f * 3);
                indices.Add(2 + f * 3);
                indices.Add(3 + f * 3);
            }
            indices.Add(16); // foreign arm bone slot
            var foreign = new GameObject("arm_unrelated");
            foreign.transform.SetParent(_rig.transform);
            var table = new List<Transform>(_boneTable) { foreign.transform };
            _renderer.bones = table.ToArray();
            return BuildMesh(indices.ToArray());
        }

        [Test]
        public void Regions_FollowDominantRealSkinWeights()
        {
            _renderer.sharedMesh = FullCoverageMesh();
            Assert.IsTrue(_sampler.TryResolve(out var rr), "resolve failed: " + rr);
            Assert.IsTrue(_sampler.TryBuildRegionMap(out var perFinger, out var palm, out _));

            Assert.AreEqual(1, palm.Regions["palm"].Count, "the palm-weighted vertex");
            for (int f = 0; f < 5; f++)
            {
                Assert.AreEqual(1, perFinger[f].Regions["tip"].Count,
                    ((FingerContactFinger)f) + " distal chain -> tip");
                Assert.AreEqual(1, perFinger[f].Regions["middle_phalanx"].Count);
                Assert.AreEqual(1, perFinger[f].Regions["proximal_phalanx"].Count);
                Assert.IsFalse(perFinger[f].Regions.ContainsKey("pad"),
                    "pad/side are not weight-invented");
            }
        }

        [Test]
        public void Export_IsByteDeterministic_ForRepeatedGeneration()
        {
            _renderer.sharedMesh = FullCoverageMesh();
            Assert.IsTrue(_sampler.TryResolve(out var rr), "resolve failed: " + rr);
            Assert.IsTrue(_sampler.TryBuildRegionMap(out var perFinger, out var palm, out _));

            string json1 = _sampler.ExportRegionMapJson(FingerContactHand.Right, perFinger, palm);
            string json2 = _sampler.ExportRegionMapJson(FingerContactHand.Right, perFinger, palm);
            Assert.AreEqual(json1, json2, "same configuration must hash-identical regenerate");
            StringAssert.Contains("\"tip\": [", json1);
            StringAssert.Contains("\"hand\": \"right\"", json1);
        }

        [Test]
        public void PalmBone_RoutesToPalmMap_NotToFingerChains()
        {
            _renderer.sharedMesh = FullCoverageMesh();
            Assert.IsTrue(_sampler.TryResolve(out var rr), "resolve failed: " + rr);
            Assert.IsTrue(_sampler.TryBuildRegionMap(out var perFinger, out var palm, out _));

            Assert.AreEqual(1, palm.Regions["palm"].Count, "the palm-dominated vertex");
            Assert.AreEqual(3, perFinger[4].TotalCount,
                "the pinky chain splits 1/1/1 across phalanges");
            Assert.AreEqual(0, perFinger[0].Regions.ContainsKey("pad")
                ? perFinger[0].Regions["pad"].Count : 0,
                "no pad bucket appears without the geometry refinement");
        }

        [Test]
        public void UnresolvedSampler_WithoutSkinData_FailsTyped()
        {
            var bare = new GameObject("bare").AddComponent<ElenaSkinContactSampler>();
            try
            {
                Assert.IsFalse(bare.TryBuildRegionMap(out _, out _, out var reason));
                StringAssert.Contains("driver", reason.ToLowerInvariant());
            }
            finally
            {
                Object.DestroyImmediate(bare.gameObject);
            }
        }
    }
}
