using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Neuralife.VirtualHand.Body;

namespace Neuralife.VirtualHand.EditorTests
{
    /// <summary>
    /// Covers the body appearance/visibility switching components with pure
    /// GameObject construction (no project assets), mirroring the
    /// HandAppearanceSwitchTests pattern: direct method calls, try/finally cleanup,
    /// and assertions on renderer state, materials and transforms only.
    /// </summary>
    public class BodyAppearanceTests
    {
        [Test]
        public void FirstPersonSwitchRestoresInitialEnabledStates()
        {
            GameObject root = null;
            try
            {
                root = new GameObject("First Person Test Root");

                // The head starts enabled; an optional extra starts disabled. Both must
                // come back to exactly these states after leaving first person.
                var head = new GameObject("Head");
                head.transform.SetParent(root.transform, false);
                var headRenderer = head.AddComponent<SkinnedMeshRenderer>();
                headRenderer.enabled = true;

                var extra = new GameObject("Helmet");
                extra.transform.SetParent(root.transform, false);
                var extraRenderer = extra.AddComponent<MeshRenderer>();
                extraRenderer.enabled = false;

                var visibility = root.AddComponent<FirstPersonVisibility>();
                visibility.HiddenRenderers = new SkinnedMeshRenderer[] { headRenderer };
                visibility.AdditionalHidden = new Renderer[] { extraRenderer };

                Assert.IsFalse(visibility.FirstPersonActive, "visibility should start in third person");

                visibility.SetFirstPerson(true);
                Assert.IsTrue(visibility.FirstPersonActive, "FirstPersonActive did not follow the switch");
                Assert.IsFalse(headRenderer.enabled, "head renderer stayed visible in first person");
                Assert.IsFalse(extraRenderer.enabled, "additional renderer stayed visible in first person");

                visibility.SetFirstPerson(false);
                Assert.IsFalse(visibility.FirstPersonActive, "FirstPersonActive did not follow the switch");
                Assert.IsTrue(headRenderer.enabled, "head renderer did not return to its initial enabled state");
                Assert.IsFalse(extraRenderer.enabled, "additional renderer did not return to its initial disabled state");

                // Repeated switches keep returning to the initial state.
                visibility.SetFirstPerson(true);
                Assert.IsFalse(headRenderer.enabled, "second first-person switch failed to hide the head");
                visibility.SetFirstPerson(false);
                Assert.IsTrue(headRenderer.enabled, "second restore did not return the head to visible");

                // Render-only concern: transforms are never touched.
                Assert.AreEqual(Vector3.zero, head.transform.localPosition, "first-person switching moved the head");
            }
            finally
            {
                Destroy(root);
            }
        }

