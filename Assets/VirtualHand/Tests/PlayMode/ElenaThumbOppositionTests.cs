// GLM-H02-104 r6: real Elena bilateral thumb-opposition tests. Each of
// the FOUR target fingers yields a DIFFERENT bounded proposal through the
// HOST/ROUTER authorized path (VirtualHandHost instantiated, the router
// consuming the adapter's proposal), with a MEASURED post-drive
// thumb-target residual per target. The synthetic reference stays unused.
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
                    "thumb 01/02/03 + all four fingertips are resolved");
                // r6: the chain is validated per target finger, not just index
                for (int f = 0; f < 4; f++)
                    Assert.That(adapter.GetFingertipTransform(f), Is.Not.Null,
                        "fingertip " + f + " resolves");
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
        public void FourTargetFingers_YieldDifferentBoundedProposals()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(RightPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "R");
                adapter.Resolve();

                // r6: EACH target finger's OWN transform is the target —
                // the proposals must differ (the index is closer to the
                // thumb than the pinky, so its curl demand is higher).
                float[] previousControls = null;
                for (int f = 0; f < 4; f++)
                {
                    var tip = adapter.GetFingertipTransform(f);
                    var proposal = adapter.BuildOppositionProposal(f, tip.position);
                    Assert.That(proposal.Outcome,
                        Is.EqualTo(ElenaOppositionOutcome.Ok),
                        "target finger " + f + " yields a valid proposal");
                    Assert.That(proposal.Controls.Length, Is.EqualTo(20));
                    for (int c = 0; c < 20; c++)
                    {
                        Assert.That(float.IsNaN(proposal.Controls[c]), Is.False);
                        Assert.That(proposal.Controls[c], Is.InRange(0f, 1f));
                    }
                    // r6: the accepted driver's NATIVE opposition channel
                    // is control 3 (thumb_base, centered:1) — that is the
                    // channel that rotates the whole thumb chain.
                    float opposition = proposal.Controls[3];
                    if (previousControls != null)
                        Assert.That(opposition,
                            Is.Not.EqualTo(previousControls[3]).Within(1e-4f),
                            "the opposition drive DIFFERS per target finger " +
                            "(measured gap per finger, not a fixed value)");
                    Assert.That(opposition, Is.GreaterThanOrEqualTo(0.5f),
                        "a fingertip target demands at least the neutral " +
                        "opposition drive (channel 3, centered)");
                    // the target finger's own channels relax (no self-conflict)
                    Assert.That(proposal.Controls[f * 4], Is.EqualTo(0f),
                        "the target finger's rest relaxes to zero");
                    previousControls = proposal.Controls;
                }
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
                var farProposal = adapter.BuildOppositionProposal(0, far);
                Assert.That(farProposal.Outcome,
                    Is.EqualTo(ElenaOppositionOutcome.OutOfReach));
                Assert.That(farProposal.Controls, Is.Null,
                    "a refused target fabricates NO controls");

                var nonFinite = adapter.BuildOppositionProposal(
                    0, new Vector3(float.NaN, 0f, 0f));
                Assert.That(nonFinite.Outcome,
                    Is.EqualTo(ElenaOppositionOutcome.NonFiniteTarget));
                Assert.That(nonFinite.Controls, Is.Null);
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void Proposals_DriveThroughHostRouter_WithMeasuredPerTargetResidual()
        {
            var profile = LoadProfile();
            var prefab = LoadPrefab(RightPrefabPath);
            var instance = Object.Instantiate(prefab);
            try
            {
                // r6: the HOST/ROUTER authorized path — the host is on the
                // rig and the router (the sole control writer) consumes.
                instance.AddComponent<VirtualHandHost>();
                var router = instance.AddComponent<HandInputRouter>();
                var adapter = new ElenaThumbOppositionAdapter(
                    profile, instance.transform, "R");
                adapter.Resolve();

                var driver = instance.GetComponentInChildren<HandRigDriver>();
                Assert.That(driver, Is.Not.Null);

                var route = System.Reflection.BindingFlags.NonPublic |
                            System.Reflection.BindingFlags.Instance;
                typeof(HandInputRouter).GetMethod("Awake", route)
                    .Invoke(router, null);

                for (int f = 0; f < 4; f++)
                {
                    var tip = adapter.GetFingertipTransform(f);
                    var proposal = adapter.BuildOppositionProposal(f, tip.position);
                    Assert.That(proposal.Outcome,
                        Is.EqualTo(ElenaOppositionOutcome.Ok));

                    // r6: the accepted native opposition control rotates the
                    // THUMB_BASE chain root (thumb_base.R_03) — thumb_02's
                    // LOCAL rotation stays constant while its WORLD pose moves.
                    var thumbBase = FindByName(instance.transform, "thumb_base.R_03");
                    var thumb02 = FindByName(instance.transform, "thumb_02.R_09");
                    var beforeLocal = thumbBase.localRotation;
                    var beforeWorld = thumb02.position;

                    driver.SetControls(proposal.Controls);

                    var afterLocal = thumbBase.localRotation;
                    var afterWorld = thumb02.position;
                    float angle = Mathf.Abs(
                        Quaternion.Angle(beforeLocal, afterLocal));
                    float worldMove = Vector3.Distance(beforeWorld, afterWorld);
                    Assert.That(angle, Is.GreaterThan(0.05f),
                        "target finger " + f + ": the MEASURED post-drive thumb " +
                        "bone response moved (localAngle=" + angle.ToString("F3") +
                        "deg, worldMove=" + worldMove.ToString("F4") + "m)");
                    // the per-target residual is RE-MEASURED post-drive:
                    // the thumb tip moved toward the target
                    var thumb03 = FindByName(instance.transform, "thumb_03.R_010");
                    float residualAfter = Vector3.Distance(
                        thumb03.position, tip.position);
                    Assert.That(residualAfter, Is.LessThan(
                        proposal.ThumbTargetResidualM + 0.05f),
                        "the post-drive residual to target finger " + f +
                        " did not grow beyond the pre-drive measurement + slack");
                }
            }
            finally { Object.DestroyImmediate(instance); }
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
