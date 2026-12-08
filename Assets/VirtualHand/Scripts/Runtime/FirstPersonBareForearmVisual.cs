using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Creates a short, skin-textured forearm extension from the existing Elena wrist mesh.
    /// The hand rig remains the only pose writer; this is a static child visual of that rig.
    /// </summary>
    public static class FirstPersonBareForearmVisual
    {
        public const string VisualObjectName = "Bare forearm";
        const string LegacyCuffObjectName = "Woven wrist cuff";
        const int RadialSegments = 48;
        const int RingCount = 24;
        const float ForearmLengthMeters = .24f;
        const float WristOverlapMeters = .002f;

        struct WristSection
        {
            public float cut;
            public float radiusLateral;
            public float radiusVertical;
            public float centerLateral;
            public float centerVertical;
        }

        /// <summary>Builds the persistent mesh used by the prefab builder.</summary>
        public static Mesh CreateMesh(Transform visualRoot, out Material skinMaterial)
        {
            skinMaterial = null;
            if (!TryResolveRig(visualRoot, out Transform mount, out Transform wrist,
                    out Transform middle, out Transform index, out Transform pinky,
                    out SkinnedMeshRenderer skinRenderer, out skinMaterial))
                return null;

            Vector3 wristPoint = mount.InverseTransformPoint(wrist.position);
            Vector3 axis = mount.InverseTransformPoint(middle.position) - wristPoint;
            if (axis.sqrMagnitude < 1e-10f)
                return null;
            axis.Normalize();

            Vector3 across = mount.InverseTransformPoint(pinky.position) -
                mount.InverseTransformPoint(index.position);
            Vector3 lateral = Vector3.ProjectOnPlane(across, axis);
            if (lateral.sqrMagnitude < 1e-10f)
                return null;
            lateral.Normalize();

            Vector3 vertical = Vector3.Cross(axis, lateral);
            if (vertical.sqrMagnitude < 1e-10f)
                return null;
            vertical.Normalize();

            if (!TryMeasureWristSection(skinRenderer, mount, wristPoint, axis, lateral, vertical,
                    out WristSection section))
                return null;

            var mesh = new Mesh { name = "First Person Bare Forearm" };
            BuildTube(mesh, visualRoot, mount, wristPoint, axis, lateral, vertical, section);
            return mesh;
        }

        /// <summary>
        /// Covers older serialized prefabs that still contain the woven cuff while the
        /// first-person prefab is rebuilt. The generated mesh is cached as a child and is
        /// never recalculated per frame.
        /// </summary>
        public static void EnsureRuntimeVisual(Transform visualRoot)
        {
            if (!visualRoot)
                return;

            DisableLegacyCuff(visualRoot);
            Transform existing = visualRoot.Find(VisualObjectName);
            if (existing)
                return;

            Mesh mesh = CreateMesh(visualRoot, out Material skinMaterial);
            if (!mesh || !skinMaterial)
            {
                if (mesh)
                    UnityEngine.Object.Destroy(mesh);
                return;
            }

            mesh.name = "Runtime Bare Forearm";
            mesh.hideFlags = HideFlags.DontSave;
            CreateVisualObject(visualRoot, mesh, skinMaterial);
        }

        public static void DestroyRuntimeVisual(Transform visualRoot)
        {
            if (!visualRoot)
                return;

            Transform visual = visualRoot.Find(VisualObjectName);
            if (!visual)
                return;

            MeshFilter filter = visual.GetComponent<MeshFilter>();
            Mesh mesh = filter ? filter.sharedMesh : null;
            if (!mesh || !string.Equals(mesh.name, "Runtime Bare Forearm", StringComparison.Ordinal))
                return;

            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(mesh);
                UnityEngine.Object.Destroy(visual.gameObject);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(visual.gameObject);
            }
        }

        public static GameObject CreateVisualObject(Transform visualRoot, Mesh mesh, Material skinMaterial)
        {
            if (!visualRoot || !mesh || !skinMaterial)
                return null;

            var forearm = new GameObject(VisualObjectName);
            forearm.layer = visualRoot.gameObject.layer;
            forearm.transform.SetParent(visualRoot, false);

            var filter = forearm.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = forearm.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = skinMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            return forearm;
        }

        static bool TryResolveRig(Transform visualRoot, out Transform mount, out Transform wrist,
            out Transform middle, out Transform index, out Transform pinky,
            out SkinnedMeshRenderer skinRenderer, out Material skinMaterial)
        {
            // Most callers provide a visual mount above the rig. Standalone
            // diagnostic hands are scene roots, so use the rig root itself as
            // the coordinate mount when no wrapper exists.
            mount = visualRoot ? (visualRoot.parent ? visualRoot.parent : visualRoot) : null;
            wrist = middle = index = pinky = null;
            skinRenderer = null;
            skinMaterial = null;
            if (!visualRoot || !mount)
                return false;

            Transform[] transforms = visualRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                Transform candidate = transforms[i];
                if (!wrist && ElenaNativeRigProfile.MatchesBone(candidate.name, "hand.R_02"))
                    wrist = candidate;
                if (!middle && ElenaNativeRigProfile.MatchesBone(candidate.name, "middle_01"))
                    middle = candidate;
                if (!index && ElenaNativeRigProfile.MatchesBone(candidate.name, "index_01"))
                    index = candidate;
                if (!pinky && ElenaNativeRigProfile.MatchesBone(candidate.name, "pinky_01"))
                    pinky = candidate;
            }
            if (!wrist || !middle || !index || !pinky)
                return false;

            SkinnedMeshRenderer[] renderers = visualRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                SkinnedMeshRenderer candidate = renderers[i];
                if (!candidate || !candidate.sharedMesh)
                    continue;

                Material[] materials = candidate.sharedMaterials;
                for (int m = 0; m < materials.Length; m++)
                {
                    Material material = materials[m];
                    if (!material)
                        continue;

                    if (!skinMaterial || material.name.IndexOf("skin", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        skinRenderer = candidate;
                        skinMaterial = material;
                    }

                    if (material.name.IndexOf("skin", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }

            return skinRenderer && skinMaterial;
        }

        static bool TryMeasureWristSection(SkinnedMeshRenderer skin, Transform mount, Vector3 wrist,
            Vector3 axis, Vector3 lateral, Vector3 vertical, out WristSection section)
        {
            section = default;
            Mesh mesh = skin ? skin.sharedMesh : null;
            if (!mesh)
                return false;

            Vector3[] vertices = mesh.vertices;
            BoneWeight[] weights = mesh.boneWeights;
            Matrix4x4[] bindPoses = mesh.bindposes;
            Transform[] bones = skin.bones;
            if (vertices.Length == 0 || weights.Length != vertices.Length ||
                bindPoses.Length == 0 || bones.Length != bindPoses.Length)
                return false;

            var boneMatrices = new Matrix4x4[bones.Length];
            Matrix4x4 mountWorldToLocal = mount.worldToLocalMatrix;
            for (int i = 0; i < bones.Length; i++)
                boneMatrices[i] = bones[i]
                    ? mountWorldToLocal * bones[i].localToWorldMatrix * bindPoses[i]
                    : Matrix4x4.identity;

            float cut = float.PositiveInfinity;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 posed = SkinVertex(vertices[i], weights[i], boneMatrices);
                float axial = Vector3.Dot(posed - wrist, axis);
                if (!IsFinite(axial))
                    return false;
                cut = Mathf.Min(cut, axial);
            }
            if (!IsFinite(cut))
                return false;

            float lateralMin = float.PositiveInfinity;
            float verticalMin = float.PositiveInfinity;
            float lateralMax = float.NegativeInfinity;
            float verticalMax = float.NegativeInfinity;
            Vector3 centerOffset = Vector3.zero;
            int included = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 relative = SkinVertex(vertices[i], weights[i], boneMatrices) - wrist;
                float axial = Vector3.Dot(relative, axis);
                if (axial > cut + .024f)
                    continue;

                float x = Vector3.Dot(relative, lateral);
                float y = Vector3.Dot(relative, vertical);
                lateralMin = Mathf.Min(lateralMin, x);
                lateralMax = Mathf.Max(lateralMax, x);
                verticalMin = Mathf.Min(verticalMin, y);
                verticalMax = Mathf.Max(verticalMax, y);
                centerOffset += lateral * x + vertical * y;
                included++;
            }

            if (included == 0 || lateralMax <= lateralMin || verticalMax <= verticalMin)
                return false;

            centerOffset /= included;
            section = new WristSection
            {
                cut = cut,
                centerLateral = Vector3.Dot(centerOffset, lateral),
                centerVertical = Vector3.Dot(centerOffset, vertical),
                radiusLateral = (lateralMax - lateralMin) * .53f,
                radiusVertical = (verticalMax - verticalMin) * .53f,
            };
            return section.radiusLateral > .001f && section.radiusVertical > .001f;
        }

        static Vector3 SkinVertex(Vector3 vertex, BoneWeight weight, Matrix4x4[] boneMatrices)
        {
            Vector3 result = Vector3.zero;
            float totalWeight = 0f;
            if (weight.weight0 > 0f && weight.boneIndex0 >= 0 && weight.boneIndex0 < boneMatrices.Length)
            {
                result += boneMatrices[weight.boneIndex0].MultiplyPoint3x4(vertex) * weight.weight0;
                totalWeight += weight.weight0;
            }
            if (weight.weight1 > 0f && weight.boneIndex1 >= 0 && weight.boneIndex1 < boneMatrices.Length)
            {
                result += boneMatrices[weight.boneIndex1].MultiplyPoint3x4(vertex) * weight.weight1;
                totalWeight += weight.weight1;
            }
            if (weight.weight2 > 0f && weight.boneIndex2 >= 0 && weight.boneIndex2 < boneMatrices.Length)
            {
                result += boneMatrices[weight.boneIndex2].MultiplyPoint3x4(vertex) * weight.weight2;
                totalWeight += weight.weight2;
            }
            if (weight.weight3 > 0f && weight.boneIndex3 >= 0 && weight.boneIndex3 < boneMatrices.Length)
            {
                result += boneMatrices[weight.boneIndex3].MultiplyPoint3x4(vertex) * weight.weight3;
                totalWeight += weight.weight3;
            }
            return totalWeight > 1e-6f ? result / totalWeight : Vector3.zero;
        }

        static void BuildTube(Mesh mesh, Transform visualRoot, Transform mount, Vector3 wrist,
            Vector3 axis, Vector3 lateral, Vector3 vertical, WristSection section)
        {
            int stride = RadialSegments + 1;
            var vertices = new Vector3[RingCount * stride];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[(RingCount - 1) * RadialSegments * 6];
            Vector3 center = wrist + lateral * section.centerLateral +
                vertical * section.centerVertical + axis * section.cut;
            Matrix4x4 toVisualRoot = visualRoot.worldToLocalMatrix * mount.localToWorldMatrix;

            for (int ring = 0; ring < RingCount; ring++)
            {
                float t = (float)ring / (RingCount - 1);
                float eased = t * t * (3f - 2f * t);
                float scale = Mathf.Lerp(1.30f, 1f, eased);
                float axial = Mathf.Lerp(-ForearmLengthMeters, WristOverlapMeters, t);
                for (int segment = 0; segment <= RadialSegments; segment++)
                {
                    float around = (float)segment / RadialSegments;
                    float angle = around * Mathf.PI * 2f;
                    float contour = 1f + .018f * Mathf.Cos(2f * angle);
                    Vector3 point = center + axis * axial
                        + lateral * (Mathf.Cos(angle) * section.radiusLateral * scale * contour)
                        + vertical * (Mathf.Sin(angle) * section.radiusVertical * scale * contour);
                    int index = ring * stride + segment;
                    vertices[index] = toVisualRoot.MultiplyPoint3x4(mount.TransformPoint(point));

                    // Sample an interior palm-skin patch from the Elena base-color UV.
                    float u = .34f + .095f * Mathf.Cos(angle);
                    float v = .52f + .045f * Mathf.Sin(angle) + (t - .5f) * .18f;
                    uv[index] = new Vector2(u, v);
                }
            }

            int cursor = 0;
            for (int ring = 0; ring < RingCount - 1; ring++)
            {
                int row = ring * stride;
                int nextRow = row + stride;
                for (int segment = 0; segment < RadialSegments; segment++)
                {
                    int a = row + segment;
                    int b = a + 1;
                    int c = nextRow + segment + 1;
                    int d = nextRow + segment;
                    triangles[cursor++] = a;
                    triangles[cursor++] = b;
                    triangles[cursor++] = c;
                    triangles[cursor++] = a;
                    triangles[cursor++] = c;
                    triangles[cursor++] = d;
                }
            }

            if (toVisualRoot.determinant < 0f)
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    int swap = triangles[i + 1];
                    triangles[i + 1] = triangles[i + 2];
                    triangles[i + 2] = swap;
                }

            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
        }

        static void DisableLegacyCuff(Transform visualRoot)
        {
            Transform cuff = visualRoot.Find(LegacyCuffObjectName);
            if (!cuff)
                return;

            Renderer[] renderers = cuff.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i])
                    renderers[i].enabled = false;
        }

        static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
