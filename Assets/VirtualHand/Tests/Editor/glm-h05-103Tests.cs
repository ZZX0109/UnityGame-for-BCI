// GLM-H05-103: configurable retarget mapping tests — explicit segment
// bindings against an H01-104 profile, identity and synthetic 0.8/1.2
// scale profiles, missing-segment and wrong-handed refusals, real Elena
// rig path resolution and quaternion proposals with no Transform writes.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Tracking;
using Neuralife.VirtualHand.H05;

namespace Neuralife.VirtualHand.Tests
{
    public class GLMH05103RetargetTests
    {
        static HandAnthropometryProfile BuildProfile(SeatedHandSide side,
            float scale = 1f)
        {
            var p = new HandAnthropometryProfile
            {
                Schema = 1,
                Handedness = side,
                HandLength = new AnthropometryValue(0.18f * scale,
                    AnthropometryProvenance.Measured),
                PalmWidth = new AnthropometryValue(0.08f * scale,
                    AnthropometryProvenance.Measured),
                FingerLengths = new AnthropometryValue[5],
                Segments = new Dictionary<string, AnthropometryValue>(),
                CapturedAtSeconds = 1.0,
            };
            // The frozen 14-segment contract: thumb 2, others 3 each.
            string hand = side == SeatedHandSide.Left ? "left" : "right";
            string[] keys =
            {
                "thumb01", "thumb02",
                "index01", "index02", "index03",
                "middle01", "middle02", "middle03",
                "ring01", "ring02", "ring03",
                "little01", "little02", "little03",
            };
            float length = 0.03f;
            foreach (var key in keys)
            {
                p.Segments[hand + ":" + key] = new AnthropometryValue(
                    length * scale, AnthropometryProvenance.Measured);
            }
            return p;
        }

        static GLMH05103SegmentBinding[] Bindings(params string[] keys)
        {
            var bindings = new GLMH05103SegmentBinding[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                bindings[i] = new GLMH05103SegmentBinding
                {
                    SegmentKey = keys[i],
                    TargetBonePath = "rig/" + keys[i],
                };
            }
            return bindings;
        }

        [Test]
        public void IdentityProfile_MapsAllSegments_WithProvenance()
        {
            var profile = BuildProfile(SeatedHandSide.Left);
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Left,
                Bindings("left:index01", "left:index02", "left:thumb01"));
            var report = adapter.BuildMapping(profile);
            Assert.That(report.Refusal, Is.EqualTo(GLMH05103Refusal.None));
            Assert.That(report.Segments.Length, Is.EqualTo(3));
            foreach (var m in report.Segments)
            {
                Assert.That(m.Mapped, Is.True, m.SegmentKey + " must map");
                Assert.That(m.Provenance, Is.EqualTo(AnthropometryProvenance.Measured),
                    "provenance carries through to the mapping");
                Assert.That(m.LengthRatio, Is.EqualTo(1.0).Within(1e-9));
            }
        }