        [Test]
        public void SetModeIsIdempotentAndRoundTrips()
        {
            Shader standard = Shader.Find("Standard");
            Assert.IsNotNull(standard, "the Built-in Standard shader is unavailable");

            GameObject root = null;
            Material materialA = null, materialB = null;
            try
            {
                // Generic host rigs may not use known avatar skin material names.
                // They must retain the legacy whole-avatar Blue behavior.
                materialA = new Material(standard) { name = "Test Material A" };
                materialB = new Material(standard) { name = "Test Material B" };

                root = new GameObject("Appearance Controller Test Root");
                var probe = new GameObject("Body Mesh");
                probe.transform.SetParent(root.transform, false);
                var renderer = probe.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = new Material[] { materialA, materialB };

                // Elena hands are nested below the full-body root but are not part
                // of the body's serialized renderer list.
                var handProbe = new GameObject("Elena hand mesh");
                handProbe.transform.SetParent(root.transform, false);
                var handRenderer = handProbe.AddComponent<MeshRenderer>();
                handRenderer.sharedMaterial = materialB;

                var controller = root.AddComponent<FullBodyAppearanceController>();
                controller.BodyRenderers = new Renderer[] { renderer };

                Assert.AreEqual(FullBodyAppearanceMode.Realistic, controller.Mode,
                    "controller should start in the realistic mode");

                // Switching to the current mode must not touch anything.
                controller.SetMode(FullBodyAppearanceMode.Realistic);
                Assert.AreSame(materialA, renderer.sharedMaterials[0], "redundant Realistic switch changed slot 0");
                Assert.AreSame(materialB, renderer.sharedMaterials[1], "redundant Realistic switch changed slot 1");

                controller.SetMode(FullBodyAppearanceMode.Blue);
                Assert.AreEqual(FullBodyAppearanceMode.Blue, controller.Mode, "Mode did not follow the switch");
                var blue = renderer.sharedMaterials;
                Assert.AreEqual(2, blue.Length, "Blue mode changed the renderer's material slot count");
                Assert.IsNotNull(blue[0], "Blue mode left an empty material slot");
                Assert.AreEqual(AvatarVisualStyle.ShaderName, blue[0].shader.name,
                    "Blue mode did not apply the blue outline shader");
                Assert.AreEqual(AvatarVisualStyle.ShaderName, handRenderer.sharedMaterial.shader.name,
                    "Blue mode did not apply to a nested Elena hand renderer");
                Assert.Contains(handRenderer, controller.BodyRenderers,
                    "The live BodyRenderers target list must include nested Elena hands");
                Material firstBlueMaterial = blue[0];

                // Repeating the same mode must reuse the exact same material instance.
                controller.SetMode(FullBodyAppearanceMode.Blue);
                Assert.AreSame(firstBlueMaterial, renderer.sharedMaterials[0],
                    "repeated Blue switch created a new material instance instead of reusing the first one");
                Assert.AreEqual(2, renderer.sharedMaterials.Length, "repeated Blue switch changed the slot count");

                controller.SetMode(FullBodyAppearanceMode.Realistic);
                Assert.AreEqual(FullBodyAppearanceMode.Realistic, controller.Mode, "Mode did not follow the switch");
                Assert.AreSame(materialA, renderer.sharedMaterials[0], "Realistic switch did not restore slot 0");
                Assert.AreSame(materialB, renderer.sharedMaterials[1], "Realistic switch did not restore slot 1");
                Assert.AreSame(materialB, handRenderer.sharedMaterial,
                    "Realistic switch did not restore the nested hand's original material");

                controller.SetMode(FullBodyAppearanceMode.Realistic);
                Assert.AreSame(materialA, renderer.sharedMaterials[0], "redundant Realistic switch after Blue changed slot 0");

                controller.ToggleMode();
                Assert.AreEqual(FullBodyAppearanceMode.Blue, controller.Mode,
                    "ToggleMode did not enter Blue from the current Realistic state");
                controller.ToggleMode();
                Assert.AreEqual(FullBodyAppearanceMode.Realistic, controller.Mode,
                    "ToggleMode did not restore Realistic from the current Blue state");
                Assert.AreSame(materialA, renderer.sharedMaterials[0],
                    "ToggleMode did not restore the original material after its round trip");
                Assert.AreSame(materialB, handRenderer.sharedMaterial,
                    "ToggleMode did not restore the nested hand's original material after its round trip");

                // Rendering-only concern: transforms are never touched.
                Assert.AreEqual(Vector3.zero, probe.transform.localPosition, "appearance switching moved the body");
            }
            finally
            {
                Destroy(root);
                Destroy(materialA);
                Destroy(materialB);
            }
        }

        [Test]
        public void RealisticModeRestoresTheSnapshotMaterialsExactly()
        {
            Shader standard = Shader.Find("Standard");
            Assert.IsNotNull(standard, "the Built-in Standard shader is unavailable");

            GameObject root = null;
            Material[] originals = null;
            try
            {
                originals = new[]
                {
                    new Material(standard) { name = "Torso Skin" },
                    new Material(standard) { name = "Limb Skin" },
                    new Material(standard) { name = "Detail Skin" }
                };

                root = new GameObject("Snapshot Test Root");
                var probe = new GameObject("Torso Mesh");
                probe.transform.SetParent(root.transform, false);
                var renderer = probe.AddComponent<MeshRenderer>();
                var snapshot = new Material[originals.Length];
                originals.CopyTo(snapshot, 0);
                renderer.sharedMaterials = snapshot;

                var controller = root.AddComponent<FullBodyAppearanceController>();
                controller.BodyRenderers = new Renderer[] { renderer };

                controller.SetMode(FullBodyAppearanceMode.Blue);
                Assert.AreEqual(AvatarVisualStyle.ShaderName, renderer.sharedMaterials[0].shader.name,
                    "Blue mode did not apply the blue outline shader");

                controller.SetMode(FullBodyAppearanceMode.Realistic);
                var restored = renderer.sharedMaterials;
                Assert.AreEqual(originals.Length, restored.Length,
                    "restore changed the renderer's material slot count");
                for (int i = 0; i < originals.Length; i++)
                    Assert.AreSame(originals[i], restored[i],
                        "slot " + i + " was not restored to the snapshot material");
            }
            finally
            {
                Destroy(root);
                if (originals != null)
                    foreach (Material material in originals)
                        Destroy(material);
            }
        }

