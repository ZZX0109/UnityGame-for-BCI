#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Tests
{
    /// <summary>
    /// Exports Unity-resolved bone references for the Game03/Game04 shared-avatar audit.
    /// The test intentionally uses serialized references and source asset IDs instead of
    /// assuming that matching FBX and prefab GUIDs imply matching runtime bindings.
    /// </summary>
    public sealed class UpperLimbRigIdentityAuditEditModeTests
    {
        const string DefaultBodyPrefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
        const string DefaultHandsPrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab";
        static readonly string[] RequiredArmBindings =
        {
            "leftUpperArm", "rightUpperArm", "leftElbow", "rightElbow", "leftWrist", "rightWrist"
        };

        [Test]
        public void SavedBodyAndHandPrefabsExposeStableRigIdentity()
        {
            RigAuditSnapshot snapshot = CaptureSnapshot();
            string outputPath = Environment.GetEnvironmentVariable("NEURALIFE_RIG_AUDIT_OUTPUT");
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "evidence", "B1",
                    "asset-rig-guid-audit", "assetdatabase-snapshot.json"));
            }
            outputPath = Path.GetFullPath(outputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath, JsonUtility.ToJson(snapshot, true));

            Assert.That(snapshot.bodyPrefabGuid, Is.Not.Empty, "Body prefab GUID was not resolved by AssetDatabase.");
            Assert.That(snapshot.bodyModelGuid, Is.Not.Empty, "Body model dependency GUID was not resolved.");
            Assert.That(snapshot.controllerBindings.Length, Is.GreaterThanOrEqualTo(RequiredArmBindings.Length));
            foreach (string field in RequiredArmBindings)
            {
                RigBinding binding = snapshot.controllerBindings.FirstOrDefault(value => value.field == field);
                Assert.IsNotNull(binding, "Serialized FullBodyPoseController field is missing: " + field);
                Assert.That(binding.relativePath, Is.Not.Empty, field + " does not resolve to a prefab transform.");
                Assert.That(binding.sourceGuid, Is.Not.Empty, field + " source GUID was not resolved.");
                Assert.That(binding.sourceLocalFileId, Is.Not.Zero, field + " source local file ID was not resolved.");
            }
            AssertSingleComponent(snapshot.handComponents, "Neuralife.VirtualHand.HandInputRouter");
            AssertSingleComponent(snapshot.handComponents, "Neuralife.VirtualHand.VirtualHandHost");

            string baselinePath = Environment.GetEnvironmentVariable("NEURALIFE_RIG_AUDIT_BASELINE");
            if (!string.IsNullOrWhiteSpace(baselinePath))
                AssertMatchesBaseline(snapshot, JsonUtility.FromJson<RigAuditSnapshot>(File.ReadAllText(baselinePath)));
        }

        static RigAuditSnapshot CaptureSnapshot()
        {
            string bodyPath = ReadPath("NEURALIFE_RIG_AUDIT_BODY_PREFAB", DefaultBodyPrefabPath);
            string handsPath = ReadPath("NEURALIFE_RIG_AUDIT_HANDS_PREFAB", DefaultHandsPrefabPath);
            GameObject bodyRoot = PrefabUtility.LoadPrefabContents(bodyPath);
            GameObject handsRoot = null;
            try
            {
                handsRoot = PrefabUtility.LoadPrefabContents(handsPath);
                MonoBehaviour[] controllers = bodyRoot.GetComponentsInChildren<MonoBehaviour>(true)
                    .Where(component => component && component.GetType().Name == "FullBodyPoseController")
                    .ToArray();
                Assert.AreEqual(1, controllers.Length,
                    "The saved body prefab must contain exactly one FullBodyPoseController bone writer.");

                var result = new RigAuditSnapshot
                {
                    schemaVersion = 1,
                    unityVersion = Application.unityVersion,
                    productName = Application.productName,
                    bodyPrefabPath = bodyPath,
                    bodyPrefabGuid = AssetDatabase.AssetPathToGUID(bodyPath),
                    bodyPrefabSha256 = Sha256(bodyPath),
                    bodyModelPath = FindModelDependency(bodyPath),
                    handsPrefabPath = handsPath,
                    handsPrefabGuid = AssetDatabase.AssetPathToGUID(handsPath),
                    handsPrefabSha256 = Sha256(handsPath),
                    handsModelPath = FindModelDependency(handsPath),
                    bodyTransforms = CaptureTransforms(bodyRoot.transform),
                    handTransforms = CaptureTransforms(handsRoot.transform),
                    controllerBindings = CaptureBindings(bodyRoot.transform, controllers[0]),
                    bodyComponents = CaptureComponents(bodyRoot.transform),
                    handComponents = CaptureComponents(handsRoot.transform)
                };
                result.bodyModelGuid = AssetDatabase.AssetPathToGUID(result.bodyModelPath);
                result.handsModelGuid = AssetDatabase.AssetPathToGUID(result.handsModelPath);
                return result;
            }
            finally
            {
                if (handsRoot) PrefabUtility.UnloadPrefabContents(handsRoot);
                if (bodyRoot) PrefabUtility.UnloadPrefabContents(bodyRoot);
            }
        }

        static string ReadPath(string variable, string fallback)
        {
            string value = Environment.GetEnvironmentVariable(variable);
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        static string FindModelDependency(string prefabPath)
        {
            return AssetDatabase.GetDependencies(prefabPath, false)
                .Where(path => path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.Ordinal)
                .FirstOrDefault() ?? string.Empty;
        }

        static RigTransform[] CaptureTransforms(Transform root)
        {
            var values = new List<RigTransform>();
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                if (!IsArmOrHandTransform(transform.name, RelativePath(root, transform)))
                    continue;
                Transform source = PrefabUtility.GetCorrespondingObjectFromSource(transform);
                values.Add(new RigTransform
                {
                    name = transform.name,
                    relativePath = RelativePath(root, transform),
                    parentName = transform.parent ? transform.parent.name : string.Empty,
                    localPosition = transform.localPosition,
                    localRotation = transform.localRotation,
                    localScale = transform.localScale,
                    sourceAssetPath = source ? AssetDatabase.GetAssetPath(source) : string.Empty,
                    sourceGuid = GetGuid(source),
                    sourceLocalFileId = GetLocalFileId(source)
                });
            }
            return values.OrderBy(value => value.relativePath, StringComparer.Ordinal).ToArray();
        }

        static RigBinding[] CaptureBindings(Transform root, MonoBehaviour controller)
        {
            var values = new List<RigBinding>();
            var serialized = new SerializedObject(controller);
            SerializedProperty iterator = serialized.GetIterator();
            bool enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (iterator.propertyType != SerializedPropertyType.ObjectReference ||
                    !IsRelevantBinding(iterator.propertyPath))
                    continue;

                UnityEngine.Object target = iterator.objectReferenceValue;
                Transform targetTransform = target as Transform;
                if (!targetTransform && target is GameObject gameObject)
                    targetTransform = gameObject.transform;
                if (!targetTransform && target is Component component)
                    targetTransform = component.transform;
                Transform source = targetTransform
                    ? PrefabUtility.GetCorrespondingObjectFromSource(targetTransform)
                    : null;
                values.Add(new RigBinding
                {
                    field = iterator.propertyPath,
                    objectType = target ? target.GetType().FullName : string.Empty,
                    relativePath = targetTransform ? RelativePath(root, targetTransform) : string.Empty,
                    sourceAssetPath = source ? AssetDatabase.GetAssetPath(source) : string.Empty,
                    sourceGuid = GetGuid(source),
                    sourceLocalFileId = GetLocalFileId(source)
                });
            }
            return values.OrderBy(value => value.field, StringComparer.Ordinal).ToArray();
        }

        static RigComponent[] CaptureComponents(Transform root)
        {
            return root.GetComponentsInChildren<MonoBehaviour>(true)
                .Where(component => component)
                .Select(component => new RigComponent
                {
                    type = component.GetType().FullName,
                    relativePath = RelativePath(root, component.transform)
                })
                .Where(value => IsHandOrTrackingComponent(value.type))
                .OrderBy(value => value.relativePath, StringComparer.Ordinal)
                .ThenBy(value => value.type, StringComparer.Ordinal)
                .ToArray();
        }

        static bool IsRelevantBinding(string field)
        {
            foreach (string required in RequiredArmBindings)
                if (string.Equals(field, required, StringComparison.Ordinal))
                    return true;
            return string.Equals(field, "leftClavicle", StringComparison.Ordinal) ||
                   string.Equals(field, "rightClavicle", StringComparison.Ordinal) ||
                   string.Equals(field, "bodySpace", StringComparison.Ordinal);
        }

        static bool IsArmOrHandTransform(string name, string path)
        {
            string value = (name + "/" + path).ToLowerInvariant();
            string[] terms = { "clavicle", "shoulder", "upperarm", "lowerarm", "forearm", "elbow",
                "wrist", "hand", "palm", "thumb", "index", "middle", "ring", "little", "pinky", "finger" };
            return terms.Any(value.Contains);
        }

        static bool IsHandOrTrackingComponent(string type)
        {
            string value = type.ToLowerInvariant();
            return value.Contains("hand") || value.Contains("tracked") || value.Contains("wrist");
        }

        static string RelativePath(Transform root, Transform value)
        {
            var segments = new Stack<string>();
            Transform current = value;
            while (current && current != root)
            {
                segments.Push(current.name);
                current = current.parent;
            }
            return current == root ? string.Join("/", segments) : string.Empty;
        }

        static string GetGuid(UnityEngine.Object value)
        {
            return value && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out string guid, out long _)
                ? guid : string.Empty;
        }

        static long GetLocalFileId(UnityEngine.Object value)
        {
            return value && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value, out _, out long localId)
                ? localId : 0L;
        }

        static string Sha256(string assetPath)
        {
            string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));
            using (var stream = File.OpenRead(fullPath))
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(stream);
                return BitConverter.ToString(hash).Replace("-", string.Empty);
            }
        }

        static void AssertMatchesBaseline(RigAuditSnapshot current, RigAuditSnapshot baseline)
        {
            Assert.IsNotNull(baseline, "The baseline AssetDatabase snapshot could not be parsed.");
            Assert.AreEqual(baseline.bodyPrefabGuid, current.bodyPrefabGuid, "Body prefab GUID diverged.");
            Assert.AreEqual(baseline.bodyModelGuid, current.bodyModelGuid, "Body source model GUID diverged.");
            Assert.AreEqual(baseline.handsPrefabGuid, current.handsPrefabGuid, "Hands prefab GUID diverged.");
            Assert.AreEqual(baseline.handsModelGuid, current.handsModelGuid, "Hands source model GUID diverged.");

            foreach (string field in RequiredArmBindings)
            {
                RigBinding expected = baseline.controllerBindings.First(value => value.field == field);
                RigBinding actual = current.controllerBindings.First(value => value.field == field);
                Assert.AreEqual(expected.relativePath, actual.relativePath, field + " resolved to a different bone path.");
                Assert.AreEqual(expected.sourceGuid, actual.sourceGuid, field + " resolved to a different source GUID.");
                Assert.AreEqual(expected.sourceLocalFileId, actual.sourceLocalFileId,
                    field + " resolved to a different source local file ID.");
            }

            AssertMatchingTransformIdentities(baseline.bodyTransforms, current.bodyTransforms, "body");
            AssertMatchingTransformIdentities(baseline.handTransforms, current.handTransforms, "hands");
            AssertMatchingComponents(baseline.bodyComponents, current.bodyComponents, "body");
            AssertMatchingComponents(baseline.handComponents, current.handComponents, "hands");
        }

        static void AssertMatchingTransformIdentities(RigTransform[] expectedValues,
            RigTransform[] actualValues, string label)
        {
            Assert.AreEqual(expectedValues.Length, actualValues.Length,
                label + " arm/hand transform count differs between projects.");
            var actual = actualValues.ToDictionary(value => value.relativePath, StringComparer.Ordinal);
            foreach (RigTransform expected in expectedValues)
            {
                Assert.IsTrue(actual.TryGetValue(expected.relativePath, out RigTransform found),
                    label + " transform path is missing in the comparison project: " + expected.relativePath);
                if (!string.IsNullOrEmpty(expected.sourceGuid) && expected.sourceLocalFileId != 0L)
                {
                    Assert.AreEqual(expected.sourceGuid, found.sourceGuid,
                        label + " transform source GUID differs at " + expected.relativePath);
                    Assert.AreEqual(expected.sourceLocalFileId, found.sourceLocalFileId,
                        label + " transform source local file ID differs at " + expected.relativePath);
                }
                Assert.That(Vector3.Distance(expected.localPosition, found.localPosition), Is.LessThanOrEqualTo(0.000001f),
                    label + " local position differs at " + expected.relativePath);
                Assert.That(Quaternion.Angle(expected.localRotation, found.localRotation), Is.LessThanOrEqualTo(0.05f),
                    label + " local rotation differs at " + expected.relativePath);
                Assert.That(MaximumComponentDifference(expected.localScale, found.localScale), Is.LessThanOrEqualTo(0.00001f),
                    label + " local scale differs at " + expected.relativePath);
            }
        }

        static void AssertMatchingComponents(RigComponent[] expected, RigComponent[] actual, string label)
        {
            string[] expectedKeys = expected.Select(value => value.type + "|" + value.relativePath)
                .OrderBy(value => value, StringComparer.Ordinal).ToArray();
            string[] actualKeys = actual.Select(value => value.type + "|" + value.relativePath)
                .OrderBy(value => value, StringComparer.Ordinal).ToArray();
            CollectionAssert.AreEqual(expectedKeys, actualKeys, label + " hand/wrist component bindings differ.");
        }

        static void AssertSingleComponent(RigComponent[] components, string type)
        {
            Assert.AreEqual(1, components.Count(value => value.type == type),
                "The saved first-person hands prefab must contain exactly one " + type + ".");
        }

        static float MaximumComponentDifference(Vector3 first, Vector3 second)
        {
            return Mathf.Max(Mathf.Abs(first.x - second.x), Mathf.Abs(first.y - second.y),
                Mathf.Abs(first.z - second.z));
        }

        [Serializable]
        sealed class RigAuditSnapshot
        {
            public int schemaVersion;
            public string unityVersion;
            public string productName;
            public string bodyPrefabPath;
            public string bodyPrefabGuid;
            public string bodyPrefabSha256;
            public string bodyModelPath;
            public string bodyModelGuid;
            public string handsPrefabPath;
            public string handsPrefabGuid;
            public string handsPrefabSha256;
            public string handsModelPath;
            public string handsModelGuid;
            public RigTransform[] bodyTransforms;
            public RigTransform[] handTransforms;
            public RigBinding[] controllerBindings;
            public RigComponent[] bodyComponents;
            public RigComponent[] handComponents;
        }

        [Serializable]
        sealed class RigTransform
        {
            public string name;
            public string relativePath;
            public string parentName;
            public Vector3 localPosition;
            public Quaternion localRotation;
            public Vector3 localScale;
            public string sourceAssetPath;
            public string sourceGuid;
            public long sourceLocalFileId;
        }

        [Serializable]
        sealed class RigBinding
        {
            public string field;
            public string objectType;
            public string relativePath;
            public string sourceAssetPath;
            public string sourceGuid;
            public long sourceLocalFileId;
        }

        [Serializable]
        sealed class RigComponent
        {
            public string type;
            public string relativePath;
        }
    }
}
#endif
