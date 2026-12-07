// Task-owned H05-104 tests: the interactive fingertip-target lab.
// Synthetic straight-chain fixtures for the lab semantics (target
// set/move/clear, per-finger independence, refusal propagation, mode
// preservation) plus the real scene-builder build for the merged baseline.
using System;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.Tests
{
    public class FingertipTargetLabTests
    {
        static readonly string[] Fingers =
            { "thumb", "index", "middle", "ring", "pinky" };

        static ElenaNativeRigProfile StraightProfile()
        {
            var profile = ScriptableObject.CreateInstance<ElenaNativeRigProfile>();
            var bones = new System.Collections.Generic.List<ElenaNativeRigProfile.NativeBone>();
            foreach (var finger in Fingers)
            {
                for (int k = 1; k <= 3; k++)
                {
                    string parent = k == 1 ? "root" : $"root/{finger}_0{k - 1}.R";
                    bones.Add(new ElenaNativeRigProfile.NativeBone
                    {
                        path = $"{parent}/{finger}_0{k}.R",
                        name = $"{finger}_0{k}.R",
                    });
                }
            }
            profile.bones = bones.ToArray();
            return profile;
        }

        static GameObject StraightRig()
        {
            var root = new GameObject("root");
            foreach (var finger in Fingers)
            {
                Transform parent = root.transform;
                for (int k = 1; k <= 3; k++)
                {
                    var bone = new GameObject($"{finger}_0{k}.R");
                    bone.transform.SetParent(parent, false);
                    bone.transform.localPosition = k == 1
                        ? Vector3.zero
                        : new Vector3(0.1f, 0f, 0f);
                    parent = bone.transform;
                }
                var end = new GameObject($"{finger}_03.R_end");
                end.transform.SetParent(parent, false);
                end.transform.localPosition = new Vector3(0.1f, 0f, 0f);
            }
            return root;
        }

        FingertipIkPoseProvider StraightProvider(out GameObject rig)
        {
            rig = StraightRig();
            return FingertipIkPoseProvider.BuildFromProfile(
                StraightProfile(), rig.transform, "R", null);
        }

        [Test]
        public void Provider_UsesEndMarkerAsTipAndAddsDistalFlexionDof()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                Assert.That(provider.TipBindPosition(1).x,
                    Is.EqualTo(0.3f).Within(1e-6f),
                    "the true tip includes the *_03.R_end offset");
                Assert.That(provider.DofCount, Is.EqualTo(15),
                    "the five terminal joints each contribute a distal flexion DOF");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void SetTarget_Reaches_AndResidualIsReported()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                var result = lab.SetTarget(1, new Vector3(0.15f, 0.08f, 0f));
                Assert.That(result, Is.Not.Null);
                Assert.That(result.AllReached, Is.True,
                    "a mid-reach target is reached");
                Assert.That(lab.LastStatuses.Count, Is.EqualTo(1));
                Assert.That(lastStatus(lab).ResidualM, Is.LessThan(1e-3f));
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void SetTarget_NonFinite_IsRefused()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                Assert.Throws<ArgumentException>(() => lab.SetTarget(1,
                    new Vector3(float.NaN, 0f, 0f)));
                Assert.That(lab.Targets.Count, Is.EqualTo(0),
                    "a refused target is not stored");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void ClearTarget_OtherFingersKeepTheirResults()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                lab.SetTarget(1, new Vector3(0.15f, 0.08f, 0f));
                lab.SetTarget(2, new Vector3(0.15f, -0.08f, 0f));
                Assert.That(lab.Targets.Count, Is.EqualTo(2));

                lab.ClearTarget(1);
                Assert.That(lab.Targets.ContainsKey(1), Is.False);
                Assert.That(lab.Targets.ContainsKey(2), Is.True,
                    "clearing one digit does not clear unrelated fingers");
                Assert.That(lab.LastResult, Is.Not.Null,
                    "the remaining finger re-solves");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void Solve_PreservesUntargetedChannelsFromCurrentDriverPose()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var current = new float[20];
                for (int i = 0; i < current.Length; i++)
                    current[i] = 0.2f + 0.01f * i;
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame,
                    () => current);

                lab.SetTarget(1, new Vector3(0.15f, 0.08f, 0f));

                float[] proposal = lab.LastResult.Controls;
                Assert.That(proposal[0], Is.EqualTo(current[0]).Within(1e-6f),
                    "untargeted thumb flexion is preserved");
                Assert.That(proposal[3], Is.EqualTo(current[3]).Within(1e-6f),
                    "untargeted thumb opposition is preserved");
                Assert.That(proposal[8], Is.EqualTo(current[8]).Within(1e-6f),
                    "untargeted middle finger flexion is preserved");
                Assert.That(proposal[11], Is.EqualTo(current[11]).Within(1e-6f),
                    "untargeted middle finger spread is preserved");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void SolveWithoutCurrentPose_UsesNeutralOpenControlFrame()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var result = provider.SolveTargets(new[]
                {
                    new FingertipIkTarget
                    {
                        Digit = 1,
                        Position = new Vector3(0.15f, 0.08f, 0f),
                    },
                }, null);

                float[] proposal = result.Controls;
                Assert.That(proposal[0], Is.EqualTo(0f).Within(1e-6f));
                Assert.That(proposal[3], Is.EqualTo(0.5f).Within(1e-6f));
                Assert.That(proposal[8], Is.EqualTo(0f).Within(1e-6f));
                Assert.That(proposal[11], Is.EqualTo(0.5f).Within(1e-6f));
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void ClearAll_LabContributesNothing()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                lab.SetTarget(1, new Vector3(0.15f, 0.08f, 0f));
                lab.ClearAll();
                Assert.That(lab.LastResult, Is.Null,
                    "with no targets the lab must not emit an all-zero proposal");
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void UnreachableTarget_IsReportedNotShownAsReached()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                var lab = new FingertipTargetLab(provider, "R", provider.SolverFrame);
                lab.SetTarget(1, new Vector3(5f, 5f, 5f));
                Assert.That(lab.LastStatuses[0].Refusal,
                    Is.EqualTo(FingertipIkRefusal.UnreachableTarget));
                Assert.That(lab.LastStatuses[0].Reached, Is.False);
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        [Test]
        public void InvalidSide_IsRefused()
        {
            var provider = StraightProvider(out var rig);
            try
            {
                Assert.Throws<ArgumentException>(
                    () => new FingertipTargetLab(provider, "X", null));
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        static FingertipTargetStatus lastStatus(FingertipTargetLab lab) =>
            lab.LastStatuses[lab.LastStatuses.Count - 1];
    }
}