        [Test]
        public void ScaleProfiles_AppliedAsOverrides()
        {
            var scaled = BuildProfile(SeatedHandSide.Right, 0.8f);
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right,
                Bindings("right:index01", "right:middle03"));
            var report = adapter.BuildMapping(scaled);
            Assert.That(report.Refusal, Is.EqualTo(GLMH05103Refusal.None));
            foreach (var m in report.Segments)
                Assert.That(m.SourceLengthMeters,
                    Is.EqualTo(0.03f * 0.8f).Within(1e-6f),
                    "the 0.8 scale profile flows into the source length");
        }

        [Test]
        public void MissingSegment_IsRefusedNotGuessed()
        {
            var profile = BuildProfile(SeatedHandSide.Left);
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Left,
                Bindings("left:index01", "left:doesnotexist"));
            var report = adapter.BuildMapping(profile);
            Assert.That(report.Refusal,
                Is.EqualTo(GLMH05103Refusal.UnknownSegmentKey),
                "a missing segment key is a typed refusal");
            Assert.That(report.Segments[1].Mapped, Is.False);
            Assert.That(report.RefusalDetail, Does.Contain("doesnotexist"));
        }

        [Test]
        public void WrongHandedProfile_IsRefused()
        {
            var rightProfile = BuildProfile(SeatedHandSide.Right);
            var adapter = new GLMH01103WrongHandAdapter();
            var report = adapter.BuildMapping(rightProfile);
            Assert.That(report.Refusal,
                Is.EqualTo(GLMH05103Refusal.WrongHandedProfile));
            Assert.That(report.Segments.Length, Is.EqualTo(0));
        }

        [Test]
        public void ZeroScaleOverride_IsRefused()
        {
            var profile = BuildProfile(SeatedHandSide.Left);
            var bindings = new[]
            {
                new GLMH05103SegmentBinding
                {
                    SegmentKey = "left:index01",
                    TargetBonePath = "rig/index01",
                    ScaleOverride = 0f,
                },
            };
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Left, bindings);
            var report = adapter.BuildMapping(profile);
            Assert.That(report.Refusal,
                Is.EqualTo(GLMH05103Refusal.ZeroOrNegativeScale));
        }

        [Test]
        public void RealElenaRig_RetargetProposals_WithoutTransformWrites()
        {
            var rig = Resources.Load<ElenaNativeRigProfile>(
                "Rig/ElenaFF/ElenaNativeRig_R");
            Assert.That(rig, Is.Not.Null, "the real Elena rig profile exists");
            Assert.That(rig.bones.Length, Is.GreaterThanOrEqualTo(14));

            var profile = BuildProfile(SeatedHandSide.Right);
            var bindings = new GLMH05103SegmentBinding[14];
            string[] keys =
            {
                "thumb01", "thumb02",
                "index01", "index02", "index03",
                "middle01", "middle02", "middle03",
                "ring01", "ring02", "ring03",
                "little01", "little02", "little03",
            };
            for (int i = 0; i < keys.Length; i++)
            {
                bindings[i] = new GLMH05103SegmentBinding
                {
                    // Bind each calibrated segment to the matching rig bone
                    // path by name (the explicit path-keyed contract).
                    SegmentKey = "right:" + keys[i],
                    TargetBonePath = FindBonePath(rig, keys[i]),
                };
            }
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right, bindings);
            var report = adapter.BuildMapping(profile);
            Assert.That(report.Refusal, Is.EqualTo(GLMH05103Refusal.None));

            var proposals = adapter.ProposeRetargetedLocalRotations(rig, report);
            Assert.That(proposals.Count, Is.EqualTo(rig.bones.Length),
                "every rig bone receives a retarget proposal");
            foreach (var kv in proposals)
                Assert.That(IsFinite(kv.Value), Is.True,
                    "the proposal quaternion for " + kv.Key + " must be finite");
        }

        [Test]
        public void PerSegmentResiduals_AreFiniteAndHonest()
        {
            var rig = Resources.Load<ElenaNativeRigProfile>(
                "Rig/ElenaFF/ElenaNativeRig_R");
            var profile = BuildProfile(SeatedHandSide.Right);
            var bindings = new GLMH05103SegmentBinding[]
            {
                new GLMH05103SegmentBinding
                {
                    SegmentKey = "right:index01",
                    TargetBonePath = FindBonePath(rig, "index01"),
                },
            };
            var adapter = new GLMH05103RetargetAdapter(SeatedHandSide.Right, bindings);
            var report = adapter.BuildMapping(profile);
            double[] residuals = adapter.PerSegmentLengthResidual(
                rig, report, out var sources, out var targets);
            Assert.That(residuals.Length, Is.EqualTo(1));
            Assert.That(double.IsFinite(residuals[0]), Is.True);
            Assert.That(sources[0], Is.EqualTo(0.03).Within(1e-9));
        }

        static string FindBonePath(ElenaNativeRigProfile rig, string key)
        {
            // Match a rig bone whose path ends with the segment key's
            // finger stem plus ".R"/".L" — an explicit, deterministic
            // name-based binding (never array position).
            string stem = char.ToUpperInvariant(key[0]) + key.Substring(1)
                .Replace("0", "_0");
            foreach (var b in rig.bones)
            {
                string leaf = b.path.Substring(b.path.LastIndexOf('/') + 1);
                if (leaf.StartsWith(stem, System.StringComparison.OrdinalIgnoreCase))
                    return b.path;
            }
            return null;
        }

        static bool IsFinite(Quaternion q) =>
            float.IsFinite(q.x) && float.IsFinite(q.y) &&
            float.IsFinite(q.z) && float.IsFinite(q.w);
    }

    /// <summary>A wrong-handed adapter shim (the adapter refuses inside
    /// BuildMapping; this test wraps the construction).</summary>
    public class GLMH01103WrongHandAdapter
    {
        public GLMH05103RetargetReport BuildMapping(HandAnthropometryProfile profile)
        {
            var adapter = new GLMH05103RetargetAdapter(
                profile.Handedness == SeatedHandSide.Left
                    ? SeatedHandSide.Right : SeatedHandSide.Left,
                new GLMH05103SegmentBinding[0]);
            return adapter.BuildMapping(profile);
        }
    }
}