        [Test]
        public void FirstPersonSwitchWithEmptyArraysDoesNotThrow()
        {
            GameObject root = null;
            try
            {
                root = new GameObject("Empty Wiring Test Root");
                var visibility = root.AddComponent<FirstPersonVisibility>();
                visibility.HiddenRenderers = new SkinnedMeshRenderer[0];
                visibility.AdditionalHidden = new Renderer[0];

                Assert.DoesNotThrow(() => visibility.SetFirstPerson(true),
                    "empty wiring must not throw when entering first person");
                Assert.IsTrue(visibility.FirstPersonActive);
                Assert.DoesNotThrow(() => visibility.SetFirstPerson(false),
                    "empty wiring must not throw when leaving first person");
                Assert.IsFalse(visibility.FirstPersonActive);

                // Null arrays must behave like empty ones.
                visibility.HiddenRenderers = null;
                visibility.AdditionalHidden = null;
                Assert.DoesNotThrow(() => visibility.SetFirstPerson(true),
                    "null wiring must not throw when entering first person");
                Assert.DoesNotThrow(() => visibility.SetFirstPerson(false),
                    "null wiring must not throw when leaving first person");

                // A controller with no body renderers must also be safe to switch.
                var controller = root.AddComponent<FullBodyAppearanceController>();
                Assert.DoesNotThrow(() => controller.SetMode(FullBodyAppearanceMode.Blue),
                    "empty body renderer list must not throw when switching to Blue");
                Assert.DoesNotThrow(() => controller.SetMode(FullBodyAppearanceMode.Realistic),
                    "empty body renderer list must not throw when switching to Realistic");
            }
            finally
            {
                Destroy(root);
            }
        }

        [Test]
        public void BlueFailureKeepsModeHonestAndRenderersUntouched()
        {
            Shader standard = Shader.Find("Standard");
            Assert.IsNotNull(standard, "the Built-in Standard shader is unavailable");

            GameObject root = null;
            GameObject external = null;
            Material skin = null;
            try
            {
                skin = new Material(standard) { name = "Test Skin" };

                // The renderer deliberately lives OUTSIDE the controller's hierarchy and
                // outside BodyRenderers, so resolution yields zero renderable targets:
                // the injectable failure path (Android's missing shader is not reproducible
                // in-editor, but "nothing applied" must report the same way).
                external = new GameObject("External Body Mesh");
                var renderer = external.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = skin;

                root = new GameObject("Blue Failure Test Root");
                var controller = root.AddComponent<FullBodyAppearanceController>();
                controller.BodyRenderers = new Renderer[0];
                var style = root.GetComponent<AvatarVisualStyle>();
                Assert.IsNull(style, "the style is only added when a Blue application is requested");

                // Failed Blue: Mode stays Realistic, nothing is applied, nothing changed.
                controller.SetMode(FullBodyAppearanceMode.Blue);
                style = root.GetComponent<AvatarVisualStyle>();
                Assert.IsNotNull(style, "the failed attempt must still create the style component");

                Assert.AreEqual(FullBodyAppearanceMode.Realistic, controller.Mode,
                    "a failed Blue application must not report the Blue mode");
                Assert.IsFalse(style.IsBlueApplied, "the style must report the application as failed");
                Assert.AreEqual(0, style.AppliedRendererCount, "a failed application must affect no renderer");
                Assert.AreSame(skin, renderer.sharedMaterial,
                    "a failed Blue application must leave the original material in place");

                // The same failure must also be reachable through the style API directly.
                Assert.IsFalse(style.TrySetBlueMode(true), "TrySetBlueMode reports the failure honestly");

                // Repair the targets and retry: state becomes honestly Blue.
                controller.BodyRenderers = new Renderer[] { renderer };
                controller.SetMode(FullBodyAppearanceMode.Blue);
                Assert.AreEqual(FullBodyAppearanceMode.Blue, controller.Mode,
                    "a successful Blue application must report the Blue mode");
                Assert.IsTrue(style.IsBlueApplied);
                Assert.AreEqual(1, style.AppliedRendererCount);
                Assert.AreEqual(AvatarVisualStyle.ShaderName, renderer.sharedMaterial.shader.name,
                    "the repaired application must actually swap the material");

                // And the round trip restores exactly (lifecycle contract preserved).
                controller.SetMode(FullBodyAppearanceMode.Realistic);
                Assert.AreSame(skin, renderer.sharedMaterial, "restore must return the original material");
                Assert.IsFalse(style.IsBlueApplied, "restore must clear the applied-state flag");
            }
            finally
            {
                Destroy(root);
                Destroy(external);
                Destroy(skin);
            }
        }

