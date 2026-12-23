#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Diagnostics;
using Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class CODEXH12005ScenePlayModeTests
    {
        public const string ScenePath =
            "Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity";

        [Test]
        [Category("CODEXH12005")]
        public void StandardTouchTypingFingerAssignmentsCoverAllQwertyLetters()
        {
            string[] rows = { "QWERTYUIOP", "ASDFGHJKL", "ZXCVBNM" };
            KeyboardLab.Finger[][] expected =
            {
                new[]
                {
                    KeyboardLab.Finger.LeftPinky, KeyboardLab.Finger.LeftRing,
                    KeyboardLab.Finger.LeftMiddle, KeyboardLab.Finger.LeftIndex,
                    KeyboardLab.Finger.LeftIndex, KeyboardLab.Finger.RightIndex,
                    KeyboardLab.Finger.RightIndex, KeyboardLab.Finger.RightMiddle,
                    KeyboardLab.Finger.RightRing, KeyboardLab.Finger.RightPinky,
                },
                new[]
                {
                    KeyboardLab.Finger.LeftPinky, KeyboardLab.Finger.LeftRing,
                    KeyboardLab.Finger.LeftMiddle, KeyboardLab.Finger.LeftIndex,
                    KeyboardLab.Finger.LeftIndex, KeyboardLab.Finger.RightIndex,
                    KeyboardLab.Finger.RightIndex, KeyboardLab.Finger.RightMiddle,
                    KeyboardLab.Finger.RightRing,
                },
                new[]
                {
                    KeyboardLab.Finger.LeftPinky, KeyboardLab.Finger.LeftRing,
                    KeyboardLab.Finger.LeftMiddle, KeyboardLab.Finger.LeftIndex,
                    KeyboardLab.Finger.LeftIndex, KeyboardLab.Finger.RightIndex,
                    KeyboardLab.Finger.RightIndex,
                },
            };

            for (int row = 0; row < rows.Length; row++)
            {
                Assert.That(expected[row], Has.Length.EqualTo(rows[row].Length));
                for (int column = 0; column < rows[row].Length; column++)
                    Assert.That(KeyboardLab.FingerFor(rows[row][column]),
                        Is.EqualTo(expected[row][column]),
                        "standard typing assignment for " + rows[row][column]);
            }
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator StandardTouchTypingRejectsWrongFingerAndRequiresOppositePinkyShift()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 4; i++) yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.softwarePoseSource, Is.Not.Null);
            Assert.That(driver.keyboard.TouchMode, Is.EqualTo(KeyboardTouchMode.FreeTouch));
            Assert.That(driver.SetKeyboardTouchMode(KeyboardTouchMode.StandardTouchTyping), Is.True);

            yield return TapKeyboardTarget(driver, router, "A",
                FingerContactHand.Right, FingerContactFinger.Index);
            Assert.That(driver.keyboard.Text, Is.Empty,
                "a wrong spatial finger must not commit a letter in standard typing mode");
            FingertipTextEvent wrongFinger = driver.keyboard.Trace.Last(x =>
                x.Target == "A" && x.RefusalReason.StartsWith("standard_touch_wrong_finger"));
            Assert.That(wrongFinger.Tip.Side, Is.EqualTo(FingertipIdentity.HandSide.Right));
            Assert.That(wrongFinger.Tip.Finger, Is.EqualTo(FingertipIdentity.Kind.Index));
            Assert.That(wrongFinger.Accepted, Is.False);
            Assert.That(wrongFinger.Applied, Is.False);

            yield return TapKeyboardTarget(driver, router, "A",
                FingerContactHand.Left, FingerContactFinger.Little);
            Assert.That(driver.keyboard.Text, Is.EqualTo("a"));

            KeyboardTargetDescriptor shiftDescriptor = router.keyboardTargetDescriptors
                .Single(x => x.Label == "Right Shift");
            GraspGeometryTarget shiftTarget = router.targets.Single(x => x != null &&
                x.objectId == shiftDescriptor.ObjectId);
            Assert.That(shiftTarget.TryProject(shiftTarget.transform.position,
                out var shiftProjection), Is.True);
            InteractiveHandPoseController.HandControls right = driver.softwarePoseSource.right;
            ElenaSkinContactSampler rightSampler = router.handSamplers[(int)FingerContactHand.Right];
            Vector3 shiftPoint = shiftTarget.transform.position;
            Vector3 shiftApproach = shiftPoint + shiftProjection.SurfaceNormalWorld * 0.04f;
            SetFingerPoseAtTarget(right, driver.softwarePoseSource.boardFrame,
                shiftTarget, FingerContactHand.Right, FingerContactFinger.Little, true);
            for (int i = 0; i < 4; i++) yield return null;
            yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                rightSampler, FingerContactFinger.Little, shiftApproach);
            for (int step = 1; step <= 4; step++)
                yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                    rightSampler, FingerContactFinger.Little,
                    Vector3.Lerp(shiftApproach, shiftPoint, step / 4f));
            for (int i = 0; i < 5; i++) yield return null;
            Assert.That(driver.keyboard.IsShiftHeld, Is.True,
                "the right pinky Shift must remain held while the left hand types");

            yield return TapKeyboardTarget(driver, router, "A",
                FingerContactHand.Left, FingerContactFinger.Little);
            Assert.That(driver.keyboard.Text, Is.EqualTo("aA"),
                "uppercase A must accept the opposite-hand right pinky Shift chord");
            Assert.That(driver.keyboard.Trace.Any(x => x.Target == "A" && x.Applied &&
                x.Key == 'A' && x.TouchMode == KeyboardTouchMode.StandardTouchTyping.ToString()), Is.True);

            Assert.That(driver.SetKeyboardTouchMode(KeyboardTouchMode.FreeTouch), Is.True);
            for (int i = 0; i < 8; i++) yield return null;
            Assert.That(driver.keyboard.ActiveEpisodeCount, Is.Zero,
                "switching touch modes must drain the old contact episode through Host cancellation");
            Assert.That(driver.keyboard.IsShiftHeld, Is.False,
                "mode switching must cancel the prior Shift latch");
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator IntegratedSceneHasOneSharedHostChainAndSupportsLabModesAndViews()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router.handSamplers, Has.Length.EqualTo(2),
                "the saved R24 scene must serialize both contact samplers on scene-owned objects");
            Assert.That(router.handSamplers.All(sampler => sampler != null), Is.True,
                "the saved R24 scene must not rely on nested hand-prefab component overrides");
            Assert.That(router.handSamplers.Select(sampler => sampler.hand),
                Is.EqualTo(new[] { FingerContactHand.Left, FingerContactHand.Right }));
            Assert.That(router.handSamplers.All(sampler => sampler.IsResolved &&
                sampler.handDriver != null && sampler.skinRenderer != null &&
                sampler.skinRenderer.sharedMesh != null), Is.True,
                "each scene sampler must resolve its existing Elena hand rig");
            Assert.That(Object.FindObjectsOfType<ElenaSkinContactSampler>(true).Length, Is.EqualTo(2),
                "the integrated scene must have one sampler per hand");
            Assert.That(router.host, Is.Not.Null);
            Assert.That(router.inputRouter, Is.Not.Null);
            Assert.That(router.keyboard, Is.Not.Null);
            Assert.That(router.piano, Is.Not.Null);
            Assert.That(Object.FindObjectsOfType<DexterousInputLabBridge>(true).Length, Is.EqualTo(1),
                "the R24 scene must have exactly one Host-event keyboard consumer");
            Assert.That(Object.FindObjectsOfType<PianoLabSceneDriver>(true).Length, Is.EqualTo(1),
                "the R24 scene must have exactly one piano event consumer");
            Assert.That(Object.FindObjectsOfType<KeyboardContactIngress>(true).Length, Is.Zero,
                "the older H12-101 ingress must not be attached beside the R24 ten-finger path");
            Assert.That(Object.FindObjectsOfType<KeyboardContactBridge>(true).Length, Is.Zero,
                "the older H12-101 bridge must not become a second Host consumer");
            Assert.That(Object.FindObjectsOfType<KeyboardLabSceneDriver>(true).Length, Is.Zero,
                "the scripted keyboard probe is test-only and must not drive R24 runtime input");
            Assert.That(Object.FindObjectsOfType<VirtualHandHost>(true).Length, Is.EqualTo(1));
            Assert.That(Object.FindObjectsOfType<HandInputRouter>(true).Length, Is.EqualTo(1));
            Assert.That(Object.FindObjectsOfType<HandRigDriver>(true).Length, Is.EqualTo(2));
            Assert.That(router.keyboardTargetDescriptors.Length, Is.EqualTo(31));
            Assert.That(router.piano.KeyMap.Count, Is.EqualTo(24));
            Renderer[] keyboardModeRenderers = GetModeVisualRenderers(driver.keyboardModeVisualRoots);
            Renderer[] pianoModeRenderers = GetModeVisualRenderers(driver.pianoModeVisualRoots);
            TextMesh keyboardHeader = Object.FindObjectsOfType<TextMesh>(true)
                .Single(x => x.text == "QWERTY");
            Renderer keyboardHeaderRenderer = keyboardHeader.GetComponent<Renderer>();
            Assert.That(keyboardModeRenderers.Length, Is.GreaterThan(0));
            Assert.That(pianoModeRenderers.Length, Is.GreaterThan(0));
            Assert.That(keyboardModeRenderers, Does.Contain(keyboardHeaderRenderer),
                "the compact keyboard caption must follow keyboard mode visibility");
            Assert.That(keyboardModeRenderers.All(x => x.enabled), Is.True);
            Assert.That(pianoModeRenderers.Any(x => x.enabled), Is.False);

            driver.SetView(true);
            Assert.That(driver.firstPersonCamera.enabled, Is.True);
            Assert.That(driver.externalCamera.enabled, Is.False);
            driver.SetView(false);
            Assert.That(driver.firstPersonCamera.enabled, Is.False);
            Assert.That(driver.externalCamera.enabled, Is.True);
            driver.SetMode(DexterousInputLabMode.Piano);
            Assert.That(router.Mode, Is.EqualTo(DexterousInputLabMode.Piano));
            Assert.That(keyboardModeRenderers.Any(x => x.enabled), Is.False);
            Assert.That(pianoModeRenderers.All(x => x.enabled), Is.True);
            driver.SetMode(DexterousInputLabMode.FreePractice);
            Assert.That(router.Mode, Is.EqualTo(DexterousInputLabMode.FreePractice));
            Assert.That(keyboardModeRenderers.All(x => x.enabled), Is.True);
            Assert.That(pianoModeRenderers.All(x => x.enabled), Is.True);
            driver.SetMode(DexterousInputLabMode.Keyboard);
            Assert.That(router.Mode, Is.EqualTo(DexterousInputLabMode.Keyboard));
            Assert.That(keyboardModeRenderers.All(x => x.enabled), Is.True);
            Assert.That(pianoModeRenderers.Any(x => x.enabled), Is.False);

            int before = router.DrainCalls;
            yield return null;
            Assert.That(router.DrainCalls - before, Is.EqualTo(1));
            Assert.That(Object.FindObjectsOfType<HostContactBatchRouter>(true).Length, Is.EqualTo(1));
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);
            Assert.That(router.host.TryGetContactFrame(Neuralife.VirtualHand.SeatedHandSide.Left,
                out _, out _, out _), Is.True);
            Assert.That(router.host.TryGetContactFrame(Neuralife.VirtualHand.SeatedHandSide.Right,
                out _, out _, out _), Is.True);
            Assert.That(router.SubmitAttempts, Is.GreaterThan(0));
            Assert.That(router.ActiveObjectByActor.Count, Is.Zero);
            Assert.That(router.keyboard.Text, Is.Empty);
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator KeyboardCapsMatchContactGeometryAndTypingStartsWithoutCalibrationPanels()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 4; i++) yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.softwarePoseSource, Is.Not.Null);
            Assert.That(driver.softwarePoseSource.showPoseControls, Is.False,
                "normal typing should not be covered by software calibration sliders");
            driver.SetCalibrationMode(true);
            Assert.That(driver.softwarePoseSource.showPoseControls, Is.True);
            Assert.That(driver.showDiagnostics, Is.True);
            driver.SetCalibrationMode(false);
            Assert.That(driver.softwarePoseSource.showPoseControls, Is.False);
            Assert.That(driver.showDiagnostics, Is.False);
            driver.softwarePoseSource.BeginNewEpoch();
            for (int frame = 0; frame < 20; frame++) yield return null;

            MeshRenderer[] bareForearms = Object.FindObjectsOfType<MeshRenderer>(true)
                .Where(x => x != null && x.name.StartsWith("BareForearmVisual_",
                    System.StringComparison.Ordinal)).ToArray();
            Assert.That(bareForearms.Length, Is.EqualTo(2),
                "both Elena wrists must have a bare forearm visual");
            Assert.That(bareForearms.All(x => x.enabled && x.GetComponent<MeshFilter>() != null &&
                x.GetComponent<MeshFilter>().sharedMesh != null && x.GetComponent<Collider>() == null),
                Is.True, "bare forearms are render-only skin meshes, without contact colliders");
            FirstPersonWrist[] wrists = Object.FindObjectsOfType<FirstPersonWrist>(true);
            Assert.That(wrists.Length, Is.EqualTo(2));
            foreach (MeshRenderer forearm in bareForearms)
            {
                FirstPersonWrist wrist = wrists.Single(x => x.visualRoot == forearm.transform.parent);
                Assert.That(Vector3.Dot(forearm.transform.forward, wrist.transform.forward),
                    Is.GreaterThan(0.99f), "forearm axis follows its tracked wrist orientation");
                Assert.That(forearm.bounds.size.magnitude, Is.GreaterThan(0.20f),
                    "bare forearm must extend visibly beyond the wrist");
                Debug.Log("[CODEX-H12-005] BareForearm=" + forearm.name +
                    " wrist=" + wrist.transform.position.ToString("F3") +
                    " forward=" + forearm.transform.forward.ToString("F2") +
                    " bounds=" + forearm.bounds.size.ToString("F3"));
            }
            Assert.That(Object.FindObjectsOfType<ContinuousArmSleeve>(true), Is.Empty,
                "the dexterous lab must not render cloth arm sleeves");
            Renderer[] wovenCuffs = Object.FindObjectsOfType<Transform>(true)
                .Where(x => x != null && x.name == "Woven wrist cuff")
                .Select(x => x.GetComponent<Renderer>()).Where(x => x != null).ToArray();
            Assert.That(wovenCuffs.Length, Is.EqualTo(2));
            Assert.That(wovenCuffs.Any(x => x.enabled), Is.False,
                "the imported wrist cuffs must stay hidden in this bare-forearm scene");

            Assert.That(router.keyboardTargetDescriptors.Length, Is.EqualTo(31));
            Assert.That(router.keyboardTargetDescriptors.Where(x => x.Function == FunctionKey.Shift)
                .Select(x => x.Label), Is.EquivalentTo(new[] { "Shift", "Right Shift" }));
            Transform board = router.board;
            Transform keyVisuals = board.Find("KeyboardKeyVisuals_KeyboardBoardMeshBuilder/Keys");
            Assert.That(keyVisuals, Is.Not.Null);
            Assert.That(keyVisuals.childCount, Is.EqualTo(26));

            foreach (KeyboardTargetDescriptor descriptor in router.keyboardTargetDescriptors)
            {
                GraspGeometryTarget target = router.targets.Single(x => x != null &&
                    x.objectId == descriptor.ObjectId);
                KeyboardVisualKey visual = driver.keyboardVisuals.Single(x =>
                    x.ObjectId == descriptor.ObjectId);
                Assert.That(visual.KeyRenderer, Is.Not.Null, descriptor.Label);
                Assert.That(visual.KeyRenderer.bounds.size.x,
                    Is.EqualTo(target.boxSizeM.x).Within(0.0001f), descriptor.Label + " width");
                Assert.That(visual.KeyRenderer.bounds.size.z,
                    Is.EqualTo(target.boxSizeM.z).Within(0.0001f), descriptor.Label + " depth");
                if (descriptor.Kind == KeyboardTargetKind.Letter)
                {
                    Assert.That(target.boxSizeM.x,
                        Is.EqualTo(VirtualKeyboardGeometry.KeyExtentUM * 1e-6f).Within(1e-6f));
                    Assert.That(target.boxSizeM.z,
                        Is.EqualTo(VirtualKeyboardGeometry.KeyExtentUM * 1e-6f).Within(1e-6f));
                    Assert.That(visual.KeyRenderer.transform.parent, Is.EqualTo(keyVisuals));
                }
            }

            TextMesh[] labels = Object.FindObjectsOfType<TextMesh>(true);
            Assert.That(labels.Count(x => x.text == "A"), Is.EqualTo(1));
            Assert.That(labels.Any(x => x.text == "Right Shift"), Is.True);
            TextMesh letterLabel = labels.Single(x => x.gameObject.name == "KeyLabel_A");
            Assert.That(letterLabel.characterSize, Is.EqualTo(0.0065f).Within(0.00001f));
            Assert.That(letterLabel.transform.lossyScale.x, Is.EqualTo(1f).Within(0.0001f),
                "letter labels must not inherit the 17 mm keycap scale");
            Renderer letterCap = driver.keyboardVisuals.Single(x => x.ObjectId == 1001).KeyRenderer;
            Assert.That(letterCap.bounds.max.y,
                Is.EqualTo(board.position.y).Within(0.0002f),
                "letter keycaps must sit above the board slab instead of being hidden below it");
            Assert.That(letterLabel.transform.position.y - letterCap.bounds.max.y,
                Is.EqualTo(0.0006f).Within(0.0002f),
                "letter labels must be just above the visible keycap face");

            var tipHeights = new List<string>();
            var tipHeightChecks = new List<KeyValuePair<string, float>>();
            foreach (FingerContactHand hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
            {
                SeatedHandSide side = hand == FingerContactHand.Left
                    ? SeatedHandSide.Left : SeatedHandSide.Right;
                var retargeted = new float[20];
                bool hasRetargeted = driver.trackedProvider.TryGetRetargetedControls(side, retargeted);
                InteractiveHandPoseController.HandControls controls = hand == FingerContactHand.Left
                    ? driver.softwarePoseSource.left : driver.softwarePoseSource.right;
                Debug.Log("[CODEX-H12-005] HomeRowControls=" + hand +
                    " sourceSpread=" + string.Join(",", new[] { 1, 2, 3, 4 }.Select(controls.Spread)) +
                    " mappedSpread=" + (hasRetargeted
                        ? string.Join(",", new[] { retargeted[7], retargeted[11], retargeted[15], retargeted[19] }
                            .Select(x => x.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)))
                        : "unavailable"));
            }
            foreach (ElenaSkinContactSampler sampler in router.handSamplers)
            {
                foreach (FingerContactFinger finger in System.Enum.GetValues(typeof(FingerContactFinger)))
                {
                    if (!sampler.TryGetTipTransform(finger, out Transform tip, out _)) continue;
                    Vector3 localTip = board.InverseTransformPoint(tip.position);
                    float height = localTip.y;
                    bool hasCandidate = VirtualKeyboardGeometry.TryGetCandidate(
                        localTip.x, localTip.z, localTip.y, out VirtualKeyboardGeometry.Candidate candidate);
                    string label = sampler.hand + "." + finger;
                    tipHeightChecks.Add(new KeyValuePair<string, float>(label, height));
                    tipHeights.Add(label + "=" +
                        height.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                        "@u" + localTip.x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                        "v" + localTip.z.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                        (hasCandidate ? ":" + candidate.Key : ":gap"));
                }
            }
            Debug.Log("[CODEX-H12-005] DefaultHomeRowTipHeightsM=" +
                string.Join(",", tipHeights));
            foreach (KeyValuePair<string, float> sample in tipHeightChecks)
                Assert.That(sample.Value, Is.InRange(-0.005f, 0.040f),
                    sample.Key + " should hover at the home row, height=" + sample.Value);

            string firstPersonScreenshot = SaveCameraEvidence(driver.firstPersonCamera,
                "r24-keyboard-layout-v25-first-person.png");
            driver.SetView(false);
            yield return null;
            string externalScreenshot = SaveCameraEvidence(driver.externalCamera,
                "r24-keyboard-layout-v25-external.png");
            TestContext.Progress.WriteLine("KeyboardLayoutScreenshots=" +
                firstPersonScreenshot + ";" + externalScreenshot);
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator UserControlledArbitraryFingerTypesSpatialTargetAndReleases()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);

            GameObject eventCaptureObject = new GameObject("R24_HostEventCapture");
            CODEXH12005HostEventCapture eventCapture =
                eventCaptureObject.AddComponent<CODEXH12005HostEventCapture>();
            eventCapture.router = router;

            KeyboardTargetDescriptor q = router.keyboardTargetDescriptors.Single(x => x.Label == "Q");
            GraspGeometryTarget target = router.targets.Single(x => x != null &&
                x.objectId == q.ObjectId);
            Assert.That(target, Is.Not.Null);

            InteractiveHandPoseController.HandControls right = driver.softwarePoseSource.right;
            driver.SetView(false);
            driver.referenceText = "q";
            driver.BeginTrial();
            for (int i = 0; i < 4 && !driver.TrialStarted; i++) yield return null;
            Assert.That(driver.TrialStarted, Is.True, "keyboard trial clock did not start");
            SetFingerPoseAtTarget(right, driver.softwarePoseSource.boardFrame,
                target, FingerContactHand.Right, FingerContactFinger.Middle, true);
            for (int i = 0; i < 4; i++) yield return null;

            Assert.That(target.TryProject(target.transform.position,
                out GraspGeometryTarget.Projection centerProjection), Is.True);
            Assert.That(centerProjection.SignedDistanceM, Is.LessThanOrEqualTo(-0.005f),
                "the selected keyboard target must have enough authored depth for the frozen contact enter threshold");
            Vector3 contactPoint = target.transform.position;
            Vector3 startPoint = contactPoint + centerProjection.SurfaceNormalWorld * 0.04f;
            ElenaSkinContactSampler sampler = router.handSamplers[(int)FingerContactHand.Right];
            yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                sampler, FingerContactFinger.Middle, startPoint);

            Assert.That(sampler.TryGetTipTransform(FingerContactFinger.Middle,
                out Transform alignedTip, out _), Is.True);
            Assert.That(Vector3.Distance(alignedTip.position, startPoint), Is.LessThan(0.01f),
                "software source did not align its actual Elena fingertip with the selected target approach point");

            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(startPoint, contactPoint, step / 4f);
                yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                    sampler, FingerContactFinger.Middle, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;

            bool hasTip = router.handSamplers[(int)FingerContactHand.Right].TryGetTipTransform(
                FingerContactFinger.Middle, out Transform liveTip, out _);
            GraspGeometryTarget.Projection liveProjection = default;
            bool hasProjection = hasTip && target.TryProject(liveTip.position, out liveProjection);
            string traceSummary = string.Join(";", router.keyboard.Trace.Select(x =>
                x.Kind + "/" + x.Target + "/" + x.RefusalReason + "/" + x.InputSource));
            object contactSide = typeof(VirtualHandHost).GetField("_rightContact",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(router.host);
            bool[] needsSeparation = (bool[])contactSide.GetType().GetField("NeedsSeparation").GetValue(contactSide);
            long[] lastSamples = (long[])contactSide.GetType().GetField("LastSample").GetValue(contactSide);
            object contactMachine = typeof(VirtualHandHost).GetField("_contacts",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(router.host);
            float enterThreshold = (float)contactMachine.GetType().GetField("EnterThreshold").GetValue(contactMachine);
            string nearbyTargets = string.Join(",", router.targets.Where(candidate => candidate != null &&
                candidate.TryProject(liveTip.position, out var candidateProjection) &&
                candidateProjection.SignedDistanceM < 0.05f).Select(candidate =>
                candidate.objectId + ":" +
                (candidate.TryProject(liveTip.position, out var candidateProjection)
                    ? candidateProjection.SignedDistanceM.ToString("R") : "invalid")));
            Assert.That(router.keyboard.Text, Is.EqualTo("q"),
                "submit=" + router.SubmitAttempts + ",hostRefused=" + router.HostSubmitRefusals +
                ",drained=" + router.DrainedEventCount + ",missing=" + router.MissingFrameCount +
                ",lastRefusal=" + router.LastRefusal + ",hasTip=" + hasTip +
                ",tip=" + (hasTip ? liveTip.position.ToString("F4") : "none") +
                ",projection=" + (hasProjection ? liveProjection.SignedDistanceM.ToString("F4") : "none") +
                ",projectionExact=" + (hasProjection ? liveProjection.SignedDistanceM.ToString("R") : "none") +
                ",threshold=" + enterThreshold.ToString("R") + ",nearTargets=" + nearbyTargets +
                ",needsSeparation=" + needsSeparation[(int)FingerContactFinger.Middle] +
                ",lastSample=" + lastSamples[(int)FingerContactFinger.Middle] +
                ",target=" + target.transform.position.ToString("F4") +
                ",frameWrist=" + driver.trackedProvider.GetFrame(Neuralife.VirtualHand.SeatedHandSide.Right).wristPosition.ToString("F4") +
                ",wristTransform=" + router.inputRouter.controllerPair.rightWrist.transform.position.ToString("F4") +
                ",rigRoot=" + sampler.handDriver.transform.position.ToString("F4") +
                ",rightSource=" + router.inputRouter.controllerPair.RightSource +
                ",leftSource=" + router.inputRouter.controllerPair.LeftSource +
                ",trace=" + traceSummary);
            FingertipTextEvent down = router.keyboard.Trace.First(x => x.Kind == "Down");
            Assert.That(down.Tip.Side, Is.EqualTo(FingertipIdentity.HandSide.Right));
            Assert.That(down.Tip.Finger, Is.EqualTo(FingertipIdentity.Kind.Middle));
            Assert.That(down.Target, Is.EqualTo("Q"));
            Assert.That(down.InputSource, Is.EqualTo("replay"));
            Assert.That(down.PoseControlSource, Is.EqualTo("software_replay_slider_control"));
            Assert.That(down.IsMeasured, Is.False);
            Assert.That(down.TruthSource, Is.EqualTo(FingerContactTruthSource.InferredContact.ToString()));

            for (int i = 0; i < 2; i++) yield return null;
            string screenshotPath = SaveCameraEvidence(driver.externalCamera,
                "r24-arbitrary-release-contact.png");
            TestContext.Progress.WriteLine("RuntimeScreenshot=" + screenshotPath +
                "; graphics=" + SystemInfo.graphicsDeviceType);

            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(contactPoint, startPoint, step / 4f);
                yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                    sampler, FingerContactFinger.Middle, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;
            string terminalHistory = string.Join(";", eventCapture.Events
                .Where(x => x.Hand == FingerContactHand.Right &&
                    x.Finger == FingerContactFinger.Middle &&
                    x.ObjectId == q.ObjectId &&
                    (x.Type == FingerContactEventType.Up ||
                     x.Type == FingerContactEventType.Cancel))
                .Select(x => x.Type + ":" + x.CancelReason + "@" + x.Time.ToString("R")));
            Assert.That(router.keyboard.ActiveEpisodeCount, Is.Zero);
            Assert.That(eventCapture.Events.Any(x =>
                x.Hand == FingerContactHand.Right &&
                x.Finger == FingerContactFinger.Middle &&
                x.ObjectId == q.ObjectId &&
                x.Type == FingerContactEventType.Up), Is.True,
                "the public Host must emit a clean Up for the same arbitrary finger and target; terminals=" +
                terminalHistory);
            Assert.That(router.keyboard.Trace.Any(x => x.Kind == "Up"), Is.True,
                "release did not produce Up; active=" + router.keyboard.ActiveEpisodeCount +
                ",hostEvents=" + router.DrainedEventCount + ",activeActors=" +
                router.ActiveObjectByActor.Count + ",trace=" + string.Join(";",
                    router.keyboard.Trace.Select(x => x.Kind + "/" + x.RefusalReason + "/" + x.Target)) +
                ",terminals=" + terminalHistory);
            driver.EndTrial();
            SaveSessionEvidence(driver, "r24-arbitrary-release-input.json");
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator SpatialShiftAndLetterUseTwoIndependentFingerEpisodes()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);

            KeyboardTargetDescriptor shiftDescriptor = router.keyboardTargetDescriptors
                .Single(x => x.Label == "Shift");
            KeyboardTargetDescriptor aDescriptor = router.keyboardTargetDescriptors
                .Single(x => x.Label == "A");
            KeyboardTargetDescriptor bDescriptor = router.keyboardTargetDescriptors
                .Single(x => x.Label == "B");
            GraspGeometryTarget shiftTarget = router.targets.Single(x => x != null &&
                x.objectId == shiftDescriptor.ObjectId);
            GraspGeometryTarget aTarget = router.targets.Single(x => x != null &&
                x.objectId == aDescriptor.ObjectId);
            GraspGeometryTarget bTarget = router.targets.Single(x => x != null &&
                x.objectId == bDescriptor.ObjectId);
            Assert.That(shiftTarget.TryProject(shiftTarget.transform.position, out var shiftCenter), Is.True);
            Assert.That(aTarget.TryProject(aTarget.transform.position, out var aCenter), Is.True);
            Assert.That(bTarget.TryProject(bTarget.transform.position, out var bCenter), Is.True);
            Assert.That(shiftCenter.SignedDistanceM, Is.LessThanOrEqualTo(-0.005f));
            Assert.That(aCenter.SignedDistanceM, Is.LessThanOrEqualTo(-0.005f));

            driver.SetView(false);
            driver.referenceText = "Ab";
            driver.BeginTrial();
            for (int i = 0; i < 4 && !driver.TrialStarted; i++) yield return null;
            Assert.That(driver.TrialStarted, Is.True, "keyboard trial clock did not start");
            Vector3 shiftPoint = shiftTarget.transform.position;
            Vector3 shiftApproach = shiftPoint + shiftCenter.SurfaceNormalWorld * 0.04f;
            Vector3 aPoint = aTarget.transform.position;
            Vector3 aApproach = aPoint + aCenter.SurfaceNormalWorld * 0.04f;
            InteractiveHandPoseController.HandControls left = driver.softwarePoseSource.left;
            InteractiveHandPoseController.HandControls right = driver.softwarePoseSource.right;
            ElenaSkinContactSampler leftSampler = router.handSamplers[(int)FingerContactHand.Left];
            ElenaSkinContactSampler rightSampler = router.handSamplers[(int)FingerContactHand.Right];

            SetFingerPoseAtTarget(left, driver.softwarePoseSource.boardFrame,
                shiftTarget, FingerContactHand.Left, FingerContactFinger.Thumb, true);
            for (int i = 0; i < 4; i++) yield return null;
            yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                leftSampler, FingerContactFinger.Thumb, shiftApproach);
            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(shiftApproach, shiftPoint, step / 4f);
                yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                    leftSampler, FingerContactFinger.Thumb, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;
            Assert.That(driver.keyboard.IsShiftHeld, Is.True,
                "actual left-thumb contact with the Shift target did not latch Shift");
            Assert.That(driver.keyboard.ActiveEpisodeCount, Is.EqualTo(1));

            SetFingerPoseAtTarget(right, driver.softwarePoseSource.boardFrame,
                aTarget, FingerContactHand.Right, FingerContactFinger.Little, true);
            for (int i = 0; i < 4; i++) yield return null;
            yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                rightSampler, FingerContactFinger.Little, aApproach);
            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(aApproach, aPoint, step / 4f);
                yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                    rightSampler, FingerContactFinger.Little, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;

            Assert.That(driver.keyboard.Text, Is.EqualTo("A"));
            Assert.That(driver.keyboard.ActiveEpisodeCount, Is.EqualTo(2));
            FingertipTextEvent shiftDown = driver.keyboard.Trace.Single(x =>
                x.Kind == "Down" && x.Target == "Shift");
            FingertipTextEvent letterDown = driver.keyboard.Trace.Single(x =>
                x.Kind == "Down" && x.Target == "A");
            Assert.That(shiftDown.Tip.Side, Is.EqualTo(FingertipIdentity.HandSide.Left));
            Assert.That(shiftDown.Tip.Finger, Is.EqualTo(FingertipIdentity.Kind.Thumb));
            Assert.That(letterDown.Tip.Side, Is.EqualTo(FingertipIdentity.HandSide.Right));
            Assert.That(letterDown.Tip.Finger, Is.EqualTo(FingertipIdentity.Kind.Pinky));
            Assert.That(letterDown.Key, Is.EqualTo('A'));
            Assert.That(letterDown.InputSource, Is.EqualTo("replay"));
            Assert.That(letterDown.IsMeasured, Is.False);
            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(aPoint, aApproach, step / 4f);
                yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                    rightSampler, FingerContactFinger.Little, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;
            Assert.That(driver.keyboard.IsShiftHeld, Is.True,
                "releasing the letter finger must leave the separate Shift episode latched");

            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(shiftPoint, shiftApproach, step / 4f);
                yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                    leftSampler, FingerContactFinger.Thumb, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;
            Assert.That(driver.keyboard.IsShiftHeld, Is.False);
            Assert.That(driver.keyboard.ActiveEpisodeCount, Is.Zero);
            Assert.That(driver.keyboard.Trace.Count(x => x.Kind == "Up"), Is.EqualTo(2));

            Vector3 bPoint = bTarget.transform.position;
            Vector3 bApproach = bPoint + bCenter.SurfaceNormalWorld * 0.04f;
            SetFingerPoseAtTarget(right, driver.softwarePoseSource.boardFrame,
                bTarget, FingerContactHand.Right, FingerContactFinger.Little, true);
            for (int i = 0; i < 4; i++) yield return null;
            yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                rightSampler, FingerContactFinger.Little, bApproach);
            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(bApproach, bPoint, step / 4f);
                yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                    rightSampler, FingerContactFinger.Little, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;

            Assert.That(driver.keyboard.Text, Is.EqualTo("Ab"),
                "releasing Shift must restore lowercase for the next spatial letter");
            Assert.That(driver.keyboard.IsShiftHeld, Is.False);
            Assert.That(driver.keyboard.ActiveEpisodeCount, Is.EqualTo(1));
            FingertipTextEvent lowercaseDown = driver.keyboard.Trace.Single(x =>
                x.Kind == "Down" && x.Target == "B");
            Assert.That(lowercaseDown.Key, Is.EqualTo('b'));
            string screenshotPath = SaveCameraEvidence(driver.externalCamera,
                "r24-shift-case-switch.png");
            TestContext.Progress.WriteLine("ShiftCaseSwitchScreenshot=" + screenshotPath);

            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(bPoint, bApproach, step / 4f);
                yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                    rightSampler, FingerContactFinger.Little, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;
            Assert.That(driver.keyboard.ActiveEpisodeCount, Is.Zero);
            Assert.That(driver.keyboard.Trace.Count(x => x.Kind == "Up"), Is.EqualTo(3));
            driver.EndTrial();
            SaveSessionEvidence(driver, "r24-shift-case-switch.json");
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator TrackingLossCancelsHeldShiftAndRecoveryDoesNotCreateGhostModifier()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);

            KeyboardTargetDescriptor shiftDescriptor = router.keyboardTargetDescriptors
                .Single(x => x.Label == "Shift");
            GraspGeometryTarget shiftTarget = router.targets.Single(x => x != null &&
                x.objectId == shiftDescriptor.ObjectId);
            Assert.That(shiftTarget.TryProject(shiftTarget.transform.position,
                out GraspGeometryTarget.Projection shiftProjection), Is.True);
            Assert.That(shiftProjection.SignedDistanceM, Is.LessThanOrEqualTo(-0.005f));

            driver.SetView(false);
            driver.referenceText = "a";
            driver.BeginTrial();
            for (int i = 0; i < 4 && !driver.TrialStarted; i++) yield return null;
            Assert.That(driver.TrialStarted, Is.True, "keyboard trial clock did not start");

            long initialEpoch;
            Assert.That(router.host.TryGetContactFrame(Neuralife.VirtualHand.SeatedHandSide.Left,
                out _, out initialEpoch, out _), Is.True);

            InteractiveHandPoseController.HandControls left = driver.softwarePoseSource.left;
            ElenaSkinContactSampler leftSampler = router.handSamplers[(int)FingerContactHand.Left];
            Vector3 shiftPoint = shiftTarget.transform.position;
            Vector3 shiftApproach = shiftPoint + shiftProjection.SurfaceNormalWorld * 0.04f;
            SetFingerPoseAtTarget(left, driver.softwarePoseSource.boardFrame,
                shiftTarget, FingerContactHand.Left, FingerContactFinger.Thumb, true);
            for (int i = 0; i < 4; i++) yield return null;
            yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                leftSampler, FingerContactFinger.Thumb, shiftApproach);
            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(shiftApproach, shiftPoint, step / 4f);
                yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                    leftSampler, FingerContactFinger.Thumb, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;

            Assert.That(driver.keyboard.IsShiftHeld, Is.True,
                "actual left-thumb contact with Shift did not latch the modifier");
            Assert.That(driver.keyboard.ActiveEpisodeCount, Is.EqualTo(1));

            driver.softwarePoseSource.enabled = false;
            for (int i = 0; i < 12 && driver.keyboard.ActiveEpisodeCount != 0; i++)
                yield return null;

            Assert.That(driver.keyboard.IsShiftHeld, Is.False,
                "loss of the replay source left Shift latched");
            Assert.That(driver.keyboard.ActiveEpisodeCount, Is.Zero,
                "loss of the replay source left a live keyboard episode");
            Assert.That(router.ActiveObjectByActor.Count, Is.Zero,
                "the Host adapter retained an actor after the Host cancelled its contact");
            FingertipTextEvent shiftCancel = driver.keyboard.Trace.Single(x =>
                x.Kind == "Cancel" && x.Target == "Shift");
            Assert.That(shiftCancel.Tip.Side, Is.EqualTo(FingertipIdentity.HandSide.Left));
            Assert.That(shiftCancel.Tip.Finger, Is.EqualTo(FingertipIdentity.Kind.Thumb));

            driver.softwarePoseSource.enabled = true;
            for (int i = 0; i < 20 && !driver.SoftwareReplayContactAuthorized; i++)
                yield return null;
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);

            long recoveredEpoch = -1;
            bool recoveredFrame = false;
            for (int i = 0; i < 20 && !recoveredFrame; i++)
            {
                recoveredFrame = router.host.TryGetContactFrame(
                    Neuralife.VirtualHand.SeatedHandSide.Left,
                    out _, out recoveredEpoch, out _);
                if (!recoveredFrame) yield return null;
            }
            Assert.That(recoveredFrame, Is.True, "replay source did not recover a current Host frame");
            Assert.That(recoveredEpoch, Is.GreaterThan(initialEpoch),
                "recovery must use a new source epoch");

            yield return TapKeyboardTarget(driver, router, "A",
                FingerContactHand.Right, FingerContactFinger.Little);
            Assert.That(driver.keyboard.Text, Is.EqualTo("a"),
                "the recovered source inherited the cancelled Shift modifier");
            FingertipTextEvent letterDown = driver.keyboard.Trace.Last(x =>
                x.Kind == "Down" && x.Target == "A");
            Assert.That(letterDown.Key, Is.EqualTo('a'));
            Assert.That(letterDown.Tip.Side, Is.EqualTo(FingertipIdentity.HandSide.Right));
            Assert.That(letterDown.Tip.Finger, Is.EqualTo(FingertipIdentity.Kind.Pinky));
            string screenshotPath = SaveCameraEvidence(driver.externalCamera,
                "r24-shift-tracking-loss.png");
            TestContext.Progress.WriteLine("TrackingLossRecoveryScreenshot=" + screenshotPath);

            driver.EndTrial();
            SaveSessionEvidence(driver, "r24-shift-tracking-loss.json");
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator SoftwareReplayFingerCurlMovesOnlyItsOwnTip()
        {
            var poseObject = new GameObject("H12-005 independent finger curl test");
            try
            {
                InteractiveHandPoseController source =
                    poseObject.AddComponent<InteractiveHandPoseController>();
                source.right.wristLocalPosition = new Vector3(0.10f, 0.10f, 0.10f);
                source.right.wristLocalEuler = Vector3.zero;
                for (int i = 0; i < 5; i++) source.right.SetCurl(i, 0f);

                Assert.That(source.TryGetJoints(Neuralife.VirtualHand.SeatedHandSide.Right,
                    out Neuralife.VirtualHand.Tracking.TrackedJointSample[] baseline), Is.True);
                source.right.SetCurl(1, 0.5f);
                yield return null;
                Assert.That(source.TryGetJoints(Neuralife.VirtualHand.SeatedHandSide.Right,
                    out Neuralife.VirtualHand.Tracking.TrackedJointSample[] curled), Is.True);
                Assert.That(source.InputSource, Is.EqualTo("replay"));
                Assert.That(source.ControlSourceLabel,
                    Is.EqualTo("software_replay_slider_control"));

                int[] fingertipJointIds = { 6, 11, 16, 21, 26 };
                for (int finger = 0; finger < fingertipJointIds.Length; finger++)
                {
                    int sampleIndex = fingertipJointIds[finger] - 1;
                    float displacement = Vector3.Distance(
                        baseline[sampleIndex].Pose.position, curled[sampleIndex].Pose.position);
                    if (finger == 1)
                        Assert.That(displacement, Is.GreaterThan(0.01f),
                            "the selected index curl must move the index fingertip");
                    else
                        Assert.That(displacement, Is.LessThan(1e-6f),
                            "curling the index must leave every other fingertip unchanged");
                }
            }
            finally
            {
                Object.Destroy(poseObject);
            }
            yield return null;
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator SceneReplayFingerCurlMovesTheSampledIndexTip()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 5; i++) yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.softwarePoseSource, Is.Not.Null);
            Assert.That(driver.trackedProvider.retargetingMode,
                Is.EqualTo(HandJointRetargetingMode.IndependentJointAngles),
                "R24 must exercise the per-joint candidate in the actual scene route");
            ElenaSkinContactSampler sampler = router.handSamplers.Single(x =>
                x != null && x.hand == FingerContactHand.Right);
            InteractiveHandPoseController.HandControls controls = driver.softwarePoseSource.right;
            for (int finger = 0; finger < 5; finger++)
            {
                controls.SetCurl(finger, 0f);
                controls.SetSpread(finger, 0.5f);
            }
            driver.softwarePoseSource.BeginNewEpoch();
            for (int i = 0; i < 5; i++) yield return null;
            var neutralControls = new float[20];
            Assert.That(driver.trackedProvider.TryGetRetargetedControls(
                Neuralife.VirtualHand.SeatedHandSide.Right, neutralControls), Is.True);

            controls.SetJointCurl(1, 1, 0.5f);
            for (int i = 0; i < 30; i++) yield return null;
            var pipOnlyControls = new float[20];
            Assert.That(driver.trackedProvider.TryGetRetargetedControls(
                Neuralife.VirtualHand.SeatedHandSide.Right, pipOnlyControls), Is.True);
            Assert.That(Mathf.Abs(pipOnlyControls[4] - neutralControls[4]), Is.LessThan(0.05f),
                "index MCP should stay at its neutral value");
            Assert.That(pipOnlyControls[5] - neutralControls[5], Is.GreaterThan(0.30f),
                "index PIP should flex independently");
            Assert.That(Mathf.Abs(pipOnlyControls[6] - neutralControls[6]), Is.LessThan(0.05f),
                "index DIP should stay at its neutral value");

            controls.SetJointCurl(1, 1, 0f);
            driver.softwarePoseSource.BeginNewEpoch();
            for (int i = 0; i < 5; i++) yield return null;

            var fingers = new[]
            {
                FingerContactFinger.Thumb,
                FingerContactFinger.Index,
                FingerContactFinger.Middle,
                FingerContactFinger.Ring,
                FingerContactFinger.Little,
            };
            var baseline = new Vector3[fingers.Length];
            for (int i = 0; i < fingers.Length; i++)
            {
                Assert.That(sampler.TryGetTipTransform(fingers[i], out Transform tip, out _), Is.True);
                baseline[i] = tip.position;
            }

            controls.SetCurl(1, 0.5f);
            for (int i = 0; i < 30; i++) yield return null;

            var displacement = new float[fingers.Length];
            for (int i = 0; i < fingers.Length; i++)
            {
                Assert.That(sampler.TryGetTipTransform(fingers[i], out Transform tip, out _), Is.True);
                displacement[i] = Vector3.Distance(baseline[i], tip.position);
            }

            string displacementSummary = string.Join(", ", fingers.Select((finger, index) =>
                finger + "=" + (displacement[index] * 1000f).ToString("F2",
                    System.Globalization.CultureInfo.InvariantCulture)));
            Debug.Log("[CODEX-H12-005] SceneReplayFingerTipDisplacementsMm=" +
                displacementSummary);
            Assert.That(displacement[(int)FingerContactFinger.Index], Is.GreaterThan(0.01f),
                "the scene contact sampler must read the moved right index tip; " + displacementSummary);
            for (int i = 0; i < displacement.Length; i++)
            {
                if (i == (int)FingerContactFinger.Index) continue;
                Assert.That(displacement[i], Is.LessThan(0.005f),
                    "an isolated index curl must not move an inactive fingertip by 5 mm or more; " +
                    displacementSummary);
            }
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator EveryDirectFingerJointAndSpreadMovesOnlyItsOwnSkinTip()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int frame = 0; frame < 6; frame++) yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.trackedProvider.allowDirectControlPoseFromSource, Is.True,
                "the R24 software source must drive the existing rig with all 20 independent controls");
            router.enabled = false;

            var fingers = new[]
            {
                FingerContactFinger.Thumb,
                FingerContactFinger.Index,
                FingerContactFinger.Middle,
                FingerContactFinger.Ring,
                FingerContactFinger.Little,
            };

            foreach (FingerContactHand hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
            {
                SeatedHandSide side = hand == FingerContactHand.Left
                    ? SeatedHandSide.Left : SeatedHandSide.Right;
                InteractiveHandPoseController.HandControls controls = hand == FingerContactHand.Left
                    ? driver.softwarePoseSource.left : driver.softwarePoseSource.right;
                ElenaSkinContactSampler sampler = router.handSamplers[(int)hand];

                for (int activeFinger = 0; activeFinger < 5; activeFinger++)
                for (int activeJoint = 0; activeJoint < 4; activeJoint++)
                {
                    for (int finger = 0; finger < 5; finger++)
                    {
                        for (int joint = 0; joint < 3; joint++)
                            controls.SetJointCurl(finger, joint, 0f);
                        controls.SetSpread(finger, 0.5f);
                    }
                    controls.SetSpread(0, 0.5f);
                    driver.softwarePoseSource.BeginNewEpoch();
                    for (int settle = 0; settle < 5; settle++) yield return null;

                    var baseline = new Vector3[5];
                    for (int finger = 0; finger < fingers.Length; finger++)
                    {
                        Assert.That(sampler.TryGetTipTransform(fingers[finger],
                            out Transform tip, out _), Is.True);
                        baseline[finger] = tip.position;
                    }

                    float expected;
                    int channel = activeFinger * 4 + activeJoint;
                    if (activeJoint < 3)
                    {
                        expected = 0.5f;
                        controls.SetJointCurl(activeFinger, activeJoint, expected);
                    }
                    else
                    {
                        expected = 1f;
                        controls.SetSpread(activeFinger, expected);
                    }

                    driver.softwarePoseSource.BeginNewEpoch();
                    for (int settle = 0; settle < 12; settle++) yield return null;

                    var mapped = new float[20];
                    Assert.That(driver.trackedProvider.TryGetRetargetedControls(side, mapped), Is.True);
                    Assert.That(mapped[channel], Is.EqualTo(expected).Within(0.02f),
                        hand + " direct channel " + channel + " must retain its individual value");

                    var displacement = new float[5];
                    for (int finger = 0; finger < fingers.Length; finger++)
                    {
                        Assert.That(sampler.TryGetTipTransform(fingers[finger],
                            out Transform tip, out _), Is.True);
                        displacement[finger] = Vector3.Distance(baseline[finger], tip.position);
                    }

                    float activeMm = displacement[activeFinger] * 1000f;
                    string summary = string.Join(",", fingers.Select((finger, index) =>
                        finger + "=" + (displacement[index] * 1000f).ToString("F2",
                            System.Globalization.CultureInfo.InvariantCulture)));
                    Debug.Log("[CODEX-H12-005] DirectControlIsolation=" + hand +
                        " finger=" + fingers[activeFinger] + " joint=" + activeJoint +
                        " activeMm=" + activeMm.ToString("F2",
                            System.Globalization.CultureInfo.InvariantCulture) + " tips=" + summary);
                    Assert.That(activeMm, Is.GreaterThan(1f),
                        hand + " control " + channel + " must move its actual Elena fingertip");
                    for (int finger = 0; finger < fingers.Length; finger++)
                    {
                        if (finger == activeFinger) continue;
                        Assert.That(displacement[finger], Is.LessThan(0.005f),
                            hand + " " + fingers[activeFinger] + " control must not drag " +
                            fingers[finger] + " fingertip; " + summary);
                    }
                }
            }
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator SceneSpreadCalibrationSweepRecordsFingerReach()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 5; i++) yield return null;

            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router, Is.Not.Null);
            var labels = new[] { "Index", "Middle", "Ring", "Little" };
            var fingers = new[]
            {
                FingerContactFinger.Index,
                FingerContactFinger.Middle,
                FingerContactFinger.Ring,
                FingerContactFinger.Little,
            };

            foreach (FingerContactHand hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
            {
                InteractiveHandPoseController.HandControls controls = hand == FingerContactHand.Left
                    ? driver.softwarePoseSource.left : driver.softwarePoseSource.right;
                ElenaSkinContactSampler sampler = router.handSamplers[(int)hand];
                for (int i = 1; i <= 4; i++) controls.SetSpread(i, 0.5f);
                driver.softwarePoseSource.BeginNewEpoch();
                for (int i = 0; i < 4; i++) yield return null;

                for (int i = 0; i < fingers.Length; i++)
                {
                    Assert.That(sampler.TryGetTipTransform(fingers[i], out Transform tip, out _), Is.True);
                    Vector3 neutral = router.board.InverseTransformPoint(tip.position);
                    controls.SetSpread((int)fingers[i], 0f);
                    driver.softwarePoseSource.BeginNewEpoch();
                    for (int frame = 0; frame < 4; frame++) yield return null;
                    Assert.That(sampler.TryGetTipTransform(fingers[i], out tip, out _), Is.True);
                    Vector3 low = router.board.InverseTransformPoint(tip.position);

                    controls.SetSpread((int)fingers[i], 1f);
                    driver.softwarePoseSource.BeginNewEpoch();
                    for (int frame = 0; frame < 4; frame++) yield return null;
                    Assert.That(sampler.TryGetTipTransform(fingers[i], out tip, out _), Is.True);
                    Vector3 high = router.board.InverseTransformPoint(tip.position);
                    Debug.Log("[CODEX-H12-005] SpreadSweep=" + hand + "." + labels[i] +
                        " neutral=" + neutral.x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                        "," + neutral.z.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                        " low=" + low.x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                        "," + low.z.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                        " high=" + high.x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                        "," + high.z.ToString("F3", System.Globalization.CultureInfo.InvariantCulture));

                    controls.SetSpread((int)fingers[i], 0.5f);
                    driver.softwarePoseSource.BeginNewEpoch();
                    for (int frame = 0; frame < 4; frame++) yield return null;
                }
            }
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator SceneFixedWristFingerControlSweepFindsDistinctKeyTargets()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int frame = 0; frame < 6; frame++) yield return null;

            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router, Is.Not.Null);

            // This is an offline calibration diagnostic only. It holds each
            // wrist fixed throughout each hand's sweep and changes only the
            // active finger's MCP/PIP/DIP/spread channels. The acceptance test
            // added after calibration uses the resulting static pose directly.
            router.enabled = false;
            foreach (HandRigDriver rig in driver.GetComponentsInChildren<HandRigDriver>(true))
                rig.maxSpreadDeg = 20f;

            var fingerIndices = new[] { 1, 2, 3, 4 };
            var targetLettersByHand = new[]
            {
                new[] { 'F', 'D', 'S', 'A' },
                new[] { 'J', 'K', 'L', 'P' },
            };
            var searchValues = new[] { 0f, 0.2f, 0.4f, 0.6f, 0.8f, 1f };

            for (int handIndex = 0; handIndex < 2; handIndex++)
            {
                FingerContactHand hand = (FingerContactHand)handIndex;
                SeatedHandSide side = hand == FingerContactHand.Left
                    ? SeatedHandSide.Left : SeatedHandSide.Right;
                InteractiveHandPoseController.HandControls controls = hand == FingerContactHand.Left
                    ? driver.softwarePoseSource.left : driver.softwarePoseSource.right;
                ElenaSkinContactSampler sampler = router.handSamplers[handIndex];
                Vector3 fixedWrist = hand == FingerContactHand.Left
                    ? new Vector3(0.065f, 0.140f, -0.140f)
                    : new Vector3(0.125f, 0.140f, -0.140f);
                controls.wristLocalPosition = fixedWrist;
                controls.wristLocalEuler = new Vector3(25f, 0f, 0f);

                for (int finger = 1; finger <= 4; finger++)
                {
                    for (int joint = 0; joint < 3; joint++)
                        controls.SetJointCurl(finger, joint, 0.2f);
                    controls.SetSpread(finger, 0.5f);
                }

                for (int targetIndex = 0; targetIndex < fingerIndices.Length; targetIndex++)
                {
                    int finger = fingerIndices[targetIndex];
                    FingerContactFinger contactFinger = (FingerContactFinger)finger;
                    char targetLetter = targetLettersByHand[handIndex][targetIndex];
                    KeyboardTargetDescriptor descriptor = router.keyboardTargetDescriptors
                        .Single(x => x.Kind == KeyboardTargetKind.Letter && x.Letter == targetLetter);
                    GraspGeometryTarget target = router.targets.Single(x => x != null &&
                        x.objectId == descriptor.ObjectId);
                    Vector3 desired = target.transform.position;
                    float bestDistance = float.PositiveInfinity;
                    float[] bestChannels = new float[4];
                    for (int joint = 0; joint < 3; joint++) bestChannels[joint] = 0.2f;
                    bestChannels[3] = 0.5f;

                    // Coordinate descent over this finger's four independent
                    // channels; the wrist and every other finger stay fixed.
                    for (int pass = 0; pass < 3; pass++)
                    {
                        for (int channel = 0; channel < 4; channel++)
                        {
                            float channelBest = bestChannels[channel];
                            float axisBestDistance = bestDistance;
                            foreach (float value in searchValues)
                            {
                                if (channel < 3) controls.SetJointCurl(finger, channel, value);
                                else controls.SetSpread(finger, value);
                                driver.softwarePoseSource.BeginNewEpoch();
                                for (int settle = 0; settle < 3; settle++) yield return null;
                                Assert.That(sampler.TryGetTipTransform(contactFinger,
                                    out Transform tip, out _), Is.True);
                                float distance = Vector3.Distance(tip.position, desired);
                                if (distance < axisBestDistance)
                                {
                                    axisBestDistance = distance;
                                    channelBest = value;
                                }
                            }
                            bestChannels[channel] = channelBest;
                            if (channel < 3) controls.SetJointCurl(finger, channel, channelBest);
                            else controls.SetSpread(finger, channelBest);
                            bestDistance = axisBestDistance;
                        }
                    }

                    driver.softwarePoseSource.BeginNewEpoch();
                    for (int settle = 0; settle < 4; settle++) yield return null;
                    Assert.That(sampler.TryGetTipTransform(contactFinger,
                        out Transform finalTip, out _), Is.True);
                    bestDistance = Vector3.Distance(finalTip.position, desired);
                    Debug.Log("[CODEX-H12-005] FixedWristKeySweep=" + hand + "." + contactFinger +
                        "->" + targetLetter + " wrist=" + fixedWrist.ToString("F3") +
                        " MCP/PIP/DIP/spread=" + string.Join("/", bestChannels.Select(x =>
                            x.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))) +
                        " tip=" + router.board.InverseTransformPoint(finalTip.position).ToString("F3") +
                        " target=" + router.board.InverseTransformPoint(desired).ToString("F3") +
                        " errorMm=" + (bestDistance * 1000f).ToString("F1",
                            System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator SpatialTwoKeySequenceUsesDifferentFingersWithoutWristMotion()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int frame = 0; frame < 6; frame++) yield return null;

            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);
            driver.SetMode(DexterousInputLabMode.Keyboard);
            Assert.That(driver.SetKeyboardTouchMode(KeyboardTouchMode.FreeTouch), Is.True);

            InteractiveHandPoseController.HandControls left = driver.softwarePoseSource.left;
            InteractiveHandPoseController.HandControls right = driver.softwarePoseSource.right;
            // Shared calibration for two different home-row targets. The
            // wrist stays fixed while only each chosen finger's own channels
            // move through the existing Host contact gate.
            left.wristLocalPosition = new Vector3(0.073f, 0.132f, -0.148f);
            left.wristLocalEuler = new Vector3(25f, 0f, 0f);
            Vector3 fixedLeftWrist = left.wristLocalPosition;
            Vector3 fixedRightWrist = right.wristLocalPosition;
            foreach (InteractiveHandPoseController.HandControls controls in new[] { left, right })
            {
                for (int finger = 0; finger < 5; finger++)
                {
                    for (int joint = 0; joint < 3; joint++)
                        controls.SetJointCurl(finger, joint, 0f);
                    controls.SetSpread(finger, 0.5f);
                }
            }
            driver.softwarePoseSource.BeginNewEpoch();
            for (int frame = 0; frame < 8; frame++) yield return null;
            Assert.That(driver.keyboard.Text, Is.Empty,
                "the open-finger ready pose must not type before a fingertip moves");

            // One constant wrist pose, two independently actuated fingertips,
            // and two different key locations. No target-based IK or wrist
            // correction runs anywhere in this sequence.
            left.SetJointCurl((int)FingerContactFinger.Index, 0, 0.2f);
            left.SetJointCurl((int)FingerContactFinger.Index, 1, 0.2f);
            left.SetJointCurl((int)FingerContactFinger.Index, 2, 0.1f);
            left.SetSpread((int)FingerContactFinger.Index, 0.25f);
            for (int frame = 0; frame < 10; frame++) yield return null;
            string afterF = driver.keyboard.Text;
            KeyboardVisualKey fVisual = driver.keyboardVisuals.Single(x => x.ObjectId == 1006);
            Assert.That(Vector3.Distance(fVisual.KeyRenderer.transform.localPosition,
                    fVisual.RestLocalPosition + fVisual.LocalPressAxis.normalized *
                    IntegratedDexterousInputLabDriver.KeyboardVisualPressTravelM),
                Is.LessThan(0.00001f),
                "accepted Host hold should visibly depress the matching keycap");
            router.TryGetContactPreview(FingerContactHand.Left, FingerContactFinger.Index,
                out string fCandidate, out float fDistance);
            string fPreview = fCandidate + "@" + fDistance.ToString("F3");
            left.SetJointCurl((int)FingerContactFinger.Index, 0, 0f);
            left.SetJointCurl((int)FingerContactFinger.Index, 1, 0f);
            left.SetJointCurl((int)FingerContactFinger.Index, 2, 0f);
            left.SetSpread((int)FingerContactFinger.Index, 0.5f);
            for (int frame = 0; frame < 10; frame++) yield return null;
            Assert.That(Vector3.Distance(fVisual.KeyRenderer.transform.localPosition,
                    fVisual.RestLocalPosition), Is.LessThan(0.00001f),
                "accepted Host release should restore the keycap");

            left.SetJointCurl((int)FingerContactFinger.Middle, 0, 0.1f);
            left.SetJointCurl((int)FingerContactFinger.Middle, 1, 0.3f);
            // Independently swept with the index finger open at this fixed
            // wrist: DIP 0.30 and spread 0.40 put D 1 mm beyond the shared
            // 5 mm enter threshold without wrist correction.
            left.SetJointCurl((int)FingerContactFinger.Middle, 2, 0.3f);
            left.SetSpread((int)FingerContactFinger.Middle, 0.4f);
            for (int frame = 0; frame < 10; frame++) yield return null;
            string afterD = driver.keyboard.Text;
            router.TryGetContactPreview(FingerContactHand.Left, FingerContactFinger.Middle,
                out string dCandidate, out float dDistance);
            string dPreview = dCandidate + "@" + dDistance.ToString("F3");
            left.SetJointCurl((int)FingerContactFinger.Middle, 0, 0f);
            left.SetJointCurl((int)FingerContactFinger.Middle, 1, 0f);
            left.SetJointCurl((int)FingerContactFinger.Middle, 2, 0f);
            left.SetSpread((int)FingerContactFinger.Middle, 0.5f);
            for (int frame = 0; frame < 10; frame++) yield return null;

            FingertipTextEvent[] downs = driver.keyboard.Trace
                .Where(x => x.Kind == "Down" && x.Accepted && x.Applied).ToArray();
            string evidence = "text=" + driver.keyboard.Text +
                " acceptedDowns=" + driver.keyboard.AcceptedDownCount +
                " downs=" + string.Join(",", downs.Select(x => x.Tip + "->" + x.Target)) +
                " afterF=" + afterF + " previewF=" + fPreview + "/" +
                    fDistance.ToString("F6", System.Globalization.CultureInfo.InvariantCulture) +
                " afterD=" + afterD + " previewD=" + dPreview + "/" +
                    dDistance.ToString("F6", System.Globalization.CultureInfo.InvariantCulture) +
                " routerEnabled=" + router.enabled + " submits=" + router.SubmitAttempts +
                " hostRefusals=" + router.HostSubmitRefusals +
                " missingFrames=" + router.MissingFrameCount +
                " leftFresh=" + driver.inputRouter.IsFreshRoutedSample(SeatedHandSide.Left) +
                " trace=" + string.Join(",", driver.keyboard.Trace.Select(x =>
                    x.Kind + ":" + x.Tip + "->" + x.Target + ":" + x.RefusalReason)) +
                " latestSamples=" + router.ExportDiagnostics();
            Debug.Log("[CODEX-H12-005] FixedWristTwoKeyInput=" + evidence);
            Assert.That(left.wristLocalPosition, Is.EqualTo(fixedLeftWrist),
                "left wrist position must stay fixed for both key touches");
            Assert.That(right.wristLocalPosition, Is.EqualTo(fixedRightWrist),
                "right wrist position must stay fixed for both key touches");
            Assert.That(downs.Length, Is.EqualTo(2), evidence);
            Assert.That(downs.Select(x => x.Target), Is.EqualTo(new[] { "F", "D" }), evidence);
            Assert.That(downs.Select(x => x.Tip.Finger),
                Is.EqualTo(new[] { FingertipIdentity.Kind.Index, FingertipIdentity.Kind.Middle }), evidence);
            Assert.That(driver.keyboard.Text.ToLowerInvariant(), Is.EqualTo("fd"), evidence);
            Assert.That(driver.keyboard.ActiveEpisodeCount, Is.Zero,
                "each physical control motion must release its own episode");
            Assert.That(driver.keyboard.Trace.Any(x => x.Kind == "Up" && x.Accepted), Is.True,
                "both typed presses must have an accepted Host release");
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator SceneFixedWristPressDepthSweepFindsIndependentFingerChannels()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int frame = 0; frame < 6; frame++) yield return null;

            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            HostContactBatchRouter router =
                Object.FindObjectOfType<HostContactBatchRouter>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router, Is.Not.Null);
            router.enabled = false;

            InteractiveHandPoseController.HandControls left = driver.softwarePoseSource.left;
            left.wristLocalPosition = new Vector3(0.073f, 0.132f, -0.148f);
            left.wristLocalEuler = new Vector3(25f, 0f, 0f);
            foreach (InteractiveHandPoseController.HandControls controls in new[]
                { left, driver.softwarePoseSource.right })
            {
                for (int finger = 0; finger < 5; finger++)
                {
                    for (int joint = 0; joint < 3; joint++)
                        controls.SetJointCurl(finger, joint, 0f);
                    controls.SetSpread(finger, 0.5f);
                }
            }

            FingerContactFinger[] activeFingers =
                { FingerContactFinger.Index, FingerContactFinger.Middle };
            char[] targetLetters = { 'F', 'D' };
            float[,] starting =
            {
                { 0.2f, 0.2f, 0.1f, 0.25f },
                { 0.1f, 0.3f, 0.25f, 0.35f },
            };
            float[] values = Enumerable.Range(0, 101).Select(x => x * 0.01f).ToArray();

            for (int targetIndex = 0; targetIndex < activeFingers.Length; targetIndex++)
            {
                FingerContactFinger finger = activeFingers[targetIndex];
                int fingerIndex = (int)finger;
                char target = targetLetters[targetIndex];
                for (int channel = 0; channel < 4; channel++)
                {
                    float initial = starting[targetIndex, channel];
                    if (channel < 3) left.SetJointCurl(fingerIndex, channel, initial);
                    else left.SetSpread(fingerIndex, initial);
                }

                float[] best = new float[4];
                for (int channel = 0; channel < 4; channel++)
                    best[channel] = starting[targetIndex, channel];
                float bestSignedDistance = float.PositiveInfinity;
                for (int pass = 0; pass < 3; pass++)
                {
                    for (int channel = 0; channel < 4; channel++)
                    {
                        float axisBest = best[channel];
                        float axisBestDistance = bestSignedDistance;
                        foreach (float value in values)
                        {
                            if (channel < 3) left.SetJointCurl(fingerIndex, channel, value);
                            else left.SetSpread(fingerIndex, value);
                            for (int settle = 0; settle < 3; settle++) yield return null;
                            if (!router.TryGetContactPreview(FingerContactHand.Left, finger,
                                    out string selected, out float signedDistance) ||
                                selected != target.ToString())
                                continue;
                            if (signedDistance < axisBestDistance)
                            {
                                axisBestDistance = signedDistance;
                                axisBest = value;
                            }
                        }
                        best[channel] = axisBest;
                        if (channel < 3) left.SetJointCurl(fingerIndex, channel, axisBest);
                        else left.SetSpread(fingerIndex, axisBest);
                        bestSignedDistance = axisBestDistance;
                    }
                }

                for (int settle = 0; settle < 4; settle++) yield return null;
                router.TryGetContactPreview(FingerContactHand.Left, finger,
                    out string finalTarget, out bestSignedDistance);
                Debug.Log("[CODEX-H12-005] FixedWristPressDepth=" + finger + "->" + target +
                    " selected=" + finalTarget + " signedMm=" +
                    (bestSignedDistance * 1000f).ToString("F2",
                        System.Globalization.CultureInfo.InvariantCulture) +
                    " MCP/PIP/DIP/spread=" + string.Join("/", best.Select(x =>
                        x.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))) +
                    " wrist=" + left.wristLocalPosition.ToString("F3"));
                Assert.That(finalTarget, Is.EqualTo(target.ToString()),
                    finger + " fingertip must stay selected on its intended key");
                Assert.That(bestSignedDistance, Is.LessThanOrEqualTo(-0.005f),
                    finger + " fingertip must cross the existing Host enter threshold");
            }
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator SceneMultiKeyPoseCalibrationKeepsOneSharedWristPose()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int frame = 0; frame < 6; frame++) yield return null;

            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            HostContactBatchRouter router =
                Object.FindObjectOfType<HostContactBatchRouter>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router, Is.Not.Null);
            router.enabled = false;

            InteractiveHandPoseController.HandControls controls = driver.softwarePoseSource.left;
            controls.wristLocalPosition = new Vector3(0.065f, 0.132f, -0.140f);
            controls.wristLocalEuler = new Vector3(25f, 0f, 0f);
            for (int finger = 0; finger < 5; finger++)
            {
                for (int joint = 0; joint < 3; joint++)
                    controls.SetJointCurl(finger, joint, 0f);
                controls.SetSpread(finger, 0.5f);
            }
            controls.SetJointCurl((int)FingerContactFinger.Index, 0, 0.2f);
            controls.SetJointCurl((int)FingerContactFinger.Index, 1, 0.2f);
            controls.SetJointCurl((int)FingerContactFinger.Index, 2, 0.1f);
            controls.SetSpread((int)FingerContactFinger.Index, 0.2f);
            controls.SetJointCurl((int)FingerContactFinger.Middle, 0, 0.2f);
            controls.SetJointCurl((int)FingerContactFinger.Middle, 1, 0.2f);
            controls.SetJointCurl((int)FingerContactFinger.Middle, 2, 0.3f);
            controls.SetSpread((int)FingerContactFinger.Middle, 0.4f);

            FingerContactFinger[] activeFingers =
                { FingerContactFinger.Index, FingerContactFinger.Middle };
            string[] targetLabels = { "F", "D" };
            float bestScore = float.PositiveInfinity;
            for (int frame = 0; frame < 6; frame++) yield return null;
            bestScore = MultiKeyPreviewScore(router, activeFingers, targetLabels,
                out float bestIndexDistance, out float bestMiddleDistance);

            // Calibration is deliberately separate from interaction evidence:
            // one shared wrist is moved as a whole, then each finger's own
            // joints/spread are optimized. No key-specific wrist correction.
            for (int pass = 0; pass < 3; pass++)
            {
                float positionStep = pass == 0 ? 0.015f : pass == 1 ? 0.0075f : 0.00375f;
                for (int axis = 0; axis < 3; axis++)
                {
                    Vector3 original = controls.wristLocalPosition;
                    Vector3 chosen = original;
                    float axisBestScore = bestScore;
                    for (int offset = -2; offset <= 2; offset++)
                    {
                        Vector3 candidate = original;
                        candidate[axis] += offset * positionStep;
                        controls.wristLocalPosition = candidate;
                        for (int settle = 0; settle < 3; settle++) yield return null;
                        float score = MultiKeyPreviewScore(router, activeFingers, targetLabels,
                            out _, out _);
                        if (score < axisBestScore)
                        {
                            axisBestScore = score;
                            chosen = candidate;
                        }
                    }
                    controls.wristLocalPosition = chosen;
                    bestScore = axisBestScore;
                }

                float pitchStep = pass == 0 ? 15f : pass == 1 ? 7.5f : 3.75f;
                float pitch = controls.wristLocalEuler.x;
                float chosenPitch = pitch;
                float pitchBestScore = bestScore;
                for (int offset = -2; offset <= 2; offset++)
                {
                    controls.wristLocalEuler = new Vector3(pitch + offset * pitchStep, 0f, 0f);
                    for (int settle = 0; settle < 3; settle++) yield return null;
                    float score = MultiKeyPreviewScore(router, activeFingers, targetLabels,
                        out _, out _);
                    if (score < pitchBestScore)
                    {
                        pitchBestScore = score;
                        chosenPitch = controls.wristLocalEuler.x;
                    }
                }
                controls.wristLocalEuler = new Vector3(chosenPitch, 0f, 0f);
                bestScore = pitchBestScore;

                float controlStep = pass == 0 ? 0.2f : pass == 1 ? 0.1f : 0.05f;
                foreach (FingerContactFinger activeFinger in activeFingers)
                for (int channel = 0; channel < 4; channel++)
                {
                    int finger = (int)activeFinger;
                    float original = channel < 3
                        ? controls.JointCurl(finger, channel) : controls.Spread(finger);
                    float chosen = original;
                    float axisBestScore = bestScore;
                    for (int offset = -2; offset <= 2; offset++)
                    {
                        float value = Mathf.Clamp01(original + offset * controlStep);
                        if (channel < 3) controls.SetJointCurl(finger, channel, value);
                        else controls.SetSpread(finger, value);
                        for (int settle = 0; settle < 3; settle++) yield return null;
                        float score = MultiKeyPreviewScore(router, activeFingers, targetLabels,
                            out _, out _);
                        if (score < axisBestScore)
                        {
                            axisBestScore = score;
                            chosen = value;
                        }
                    }
                    if (channel < 3) controls.SetJointCurl(finger, channel, chosen);
                    else controls.SetSpread(finger, chosen);
                    bestScore = axisBestScore;
                }
            }

            for (int frame = 0; frame < 6; frame++) yield return null;
            bestScore = MultiKeyPreviewScore(router, activeFingers, targetLabels,
                out bestIndexDistance, out bestMiddleDistance);
            var contactGeometry = new List<string>();
            for (int targetIndex = 0; targetIndex < activeFingers.Length; targetIndex++)
            {
                KeyboardTargetDescriptor descriptor = router.keyboardTargetDescriptors
                    .Single(x => x.Kind == KeyboardTargetKind.Letter &&
                        x.Label == targetLabels[targetIndex]);
                GraspGeometryTarget target = router.targets.Single(x => x != null &&
                    x.objectId == descriptor.ObjectId);
                Assert.That(router.handSamplers[(int)FingerContactHand.Left].TryGetTipTransform(
                    activeFingers[targetIndex], out Transform tip, out _), Is.True);
                Vector3 tipLocal = target.transform.InverseTransformPoint(tip.position);
                target.TryProject(tip.position, out GraspGeometryTarget.Projection projection);
                ElenaSkinContactSampler.SkinSample skinSample;
                bool hasSkinSample = router.handSamplers[(int)FingerContactHand.Left]
                    .TrySampleClosestSurface(activeFingers[targetIndex], target, out skinSample);
                Vector3 surfaceLocal = hasSkinSample
                    ? target.transform.InverseTransformPoint(skinSample.HandSurfaceWorldM)
                    : Vector3.zero;
                contactGeometry.Add(targetLabels[targetIndex] + " tipLocal=" + tipLocal.ToString("F3") +
                    " halfBox=" + (target.boxSizeM * 0.5f).ToString("F3") +
                    " nearestNormal=" + projection.ObjectLocalNormal.ToString("F1") +
                    " signed=" + projection.SignedDistanceM.ToString("F4") +
                    " distalSkin=" + (hasSkinSample
                        ? surfaceLocal.ToString("F3") + "/" +
                          skinSample.Surface.SignedDistanceM.ToString("F4") +
                          "#" + skinSample.SourceVertexIndex
                        : "invalid:" + skinSample.InvalidReason));
            }
            Debug.Log("[CODEX-H12-005] MultiKeyFixedWristCalibration=" +
                "wrist=" + controls.wristLocalPosition.ToString("F3") +
                " pitch=" + controls.wristLocalEuler.x.ToString("F1") +
                " index(F)=" + bestIndexDistance.ToString("F3") +
                " middle(D)=" + bestMiddleDistance.ToString("F3") +
                " maxSigned=" + Mathf.Max(bestIndexDistance, bestMiddleDistance).ToString("F3") +
                " jointObjective=" + bestScore.ToString("F3") +
                " indexChannels=" + string.Join("/", new[] { 4, 5, 6, 7 }.Select(x =>
                    (x == 7 ? controls.Spread((int)FingerContactFinger.Index) :
                        controls.JointCurl((int)FingerContactFinger.Index, x - 4)).ToString("F2"))) +
                " middleChannels=" + string.Join("/", new[] { 8, 9, 10, 11 }.Select(x =>
                    (x == 11 ? controls.Spread((int)FingerContactFinger.Middle) :
                        controls.JointCurl((int)FingerContactFinger.Middle, x - 8)).ToString("F2"))) +
                " geometry=" + string.Join(";", contactGeometry));
        }

        private static float MultiKeyPreviewScore(
            HostContactBatchRouter router, FingerContactFinger[] fingers,
            string[] targetLabels, out float firstDistance, out float secondDistance)
        {
            firstDistance = secondDistance = float.PositiveInfinity;
            if (router == null || fingers == null || targetLabels == null ||
                fingers.Length != 2 || targetLabels.Length != 2 ||
                !router.TryGetContactPreview(FingerContactHand.Left, fingers[0],
                    out string firstTarget, out firstDistance) || firstTarget != targetLabels[0] ||
                !router.TryGetContactPreview(FingerContactHand.Left, fingers[1],
                    out string secondTarget, out secondDistance) || secondTarget != targetLabels[1])
                return float.PositiveInfinity;
            // Keep improving both independently actuated fingers. Optimizing
            // only the worse distance lets the other fingertip stop making
            // progress as soon as it becomes the better one.
            return Mathf.Max(firstDistance, secondDistance) +
                0.25f * (firstDistance + secondDistance);
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator IndependentSpreadInputsRetargetToTheirOwnChannels()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int frame = 0; frame < 5; frame++) yield return null;

            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(driver, Is.Not.Null);
            int[] spreadChannels = { 7, 11, 15, 19 };
            foreach (FingerContactHand hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
            {
                SeatedHandSide side = hand == FingerContactHand.Left
                    ? SeatedHandSide.Left : SeatedHandSide.Right;
                InteractiveHandPoseController.HandControls controls = hand == FingerContactHand.Left
                    ? driver.softwarePoseSource.left : driver.softwarePoseSource.right;
                foreach (int activeFinger in new[] { 1, 2, 3, 4 })
                foreach (float value in new[] { 0f, 1f })
                {
                    for (int finger = 1; finger <= 4; finger++)
                        controls.SetSpread(finger, 0.5f);
                    controls.SetSpread(activeFinger, value);
                    driver.softwarePoseSource.BeginNewEpoch();
                    for (int frame = 0; frame < 5; frame++) yield return null;

                    var retargeted = new float[20];
                    Assert.That(driver.trackedProvider.TryGetRetargetedControls(side, retargeted), Is.True,
                        hand + " must publish fresh retargeted spread controls");
                    for (int finger = 1; finger <= 4; finger++)
                    {
                        float expected = finger == activeFinger ? value : 0.5f;
                        Assert.That(retargeted[spreadChannels[finger - 1]],
                            Is.EqualTo(expected).Within(0.05f),
                            hand + " spread input " + activeFinger + "=" + value +
                            " must not leak into finger " + finger);
                    }
                    Debug.Log("[CODEX-H12-005] IndependentSpreadMapped=" + hand +
                        " finger=" + activeFinger + " input=" + value.ToString("F1",
                            System.Globalization.CultureInfo.InvariantCulture) +
                        " controls=" + string.Join(",", spreadChannels.Select(index =>
                            retargeted[index].ToString("F2",
                                System.Globalization.CultureInfo.InvariantCulture))));
                }
            }
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator SceneHomeRowWristSweepReportsBestFixedPose()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 5; i++) yield return null;

            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router, Is.Not.Null);

            int[] fingerIndices = { 4, 3, 2, 1 };
            var fingers = new[]
            {
                FingerContactFinger.Little,
                FingerContactFinger.Ring,
                FingerContactFinger.Middle,
                FingerContactFinger.Index,
            };
            string[] targets = { "A", "S", "D", "F", "P", "L", "K", "J" };
            float[] xOffsets = { -0.04f, 0f, 0.04f };
            float[] zOffsets = { -0.08f, -0.04f, 0f, 0.04f };
            float[] pitches = { 25f, 55f, 75f, 90f };

            foreach (FingerContactHand hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
            {
                InteractiveHandPoseController.HandControls controls = hand == FingerContactHand.Left
                    ? driver.softwarePoseSource.left : driver.softwarePoseSource.right;
                ElenaSkinContactSampler sampler = router.handSamplers[(int)hand];
                Vector3 origin = controls.wristLocalPosition;
                float bestScore = float.PositiveInfinity;
                Vector3 bestPosition = origin;
                float bestPitch = controls.wristLocalEuler.x;
                string bestDetails = string.Empty;

                foreach (float xOffset in xOffsets)
                foreach (float zOffset in zOffsets)
                foreach (float pitch in pitches)
                {
                    controls.wristLocalPosition = new Vector3(origin.x + xOffset,
                        origin.y, origin.z + zOffset);
                    controls.wristLocalEuler = new Vector3(pitch,
                        controls.wristLocalEuler.y, controls.wristLocalEuler.z);
                    driver.softwarePoseSource.BeginNewEpoch();
                    for (int frame = 0; frame < 4; frame++) yield return null;

                    float score = 0f;
                    string details = string.Empty;
                    int letterOffset = hand == FingerContactHand.Left ? 0 : 4;
                    for (int i = 0; i < fingers.Length; i++)
                    {
                        Assert.That(sampler.TryGetTipTransform(fingers[i], out Transform tip, out _), Is.True);
                        Vector3 local = router.board.InverseTransformPoint(tip.position);
                        Vector2 target = KeyboardLab.KeyCenterMeters(targets[letterOffset + i][0]);
                        float dx = local.x - target.x;
                        float dz = local.z - target.y;
                        score += dx * dx + dz * dz;
                        details += (i == 0 ? string.Empty : ";") +
                            ((FingerContactFinger)fingerIndices[i]) + "=" +
                            local.x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "," +
                            local.z.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                            "->" + targets[letterOffset + i] +
                            "(" + (Mathf.Sqrt(dx * dx + dz * dz) * 1000f).ToString("F1",
                                System.Globalization.CultureInfo.InvariantCulture) + "mm)";
                    }

                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestPosition = controls.wristLocalPosition;
                        bestPitch = pitch;
                        bestDetails = details;
                    }
                }

                controls.wristLocalPosition = bestPosition;
                controls.wristLocalEuler = new Vector3(bestPitch,
                    controls.wristLocalEuler.y, controls.wristLocalEuler.z);
                Debug.Log("[CODEX-H12-005] HomeRowPoseSweep=" + hand +
                    " wrist=" + bestPosition.ToString("F3") +
                    " pitch=" + bestPitch.ToString("F0") +
                    " rms=" + (Mathf.Sqrt(bestScore / fingers.Length) * 1000f).ToString("F1",
                        System.Globalization.CultureInfo.InvariantCulture) + "mm " + bestDetails);
            }
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator SceneJointCurlReachSweepRecordsFingerPositions()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 5; i++) yield return null;

            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router, Is.Not.Null);
            float[] values = { 0f, 0.10f, 0.20f, 0.30f, 0.40f };
            var fingers = new[]
            {
                FingerContactFinger.Thumb,
                FingerContactFinger.Index,
                FingerContactFinger.Middle,
                FingerContactFinger.Ring,
                FingerContactFinger.Little,
            };

            foreach (FingerContactHand hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
            {
                InteractiveHandPoseController.HandControls controls = hand == FingerContactHand.Left
                    ? driver.softwarePoseSource.left : driver.softwarePoseSource.right;
                ElenaSkinContactSampler sampler = router.handSamplers[(int)hand];
                controls.wristLocalPosition = new Vector3(
                    hand == FingerContactHand.Left ? 0.065f : 0.125f, 0.140f, -0.140f);
                controls.wristLocalEuler = new Vector3(25f, 0f, 0f);
                float[] targetSpreads = hand == FingerContactHand.Left
                    ? new[] { 0f, 0.5f, 0f, 0f } : new[] { 0f, 0.5f, 1f, 0f };
                for (int finger = 1; finger < 5; finger++)
                    controls.SetSpread(finger, targetSpreads[finger - 1]);

                foreach (FingerContactFinger finger in fingers)
                foreach (float value in values)
                {
                    int fingerIndex = (int)finger;
                    for (int other = 0; other < 5; other++)
                        for (int joint = 0; joint < 3; joint++)
                            controls.SetJointCurl(other, joint, 0.20f);
                    for (int joint = 0; joint < 3; joint++)
                        controls.SetJointCurl(fingerIndex, joint, value);
                    driver.softwarePoseSource.BeginNewEpoch();
                    for (int frame = 0; frame < 4; frame++) yield return null;

                    var positions = new string[5];
                    for (int i = 0; i < fingers.Length; i++)
                    {
                        Assert.That(sampler.TryGetTipTransform(fingers[i], out Transform tip, out _), Is.True);
                        Vector3 local = router.board.InverseTransformPoint(tip.position);
                        positions[i] = fingers[i] + "=" +
                            local.x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "," +
                            local.y.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "," +
                            local.z.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
                    }
                    Debug.Log("[CODEX-H12-005] JointReach=" + hand + "." + finger +
                        " curl=" + value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                        " " + string.Join(";", positions));
                }
            }
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator ScenePinkyJointGridReportsFixedWristHomeKeyReach()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int frame = 0; frame < 5; frame++) yield return null;

            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router, Is.Not.Null);
            float[] levels = { 0f, 0.10f, 0.20f, 0.30f, 0.40f };
            foreach (FingerContactHand hand in new[] { FingerContactHand.Left, FingerContactHand.Right })
            {
                SeatedHandSide side = hand == FingerContactHand.Left
                    ? SeatedHandSide.Left : SeatedHandSide.Right;
                InteractiveHandPoseController.HandControls controls = hand == FingerContactHand.Left
                    ? driver.softwarePoseSource.left : driver.softwarePoseSource.right;
                ElenaSkinContactSampler sampler = router.handSamplers[(int)hand];
                controls.wristLocalPosition = new Vector3(
                    hand == FingerContactHand.Left ? 0.070f : 0.118f, 0.140f, -0.140f);
                controls.wristLocalEuler = new Vector3(25f, 0f, 0f);
                controls.SetSpread(1, 0f);
                controls.SetSpread(2, hand == FingerContactHand.Left ? 0.5f : 0f);
                controls.SetSpread(3, 0f);
                controls.SetSpread(4, 0f);
                Vector2 target = KeyboardLab.KeyCenterMeters(
                    hand == FingerContactHand.Left ? 'A' : 'P');
                var candidates = new List<KeyValuePair<float, string>>();

                foreach (float mcp in levels)
                foreach (float pip in levels)
                foreach (float dip in levels)
                {
                    for (int finger = 0; finger < 5; finger++)
                        for (int joint = 0; joint < 3; joint++)
                            controls.SetJointCurl(finger, joint, 0.20f);
                    controls.SetJointCurl(4, 0, mcp);
                    controls.SetJointCurl(4, 1, pip);
                    controls.SetJointCurl(4, 2, dip);
                    driver.softwarePoseSource.BeginNewEpoch();
                    for (int frame = 0; frame < 3; frame++) yield return null;

                    Assert.That(sampler.TryGetTipTransform(FingerContactFinger.Little,
                        out Transform tip, out _), Is.True);
                    Vector3 local = router.board.InverseTransformPoint(tip.position);
                    float dx = local.x - target.x;
                    float dz = local.z - target.y;
                    float dy = local.y - 0.010f;
                    float score = dx * dx + dz * dz + dy * dy;
                    candidates.Add(new KeyValuePair<float, string>(score,
                        "MCP/PIP/DIP=" + mcp.ToString("F2") + "/" + pip.ToString("F2") + "/" +
                        dip.ToString("F2") + " tip=" + local.ToString("F3") +
                        " error=" + (Mathf.Sqrt(score) * 1000f).ToString("F1",
                            System.Globalization.CultureInfo.InvariantCulture) + "mm"));
                }

                Debug.Log("[CODEX-H12-005] FixedWristPinkyCalibration=" + hand +
                    " target=" + (hand == FingerContactHand.Left ? "A" : "P") +
                    " top=" + string.Join(" | ", candidates.OrderBy(x => x.Key)
                        .Take(8).Select(x => x.Value)));
            }
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator AllTenFingerIdentitiesCanTypeTheSameSpatialKey()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);

            driver.SetView(false);
            driver.referenceText = string.Concat(Enumerable.Repeat("q", 10));
            driver.BeginTrial();
            for (int i = 0; i < 4 && !driver.TrialStarted; i++) yield return null;
            Assert.That(driver.TrialStarted, Is.True, "keyboard trial clock did not start");

            FingerContactHand[] hands = { FingerContactHand.Left, FingerContactHand.Right };
            FingerContactFinger[] fingers = {
                FingerContactFinger.Thumb, FingerContactFinger.Index,
                FingerContactFinger.Middle, FingerContactFinger.Ring,
                FingerContactFinger.Little,
            };
            foreach (FingerContactHand hand in hands)
            foreach (FingerContactFinger finger in fingers)
                yield return TapKeyboardTarget(driver, router, "Q", hand, finger);

            FingertipTextEvent[] downs = driver.keyboard.Trace
                .Where(x => x.Kind == "Down" && x.Applied && x.Target == "Q").ToArray();
            Assert.That(downs.Length, Is.EqualTo(10));
            Assert.That(downs.Select(x => x.Tip.ChannelId).Distinct().Count(), Is.EqualTo(10));
            Assert.That(driver.keyboard.Text, Is.EqualTo(new string('q', 10)));
            Assert.That(driver.keyboard.ActiveEpisodeCount, Is.Zero);
            string screenshot = SaveCameraEvidence(driver.externalCamera,
                "r24-ten-finger-identities.png");
            Assert.That(screenshot, Is.Not.Empty);
            driver.EndTrial();
            SaveSessionEvidence(driver, "r24-ten-finger-identities.json");
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator TwoHandsTypeDifferentLettersWithConcurrentSpatialContacts()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);

            driver.SetMode(DexterousInputLabMode.Keyboard);
            driver.SetView(false);
            driver.referenceText = "al";
            driver.BeginTrial();
            for (int i = 0; i < 4 && !driver.TrialStarted; i++) yield return null;
            Assert.That(driver.TrialStarted, Is.True);
            driver.referenceText = "edited-after-trial-start";

            KeyboardTargetDescriptor aDescriptor = router.keyboardTargetDescriptors
                .Single(x => x.Label == "A");
            KeyboardTargetDescriptor bDescriptor = router.keyboardTargetDescriptors
                .Single(x => x.Label == "L");
            GraspGeometryTarget aTarget = router.targets.Single(x => x != null &&
                x.objectId == aDescriptor.ObjectId);
            GraspGeometryTarget bTarget = router.targets.Single(x => x != null &&
                x.objectId == bDescriptor.ObjectId);
            Assert.That(aTarget.TryProject(aTarget.transform.position,
                out GraspGeometryTarget.Projection aProjection), Is.True);
            Assert.That(bTarget.TryProject(bTarget.transform.position,
                out GraspGeometryTarget.Projection bProjection), Is.True);
            Assert.That(aProjection.SignedDistanceM, Is.LessThanOrEqualTo(-0.005f));
            Assert.That(bProjection.SignedDistanceM, Is.LessThanOrEqualTo(-0.005f));

            InteractiveHandPoseController.HandControls left = driver.softwarePoseSource.left;
            InteractiveHandPoseController.HandControls right = driver.softwarePoseSource.right;
            Transform board = driver.softwarePoseSource.boardFrame;
            ElenaSkinContactSampler leftSampler = router.handSamplers[(int)FingerContactHand.Left];
            ElenaSkinContactSampler rightSampler = router.handSamplers[(int)FingerContactHand.Right];
            SetFingerPoseAtTarget(left, board, aTarget, FingerContactHand.Left,
                FingerContactFinger.Index, true);
            SetFingerPoseAtTarget(right, board, bTarget, FingerContactHand.Right,
                FingerContactFinger.Middle, true);
            for (int i = 0; i < 4; i++) yield return null;

            Vector3 aPoint = aTarget.transform.position;
            Vector3 bPoint = bTarget.transform.position;
            Vector3 aApproach = aPoint + aProjection.SurfaceNormalWorld * 0.04f;
            Vector3 bApproach = bPoint + bProjection.SurfaceNormalWorld * 0.04f;
            yield return MoveTwoFingerTipsToPoints(left, leftSampler,
                FingerContactFinger.Index, aApproach,
                right, rightSampler, FingerContactFinger.Middle, bApproach, board);

            // Correct both real fingertip transforms together so rig smoothing
            // cannot leave one target short of the frozen contact threshold.
            yield return MoveTwoFingerTipsToPoints(left, leftSampler,
                FingerContactFinger.Index, aPoint,
                right, rightSampler, FingerContactFinger.Middle, bPoint, board);
            for (int i = 0; i < 8; i++) yield return null;

            FingertipTextEvent[] downs = router.keyboard.Trace
                .Where(x => x.Kind == "Down" && x.Applied &&
                    (x.Target == "A" || x.Target == "L"))
                .ToArray();
            Assert.That(downs.Length, Is.EqualTo(2),
                "each hand must submit one independent spatial key-down");
            Assert.That(downs.Select(x => x.Target), Is.EquivalentTo(new[] { "A", "L" }));
            Assert.That(downs.Select(x => x.Tip), Is.EquivalentTo(new[]
            {
                new FingertipIdentity(FingertipIdentity.HandSide.Left,
                    FingertipIdentity.Kind.Index),
                new FingertipIdentity(FingertipIdentity.HandSide.Right,
                    FingertipIdentity.Kind.Middle),
            }));
            Assert.That(downs.All(x => x.InputSource == "replay" &&
                x.PoseControlSource == "software_replay_slider_control" && !x.IsMeasured &&
                !x.AssistanceActive && x.HasFrameContext && x.Epoch > 0 && x.Revision > 0),
                Is.True, "each accepted letter must retain software provenance and frame identity");
            Assert.That(System.Math.Abs(downs[0].Timestamp - downs[1].Timestamp),
                Is.LessThanOrEqualTo(0.12d), "the two contacts must overlap in time");
            Assert.That(router.keyboard.Text.OrderBy(x => x),
                Is.EquivalentTo(new[] { 'a', 'l' }));
            Assert.That(router.ActiveObjectByActor.Values,
                Is.EquivalentTo(new[] { aTarget.objectId, bTarget.objectId }));

            SaveCameraEvidence(driver.externalCamera,
                "r24-reference-frozen-concurrent-contact.png");

            for (int step = 1; step <= 4; step++)
            {
                left.wristLocalPosition += board.InverseTransformVector(
                    (aApproach - aPoint) * 0.25f);
                right.wristLocalPosition += board.InverseTransformVector(
                    (bApproach - bPoint) * 0.25f);
                yield return null;
            }
            for (int i = 0; i < 8; i++) yield return null;
            Assert.That(router.ActiveObjectByActor, Is.Empty,
                "both concurrent contacts must release without leaving a held key");
            Assert.That(router.keyboard.Trace.Count(x => x.Kind == "Up" &&
                (x.Target == "A" || x.Target == "L")), Is.EqualTo(2));

            driver.EndTrial();
            string exportedPath = driver.ExportNow();
            Assert.That(File.Exists(exportedPath), Is.True);
            string exported = File.ReadAllText(exportedPath);
            Assert.That(exported, Does.Contain("\"max_concurrent_episodes\":2"));
            Assert.That(exported, Does.Not.Contain("\"concurrent_input_frames\":0"));
            Assert.That(exported, Does.Contain("\"measured_device_input\":false"));
            Assert.That(exported, Does.Contain("\"automatic_assistance_participated\":false"));
            Assert.That(exported, Does.Contain("\"reference_text\":\"al\""),
                "the export must retain the reference captured at trial start after the editable field changes");
            CopyEvidenceFile(exportedPath, "r24-reference-frozen-concurrent-input.json");
        }

        [Test]
        [Category("CODEXH12005")]
        public void IntegratedExportReportsAssistanceSeenInPianoRawEvents()
        {
            string exportDirectory = "DexterousInputLabTest_" +
                System.Guid.NewGuid().ToString("N");
            string absoluteDirectory = Path.Combine(Application.persistentDataPath, exportDirectory);
            string exportedPath = string.Empty;
            var pianoObject = new GameObject("CODEXH12005_AssistancePianoTest");
            var keyboardObject = new GameObject("CODEXH12005_AssistanceKeyboardTest");
            var labObject = new GameObject("CODEXH12005_AssistanceExportTest");
            try
            {
                pianoObject.SetActive(false);
                var key = new GameObject("Key_C4_2000");
                key.transform.SetParent(pianoObject.transform, false);
                PianoLabSceneDriver piano = pianoObject.AddComponent<PianoLabSceneDriver>();
                piano.keysRoot = pianoObject.transform;
                piano.audioFeedback = false;
                pianoObject.SetActive(true);
                piano.Initialize();

                var noteDown = new FingerContactEvent
                {
                    Type = FingerContactEventType.Down,
                    Hand = FingerContactHand.Left,
                    Finger = FingerContactFinger.Index,
                    ObjectId = 2000,
                    Point = Vector3.zero,
                    Normal = Vector3.up,
                    Time = 1d,
                    Sequence = 1,
                    TruthSource = FingerContactTruthSource.InferredContact,
                };
                FingertipEventContext assistedContext = new FingertipEventContext
                {
                    HasFrameContext = true,
                    Timestamp = 1d,
                    Epoch = 1,
                    Revision = 1,
                    InputSource = "replay",
                    PoseControlSource = "assisted_test_fixture",
                    IsMeasured = false,
                    AssistanceActive = true,
                };
                piano.ConsumeAuthorizedBatch(new[] { noteDown }, new[] { assistedContext });
                Assert.That(piano.Player.OnsetCount, Is.EqualTo(1));

                DexterousInputLabBridge keyboard =
                    keyboardObject.AddComponent<DexterousInputLabBridge>();
                labObject.SetActive(false);
                IntegratedDexterousInputLabDriver lab =
                    labObject.AddComponent<IntegratedDexterousInputLabDriver>();
                lab.keyboard = keyboard;
                lab.piano = piano;
                lab.exportDirectory = exportDirectory;
                labObject.SetActive(true);

                exportedPath = lab.ExportNow();
                Assert.That(File.Exists(exportedPath), Is.True);
                string exported = File.ReadAllText(exportedPath);
                Assert.That(exported, Does.Contain("\"automatic_assistance_participated\":true"));
                Assert.That(exported, Does.Contain("\"assistance_active\":true"));
            }
            finally
            {
                if (!string.IsNullOrEmpty(exportedPath) && File.Exists(exportedPath))
                    File.Delete(exportedPath);
                if (Directory.Exists(absoluteDirectory)) Directory.Delete(absoluteDirectory);
                Object.DestroyImmediate(labObject);
                Object.DestroyImmediate(keyboardObject);
                Object.DestroyImmediate(pianoObject);
            }
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator SpatialFunctionKeysAppendDeleteRepeatAndConfirm()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);
            driver.SetView(false);
            driver.referenceText = "q\n";
            driver.BeginTrial();
            for (int i = 0; i < 4 && !driver.TrialStarted; i++) yield return null;
            Assert.That(driver.TrialStarted, Is.True, "keyboard trial clock did not start");

            yield return TapKeyboardTarget(driver, router, "Q",
                FingerContactHand.Right, FingerContactFinger.Index);
            yield return TapKeyboardTarget(driver, router, "Space",
                FingerContactHand.Right, FingerContactFinger.Index);
            yield return TapKeyboardTarget(driver, router, "A",
                FingerContactHand.Right, FingerContactFinger.Index);
            yield return TapKeyboardTarget(driver, router, "A",
                FingerContactHand.Right, FingerContactFinger.Index);
            yield return TapKeyboardTarget(driver, router, "Backspace",
                FingerContactHand.Right, FingerContactFinger.Index,
                waitForBackspaceAutoRepeat: true);
            yield return TapKeyboardTarget(driver, router, "Enter",
                FingerContactHand.Right, FingerContactFinger.Index);

            Assert.That(driver.keyboard.Text, Is.EqualTo("q\n"));
            Assert.That(driver.keyboard.Trace.Any(x => x.Kind == "Down" && x.Target == "Space" && x.Applied), Is.True);
            Assert.That(driver.keyboard.Trace.Any(x => x.Kind == "Backspace:LongPressFired" && x.Applied), Is.True);
            Assert.That(driver.keyboard.Trace.Any(x => x.Kind == "Backspace:AutoRepeat" && x.Applied), Is.True);
            Assert.That(driver.keyboard.FunctionEvents.Any(x =>
                x.Key == Neuralife.VirtualHand.FunctionKey.Enter &&
                x.Kind == Neuralife.VirtualHand.FunctionKeyEventKind.Down), Is.True);
            Assert.That(driver.keyboard.ActiveEpisodeCount, Is.Zero);
            driver.EndTrial();
            SaveSessionEvidence(driver, "r24-function-keys-repeat.json");
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator UserControlledArbitraryFingerPlaysPianoNoteAndReleases()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(driver, Is.Not.Null);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);
            Assert.That(driver.piano, Is.Not.Null);

            driver.SetView(false);
            driver.SetMode(DexterousInputLabMode.Piano);
            for (int i = 0; i < 4; i++) yield return null;
            driver.BeginTrial();
            for (int i = 0; i < 4 && !driver.TrialStarted; i++) yield return null;
            Assert.That(driver.TrialStarted, Is.True, "piano trial clock did not start");

            int noteObjectId = driver.piano.KeyMap.Single(x => x.Value == "C4").Key;
            GraspGeometryTarget target = router.targets.Single(x => x != null &&
                x.objectId == noteObjectId);
            Assert.That(target, Is.Not.Null);
            Assert.That(target.TryProject(target.transform.position,
                out GraspGeometryTarget.Projection centerProjection), Is.True);
            Assert.That(centerProjection.SignedDistanceM, Is.LessThanOrEqualTo(-0.005f));

            InteractiveHandPoseController.HandControls left = driver.softwarePoseSource.left;
            ElenaSkinContactSampler sampler = router.handSamplers[(int)FingerContactHand.Left];
            Vector3 contactPoint = target.transform.position;
            Vector3 startPoint = contactPoint + centerProjection.SurfaceNormalWorld * 0.04f;
            SetFingerPoseAtTarget(left, driver.softwarePoseSource.boardFrame,
                target, FingerContactHand.Left, FingerContactFinger.Ring, true);
            for (int i = 0; i < 4; i++) yield return null;
            yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                sampler, FingerContactFinger.Ring, startPoint);
            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(startPoint, contactPoint, step / 4f);
                yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                    sampler, FingerContactFinger.Ring, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;

            Assert.That(driver.piano.Player.OnsetCount, Is.EqualTo(1),
                "the spatial piano touch did not produce one accepted note onset; router=" +
                router.LastRefusal + ",drained=" + router.DrainedEventCount +
                ",activeNotes=" + driver.piano.Player.SummaryLine());
            Assert.That(driver.piano.Player.IsNoteActive("C4"), Is.True);
            AudioSource c4Voice = driver.piano.GetComponentsInChildren<AudioSource>()
                .Single(x => x.clip != null && x.clip.name == "DexterousPiano_C4");
            Assert.That(c4Voice.isPlaying, Is.True,
                "accepted spatial C4 contact did not start the software piano voice");
            string pianoScreenshot = SaveCameraEvidence(driver.externalCamera,
                "r24-piano-spatial-contact.png");
            Assert.That(pianoScreenshot, Is.Not.Empty);
            PianoContactPlayer.NoteEvent noteOn = driver.piano.Player.Ledger.Single(
                x => x.Kind == PianoContactPlayer.TerminalKind.NoteOn);
            Assert.That(noteOn.ObjectId, Is.EqualTo(noteObjectId));
            Assert.That(noteOn.Hand, Is.EqualTo(FingerContactHand.Left));
            Assert.That(noteOn.Finger, Is.EqualTo(FingerContactFinger.Ring));
            Assert.That(noteOn.TruthSource, Is.EqualTo(FingerContactTruthSource.InferredContact));
            Assert.That(noteOn.InputSource, Is.EqualTo("replay"));
            Assert.That(noteOn.PoseControlSource, Is.EqualTo("software_replay_slider_control"));
            Assert.That(noteOn.IsMeasured, Is.False);
            Assert.That(driver.piano.RawEventCount, Is.GreaterThan(0));

            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(contactPoint, startPoint, step / 4f);
                yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                    sampler, FingerContactFinger.Ring, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;

            Assert.That(driver.piano.Player.TerminalCount, Is.EqualTo(1));
            Assert.That(driver.piano.Player.IsNoteActive("C4"), Is.False);
            PianoContactPlayer.NoteEvent noteOff = driver.piano.Player.Ledger.Single(
                x => x.Kind == PianoContactPlayer.TerminalKind.NoteOff);
            Assert.That(noteOff.DurationSeconds, Is.GreaterThan(0d));
            Assert.That(driver.piano.Player.RawInput.Any(x =>
                x.Type == FingerContactEventType.Up && x.Applied), Is.True);
            driver.EndTrial();
            SaveSessionEvidence(driver, "r24-piano-single-note.json");
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator TrackingLossCancelsHeldPianoNoteAndStopsVoice()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);

            driver.SetView(false);
            driver.SetMode(DexterousInputLabMode.Piano);
            for (int i = 0; i < 4; i++) yield return null;
            driver.BeginTrial();
            for (int i = 0; i < 4 && !driver.TrialStarted; i++) yield return null;
            Assert.That(driver.TrialStarted, Is.True, "piano trial clock did not start");

            Assert.That(router.host.TryGetContactFrame(Neuralife.VirtualHand.SeatedHandSide.Left,
                out _, out long initialEpoch, out _), Is.True);

            int c4ObjectId = driver.piano.KeyMap.Single(x => x.Value == "C4").Key;
            GraspGeometryTarget target = router.targets.Single(x => x != null &&
                x.objectId == c4ObjectId);
            Assert.That(target.TryProject(target.transform.position,
                out GraspGeometryTarget.Projection projection), Is.True);
            Assert.That(projection.SignedDistanceM, Is.LessThanOrEqualTo(-0.005f));

            InteractiveHandPoseController.HandControls left = driver.softwarePoseSource.left;
            ElenaSkinContactSampler sampler = router.handSamplers[(int)FingerContactHand.Left];
            Vector3 contactPoint = target.transform.position;
            Vector3 approachPoint = contactPoint + projection.SurfaceNormalWorld * 0.04f;
            SetFingerPoseAtTarget(left, driver.softwarePoseSource.boardFrame,
                target, FingerContactHand.Left, FingerContactFinger.Ring, true);
            for (int i = 0; i < 4; i++) yield return null;
            yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                sampler, FingerContactFinger.Ring, approachPoint);
            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(approachPoint, contactPoint, step / 4f);
                yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                    sampler, FingerContactFinger.Ring, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;

            Assert.That(driver.piano.Player.OnsetCount, Is.EqualTo(1),
                "actual left-ring contact did not start C4; router=" + router.LastRefusal +
                ",activeNotes=" + driver.piano.Player.SummaryLine());
            Assert.That(driver.piano.Player.IsNoteActive("C4"), Is.True);
            AudioSource c4Voice = driver.piano.GetComponentsInChildren<AudioSource>()
                .Single(x => x.clip != null && x.clip.name == "DexterousPiano_C4");
            Assert.That(c4Voice.isPlaying, Is.True);
            string heldScreenshot = SaveCameraEvidence(driver.externalCamera,
                "r24-piano-held-contact.png");
            Assert.That(heldScreenshot, Is.Not.Empty);
            TestContext.Progress.WriteLine("PianoHeldContactScreenshot=" + heldScreenshot);

            driver.softwarePoseSource.enabled = false;
            for (int i = 0; i < 20 && driver.piano.Player.TerminalCount == 0; i++)
                yield return null;

            Assert.That(driver.piano.Player.TerminalCount, Is.EqualTo(1),
                "tracking loss did not close the held piano episode");
            Assert.That(driver.piano.Player.IsNoteActive("C4"), Is.False,
                "tracking loss left C4 logically held");
            Assert.That(c4Voice.isPlaying, Is.False,
                "tracking loss left the synthesized piano voice playing");
            PianoContactPlayer.NoteEvent cancelled = driver.piano.Player.Ledger.Single(
                x => x.Kind == PianoContactPlayer.TerminalKind.Cancelled);
            Assert.That(cancelled.Note, Is.EqualTo("C4"));
            Assert.That(cancelled.Hand, Is.EqualTo(FingerContactHand.Left));
            Assert.That(cancelled.Finger, Is.EqualTo(FingerContactFinger.Ring));
            Assert.That(cancelled.DurationSeconds, Is.GreaterThan(0d));
            Assert.That(driver.piano.Player.RawInput.Any(x =>
                x.Type == FingerContactEventType.Cancel && x.Applied &&
                x.Hand == FingerContactHand.Left && x.Finger == FingerContactFinger.Ring), Is.True,
                "piano consumer did not record the Host Cancel event");

            string lossScreenshot = SaveCameraEvidence(driver.externalCamera,
                "r24-piano-tracking-loss.png");
            Assert.That(lossScreenshot, Is.Not.Empty);
            TestContext.Progress.WriteLine("PianoTrackingLossScreenshot=" + lossScreenshot);

            yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                sampler, FingerContactFinger.Ring, approachPoint);
            driver.softwarePoseSource.enabled = true;
            for (int i = 0; i < 20 && !driver.SoftwareReplayContactAuthorized; i++)
                yield return null;
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);

            long recoveredEpoch = -1;
            bool recoveredFrame = false;
            for (int i = 0; i < 20 && !recoveredFrame; i++)
            {
                recoveredFrame = router.host.TryGetContactFrame(
                    Neuralife.VirtualHand.SeatedHandSide.Left,
                    out _, out recoveredEpoch, out _);
                if (!recoveredFrame) yield return null;
            }
            Assert.That(recoveredFrame, Is.True, "piano source did not recover a Host frame");
            Assert.That(recoveredEpoch, Is.GreaterThan(initialEpoch),
                "piano source recovery must use a fresh epoch");
            for (int i = 0; i < 4; i++) yield return null;
            Assert.That(driver.piano.Player.OnsetCount, Is.EqualTo(1),
                "recovery while the finger is away from the key created a ghost note");
            Assert.That(driver.piano.Player.IsNoteActive("C4"), Is.False);

            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(approachPoint, contactPoint, step / 4f);
                yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                    sampler, FingerContactFinger.Ring, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;
            Assert.That(driver.piano.Player.OnsetCount, Is.EqualTo(2),
                "recovered fingertip contact did not create a fresh C4 onset");
            Assert.That(driver.piano.Player.IsNoteActive("C4"), Is.True);
            Assert.That(c4Voice.isPlaying, Is.True);

            for (int step = 1; step <= 4; step++)
            {
                Vector3 nextPoint = Vector3.Lerp(contactPoint, approachPoint, step / 4f);
                yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                    sampler, FingerContactFinger.Ring, nextPoint);
            }
            for (int i = 0; i < 8; i++) yield return null;
            Assert.That(driver.piano.Player.TerminalCount, Is.EqualTo(2),
                "expected one tracking-loss Cancel plus one recovered note release");
            Assert.That(driver.piano.Player.IsNoteActive("C4"), Is.False);
            Assert.That(c4Voice.isPlaying, Is.False);
            Assert.That(driver.piano.Player.Ledger.Count(x =>
                x.Kind == PianoContactPlayer.TerminalKind.Cancelled), Is.EqualTo(1));
            Assert.That(driver.piano.Player.Ledger.Count(x =>
                x.Kind == PianoContactPlayer.TerminalKind.NoteOff), Is.EqualTo(1));
            driver.EndTrial();
            SaveSessionEvidence(driver, "r24-piano-tracking-loss.json");
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator RepeatedSpatialPianoContactsRecordInterstrikeTiming()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);
            driver.SetView(false);
            driver.SetMode(DexterousInputLabMode.Piano);
            for (int i = 0; i < 4; i++) yield return null;
            driver.BeginTrial();
            for (int i = 0; i < 4 && !driver.TrialStarted; i++) yield return null;
            Assert.That(driver.TrialStarted, Is.True, "piano trial clock did not start");

            int c4ObjectId = driver.piano.KeyMap.Single(x => x.Value == "C4").Key;
            GraspGeometryTarget c4 = router.targets.Single(x => x != null &&
                x.objectId == c4ObjectId);
            yield return TapSpatialTarget(driver, router, c4,
                FingerContactHand.Left, FingerContactFinger.Ring);
            yield return null;
            yield return TapSpatialTarget(driver, router, c4,
                FingerContactHand.Left, FingerContactFinger.Ring);

            PianoContactPlayer.NoteEvent[] onsets = driver.piano.Player.Ledger
                .Where(x => x.Kind == PianoContactPlayer.TerminalKind.NoteOn).ToArray();
            Assert.That(onsets.Length, Is.EqualTo(2));
            Assert.That(onsets.All(x => x.Note == "C4"), Is.True);
            Assert.That(onsets.All(x => x.Hand == FingerContactHand.Left &&
                x.Finger == FingerContactFinger.Ring), Is.True);
            Assert.That(onsets[1].RepeatIntervalSeconds, Is.GreaterThan(0d));
            Assert.That(driver.piano.Player.Ledger.Count(x =>
                x.Kind == PianoContactPlayer.TerminalKind.NoteOff), Is.EqualTo(2));
            Assert.That(driver.piano.Player.IsNoteActive("C4"), Is.False);
            driver.EndTrial();
            SaveSessionEvidence(driver, "r24-piano-repeat-interval.json");
        }

        [UnityTest]
        [Category("CODEXH12005")]
        public IEnumerator TwoHandsPlayConcurrentPianoChordFromSpatialContacts()
        {
            EditorSceneManager.LoadSceneInPlayMode(ScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;

            HostContactBatchRouter router = Object.FindObjectOfType<HostContactBatchRouter>(true);
            IntegratedDexterousInputLabDriver driver =
                Object.FindObjectOfType<IntegratedDexterousInputLabDriver>(true);
            Assert.That(router, Is.Not.Null);
            Assert.That(driver, Is.Not.Null);
            Assert.That(driver.piano, Is.Not.Null);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True,
                driver.SoftwareReplayContactRefusal);
            driver.SetMode(DexterousInputLabMode.Piano);
            for (int i = 0; i < 4; i++) yield return null;
            driver.BeginTrial();
            for (int i = 0; i < 4 && !driver.TrialStarted; i++) yield return null;
            Assert.That(driver.TrialStarted, Is.True, "piano trial clock did not start");

            int c4Id = driver.piano.KeyMap.Single(x => x.Value == "C4").Key;
            int e4Id = driver.piano.KeyMap.Single(x => x.Value == "E4").Key;
            GraspGeometryTarget c4 = router.targets.Single(x => x != null && x.objectId == c4Id);
            GraspGeometryTarget e4 = router.targets.Single(x => x != null && x.objectId == e4Id);
            Assert.That(c4.TryProject(c4.transform.position, out var c4Center), Is.True);
            Assert.That(e4.TryProject(e4.transform.position, out var e4Center), Is.True);
            Assert.That(c4Center.SignedDistanceM, Is.LessThanOrEqualTo(-0.005f));
            Assert.That(e4Center.SignedDistanceM, Is.LessThanOrEqualTo(-0.005f));

            Vector3 c4Point = c4.transform.position;
            Vector3 e4Point = e4.transform.position;
            Vector3 c4Approach = c4Point + c4Center.SurfaceNormalWorld * 0.04f;
            Vector3 e4Approach = e4Point + e4Center.SurfaceNormalWorld * 0.04f;
            InteractiveHandPoseController.HandControls right = driver.softwarePoseSource.right;
            InteractiveHandPoseController.HandControls left = driver.softwarePoseSource.left;
            ElenaSkinContactSampler rightSampler = router.handSamplers[(int)FingerContactHand.Right];
            ElenaSkinContactSampler leftSampler = router.handSamplers[(int)FingerContactHand.Left];
            SetFingerPoseAtTarget(right, driver.softwarePoseSource.boardFrame,
                c4, FingerContactHand.Right, FingerContactFinger.Middle, true);
            SetFingerPoseAtTarget(left, driver.softwarePoseSource.boardFrame,
                e4, FingerContactHand.Left, FingerContactFinger.Ring, true);
            for (int i = 0; i < 4; i++) yield return null;
            yield return MoveFingerTipToPoint(right, driver.softwarePoseSource.boardFrame,
                rightSampler, FingerContactFinger.Middle, c4Approach);
            yield return MoveFingerTipToPoint(left, driver.softwarePoseSource.boardFrame,
                leftSampler, FingerContactFinger.Ring, e4Approach);

            yield return MoveTwoFingerTipsToPoints(
                right, rightSampler, FingerContactFinger.Middle, c4Point,
                left, leftSampler, FingerContactFinger.Ring, e4Point,
                driver.softwarePoseSource.boardFrame);
            for (int i = 0; i < 8; i++) yield return null;

            Assert.That(driver.piano.Player.OnsetCount, Is.EqualTo(2),
                "both actual fingertip contacts must create one piano onset each; " +
                driver.piano.Player.SummaryLine());
            Assert.That(driver.piano.Player.IsNoteActive("C4"), Is.True);
            Assert.That(driver.piano.Player.IsNoteActive("E4"), Is.True);
            PianoContactPlayer.NoteEvent[] onsets = driver.piano.Player.Ledger
                .Where(x => x.Kind == PianoContactPlayer.TerminalKind.NoteOn)
                .OrderBy(x => x.TimeSeconds).ToArray();
            Assert.That(onsets.Length, Is.EqualTo(2));
            Assert.That(onsets.Select(x => x.Note), Is.EquivalentTo(new[] { "C4", "E4" }));
            Assert.That(onsets.Any(x => x.Hand == FingerContactHand.Right &&
                x.Finger == FingerContactFinger.Middle), Is.True);
            Assert.That(onsets.Any(x => x.Hand == FingerContactHand.Left &&
                x.Finger == FingerContactFinger.Ring), Is.True);
            Assert.That(onsets.All(x => x.TruthSource == FingerContactTruthSource.InferredContact &&
                x.InputSource == "replay" && x.PoseControlSource == "software_replay_slider_control" &&
                !x.IsMeasured), Is.True);
            Assert.That(onsets[1].TimeSeconds - onsets[0].TimeSeconds, Is.LessThan(0.12d));
            Assert.That(onsets[1].OverlapsHeldNote, Is.True);
            AudioSource[] activeVoices = driver.piano.GetComponentsInChildren<AudioSource>()
                .Where(x => x.clip != null && x.isPlaying).ToArray();
            Assert.That(activeVoices.Select(x => x.clip.name).OrderBy(x => x),
                Is.EquivalentTo(new[] { "DexterousPiano_C4", "DexterousPiano_E4" }));
            string chordScreenshot = SaveCameraEvidence(driver.externalCamera,
                "r24-piano-bimanual-chord.png");
            Assert.That(chordScreenshot, Is.Not.Empty);
            TestContext.Progress.WriteLine("ChordScreenshot=" + chordScreenshot);

            yield return MoveTwoFingerTipsToPoints(
                right, rightSampler, FingerContactFinger.Middle, c4Approach,
                left, leftSampler, FingerContactFinger.Ring, e4Approach,
                driver.softwarePoseSource.boardFrame);
            for (int i = 0; i < 8; i++) yield return null;
            Assert.That(driver.piano.Player.TerminalCount, Is.EqualTo(2));
            Assert.That(driver.piano.Player.IsNoteActive("C4"), Is.False);
            Assert.That(driver.piano.Player.IsNoteActive("E4"), Is.False);
            Assert.That(driver.piano.Player.Ledger.Count(x =>
                x.Kind == PianoContactPlayer.TerminalKind.NoteOff), Is.EqualTo(2));
            driver.EndTrial();
            SaveSessionEvidence(driver, "r24-piano-bimanual-chord.json");
        }

        private static Renderer[] GetModeVisualRenderers(Transform[] roots)
        {
            return (roots ?? new Transform[0]).Where(root => root != null)
                .SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                .Where(renderer => renderer != null).Distinct().ToArray();
        }

        private static void SetFingerPoseAtTarget(
            InteractiveHandPoseController.HandControls controls, Transform board,
            GraspGeometryTarget target, FingerContactHand hand,
            FingerContactFinger finger, bool aboveSurface)
        {
            int fingerIndex = (int)finger;
            float[] offsets = { -0.038f, -0.022f, -0.007f, 0.009f, 0.025f };
            float mirror = hand == FingerContactHand.Left ? -1f : 1f;
            Quaternion wristRotation = board.rotation * Quaternion.Euler(90f, 0f, 0f);
            Vector3 desiredTip = target.transform.TransformPoint(new Vector3(0f,
                target.boxSizeM.y * 0.5f - 0.008f, 0f));
            if (aboveSurface) desiredTip += target.transform.up * 0.04f;

            Vector3 lateral = wristRotation * Vector3.right * offsets[fingerIndex] * mirror;
            Vector3 thumbOffset = fingerIndex == 0
                ? wristRotation * Vector3.right * -0.018f * mirror
                : Vector3.zero;
            Vector3 wristWorld = desiredTip - wristRotation * Vector3.forward * 0.115f -
                lateral - thumbOffset;

            for (int i = 0; i < 5; i++) controls.SetCurl(i, 1f);
            controls.SetCurl(fingerIndex, 0f);
            controls.wristLocalEuler = new Vector3(90f, 0f, 0f);
            controls.wristLocalPosition = board.InverseTransformPoint(wristWorld);
        }

        private static IEnumerator TapKeyboardTarget(
            IntegratedDexterousInputLabDriver driver, HostContactBatchRouter router,
            string label, FingerContactHand hand, FingerContactFinger finger,
            bool waitForBackspaceAutoRepeat = false)
        {
            KeyboardTargetDescriptor descriptor = router.keyboardTargetDescriptors
                .Single(x => x.Label == label);
            GraspGeometryTarget target = router.targets.Single(x => x != null &&
                x.objectId == descriptor.ObjectId);
            yield return TapSpatialTarget(driver, router, target, hand, finger,
                waitForBackspaceAutoRepeat);
        }

        private static IEnumerator TapSpatialTarget(
            IntegratedDexterousInputLabDriver driver, HostContactBatchRouter router,
            GraspGeometryTarget target, FingerContactHand hand, FingerContactFinger finger,
            bool waitForBackspaceAutoRepeat = false)
        {
            Assert.That(target.TryProject(target.transform.position, out var projection), Is.True);
            Assert.That(projection.SignedDistanceM, Is.LessThanOrEqualTo(-0.005f));

            InteractiveHandPoseController.HandControls controls = hand == FingerContactHand.Left
                ? driver.softwarePoseSource.left : driver.softwarePoseSource.right;
            ElenaSkinContactSampler sampler = router.handSamplers[(int)hand];
            Vector3 point = target.transform.position;
            Vector3 approach = point + projection.SurfaceNormalWorld * 0.04f;
            SetFingerPoseAtTarget(controls, driver.softwarePoseSource.boardFrame,
                target, hand, finger, true);
            for (int i = 0; i < 4; i++) yield return null;
            yield return MoveFingerTipToPoint(controls, driver.softwarePoseSource.boardFrame,
                sampler, finger, approach);
            for (int step = 1; step <= 4; step++)
                yield return MoveFingerTipToPoint(controls, driver.softwarePoseSource.boardFrame,
                    sampler, finger, Vector3.Lerp(approach, point, step / 4f));
            for (int i = 0; i < 8; i++) yield return null;

            if (waitForBackspaceAutoRepeat)
            {
                double deadline = Time.realtimeSinceStartupAsDouble + 2d;
                while (!driver.keyboard.Trace.Any(x => x.Kind == "Backspace:AutoRepeat") &&
                    Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.That(driver.keyboard.Trace.Any(x => x.Kind == "Backspace:LongPressFired"), Is.True,
                    "Backspace did not cross its configured long-press threshold");
                Assert.That(driver.keyboard.Trace.Any(x => x.Kind == "Backspace:AutoRepeat"), Is.True,
                    "Backspace did not repeat while the spatial contact remained held");
            }

            for (int step = 1; step <= 4; step++)
                yield return MoveFingerTipToPoint(controls, driver.softwarePoseSource.boardFrame,
                    sampler, finger, Vector3.Lerp(point, approach, step / 4f));
            for (int i = 0; i < 8; i++) yield return null;
        }

        private static IEnumerator MoveFingerTipToPoint(
            InteractiveHandPoseController.HandControls controls, Transform board,
            ElenaSkinContactSampler sampler, FingerContactFinger finger, Vector3 desiredWorldPosition)
        {
            for (int correctionIndex = 0; correctionIndex < 24; correctionIndex++)
            {
                Assert.That(sampler.TryGetTipTransform(finger,
                    out Transform tip, out _), Is.True);
                Vector3 error = desiredWorldPosition - tip.position;
                if (error.magnitude <= 0.000002f) yield break;
                controls.wristLocalPosition += board.InverseTransformVector(error);
                for (int settle = 0; settle < 3; settle++) yield return null;
            }
        }

        private static IEnumerator MoveTwoFingerTipsToPoints(
            InteractiveHandPoseController.HandControls firstControls,
            ElenaSkinContactSampler firstSampler, FingerContactFinger firstFinger,
            Vector3 firstPoint,
            InteractiveHandPoseController.HandControls secondControls,
            ElenaSkinContactSampler secondSampler, FingerContactFinger secondFinger,
            Vector3 secondPoint, Transform board)
        {
            for (int correctionIndex = 0; correctionIndex < 24; correctionIndex++)
            {
                Assert.That(firstSampler.TryGetTipTransform(firstFinger,
                    out Transform firstTip, out _), Is.True);
                Assert.That(secondSampler.TryGetTipTransform(secondFinger,
                    out Transform secondTip, out _), Is.True);
                Vector3 firstError = firstPoint - firstTip.position;
                Vector3 secondError = secondPoint - secondTip.position;
                bool firstAligned = firstError.magnitude <= 0.000002f;
                bool secondAligned = secondError.magnitude <= 0.000002f;
                if (firstAligned && secondAligned) yield break;
                if (!firstAligned)
                    firstControls.wristLocalPosition += board.InverseTransformVector(firstError);
                if (!secondAligned)
                    secondControls.wristLocalPosition += board.InverseTransformVector(secondError);
                for (int settle = 0; settle < 3; settle++) yield return null;
            }
        }

        private static void SaveSessionEvidence(
            IntegratedDexterousInputLabDriver driver, string evidenceName)
        {
            string exportedPath = driver.ExportNow();
            Assert.That(File.Exists(exportedPath), Is.True,
                "lab export was not written: " + exportedPath);
            string exportedJson = File.ReadAllText(exportedPath);
            Assert.That(exportedJson, Does.Contain("\"trial_started\":true"));
            Assert.That(exportedJson, Does.Contain("\"trial_ended\":true"));
            bool keyboardMode = driver.contactRouter == null ||
                driver.contactRouter.Mode == DexterousInputLabMode.Keyboard;
            Assert.That(exportedJson, Does.Contain(keyboardMode
                ? "\"metrics_applicable\":true"
                : "\"metrics_applicable\":false"));
            if (keyboardMode)
            {
                Assert.That(exportedJson, Does.Contain("\"cer\":0"));
                Assert.That(exportedJson, Does.Contain("\"wpm_status\":\"available\""));
            }
            else
            {
                Assert.That(exportedJson, Does.Contain("\"cer_status\":\"not_applicable_mode\""));
                Assert.That(exportedJson, Does.Contain("\"wpm_status\":\"not_applicable_mode\""));
            }
            CopyEvidenceFile(exportedPath, evidenceName);
        }

        private static void CopyEvidenceFile(string sourcePath, string evidenceName)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string evidenceDirectory = Path.Combine(projectRoot, "evidence", "CODEX-H12-005");
            Directory.CreateDirectory(evidenceDirectory);
            string destinationPath = Path.Combine(evidenceDirectory, evidenceName);
            File.Copy(sourcePath, destinationPath, true);
            Assert.That(new FileInfo(destinationPath).Length, Is.GreaterThan(0L),
                "evidence copy is empty: " + destinationPath);
        }

        private static string SaveCameraEvidence(Camera camera, string evidenceName)
        {
            if (camera == null ||
                SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return string.Empty;

            const int width = 1280;
            const int height = 720;
            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            float previousAspect = camera.aspect;
            float previousFieldOfView = camera.fieldOfView;
            var renderTarget = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = renderTarget;
                camera.aspect = width / (float)height;
                camera.Render();
                RenderTexture.active = renderTarget;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                image.Apply(false, false);

                string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                string evidenceDirectory = Path.Combine(projectRoot, "evidence", "CODEX-H12-005");
                Directory.CreateDirectory(evidenceDirectory);
                string destinationPath = Path.Combine(evidenceDirectory, evidenceName);
                File.WriteAllBytes(destinationPath, image.EncodeToPNG());
                Assert.That(new FileInfo(destinationPath).Length, Is.GreaterThan(1024L),
                    "runtime camera capture is unexpectedly small: " + destinationPath);
                return destinationPath;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                camera.aspect = previousAspect;
                camera.fieldOfView = previousFieldOfView;
                RenderTexture.active = previousActive;
                Object.Destroy(image);
                renderTarget.Release();
                Object.Destroy(renderTarget);
            }
        }
    }

    [DefaultExecutionOrder(30)]
    public sealed class CODEXH12005HostEventCapture : MonoBehaviour
    {
        public HostContactBatchRouter router;
        public List<FingerContactEvent> Events { get; } = new List<FingerContactEvent>();

        private void LateUpdate()
        {
            if (router == null) return;
            IReadOnlyList<FingerContactEvent> frame = router.LastDrainedEvents;
            for (int i = 0; i < frame.Count; i++) Events.Add(frame[i]);
        }
    }
}
#endif
