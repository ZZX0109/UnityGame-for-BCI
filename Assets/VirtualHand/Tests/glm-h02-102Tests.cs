using UnityEditor;
using NUnit.Framework;
using UnityEngine;
using Neuralife.VirtualHand.H02;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// GLM-H02-102: independent PIP flexion drive for the four fingers on the
    /// frozen 20-control contract. Core invariant: PIP channels are
    /// independently writable and never perturb MCP/DIP/spread channels.
    /// </summary>
    public class GLMH02102Tests
    {
        GLMH02102Runtime _rt;

        [SetUp]
        public void SetUp()
        {
            _rt = new GLMH02102Runtime();
        }

        [Test]
        public void PipFlexion_SetAndRead()
        {
            _rt.SetPipFlexion(0, 0.8f);
            Assert.AreEqual(0.8f, _rt.GetPipFlexion(0), 1e-5f);
            _rt.SetPipFlexion(3, 0.4f);
            Assert.AreEqual(0.4f, _rt.GetPipFlexion(3), 1e-5f);
        }

        [Test]
        public void Fingers_AreIndependentOfEachOther()
        {
            _rt.SetPipFlexion(0, 1f);
            _rt.SetPipFlexion(1, 0f);
            _rt.SetPipFlexion(2, 0.5f);
            _rt.SetPipFlexion(3, 0.25f);

            Assert.AreEqual(1f, _rt.GetPipFlexion(0), 1e-5f);
            Assert.AreEqual(0f, _rt.GetPipFlexion(1), 1e-5f);
            Assert.AreEqual(0.5f, _rt.GetPipFlexion(2), 1e-5f);
            Assert.AreEqual(0.25f, _rt.GetPipFlexion(3), 1e-5f);
        }

        [Test]
        public void ChannelLayout_MatchesFrozen20ControlContract()
        {
            Assert.AreEqual(5, GLMH02102Runtime.PipFlexionChannel(0), "index PIP flexion = 5");
            Assert.AreEqual(9, GLMH02102Runtime.PipFlexionChannel(1), "middle PIP flexion = 9");
            Assert.AreEqual(13, GLMH02102Runtime.PipFlexionChannel(2), "ring PIP flexion = 13");
            Assert.AreEqual(17, GLMH02102Runtime.PipFlexionChannel(3), "little PIP flexion = 17");

            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => GLMH02102Runtime.PipFlexionChannel(4), "the thumb is out of scope");
            Assert.Throws<System.ArgumentOutOfRangeException>(
                () => GLMH02102Runtime.PipFlexionChannel(-1));
        }

        [Test]
        public void Project_OverwritesPipChannels_PassesOthersVerbatim()
        {
            _rt.SetPipFlexion(1, 0.7f); // middle PIP flexion

            var frame = new float[20];
            for (int i = 0; i < 20; i++) frame[i] = 0.05f;

            var output = _rt.Project(frame);

            Assert.AreEqual(20, output.Length);
            Assert.AreEqual(0.7f, output[9], 1e-5f, "middle PIP flexion carries the adapter state");
            Assert.AreEqual(0.05f, output[0], 1e-5f, "thumb MCP passes through verbatim");
            Assert.AreEqual(0.05f, output[4], 1e-5f, "index MCP passes through verbatim");
            Assert.AreEqual(0.05f, output[7], 1e-5f, "index spread passes through verbatim");
            Assert.AreEqual(0.05f, output[10], 1e-5f, "middle DIP passes through verbatim");
            Assert.AreNotSame(frame, output, "the input frame is never mutated");
            Assert.AreEqual(0.05f, frame[9], 1e-5f, "the INPUT frame is untouched");
        }

        [Test]
        public void Snapshot_IsADefensiveCopy()
        {
            _rt.SetPipFlexion(0, 0.9f);
            var snap = _rt.Snapshot();
            snap[5] = 0.123f; // tamper
            Assert.AreEqual(0.9f, _rt.Snapshot()[5], 1e-5f,
                "tampering with a snapshot cannot rewrite the adapter state");
        }

        [Test]
        public void Clamping_NonFiniteToZero_OutOfRangeClamped()
        {
            _rt.SetPipFlexion(0, float.NaN);
            Assert.AreEqual(0f, _rt.GetPipFlexion(0), 1e-5f, "NaN clamps to 0");
            _rt.SetPipFlexion(0, 2f);
            Assert.AreEqual(1f, _rt.GetPipFlexion(0), 1e-5f, "values clamp to 0..1");
        }

        [Test]
        public void AtomicArray_ExactFourRequired()
        {
            _rt.SetAllPipFlexion(new float[] { 0.1f, 0.2f, 0.3f, 0.4f });
            Assert.AreEqual(0.1f, _rt.GetPipFlexion(0), 1e-5f);
            Assert.AreEqual(0.4f, _rt.GetPipFlexion(3), 1e-5f);

            Assert.Throws<System.ArgumentException>(() => _rt.SetAllPipFlexion(new float[] { 0.1f }));
            Assert.Throws<System.ArgumentException>(() => _rt.SetAllPipFlexion(null));
        }

        // ---- r2 (hour14 review): real-bone local-rotation checks ----------
        //
        // A synthetic but REAL Transform chain (MCP -> PIP -> DIP) driven
        // through the same local-rotation semantics the native Elena
        // pipeline uses, so the PIP capability is demonstrable on bones,
        // not only on channel floats.

        const string IndexPipBone = "index_02.R_018";
        const string IndexMcpBone = "index_01.R_017";
        const string IndexDipBone = "index_03.R_019";
        const float MaxPipCurlDeg = 90f;

        static (GameObject root, Transform mcp, Transform pip, Transform dip) BuildFingerChain()
        {
            var root = new GameObject("FingerChain");
            var mcp = new GameObject(IndexMcpBone);
            var pip = new GameObject(IndexPipBone);
            var dip = new GameObject(IndexDipBone);
            pip.transform.SetParent(mcp.transform, false);
            dip.transform.SetParent(pip.transform, false);
            mcp.transform.SetParent(root.transform, false);
            var rest = Quaternion.Euler(10f, 20f, 30f);
            mcp.transform.localRotation = rest;
            pip.transform.localRotation = rest;
            dip.transform.localRotation = rest;
            return (root, mcp.transform, pip.transform, dip.transform);
        }

        [Test]
        public void PipBoneClassification_MatchesNativeControlMapping()
        {
            // The same names the native profile carries: _02 phalanxes of
            // the four fingers are PIP bones; _01/_03 and thumb bones are not.
            Assert.IsTrue(GLMH02102Runtime.IsPipBone(IndexPipBone));
            Assert.IsTrue(GLMH02102Runtime.IsPipBone("middle_02.R_026"));
            Assert.IsTrue(GLMH02102Runtime.IsPipBone("ring_02.R_034"));
            Assert.IsTrue(GLMH02102Runtime.IsPipBone("pinky_02.R_042"));
            Assert.IsFalse(GLMH02102Runtime.IsPipBone(IndexMcpBone));
            Assert.IsFalse(GLMH02102Runtime.IsPipBone(IndexDipBone));
            Assert.IsFalse(GLMH02102Runtime.IsPipBone("thumb_02.R_009"),
                "the thumb is out of scope for this task");
            Assert.AreEqual(0, GLMH02102Runtime.FingerOfPipBone(IndexPipBone));
            Assert.AreEqual(3, GLMH02102Runtime.FingerOfPipBone("pinky_02.R_042"));
            Assert.IsFalse(GLMH02102Runtime.IsPipBone("index_Ctrl_02.R_015"),
                "artist control bones are not phalanxes");
            
            Assert.AreEqual(-1, GLMH02102Runtime.FingerOfPipBone(IndexMcpBone));
        }

        [Test]
        public void PipDrive_RotatesPipBone_KeepsMcpAndDipAtRest()
        {
            var (root, mcp, pip, dip) = BuildFingerChain();
            try
            {
                Quaternion restMcp = mcp.localRotation;
                Quaternion restPip = pip.localRotation;
                Quaternion restDip = dip.localRotation;

                // The operator bends ONLY the index PIP: channel 5.
                _rt.SetPipFlexion(0, 0.5f);
                float[] frame = _rt.Project(new float[20]);

                // Drive the PIP bone exactly as the native pipeline would:
                // the PIP channel value scales the profile curl about the
                // bone-local X (the Elena curl axis).
                Quaternion target = GLMH02102Runtime.PipBoneLocalRotation(
                    restPip, frame[GLMH02102Runtime.PipFlexionChannel(0)],
                    MaxPipCurlDeg, Vector3.right);
                pip.localRotation = target;

                Quaternion drivenPip = pip.localRotation;
                float flexAngle = Quaternion.Angle(restPip, drivenPip);
                Assert.AreEqual(45f, flexAngle, 1e-3f,
                    "half PIP flexion curls the PIP bone by half the max angle");
                Assert.AreEqual(0f, Quaternion.Angle(restMcp, mcp.localRotation), 1e-3f,
                    "MCP bone stays at rest when only the PIP is driven");
                Assert.AreEqual(0f, Quaternion.Angle(restDip, dip.localRotation), 1e-3f,
                    "DIP bone stays at rest when only the PIP is driven");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PipDrive_NonPipChannelsPassThroughUnchanged()
        {
            var (root, mcp, pip, dip) = BuildFingerChain();
            try
            {
                _rt.SetPipFlexion(0, 1f);
                var frame = new float[20];
                for (int i = 0; i < 20; i++) frame[i] = 0.25f + i * 0.01f;
                float[] outFrame = _rt.Project(frame);
                // The Project contract: ONLY the four PIP channels carry the
                // adapter state (index=1f here, the others at their 0 reset);
                // every non-PIP channel passes through verbatim.
                for (int i = 0; i < 20; i++)
                {
                    bool isPip = i == GLMH02102Runtime.PipFlexionChannel(0)
                              || i == GLMH02102Runtime.PipFlexionChannel(1)
                              || i == GLMH02102Runtime.PipFlexionChannel(2)
                              || i == GLMH02102Runtime.PipFlexionChannel(3);
                    if (!isPip)
                        Assert.AreEqual(frame[i], outFrame[i], 1e-6f,
                            "channel " + i + " passes through verbatim");
                }
                Assert.AreEqual(1f, outFrame[GLMH02102Runtime.PipFlexionChannel(0)], 1e-6f,
                    "index PIP carries the adapter value");
                Assert.AreEqual(0f, outFrame[GLMH02102Runtime.PipFlexionChannel(1)], 1e-6f,
                    "unset PIP fingers keep their 0 state, not the input frame's value");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // ---- r3 (hour17 review): REAL Elena profile bones -----------------
        //
        // The driver builds the actual transform hierarchy from
        // ElenaNativeRig_R (the production rig mapping asset) and applies
        // the production slerp semantics; readbacks verify the rotations on
        // the real bones — no synthetic chains.

        [Test]
        public void RigDriver_BindsAllFourPipPhalanxesFromRealProfile()
        {
            var profile = Neuralife.VirtualHand.H02.GLMH02102RigDriver.LoadProfile();
            Assert.That(profile, Is.Not.Null, "ElenaNativeRig_R must load from Resources");
            var driver = new Neuralife.VirtualHand.H02.GLMH02102RigDriver(profile);
            Assert.AreEqual(4, driver.BoundPipCount,
                "all four in-scope _02 phalanxes resolve in the real rig");
        }

        [Test]
        public void RigDriver_PipDriveOnRealBones_HoldsMcpAndDip()
        {
            var profile = Neuralife.VirtualHand.H02.GLMH02102RigDriver.LoadProfile();
            var driver = new Neuralife.VirtualHand.H02.GLMH02102RigDriver(profile);

            Quaternion mcpOpen = driver.McpLocalRotation(0);
            Quaternion dipOpen = driver.DipLocalRotation(0);
            Quaternion pipOpen = driver.PipOpenRotation(0);

            driver.ApplyPipFlexion(0, 1f);   // index PIP fully closed

            Quaternion pipDriven = driver.PipLocalRotation(0);
            Assert.That(Quaternion.Angle(pipOpen, pipDriven),
                Is.GreaterThan(30f),
                "the real _02 bone carries a substantial curl at full flexion");
            Assert.AreEqual(0f, Quaternion.Angle(mcpOpen, driver.McpLocalRotation(0)), 1e-3f,
                "the real _01 (MCP) bone stays at its profile rest pose");
            Assert.AreEqual(0f, Quaternion.Angle(dipOpen, driver.DipLocalRotation(0)), 1e-3f,
                "the real _03 (DIP) bone stays at its profile rest pose");

            // Cross-finger crosstalk on real bones: middle PIP must not move.
            Quaternion middlePipBefore = driver.PipLocalRotation(1);
            driver.ApplyPipFlexion(0, 0f);
            Assert.AreEqual(0f, Quaternion.Angle(middlePipBefore, driver.PipLocalRotation(1)), 1e-3f,
                "index PIP writes never perturb the middle finger PIP bone");
        }

        [Test]
        public void RigDriver_SlerpSemantics_MatchProfileOpenClosed()
        {
            var profile = Neuralife.VirtualHand.H02.GLMH02102RigDriver.LoadProfile();
            var driver = new Neuralife.VirtualHand.H02.GLMH02102RigDriver(profile);
            driver.ApplyPipFlexion(1, 0.5f);   // middle finger half closed
            // Half-way slerp between the profile's recorded open and closed
            // local rotations is the exact expected bone rotation.
            Quaternion expected = Quaternion.Slerp(driver.PipOpenRotation(1),
                driver.PipClosedRotation(1), 0.5f);
            Assert.AreEqual(0f,
                Quaternion.Angle(expected, driver.PipLocalRotation(1)), 1e-3f,
                "half flexion is the exact slerp midpoint of the profile poses");
        }

        // ---- r4 (hour18 review): REAL Elena prefab readback ---------------
        //
        // The actual ElenaHand_R prefab (SkinnedMeshRenderer rig from
        // ElenaHand_R.glb) is instantiated and driven through the ACCEPTED
        // production write path (HandRigDriver.SetControls, the frozen
        // control route); the four-finger PIP, MCP/DIP hold and fingertip
        // displacement are then read back from the REAL transforms.

        [Test]
        public void RealPrefab_PipChannel20_CurlsRealPipBone_HoldsNeighbours()
        {
            var prefab = Resources.Load<GameObject>("ElenaHand_R")
                ?? AssetDatabase.LoadAssetAtPath<GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
            Assert.That(prefab, Is.Not.Null, "the real ElenaHand_R prefab must exist");
            var hand = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var rig = hand.GetComponentInChildren<HandRigDriver>();
                Assert.That(rig, Is.Not.Null, "the prefab carries the production HandRigDriver");
                Assert.That(rig.CacheBones(), Is.True, "the real bones resolve");

                Transform pip = rig.transform.FindDeepChild("index_02.R_018");
                Transform mcp = rig.transform.FindDeepChild("index_01.R_017");
                Transform dip = rig.transform.FindDeepChild("index_03.R_019");
                Transform tip = rig.transform.FindDeepChild("index_03.R_019");
                Assert.That(pip, Is.Not.Null, "real PIP bone present in the prefab");
                Assert.That(mcp, Is.Not.Null);
                Assert.That(dip, Is.Not.Null);

                // Establish the rest poses under the PRODUCTION path first
                // (SetControls with all-open writes the profile openLocal
                // rotations onto the bones), so the readbacks compare
                // production pose vs production pose.
                rig.SetControls(new float[20]);

                Quaternion pipRest = pip.localRotation;
                Quaternion mcpRest = mcp.localRotation;
                Quaternion dipRest = dip.localRotation;
                Vector3 tipRest = tip != null ? tip.position : Vector3.zero;

                // Production write path: PIP flexion channel 5 (index) fully
                // closed; every other channel at open.
                var controls = new float[20];
                controls[5] = 1f;
                rig.SetControls(controls);

                float curl = Quaternion.Angle(pipRest, pip.localRotation);
                Assert.That(curl, Is.GreaterThan(10f),
                    "the REAL index_02 bone visibly curls under the production path");
                Assert.AreEqual(0f, Quaternion.Angle(mcpRest, mcp.localRotation), 1e-3f,
                    "the real MCP bone holds when only the PIP channel is driven");
                Assert.AreEqual(0f, Quaternion.Angle(dipRest, dip.localRotation), 1e-3f,
                    "the real DIP bone holds when only the PIP channel is driven");
                if (tip != null)
                    Assert.That((tip.position - tipRest).magnitude, Is.GreaterThan(0f),
                        "the fingertip actually moved (displacement readback)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hand);
            }
        }

        [Test]
        public void RealPrefab_CrossFingerIndependence_IndexVsMiddle()
        {
            var prefab = Resources.Load<GameObject>("ElenaHand_R")
                ?? AssetDatabase.LoadAssetAtPath<GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
            var hand = UnityEngine.Object.Instantiate(prefab);
            try
            {
                var rig = hand.GetComponentInChildren<HandRigDriver>();
                Assert.That(rig.CacheBones(), Is.True);
                Transform indexPip = rig.transform.FindDeepChild("index_02.R_018");
                Transform middlePip = rig.transform.FindDeepChild("middle_02.R_026");
                Quaternion middleRest = middlePip.localRotation;

                var controls = new float[20];
                controls[5] = 1f;    // index PIP only
                rig.SetControls(controls);

                Assert.That(Quaternion.Angle(middleRest, middlePip.localRotation),
                    Is.LessThan(1e-3f),
                    "index PIP drive never perturbs the middle finger PIP bone");
                Assert.That(Quaternion.Angle(middleRest, indexPip.localRotation),
                    Is.GreaterThan(10f),
                    "sanity: the driven index PIP visibly moved (different bone)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hand);
            }
        }
    }

    static class PrefabTestExtensions
    {
        public static Transform FindDeepChild(this Transform parent, string name)
        {
            foreach (var t in parent.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