        [Test]
        public void BluePrefabHidesGarmentsShowsSkinAndHandsAndRestoresExactly()
        {
            const string prefabPath = "Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.IsNotNull(prefab, "the delivered full-body prefab is required");

            GameObject avatar = null;
            try
            {
                avatar = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
                Assert.IsNotNull(avatar);
                var appearance = avatar.GetComponent<FullBodyAppearanceController>();
                var firstPerson = avatar.GetComponent<FirstPersonVisibility>();
                Assert.IsNotNull(appearance, "the delivered prefab must wire its appearance controller");
                Assert.IsNotNull(firstPerson, "the delivered prefab must wire first-person visibility");

                // PrefabUtility.InstantiatePrefab does not run MonoBehaviour.OnEnable
                // for this EditMode object, so the serialized list is only the eight
                // original body renderers. The two nested Elena hand meshes still
                // belong to the live whole-body set and must be included in snapshots.
                Renderer[] renderers = avatar.GetComponentsInChildren<Renderer>(true);
                Assert.Greater(renderers.Length, 0, "appearance must resolve the full body and nested hands");
                Material[][] originalMaterials = SnapshotMaterials(renderers);
                bool[] originalForceOff = SnapshotForceRenderingOff(renderers);
                bool[] originalEnabled = SnapshotEnabled(renderers);

                Renderer[] clothing = FindByObjectName(renderers, "Clothing");
                Renderer[] shoes = FindByObjectName(renderers, "Shoes");
                Renderer[] bodySkin = FindByObjectName(renderers, "Body");
                Assert.AreEqual(2, clothing.Length,
                    "the prefab has separate torso and trouser renderers named Clothing");
                Assert.AreEqual(1, shoes.Length, "the prefab shoes must be classified separately");
                Assert.AreEqual(1, bodySkin.Length, "the underlying skin mesh must remain separate from garments");

                Renderer hair = FindByOriginalMaterialToken(renderers, originalMaterials, "blunt_bob");
                Assert.IsNotNull(hair, "the prefab's bob hair material must resolve to a renderer");
                SkinnedMeshRenderer[] firstPersonHead = firstPerson.HiddenRenderers;
                Assert.AreEqual(4, firstPersonHead.Length,
                    "first-person mode must hide every separate head renderer, including hair/accessories");

                HandRigDriver[] handDrivers = avatar.GetComponentsInChildren<HandRigDriver>(true);
                Assert.AreEqual(2, handDrivers.Length, "the full-body prefab must contain both hand rigs");
                Renderer[] leftHandSkin = FindHandRenderers(avatar.transform, "ElenaHand_L");
                Renderer[] rightHandSkin = FindHandRenderers(avatar.transform, "ElenaHand_R");
                Assert.Greater(leftHandSkin.Length, 0, "the left Elena hand mesh must be found under its hand root");
                Assert.Greater(rightHandSkin.Length, 0, "the right Elena hand mesh must be found under its hand root");
                foreach (Renderer handSkin in leftHandSkin)
                    Assert.IsTrue(ContainsRenderer(renderers, handSkin),
                        "the left hand renderer must participate in whole-body appearance");
                foreach (Renderer handSkin in rightHandSkin)
                    Assert.IsTrue(ContainsRenderer(renderers, handSkin),
                        "the right hand renderer must participate in whole-body appearance");

                Assert.IsFalse(firstPerson.FirstPersonActive, "the prefab should begin in third-person visibility");
                appearance.SetMode(FullBodyAppearanceMode.Blue);
                Assert.AreEqual(FullBodyAppearanceMode.Blue, appearance.Mode);
                foreach (Renderer renderer in renderers)
                    Assert.IsTrue(ContainsRenderer(appearance.BodyRenderers, renderer),
                        "Blue must resolve every descendant renderer, including the nested hand meshes");
                var style = avatar.GetComponent<AvatarVisualStyle>();
                Assert.IsNotNull(style);
                Assert.IsTrue(style.IsBlueApplied);

                Renderer[] blueSkin = appearance.BlueSkinRenderers;
                Renderer[] blueHidden = appearance.BlueHiddenRenderers;
                Assert.IsTrue(ContainsRenderer(blueSkin, bodySkin[0]),
                    "the body skin underlay must remain in the blue silhouette");
                Assert.IsFalse(ContainsRenderer(blueHidden, bodySkin[0]),
                    "the body skin underlay must not be force-hidden with clothing");
                Renderer headSkin = null;
                int hiddenHeadParts = 0;
                foreach (SkinnedMeshRenderer head in firstPersonHead)
                {
                    if (ContainsRenderer(blueSkin, head)) headSkin = head;
                    if (ContainsRenderer(blueHidden, head)) hiddenHeadParts++;
                    Assert.AreNotEqual(ContainsRenderer(blueSkin, head), ContainsRenderer(blueHidden, head),
                        "each head renderer must be either blue head skin or hidden hair/accessory");
                }
                Assert.IsNotNull(headSkin, "the face/head skin must remain in the blue silhouette");
                Assert.AreEqual(3, hiddenHeadParts,
                    "hair, eyebrows and non-skin eye/accessory renderers must stay out of the body-only silhouette");
                int bodyIndex = IndexOfRenderer(renderers, bodySkin[0]);
                Assert.GreaterOrEqual(bodyIndex, 0);
                Assert.AreEqual(originalEnabled[bodyIndex], bodySkin[0].enabled,
                    "the body skin underlay must remain enabled when garments are hidden");
                Assert.IsFalse(bodySkin[0].forceRenderingOff,
                    "the body skin underlay must remain renderable when garments are hidden");
                foreach (Renderer garment in clothing)
                    AssertExcludedAndUnmodified(garment, blueHidden, renderers, originalMaterials,
                        originalEnabled, "torso/trouser clothing");
                foreach (Renderer shoe in shoes)
                    AssertExcludedAndUnmodified(shoe, blueHidden, renderers, originalMaterials,
                        originalEnabled, "shoes");
                Assert.IsTrue(ContainsRenderer(blueHidden, hair), "the bob hair must be hidden in the body-only Blue mode");
                Assert.IsFalse(ContainsRenderer(blueSkin, hair), "hair must not receive the skin silhouette material");
                foreach (Renderer handSkin in leftHandSkin)
                {
                    Assert.IsTrue(ContainsRenderer(blueSkin, handSkin), "left hand skin must remain in the blue silhouette");
                    Assert.IsFalse(ContainsRenderer(blueHidden, handSkin), "left hand skin must remain renderable in Blue");
                    Assert.IsFalse(handSkin.forceRenderingOff, "Blue must not force-hide the left hand mesh");
                    AssertBlueShader(handSkin, "left hand skin must receive the blue silhouette material");
                }
                foreach (Renderer handSkin in rightHandSkin)
                {
                    Assert.IsTrue(ContainsRenderer(blueSkin, handSkin), "right hand skin must remain in the blue silhouette");
                    Assert.IsFalse(ContainsRenderer(blueHidden, handSkin), "right hand skin must remain renderable in Blue");
                    Assert.IsFalse(handSkin.forceRenderingOff, "Blue must not force-hide the right hand mesh");
                    AssertBlueShader(handSkin, "right hand skin must receive the blue silhouette material");
                }

                AssertBlueShader(bodySkin[0], "body skin must visibly receive the blue silhouette material");
                AssertBlueShader(headSkin, "head skin must receive the blue silhouette material");
                Assert.IsTrue(headSkin.enabled, "third-person Blue must leave head skin visible");
                foreach (Renderer handSkin in leftHandSkin)
                    Assert.AreEqual(originalEnabled[IndexOfRenderer(renderers, handSkin)], handSkin.enabled,
                        "Blue must preserve the left hand mesh enabled state");
                foreach (Renderer handSkin in rightHandSkin)
                    Assert.AreEqual(originalEnabled[IndexOfRenderer(renderers, handSkin)], handSkin.enabled,
                        "Blue must preserve the right hand mesh enabled state");

                firstPerson.SetFirstPerson(true);
                foreach (SkinnedMeshRenderer head in firstPersonHead)
                    Assert.IsFalse(head.enabled,
                        "entering first person after Blue must hide every head renderer");

                // Reapplying Blue must not replace the original force-off snapshot.
                appearance.SetMode(FullBodyAppearanceMode.Blue);
                appearance.SetMode(FullBodyAppearanceMode.Realistic);
                Assert.AreEqual(FullBodyAppearanceMode.Realistic, appearance.Mode);
                AssertOriginalMaterials(renderers, originalMaterials,
                    "Realistic must restore each original material slot after repeated Blue");
                AssertOriginalForceOff(renderers, originalForceOff,
                    "Realistic must restore each renderer's exact pre-Blue forceRenderingOff value");
                AssertEnabledAfterFirstPerson(renderers, originalEnabled, firstPersonHead,
                    "Realistic must not reveal a first-person-hidden head");
                foreach (SkinnedMeshRenderer head in firstPersonHead)
                    Assert.IsFalse(head.enabled,
                        "switching back to Realistic must preserve first-person head hiding");

                firstPerson.SetFirstPerson(false);
                foreach (SkinnedMeshRenderer head in firstPersonHead)
                {
                    int index = IndexOfRenderer(renderers, head);
                    Assert.AreEqual(originalEnabled[index], head.enabled,
                        "leaving first-person after Realistic must restore the original head state");
                }

                // Disabling the appearance controller while Blue is selected must also
                // restore materials and excluded garments without leaking the head.
                firstPerson.SetFirstPerson(true);
                appearance.SetMode(FullBodyAppearanceMode.Blue);
                appearance.enabled = false;
                // EditMode prefab instances do not dispatch MonoBehaviour.OnDisable
                // when toggling enabled; invoke only this component's restore handler
                // without triggering FirstPersonVisibility.OnDisable on the same root.
                MethodInfo onDisable = typeof(FullBodyAppearanceController).GetMethod(
                    "OnDisable", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.IsNotNull(onDisable, "the appearance restore lifecycle handler must exist");
                onDisable.Invoke(appearance, null);
                Assert.AreEqual(FullBodyAppearanceMode.Realistic, appearance.Mode,
                    "the OnDisable restore handler must leave its reported mode realistic");
                Assert.IsFalse(style.IsBlueApplied,
                    "the OnDisable restore handler must clear the applied Blue material state");
                AssertOriginalMaterials(renderers, originalMaterials,
                    "the OnDisable restore handler must restore every original material slot");
                AssertOriginalForceOff(renderers, originalForceOff,
                    "the OnDisable restore handler must restore exact garment visibility");
                foreach (SkinnedMeshRenderer head in firstPersonHead)
                    Assert.IsFalse(head.enabled,
                        "the OnDisable restore handler must not undo first-person head hiding");

                firstPerson.SetFirstPerson(false);
                Assert.IsFalse(firstPerson.FirstPersonActive);
                foreach (SkinnedMeshRenderer head in firstPersonHead)
                {
                    int index = IndexOfRenderer(renderers, head);
                    Assert.IsTrue(index >= 0);
                    Assert.AreEqual(originalEnabled[index], head.enabled,
                        "leaving first-person must restore the head's exact original enabled state");
                }
                AssertOriginalMaterials(renderers, originalMaterials,
                    "leaving first-person must not change restored realistic materials");
            }
            finally
            {
                Destroy(avatar);
            }
        }

        static Material[][] SnapshotMaterials(Renderer[] renderers)
        {
            var snapshot = new Material[renderers.Length][];
            for (int i = 0; i < renderers.Length; i++)
                snapshot[i] = (Material[])renderers[i].sharedMaterials.Clone();
            return snapshot;
        }

        static bool[] SnapshotForceRenderingOff(Renderer[] renderers)
        {
            var snapshot = new bool[renderers.Length];
            for (int i = 0; i < renderers.Length; i++) snapshot[i] = renderers[i].forceRenderingOff;
            return snapshot;
        }

        static bool[] SnapshotEnabled(Renderer[] renderers)
        {
            var snapshot = new bool[renderers.Length];
            for (int i = 0; i < renderers.Length; i++) snapshot[i] = renderers[i].enabled;
            return snapshot;
        }

        static Renderer[] FindByObjectName(Renderer[] renderers, string objectName)
        {
            var matches = new List<Renderer>();
            foreach (Renderer renderer in renderers)
                if (renderer && renderer.gameObject.name == objectName)
                    matches.Add(renderer);
            return matches.ToArray();
        }

        static Renderer[] FindHandRenderers(Transform avatarRoot, string handRootName)
        {
            Transform handRoot = FindTransformByName(avatarRoot, handRootName);
            return handRoot ? handRoot.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
        }

        static Transform FindTransformByName(Transform root, string objectName)
        {
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
                if (candidate.name == objectName)
                    return candidate;
            return null;
        }

        static Renderer FindByOriginalMaterialToken(Renderer[] renderers, Material[][] originals, string token)
        {
            for (int i = 0; i < renderers.Length; i++)
                foreach (Material material in originals[i])
                    if (material && material.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                        return renderers[i];
            return null;
        }

        static bool ContainsRenderer(Renderer[] renderers, Renderer target) => IndexOfRenderer(renderers, target) >= 0;

        static int IndexOfRenderer(Renderer[] renderers, Renderer target)
        {
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] == target)
                    return i;
            return -1;
        }

