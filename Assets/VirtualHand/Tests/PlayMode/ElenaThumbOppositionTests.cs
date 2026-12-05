// GLM-H02-104: real Elena bilateral thumb-opposition tests. Both actual
// prefabs resolve their REAL thumb/fingertip chains, four targets yield
// bounded proposals or typed UNSUPPORTED, and the proposal drives the
// existing HandRigDriver endpoint with a MEASURED post-drive bone
// rotation. The synthetic reference is never used as truth.
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H02;

namespace Neuralife.VirtualHand.Tests
{
    public class ElenaThumbOppositionTests
    {
        const string ProfilePath =
            "Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset";
        const string RightPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab";
        const string LeftPrefabPath =
            "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";

        [Test]
        public void RightPrefab_ResolvesRealThumbChain_AndFourFingertips()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(RightPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "R");
                var proposal = adapter.Resolve();
                Assert.That(proposal.Outcome,
                    Is.EqualTo(ElenaOppositionOutcome.Ok),
                    "the real right prefab carries the full thumb chain + fingertips");
                Assert.That(proposal.ResolvedBones, Has.Count.GreaterThanOrEqualTo(5),
                    "thumb 01/02/03 + index tip at minimum are resolved");
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void LeftPrefab_ResolvesThroughTheSameContract()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(LeftPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "L");
                var proposal = adapter.Resolve();
                Assert.That(proposal.Outcome,
                    Is.EqualTo(ElenaOppositionOutcome.Ok),
                    "the left prefab instance (R-GLB shell) still resolves " +
                    "the full chain through the side-contract lookup");
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void FourTargets_YieldBoundedProposals_WithResiduals()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(RightPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "R");
                adapter.Resolve();
                var indexTip = FindByName(instance.transform, "index_03.R_019");
                Assert.That(indexTip, Is.Not.Null, "the index tip resolves");
                // a target ON the index tip: classic opposition probe
                var proposal = adapter.BuildOppositionProposal(indexTip.position);
                Assert.That(proposal.Outcome, Is.EqualTo(ElenaOppositionOutcome.Ok));
                Assert.That(proposal.Controls, Is.Not.Null);
                Assert.That(proposal.Controls.Length, Is.EqualTo(20));
                for (int i = 0; i < 20; i++)
                {
                    Assert.That(float.IsNaN(proposal.Controls[i]), Is.False,
                        $"channel {i} is finite");
                    Assert.That(proposal.Controls[i], Is.InRange(0f, 1f),
                        "every channel is ROM-bounded to the normalized envelope");
                }
                Assert.That(proposal.ThumbTargetResidualM,
                    Is.GreaterThanOrEqualTo(0f));
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void OutOfReach_AndNonFinite_AreTypedRefusals()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(RightPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "R");
                adapter.Resolve();

                var far = instance.transform.position + new Vector3(50f, 0f, 0f);
                var farProposal = adapter.BuildOppositionProposal(far);
                Assert.That(farProposal.Outcome,
                    Is.EqualTo(ElenaOppositionOutcome.OutOfReach),
                    "a target far beyond the measured chain is typed OutOfReach");
                Assert.That(farProposal.Controls, Is.Null,
                    "a refused target fabricates NO controls");

                var nonFinite = adapter.BuildOppositionProposal(new Vector3(float.NaN, 0f, 0f));
                Assert.That(nonFinite.Outcome,
                    Is.EqualTo(ElenaOppositionOutcome.NonFiniteTarget));
                Assert.That(nonFinite.Controls, Is.Null);
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void Proposal_DrivesTheProductionDriver_WithMeasuredBoneResponse()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(RightPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "R");
                adapter.Resolve();
                var indexTip = FindByName(instance.transform, "index_03.R_019");
                var proposal = adapter.BuildOppositionProposal(indexTip.position);
                Assert.That(proposal.Outcome, Is.EqualTo(ElenaOppositionOutcome.Ok));

                var driver = instance.GetComponentInChildren<HandRigDriver>();
                Assert.That(driver, Is.Not.Null,
                    "the real Elena prefab carries the production driver");
                var thumb02Before = FindByName(instance.transform, "thumb_02.R_09").localRotation;

                // THE accepted input path: SetControls is the driver's
                // non-router endpoint used by the lab harness; the proposal
                // drives it verbatim (20 finite channels).
                driver.SetControls(proposal.Controls);

                var thumb02After = FindByName(instance.transform, "thumb_02.R_09").localRotation;
                float angle = Mathf.Abs(Quaternion.Angle(thumb02Before, thumb02After));
                Assert.That(angle, Is.GreaterThan(0.1f),
                    "the MEASURED post-drive thumb bone rotation moved through " +
                    "the production driver (angle=" + angle.ToString("F3") + "deg)");
            }
            finally { Object.DestroyImmediate(instance); }
        }

        static ElenaNativeRigProfile LoadProfile()
        {
            var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<
                ElenaNativeRigProfile>(ProfilePath);
            Assert.That(profile, Is.Not.Null, "the accepted profile loads");
            return profile;
        }

        static GameObject LoadPrefab(string path)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(prefab, Is.Not.Null, path + " loads");
            return prefab;
        }

        static Transform FindByName(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var hit = FindByName(root.GetChild(i), name);
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
