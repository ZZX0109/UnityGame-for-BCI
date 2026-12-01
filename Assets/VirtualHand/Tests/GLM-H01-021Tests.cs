using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.Rig;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H01-021: rig admission validator tests. All injected topology,
    /// weight and mirror defects must be rejected with typed codes; the
    /// nominal rig must pass; bone-length drift must be exactly reported.
    /// </summary>
    public class GLM_H01_021Tests
    {
        private static RigBone Bone(string name, string parent, bool mirroredFromLeft = false,
            float length = 0.04f, float weightSum = 1f)
        {
            // mirrored-from-left bones declare a reflected (det=-1) frame by
            // flipping the Z axis; native left bones declare det=+1.
            var z = mirroredFromLeft ? new Vector3(0, 0, -1) : new Vector3(0, 0, 1);
            return new RigBone(name, parent,
                new Vector3(1, 0, 0), new Vector3(0, 1, 0), z,
                length, weightSum, mirroredFromLeft);
        }

        private static List<RigBone> NominalRig(bool mirroredFromLeft = false)
        {
            var rig = new List<RigBone>
            {
                Bone("Wrist", null, mirroredFromLeft, 0.05f),
                Bone("Palm", "Wrist", mirroredFromLeft),
            };
            string[][] chains =
            {
                new[] { "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", "ThumbTip" },
                new[] { "IndexMetacarpal", "IndexProximal", "IndexIntermediate", "IndexDistal", "IndexTip" },
                new[] { "MiddleMetacarpal", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", "MiddleTip" },
                new[] { "RingMetacarpal", "RingProximal", "RingIntermediate", "RingDistal", "RingTip" },
                new[] { "LittleMetacarpal", "LittleProximal", "LittleIntermediate", "LittleDistal", "LittleTip" },
            };
            foreach (var chain in chains)
            {
                rig.Add(Bone(chain[0], "Palm", mirroredFromLeft));
                for (int i = 1; i < chain.Length; i++)
                    rig.Add(Bone(chain[i], chain[i - 1], mirroredFromLeft));
            }
            return rig;
        }

        [Test]
        public void NominalRig_Passes()
        {
            foreach (var left in new[] { true, false })
            {
                var result = HandRigAdmissionValidator.Validate(NominalRig(left), left);
                Assert.IsTrue(result.Accepted, result.Code + " " + result.Detail);
            }
        }

        [Test]
        public void CountMismatch_Rejected()
        {
            var rig = NominalRig();
            rig.RemoveAt(0);
            var result = HandRigAdmissionValidator.Validate(rig, false);
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual("COUNT", result.Code);
        }

        [Test]
        public void Cycle_Rejected()
        {
            var rig = NominalRig();
            // a true parent cycle among reachable bones: Palm -> IndexMetacarpal,
            // IndexMetacarpal -> IndexProximal, IndexProximal -> Palm. Every edge
            // resolves (no orphans), so traversal must reach cycle detection.
            rig[1] = Bone("Palm", "IndexProximal");
            rig[6] = Bone("IndexMetacarpal", "Palm");
            rig[7] = Bone("IndexProximal", "IndexMetacarpal");
            var result = HandRigAdmissionValidator.Validate(rig, false);
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual("CYCLE", result.Code,
                "a closed parent cycle must be reported exactly as CYCLE");
            Assert.That(result.Detail, Does.Contain("cycle"));
        }

        [Test]
        public void NullVertexInfluenceArray_RejectedWithoutThrowing()
        {
            var rig = NominalRig();
            var influences = new (string, float)[][] { new[] { ("Wrist", 1.0f) }, null };
            Assert.DoesNotThrow(() =>
            {
                var result = HandRigAdmissionValidator.ValidateVertexInfluences(rig, influences);
                Assert.IsFalse(result.Accepted);
                Assert.AreEqual("VERTEX", result.Code);
                Assert.That(result.Detail, Does.Contain("null"));
            }, "a null per-vertex array must be a typed rejection, not an exception");
        }

        [Test]
        public void OrphanBone_Rejected()
        {
            var rig = NominalRig();
            rig[5] = Bone("ThumbTip", "NonexistentParent");
            var result = HandRigAdmissionValidator.Validate(rig, false);
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual("ORPHAN", result.Code);
        }

        [Test]
        public void NonNormalizedWeights_Rejected()
        {
            var rig = NominalRig();
            rig[1] = Bone("Palm", "Wrist", weightSum: 0.7f);
            var result = HandRigAdmissionValidator.Validate(rig, false);
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual("WEIGHTS", result.Code);
            Assert.That(result.Detail, Does.Contain("0.7"));
        }

        [Test]
        public void LeftRightSwap_Rejected()
        {
            // classic left-right swap: a right rig whose mirrored-from-left
            // bones declare an UNREFLECTED det=+1 frame (the left rig's axes
            // copied verbatim). The MIRROR gate is a determinant proof.
            var rig = NominalRig(mirroredFromLeft: true);
            for (int i = 0; i < rig.Count; i++)
                rig[i] = new RigBone(rig[i].Name, rig[i].Parent,
                    new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1),
                    rig[i].BoneLength, rig[i].SkinWeightSum, mirroredFromLeft: true);
            var result = HandRigAdmissionValidator.Validate(rig, isLeft: false);
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual("MIRROR", result.Code);
            Assert.That(result.Detail, Does.Contain("determinant"));
        }

        [Test]
        public void NonFiniteBoneData_Refused()
        {
            var rig = NominalRig();
            rig[1] = Bone("Palm", "Wrist", length: float.NaN);
            Assert.AreEqual("NON_FINITE",
                HandRigAdmissionValidator.Validate(rig, false).Code);

            var rig2 = NominalRig();
            rig2[1] = Bone("Palm", "Wrist", weightSum: float.PositiveInfinity);
            Assert.AreEqual("NON_FINITE",
                HandRigAdmissionValidator.Validate(rig2, false).Code);
        }

        [Test]
        public void VertexInfluences_NominalPass_DefectsRefused()
        {
            var rig = NominalRig();
            var influences = new[]
            {
                new[] { ("Wrist", 0.6f), ("Palm", 0.4f) },
                new[] { ("Palm", 1.0f) },
            };
            var ok = HandRigAdmissionValidator.ValidateVertexInfluences(rig, influences);
            Assert.IsTrue(ok.Accepted, ok.Detail);

            var unknown = new[]
            {
                new[] { ("NotABone", 1.0f) },
            };
            Assert.AreEqual("VERTEX",
                HandRigAdmissionValidator.ValidateVertexInfluences(rig, unknown).Code);

            var unnormalized = new[]
            {
                new[] { ("Wrist", 0.6f), ("Palm", 0.7f) },
            };
            Assert.AreEqual("VERTEX",
                HandRigAdmissionValidator.ValidateVertexInfluences(rig, unnormalized).Code);
        }

        [Test]
        public void ZeroLengthBone_Rejected()
        {
            var rig = NominalRig();
            rig[2] = Bone("ThumbMetacarpal", "Palm", length: 0f);
            var result = HandRigAdmissionValidator.Validate(rig, false);
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual("ZERO_BONE", result.Code);
        }

        [Test]
        public void ReflectionMismatch_AxisCheck()
        {
            // a mirrored bone whose axes are not orthonormal is rejected by
            // the axis gate regardless of handedness
            var rig = NominalRig(mirroredFromLeft: true);
            rig[2] = new RigBone("ThumbMetacarpal", "Palm",
                new Vector3(2, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1),
                0.04f, 1f, mirroredFromLeft: true);
            var result = HandRigAdmissionValidator.Validate(rig, isLeft: true);
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual("AXIS", result.Code);
        }

        [Test]
        public void BoneLengthDrift_ExactReporting()
        {
            var reference = NominalRig();
            var drifted = NominalRig();
            drifted[1] = Bone("Palm", "Wrist", length: 0.04f + 0.0125f);

            var ok = HandRigAdmissionValidator.CheckBoneLengthDrift(drifted, reference, 0.05f);
            Assert.IsTrue(ok.Accepted, "drift 0.0125 within tolerance 0.05");

            var bad = HandRigAdmissionValidator.CheckBoneLengthDrift(drifted, reference, 0.01f);
            Assert.IsFalse(bad.Accepted);
            Assert.AreEqual("DRIFT", bad.Code);
            Assert.AreEqual("Palm", bad.Bone);
            Assert.That(bad.Detail, Does.Contain("0.0125"));
        }

        [Test]
        public void DuplicateName_Rejected()
        {
            var rig = NominalRig();
            rig[2] = Bone("Wrist", "Wrist");
            var result = HandRigAdmissionValidator.Validate(rig, false);
            Assert.IsFalse(result.Accepted);
            Assert.AreEqual("NAME", result.Code);
        }
    }
}