        static void AssertExcludedAndUnmodified(Renderer target, Renderer[] blueHidden,
            Renderer[] allRenderers, Material[][] originals, bool[] originalEnabled, string label)
        {
            Assert.IsTrue(ContainsRenderer(blueHidden, target), label + " must be in BlueHiddenRenderers");
            Assert.IsTrue(target.forceRenderingOff, label + " must be force-hidden during Blue");
            int index = IndexOfRenderer(allRenderers, target);
            Assert.GreaterOrEqual(index, 0);
            Assert.AreEqual(originalEnabled[index], target.enabled,
                label + " must preserve its component enabled state while force-hidden");
            Material[] current = target.sharedMaterials;
            Assert.AreEqual(originals[index].Length, current.Length,
                label + " material slots must not be replaced while excluded");
            for (int slot = 0; slot < current.Length; slot++)
                Assert.AreSame(originals[index][slot], current[slot],
                    label + " original material slot " + slot + " must remain intact in Blue");
        }

        static void AssertBlueShader(Renderer renderer, string message)
        {
            Material[] materials = renderer.sharedMaterials;
            Assert.Greater(materials.Length, 0, message);
            foreach (Material material in materials)
            {
                Assert.IsNotNull(material, message);
                Assert.AreEqual(AvatarVisualStyle.ShaderName, material.shader.name, message);
            }
        }

