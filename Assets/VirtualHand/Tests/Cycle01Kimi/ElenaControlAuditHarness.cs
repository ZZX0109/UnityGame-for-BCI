using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.Tests.Cycle01Kimi
{
    /// <summary>
    /// K12 audit fixture. Every sample comes from the imported Elena prefabs and
    /// the production HandRigDriver; no substitute hierarchy or FK solver is used.
    /// </summary>
    internal sealed class ElenaControlAuditHarness : IDisposable
    {
        internal const string PrefabFolder = "Assets/VirtualHand/Prefabs/ElenaFF/";
        internal const float ZeroToleranceDegrees = 0.03f;
        internal const float ActiveThresholdDegrees = 0.10f;
        internal const float EndpointToleranceMeters = 0.000001f;

        internal static readonly string[] ChannelNames =
        {
            "Thumb.CMC.flexion", "Thumb.MCP.flexion", "Thumb.IP.flexion", "Thumb.opposition",
            "Index.MCP.flexion", "Index.PIP.flexion", "Index.DIP.flexion", "Index.spread",
            "Middle.MCP.flexion", "Middle.PIP.flexion", "Middle.DIP.flexion", "Middle.spread",
            "Ring.MCP.flexion", "Ring.PIP.flexion", "Ring.DIP.flexion", "Ring.spread",
            "Little.MCP.flexion", "Little.PIP.flexion", "Little.DIP.flexion", "Little.spread"
        };

        internal static readonly string[] LevelNames = { "Low", "Mid", "High" };
        internal static readonly float[] LevelValues = { 0f, 0.5f, 1f };

        readonly List<Object> _extraObjects = new List<Object>();
        internal GameObject Root { get; }
        internal HandRigDriver Left { get; }
        internal HandRigDriver Right { get; }
        internal ElenaNativeRigProfile Profile { get; }
        internal Transform[] LeftBones { get; }
        internal Transform[] RightBones { get; private set; }

        internal ElenaControlAuditHarness()
        {
            try
            {
                Root = new GameObject("K12 real Elena control audit");
                Left = Load("ElenaHand_L", true);
                Right = Load("ElenaHand_R", false);
                Profile = Left.nativeProfile;
                Assert.That(Profile, Is.SameAs(Right.nativeProfile));
                Assert.That(Profile.IsValid, Is.True);
                Assert.That(Profile.bones.Length, Is.EqualTo(69));
                Left.transform.localPosition = Vector3.left * 0.25f;
                Right.transform.localPosition = Vector3.right * 0.25f;
                LeftBones = ResolveBones(Left);
                RightBones = ResolveBones(Right);
                Left.ResetControls();
                Right.ResetControls();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        HandRigDriver Load(string prefabName, bool mirrored)
        {
            string path = PrefabFolder + prefabName + ".prefab";
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(asset, Is.Not.Null, "Missing real imported asset: " + path);
            var instance = PrefabUtility.InstantiatePrefab(asset, Root.transform) as GameObject;
            Assert.That(instance, Is.Not.Null);
            instance.name = prefabName + " (K12 audit instance)";
            foreach (var animator in instance.GetComponentsInChildren<Animator>(true))
                animator.enabled = false;
            foreach (var animation in instance.GetComponentsInChildren<Animation>(true))
                animation.enabled = false;
            var driver = instance.GetComponentInChildren<HandRigDriver>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.IsMirrored, Is.EqualTo(mirrored));
            Assert.That(driver.CacheBones(), Is.True);
            Assert.That(driver.HasNativeProfileBindings, Is.True,
                "The audit must not fall back to a reconstructed or legacy rig.");
            return driver;
        }

        Transform[] ResolveBones(HandRigDriver driver)
        {
            return driver.nativeProfile.bones.Select(bone =>
            {
                Transform result = string.IsNullOrEmpty(bone.path) ? null : driver.transform.Find(bone.path);
                if (result == null)
                    result = driver.GetComponentsInChildren<Transform>(true)
                                   .SingleOrDefault(t => t.name == bone.name);
                Assert.That(result, Is.Not.Null, "Unresolved real Elena bone: " + bone.path);
                return result;
            }).ToArray();
        }

        internal HandRigDriver Driver(string side) => side == "left" ? Left : Right;
        internal Transform[] Bones(string side) => side == "left" ? LeftBones : RightBones;

        internal PoseSnapshot Apply(string side, float[] controls, string label)
        {
            var driver = Driver(side);
            Assert.That(controls, Has.Length.EqualTo(20));
            driver.SetControls(controls);
            return Capture(side, controls, label);
        }

        internal PoseSnapshot Capture(string side, float[] controls, string label)
        {
            var driver = Driver(side);
            var bones = Bones(side);
            var poses = new BonePose[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                Transform bone = bones[i];
                poses[i] = new BonePose
                {
                    localRotation = bone.localRotation,
                    worldRotation = bone.rotation,
                    localPosition = bone.localPosition,
                    worldPosition = bone.position,
                    rootLocalPosition = driver.transform.InverseTransformPoint(bone.position),
                    // Full rendered world directions (include negative-scale parity of the
                    // mirrored rig); Transform.rotation alone drops the parity flip.
                    worldAxisX = bone.TransformVector(Vector3.right).normalized,
                    worldAxisY = bone.TransformVector(Vector3.up).normalized,
                    worldAxisZ = bone.TransformVector(Vector3.forward).normalized
                };
            }
            return new PoseSnapshot
            {
                side = side,
                label = label,
                controls = (float[])controls.Clone(),
                bones = poses
            };
        }

        internal float[] Neutral()
        {
            var result = (float[])Profile.openControls.Clone();
            Assert.That(HandRigDriver.IsValidControlArray(result), Is.True);
            return result;
        }

        internal static float LocalDelta(PoseSnapshot reference, PoseSnapshot posed, int bone) =>
            Quaternion.Angle(reference.bones[bone].localRotation, posed.bones[bone].localRotation);

        internal static float WorldDelta(PoseSnapshot reference, PoseSnapshot posed, int bone) =>
            Quaternion.Angle(reference.bones[bone].worldRotation, posed.bones[bone].worldRotation);

        internal static float EndpointDelta(PoseSnapshot reference, PoseSnapshot posed, int bone) =>
            Vector3.Distance(reference.bones[bone].worldPosition, posed.bones[bone].worldPosition);

        internal int BoneIndex(string semanticName)
        {
            int index = Array.FindIndex(Profile.bones,
                bone => ElenaNativeRigProfile.MatchesBone(bone.name, semanticName));
            Assert.That(index, Is.GreaterThanOrEqualTo(0), "Missing semantic bone " + semanticName);
            return index;
        }

        internal int[] DirectBindings(int control)
        {
            var paths = new HashSet<string>(Profile.bindings.Where(b => b.control == control).Select(b => b.bonePath));
            return Enumerable.Range(0, Profile.bones.Length)
                             .Where(i => paths.Contains(Profile.bones[i].path)).ToArray();
        }

        internal bool AuthoredAlias(int candidate, int direct)
        {
            var a = Profile.bones[candidate];
            var b = Profile.bones[direct];
            return Quaternion.Angle(a.openLocal, b.openLocal) <= 0.01f &&
                   Quaternion.Angle(a.closedLocal, b.closedLocal) <= 0.01f;
        }

        internal static int FingerOfControl(int control) => control / 4;

        internal static int FingerOfBone(string name)
        {
            string value = name.ToLowerInvariant();
            if (value.StartsWith("thumb", StringComparison.Ordinal)) return 0;
            if (value.StartsWith("index", StringComparison.Ordinal)) return 1;
            if (value.StartsWith("middle", StringComparison.Ordinal)) return 2;
            if (value.StartsWith("ring", StringComparison.Ordinal)) return 3;
            if (value.StartsWith("pinky", StringComparison.Ordinal)) return 4;
            if (value.StartsWith("hand.r.001", StringComparison.Ordinal)) return -1;
            return -2;
        }

        internal string Association(int control, int bone)
        {
            int[] direct = DirectBindings(control);
            if (direct.Contains(bone)) return "direct-profile-binding";
            if (direct.Any(d => AuthoredAlias(bone, d))) return "authored-ctrl-skin-alias";
            string name = Profile.bones[bone].name;
            int finger = FingerOfBone(name);
            if (name.IndexOf("hand.R.001", StringComparison.OrdinalIgnoreCase) >= 0 &&
                (control == 4 || control == 8 || control == 12 || control == 16))
                return "driver-declared-shared-palm-flexion";
            if (name.IndexOf("_base", StringComparison.OrdinalIgnoreCase) >= 0 &&
                finger == FingerOfControl(control) && control % 4 == 0)
                return "driver-declared-metacarpal-mcp-coupling";
            if (direct.Any(d => IsDescendant(LeftBones[bone], LeftBones[d])))
                return "hierarchical-world-motion-only";
            return finger == FingerOfControl(control) ? "same-finger-unlisted" : "non-target-unlisted";
        }

        static bool IsDescendant(Transform candidate, Transform ancestor)
        {
            for (Transform current = candidate.parent; current != null; current = current.parent)
                if (current == ancestor) return true;
            return false;
        }

        internal bool DeclaredLocalAssociation(int control, int bone)
        {
            string category = Association(control, bone);
            return category == "direct-profile-binding" || category == "authored-ctrl-skin-alias" ||
                   category == "driver-declared-shared-palm-flexion" ||
                   category == "driver-declared-metacarpal-mcp-coupling";
        }

        internal ElenaNativeRigProfile CloneProfileWithSwappedPaths(string first, string second)
        {
            var clone = CloneProfile();
            clone.name = "K12 deliberately corrupted mapping";
            int a = BoneIndex(first);
            int b = BoneIndex(second);
            (clone.bones[a].path, clone.bones[b].path) = (clone.bones[b].path, clone.bones[a].path);
            return clone;
        }

        internal ElenaNativeRigProfile CloneProfile()
        {
            var clone = ScriptableObject.CreateInstance<ElenaNativeRigProfile>();
            clone.name = "K12 cloned native profile";
            clone.modelName = Profile.modelName;
            clone.license = Profile.license;
            clone.bones = Profile.bones.Select(b => new ElenaNativeRigProfile.NativeBone
            {
                path = b.path, name = b.name, openLocal = b.openLocal, closedLocal = b.closedLocal
            }).ToArray();
            clone.bindings = Profile.bindings.Select(b => new ElenaNativeRigProfile.ControlBinding
            {
                control = b.control, bonePath = b.bonePath, centered = b.centered, influence = b.influence
            }).ToArray();
            clone.openControls = (float[])Profile.openControls.Clone();
            clone.fistControls = (float[])Profile.fistControls.Clone();
            clone.pinchControls = (float[])Profile.pinchControls.Clone();
            clone.fingerSpheres = (ElenaNativeRigProfile.FingerSphere[])Profile.fingerSpheres.Clone();
            _extraObjects.Add(clone);
            return clone;
        }

        internal void RebindRight(ElenaNativeRigProfile profile)
        {
            Right.nativeProfile = profile;
            Assert.That(Right.CacheBones(), Is.True);
            Assert.That(Right.HasNativeProfileBindings, Is.True);
            RightBones = ResolveBones(Right);
            Right.ResetControls();
        }

        internal void RebindBoth(ElenaNativeRigProfile profile)
        {
            Left.nativeProfile = profile;
            Assert.That(Left.CacheBones(), Is.True);
            Assert.That(Left.HasNativeProfileBindings, Is.True);
            Left.ResetControls();
            RebindRight(profile);
        }

        internal static string OutputRoot
        {
            get
            {
                string configured = Environment.GetEnvironmentVariable("NEURALIFE_K12_AUDIT_DIR");
                string root = string.IsNullOrWhiteSpace(configured)
                    ? Path.Combine(Directory.GetParent(Application.dataPath).FullName, "cycle01-kimi")
                    : configured;
                Directory.CreateDirectory(root);
                return Path.GetFullPath(root);
            }
        }

        internal static string OutputPath(string filename) => Path.Combine(OutputRoot, filename);

        internal static string Csv(object value)
        {
            if (value == null) return "";
            string text = value is float f
                ? f.ToString("0.########", CultureInfo.InvariantCulture)
                : value is double d
                    ? d.ToString("0.########", CultureInfo.InvariantCulture)
                    : Convert.ToString(value, CultureInfo.InvariantCulture);
            return text.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0
                ? "\"" + text.Replace("\"", "\"\"") + "\""
                : text;
        }

        internal static void WriteCsv(string filename, IEnumerable<string> headers, IEnumerable<IEnumerable<object>> rows)
        {
            var lines = new List<string> { string.Join(",", headers.Select(Csv)) };
            lines.AddRange(rows.Select(row => string.Join(",", row.Select(Csv))));
            File.WriteAllText(OutputPath(filename), string.Join("\n", lines) + "\n");
        }

        public void Dispose()
        {
            if (Root != null) Object.DestroyImmediate(Root);
            foreach (var item in _extraObjects)
                if (item != null) Object.DestroyImmediate(item);
        }

        internal sealed class PoseSnapshot
        {
            internal string side;
            internal string label;
            internal float[] controls;
            internal BonePose[] bones;
        }

        internal struct BonePose
        {
            internal Quaternion localRotation;
            internal Quaternion worldRotation;
            internal Vector3 localPosition;
            internal Vector3 worldPosition;
            internal Vector3 rootLocalPosition;
            internal Vector3 worldAxisX;
            internal Vector3 worldAxisY;
            internal Vector3 worldAxisZ;
        }
    }
}
