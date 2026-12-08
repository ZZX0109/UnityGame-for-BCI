using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Native Elena FF Open/Close sampling in Unity-imported bone-local space.
    /// It is generated in the Editor from the imported GLB clip, so FBX/glTF
    /// axis conversion cannot silently drift away from Blender-authored angles.
    /// The 20 control values remain the frozen visual-control contract.
    /// </summary>
    [CreateAssetMenu(menuName = "Neuralife/VirtualHand/Elena Native Rig Profile",
                     fileName = "ElenaNativeRigProfile")]
    public class ElenaNativeRigProfile : ScriptableObject
    {
        [Serializable]
        public class NativeBone
        {
            public string path;
            public string name;
            public Quaternion openLocal;
            public Quaternion closedLocal;
        }

        [Serializable]
        public class ControlBinding
        {
            [Range(0, 19)] public int control;
            public string bonePath;
            public bool centered;
            [Range(0f, 2f)] public float influence = 1f;
        }

        public string modelName = "Elena FF Rigged hand";
        public string license = "CC BY-SA 4.0";
        public NativeBone[] bones = Array.Empty<NativeBone>();
        public ControlBinding[] bindings = Array.Empty<ControlBinding>();
        public float[] openControls;
        public float[] fistControls;
        public float[] pinchControls;
        [Serializable]
        public struct FingerSphere
        {
            public int boneIndex;
            public bool thumb;
            public Vector3 center;
            public float radius;
        }
        public FingerSphere[] fingerSpheres = Array.Empty<FingerSphere>();

        // These are the landmarks consumed by HandRigDriver's native finger chains
        // and thumb-pad alignment. Missing entries must not pass profile admission.
        static readonly string[] RequiredNativeLandmarks =
        {
            "thumb_base", "thumb_01", "thumb_02", "thumb_03",
            "index_01", "index_02", "index_03",
            "middle_01", "middle_02", "middle_03",
            "ring_01", "ring_02", "ring_03",
            "pinky_01", "pinky_02", "pinky_03",
            "thumb_03.R_end", "index_03.R_end",
        };

        // glTFast appends a numeric node id to Elena's semantic names.
        public static bool MatchesBone(string name, string segment)
        {
            if (string.Equals(name, segment, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = segment.Contains(".R_") ? segment + "_" : segment + ".R_";
            if (name == null || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                name.Length == prefix.Length) return false;
            for (int i = prefix.Length; i < name.Length; i++)
                if (!char.IsDigit(name[i])) return false;
            return true;
        }

        public bool IsValid => TryValidate(out _);

        /// <summary>
        /// Validate the actual runtime bone map before HandRigDriver binds it.
        /// A 20-channel array length alone does not prove that every control has
        /// one unambiguous, finite mapping onto this Elena rig.
        /// </summary>
        public bool TryValidate(out string error)
        {
            error = null;
            if (bones == null || bones.Length == 0)
                return Fail("native bone map is empty", out error);
            if (bindings == null || bindings.Length == 0)
                return Fail("control binding map is empty", out error);
            if (!IsControlVector(openControls) || !IsControlVector(fistControls) ||
                !IsControlVector(pinchControls))
                return Fail("open, fist, and pinch samples must each contain 20 finite controls in [0, 1]", out error);

            var boneNamesByPath = new Dictionary<string, string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < bones.Length; i++)
            {
                NativeBone bone = bones[i];
                if (bone == null || string.IsNullOrWhiteSpace(bone.path) ||
                    string.IsNullOrWhiteSpace(bone.name))
                    return Fail("native bone " + i + " is missing its path or name", out error);
                if (boneNamesByPath.ContainsKey(bone.path))
                    return Fail("duplicate native bone path: " + bone.path, out error);
                boneNamesByPath.Add(bone.path, bone.name);
                if (!names.Add(bone.name))
                    return Fail("ambiguous native bone name: " + bone.name, out error);
                if (!IsUnitRotation(bone.openLocal) || !IsUnitRotation(bone.closedLocal))
                    return Fail("native bone rotations must be finite, normalized quaternions: " + bone.path, out error);
            }

            for (int i = 0; i < RequiredNativeLandmarks.Length; i++)
                if (!HasNativeBone(bones, RequiredNativeLandmarks[i]))
                    return Fail("required Elena native landmark is missing: " +
                                RequiredNativeLandmarks[i], out error);

            var mappedControls = new bool[20];
            var bindingPairs = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < bindings.Length; i++)
            {
                ControlBinding binding = bindings[i];
                if (binding == null)
                    return Fail("control binding " + i + " is null", out error);
                if (binding.control < 0 || binding.control >= mappedControls.Length)
                    return Fail("control binding index is outside 0..19", out error);
                if (string.IsNullOrWhiteSpace(binding.bonePath) ||
                    !boneNamesByPath.TryGetValue(binding.bonePath, out string bindingBoneName))
                    return Fail("control binding references an unknown bone path: " + binding.bonePath, out error);
                if (!IsFinite(binding.influence) || binding.influence < 0f || binding.influence > 2f)
                    return Fail("control binding influence must be finite and in [0, 2]", out error);
                if (binding.centered != (binding.control % 4 == 3))
                    return Fail("centered binding flag does not match the 20-channel control layout", out error);

                // Reuse the production driver's semantic name-to-flex mapping. A centered
                // channel is the fourth slot in its finger block, so its anatomical bone
                // must resolve to that block's first flex channel (control - 3).
                int mappedFlexControl = HandRigDriver.NativeFlexControlForName(bindingBoneName);
                int expectedFlexControl = binding.centered ? binding.control - 3 : binding.control;
                if (mappedFlexControl != expectedFlexControl)
                    return Fail("control " + binding.control + " is bound to " + bindingBoneName +
                                " (flex channel " + mappedFlexControl + ", expected flex channel " +
                                expectedFlexControl + ")", out error);

                string pair = binding.control + "\u001f" + binding.bonePath;
                if (!bindingPairs.Add(pair))
                    return Fail("duplicate control-to-bone binding: " + binding.control + " -> " + binding.bonePath, out error);
                mappedControls[binding.control] = true;
            }

            for (int control = 0; control < mappedControls.Length; control++)
                if (!mappedControls[control])
                    return Fail("control " + control + " has no Elena bone binding", out error);

            if (fingerSpheres != null)
            {
                bool nonThumbSphereSeen = false;
                for (int i = 0; i < fingerSpheres.Length; i++)
                {
                    FingerSphere sphere = fingerSpheres[i];
                    if (sphere.boneIndex < 0 || sphere.boneIndex >= bones.Length ||
                        !IsFinite(sphere.center.x) || !IsFinite(sphere.center.y) ||
                        !IsFinite(sphere.center.z) || !IsFinite(sphere.radius) || sphere.radius <= 0f)
                        return Fail("finger sphere " + i + " has an invalid bone index, center, or radius", out error);

                    int flexControl = HandRigDriver.NativeFlexControlForName(
                        bones[sphere.boneIndex].name);
                    bool boneIsThumb = flexControl >= 0 && flexControl <= 2;
                    if (sphere.thumb != boneIsThumb)
                        return Fail("finger sphere " + i +
                                    " thumb flag does not match its Elena bone", out error);
                    if (!sphere.thumb)
                        nonThumbSphereSeen = true;
                    else if (nonThumbSphereSeen)
                        return Fail("thumb finger spheres must precede non-thumb spheres for thumb clearance", out error);
                }
            }

            return true;
        }

        static bool HasNativeBone(NativeBone[] profileBones, string semanticName)
        {
            for (int i = 0; i < profileBones.Length; i++)
                if (MatchesBone(profileBones[i].name, semanticName))
                    return true;
            return false;
        }

        static bool Fail(string message, out string error)
        {
            error = message;
            return false;
        }

        static bool IsControlVector(float[] values)
        {
            if (values == null || values.Length != 20)
                return false;
            for (int i = 0; i < values.Length; i++)
                if (!IsFinite(values[i]) || values[i] < 0f || values[i] > 1f)
                    return false;
            return true;
        }

        static bool IsUnitRotation(Quaternion value)
        {
            if (!IsFinite(value.x) || !IsFinite(value.y) ||
                !IsFinite(value.z) || !IsFinite(value.w))
                return false;
            float normSquared = value.x * value.x + value.y * value.y +
                                value.z * value.z + value.w * value.w;
            return IsFinite(normSquared) && Mathf.Abs(normSquared - 1f) <= 0.01f;
        }

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        public NativeBone Find(string path, string name)
        {
            if (bones == null) return null;
            for (int i = 0; i < bones.Length; i++)
            {
                if (!string.IsNullOrEmpty(path) && bones[i].path == path) return bones[i];
                if (!string.IsNullOrEmpty(name) && bones[i].name == name) return bones[i];
            }
            return null;
        }
    }
}