        static void AssertOriginalMaterials(Renderer[] renderers, Material[][] originals, string message)
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] current = renderers[i].sharedMaterials;
                Assert.AreEqual(originals[i].Length, current.Length, message + " (" + renderers[i].name + ")");
                for (int slot = 0; slot < current.Length; slot++)
                    Assert.AreSame(originals[i][slot], current[slot],
                        message + " (" + renderers[i].name + " slot " + slot + ")");
            }
        }

        static void AssertOriginalForceOff(Renderer[] renderers, bool[] originalForceOff, string message)
        {
            for (int i = 0; i < renderers.Length; i++)
                Assert.AreEqual(originalForceOff[i], renderers[i].forceRenderingOff,
                    message + " (" + renderers[i].name + ")");
        }

        static void AssertEnabledAfterFirstPerson(Renderer[] renderers, bool[] originalEnabled,
            Renderer[] firstPersonHead, string message)
        {
            for (int i = 0; i < renderers.Length; i++)
            {
                bool expected = ContainsRenderer(firstPersonHead, renderers[i]) ? false : originalEnabled[i];
                Assert.AreEqual(expected, renderers[i].enabled, message + " (" + renderers[i].name + ")");
            }
        }

        static void Destroy(UnityEngine.Object o)
        {
            if (o)
                UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
