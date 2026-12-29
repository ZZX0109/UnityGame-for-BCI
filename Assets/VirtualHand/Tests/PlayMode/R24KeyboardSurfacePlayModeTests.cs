using System;
using System.Collections;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab;
using Neuralife.VirtualHand.Experiments.DexterousInputLab;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Neuralife.VirtualHand.PlayTests
{
    public sealed class R24KeyboardSurfacePlayModeTests
    {
        [Test]
        public void KeyboardOvertravelCannotSwallowLiftOrLeakAcrossCaps()
        {
            // A real overrun left the wrist 5.772 mm below its stop even
            // after four 10 mm lifts. Check repeated requests and reversal.
            const float floor = .091057f;
            float y = .045285f;
            var stroke = new KeyboardSurfaceContact.KeyStroke();
            for (int i = 0; i < 24; i++)
                Assert.AreEqual(floor, stroke.Resolve(1001, y, floor), 1e-6f);
            float partial = stroke.Resolve(1001, y + .0002f, floor);
            Assert.AreEqual(floor + .0002f, partial, 1e-6f);
            Assert.AreEqual(floor, stroke.Resolve(1001, y, floor), 1e-6f);
            for (int i = 1; i <= 4; i++)
                Assert.Greater(stroke.Resolve(1001, y + i * .01f, floor),
                    floor + KeyboardKeycapVisual.MaxTravelM + .0007f);
            Assert.AreEqual(floor, stroke.Resolve(1012, y + .041f, floor), 1e-6f);
            Assert.AreEqual(y, stroke.Resolve(0, y, float.NegativeInfinity));
            Assert.AreEqual(floor, stroke.Resolve(1012, y + .042f, floor), 1e-6f);
            Assert.AreEqual(.14f, stroke.Resolve(1012, .14f, floor));
        }

        [Test]
        public void PianoDiagonalContactAllowsDownstrokeWithoutHandOverlap()
        {
            // One region per hand, an octahedron of radius 20 mm. A vertical
            // stroke encounters the YZ separating plane before either axis.
            var root = new GameObject("Synthetic piano hand");
            var mesh = new Mesh();
            try
            {
                var points = new[]{Vector3.right, Vector3.left, Vector3.up, Vector3.down,
                    Vector3.forward, Vector3.back}.Select(p => p * .02f).ToArray();
                mesh.vertices = points;
                mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1f }, points.Length).ToArray();
                mesh.triangles = new[]{0,2,4, 0,4,3, 0,3,5, 0,5,2, 1,4,2, 1,3,4, 1,5,3, 1,2,5};
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                var shape = new DesktopHandCollision.SkinBounds(new[]{renderer});
                shape.Read(points, Vector3.zero);
                foreach (float sign in new[]{-1f, 1f})
                {
                    var left = Vector3.zero;
                    var start = new Vector3(0f,.025f,sign*.018f);
                    var end = new Vector3(0f,.010f,sign*.018f);
                    Assert.False(DesktopHandCollision.Overlaps(shape,shape,start));
                    Assert.True(DesktopHandCollision.Overlaps(shape,shape,end));
                    DesktopHandCollision.LimitMotion(shape,shape,left,start,ref left,ref end,piano:true);
                    Assert.AreEqual(Vector3.zero,left);
                    Assert.False(DesktopHandCollision.Overlaps(shape,shape,end-left));
                    Assert.AreEqual(.010f,end.y,1e-6f);
                    Assert.AreEqual(0f,end.x,1e-6f);
                    Assert.Greater(end.z*sign,.030f);
                    // Keep pressure against an XZ slope. The next blocked
                    // depth request must not progressively change the key lane.
                    start = new Vector3(.025f,0f,sign*.018f);
                    for (int step=0; step<24; ++step)
                    {
                        end = new Vector3(.025f,0f,sign*(.010f-step*.005f));
                        DesktopHandCollision.LimitMotion(shape,shape,left,start,ref left,ref end,piano:true);
                        Assert.AreEqual(Vector3.zero,left);
                        Assert.AreEqual(.025f,end.x,1e-6f);
                        Assert.AreEqual(0f,end.y,1e-6f);
                        Assert.Greater(end.z*sign,.015f);
                        Assert.False(DesktopHandCollision.Overlaps(shape,shape,end-left));
                        start = end;
                    }
                    CheckPianoSharedStroke(shape, sign);
                    var vertical = new Vector3(0f,.05f,0f);
                    end = Vector3.zero;
                    DesktopHandCollision.LimitMotion(shape,shape,left,vertical,ref left,ref end,piano:true);
                    Assert.Greater(end.y,.04f,"Direct vertical impact must still stop.");
                    Assert.AreEqual(0f,end.z,1e-6f);
                    Assert.False(DesktopHandCollision.Overlaps(shape,shape,end-left));
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
            }
        }

        private static void CheckPianoSharedStroke(DesktopHandCollision.SkinBounds shape, float sign)
        {
            var start = new Vector3(.025f, 0f, sign * .018f);
            var priorRaw = start - Vector3.forward * (sign * 1.5f);
            var press = Vector3.down * .01f;
            var request = priorRaw + press - Vector3.forward * (sign * .008f);
            Vector3 left = Vector3.zero, right = request;
            DesktopHandCollision.LimitPianoMotion(shape, shape, Vector3.zero, start,
                Vector3.zero, priorRaw, ref left, ref right);
            Assert.AreEqual(Vector3.zero, left, "An idle partner must stay still.");
            Assert.False(DesktopHandCollision.Overlaps(shape, shape, right - left));
            right = start - Vector3.forward * (sign * .001f);
            DesktopHandCollision.LimitPianoMotion(shape, shape, Vector3.zero, start,
                Vector3.zero, priorRaw, ref left, ref right);
            Assert.AreEqual(Vector3.zero, left);
            Assert.AreEqual(start, right, "A blocked slider reset must not launch the wrist.");
            right = start + Vector3.forward * (sign * .001f);
            DesktopHandCollision.LimitPianoMotion(shape, shape, Vector3.zero, start,
                Vector3.zero, priorRaw, ref left, ref right);
            Assert.AreEqual(start.z + sign * .001f, right.z, 1e-6f, "A free reversal must work immediately.");
            left = press;
            right = request;
            DesktopHandCollision.LimitPianoMotion(shape, shape, Vector3.zero, start,
                Vector3.zero, priorRaw, ref left, ref right);
            Assert.False(DesktopHandCollision.Overlaps(shape, shape, right - left));
            Assert.AreEqual(.010f * sign, left.z + right.z, 1e-6f);
            Assert.AreEqual(.025f, right.x, 1e-6f);
            Assert.Less(left.z * sign, -.001f);
            Assert.Greater(left.y, press.y, "Shared travel consumes some vertical motion.");
            Assert.AreEqual(press.magnitude, left.magnitude, 1e-6f);
            float settledLeft = left.z, settledRight = right.z;
            for (int step = 0; step < 24; ++step)
            {
                Vector3 a = press, b = request;
                DesktopHandCollision.LimitPianoMotion(shape, shape, left, right,
                    press, request, ref a, ref b);
                Assert.AreEqual(settledLeft, a.z, 1e-6f);
                Assert.AreEqual(settledRight, b.z, 1e-6f);
                Assert.AreEqual(press.y, a.y, 1e-6f);
                Assert.AreEqual(press.y, b.y, 1e-6f);
                Assert.False(DesktopHandCollision.Overlaps(shape, shape, b - a));
                left = a;
                right = b;
            }
        }

        [UnityTest]
        public IEnumerator DesktopKeyboardsTypeWithSkinStoppedAtTheCap()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(DexterousInputLabBridge.IntegratedLabScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            var driver = Object.FindObjectOfType<IntegratedDexterousInputLabDriver>();
            Assert.That(driver, Is.Not.Null);
            yield return WaitFrames(12);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True, driver.SoftwareReplayContactRefusal);
            Assert.That(driver.keyboard.Text, Is.Empty, "Startup hands must not type.");
            Assert.That(driver.keyboardVisuals.Length, Is.EqualTo(31));
            Assert.That(driver.nineKeyVisuals.Length, Is.EqualTo(9));

            ParkBothHands(driver);
            driver.SetView(true);
            driver.referenceText = "dalkqz";
            driver.BeginTrial();
            yield return WaitFrames(10);
            AssertLayoutGeometry(driver, false);
            SaveCamera(driver.firstPersonCamera, "qwerty-rest.png");
            foreach (char letter in "dalkqz")
            {
                var hand = letter == 'l' || letter == 'k' ? FingerContactHand.Right : FingerContactHand.Left;
                yield return Press(driver, letter, hand, letter == 'd' ? "qwerty-press-d.png" : null);
            }
            Assert.That(driver.keyboard.Text, Is.EqualTo("dalkqz"));

            driver.SetMode(DexterousInputLabMode.NineKey);
            ParkBothHands(driver);
            driver.BeginTrial();
            yield return WaitFrames(10);
            Assert.That(driver.contactRouter.keyboardHousing.enabled, Is.False);
            Assert.That(driver.contactRouter.nineKeyHousing.enabled, Is.True);
            Assert.That(driver.keyboardVisuals.All(key => !key.KeyRenderer.enabled), Is.True);
            AssertLayoutGeometry(driver, true);
            SaveCamera(driver.firstPersonCamera, "nine-key-rest.png");
            foreach (char digit in "159")
                yield return Press(driver, digit, digit == '9' ? FingerContactHand.Right : FingerContactHand.Left,
                    digit == '5' ? "nine-key-press-5.png" : null);
            Assert.That(driver.keyboard.Text, Is.EqualTo("159"));

            driver.SetMode(DexterousInputLabMode.Piano);
            yield return WaitFrames(3);
            Assert.That(driver.contactRouter.nineKeyHousing.enabled, Is.False);
            Assert.That(driver.contactRouter.keyboardHousing.enabled, Is.False);
            Assert.That(driver.pianoModeVisualRoots.SelectMany(root =>
                root.GetComponentsInChildren<Renderer>()).Any(renderer => renderer.enabled), Is.True);
        }

        [UnityTest]
        public IEnumerator DesktopHandsStopAtEachOtherAndCanPassAbove()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(DexterousInputLabBridge.IntegratedLabScenePath,
                new LoadSceneParameters(LoadSceneMode.Single));
            var driver = Object.FindObjectOfType<IntegratedDexterousInputLabDriver>();
            Assert.That(driver, Is.Not.Null);
            driver.SetMode(DexterousInputLabMode.NineKey);
            driver.SetView(true);
            var left = driver.softwarePoseSource.left;
            var right = driver.softwarePoseSource.right;
            left.wristLocalEuler = right.wristLocalEuler = new Vector3(12f, 0f, 0f);
            left.wristLocalPosition = new Vector3(0.015f, 0.113f, -0.166f);
            right.wristLocalPosition = new Vector3(0.210f, 0.113f, -0.166f);
            yield return WaitFrames(12);
            Assert.That(driver.SoftwareReplayContactAuthorized, Is.True, driver.SoftwareReplayContactRefusal);
            var router = driver.contactRouter;
            var board = router.board;
            var leftSampler = router.handSamplers[(int)FingerContactHand.Left];
            var rightSampler = router.handSamplers[(int)FingerContactHand.Right];
            Vector3 leftStart = board.InverseTransformPoint(leftSampler.handDriver.transform.position);
            Vector3 rightStart = board.InverseTransformPoint(rightSampler.handDriver.transform.position);

            // A single Across slider update requests a position on the far side
            // of the stationary hand. The motion must stop at the near side.
            left.wristLocalPosition.x = 0.315f;
            yield return WaitFrames(12);
            Vector3 stopped = board.InverseTransformPoint(leftSampler.handDriver.transform.position);
            Vector3 rightStill = board.InverseTransformPoint(rightSampler.handDriver.transform.position);
            DisplayedSkin leftSkin = ReadDisplayedSkin(leftSampler.skinRenderer, board);
            DisplayedSkin rightSkin = ReadDisplayedSkin(rightSampler.skinRenderer, board);
            float acrossGap = rightSkin.Bounds.min.x - leftSkin.Bounds.max.x;
            AssertSeparated(leftSkin, rightSkin);
            Debug.Log($"[R24 hands] Across requested={left.wristLocalPosition.x:F3} " +
                $"displayed={stopped.x:F3} stationary={rightStill.x:F3} skin_gap_mm={acrossGap * 1000f:F2}");
            Assert.That(stopped.x, Is.GreaterThan(leftStart.x + 0.025f));
            Assert.That(stopped.x, Is.LessThan(rightStart.x));
            Assert.That(Vector3.Distance(rightStill, rightStart), Is.LessThan(0.0002f));
            Assert.That(acrossGap, Is.GreaterThanOrEqualTo(-0.0001f));
            Assert.That(acrossGap, Is.LessThan(0.012f));
            Assert.That(driver.keyboard.Text, Is.Empty);
            SaveCamera(driver.firstPersonCamera, "hands-contact.png");

            // Keep the original Across request and lift. Height stays responsive
            // at contact, so the left hand can cross once it has clearance.
            left.wristLocalPosition.y = 0.277f;
            yield return WaitFrames(14);
            Vector3 raised = board.InverseTransformPoint(leftSampler.handDriver.transform.position);
            DisplayedSkin lifted = ReadDisplayedSkin(leftSampler.skinRenderer, board);
            rightSkin = ReadDisplayedSkin(rightSampler.skinRenderer, board);
            Debug.Log($"[R24 hands] Above requested={left.wristLocalPosition.x:F3} " +
                $"displayed={raised.x:F3}, wrist_height_difference_mm={(raised.y - rightStart.y) * 1000f:F2}");
            Assert.That(raised.x, Is.GreaterThan(rightStart.x + 0.06f));
            Assert.That(raised.y, Is.GreaterThan(rightStart.y + 0.09f));
            Assert.That(Vector3.Distance(board.InverseTransformPoint(rightSampler.handDriver.transform.position),
                rightStart), Is.LessThan(0.0002f));
            AssertSeparated(lifted, rightSkin);
            Assert.That(driver.keyboard.Text, Is.Empty);
            SaveCamera(driver.firstPersonCamera, "hands-passing-above.png");

            // Turn the palms away from each other so only the two forearms meet.
            left.wristLocalPosition.x = -0.095f;
            yield return WaitFrames(12);
            left.wristLocalEuler = new Vector3(12f, -38f, 0f);
            right.wristLocalEuler = new Vector3(12f, 38f, 0f);
            left.wristLocalPosition.y = 0.113f;
            right.wristLocalPosition.x = 0.330f;
            yield return WaitFrames(10);
            left.wristLocalPosition.x = 0.190f;
            yield return WaitFrames(12);
            leftSkin = ReadDisplayedSkin(leftSampler.skinRenderer, board);
            rightSkin = ReadDisplayedSkin(rightSampler.skinRenderer, board);
            float palmGap = rightSkin.PalmBounds.min.x - leftSkin.PalmBounds.max.x;
            float forearmStop = left.wristLocalPosition.x - leftSkin.Origin.x;
            Debug.Log($"[R24 hands] Forearms requested={left.wristLocalPosition.x:F3} " +
                $"displayed={leftSkin.Origin.x:F3}, palm_gap_mm={palmGap * 1000f:F2}");
            Assert.That(forearmStop, Is.GreaterThan(0.02f));
            Assert.That(palmGap, Is.GreaterThan(0.07f));
            AssertSeparated(leftSkin, rightSkin);
            Assert.That(driver.keyboard.Text, Is.Empty);
            SaveCamera(driver.firstPersonCamera, "forearms-contact.png");
        }

        private readonly struct DisplayedSkin
        {
            public readonly DesktopHandCollision.SkinBounds Shape;
            public readonly Bounds Bounds;
            public readonly Bounds PalmBounds;
            public readonly Vector3 Origin;

            public DisplayedSkin(DesktopHandCollision.SkinBounds shape, Bounds bounds, Bounds palmBounds, Vector3 origin)
            {
                Shape = shape;
                Bounds = bounds;
                PalmBounds = palmBounds;
                Origin = origin;
            }
        }

        private static void AssertSeparated(DisplayedSkin left, DisplayedSkin right)
        {
            Assert.That(DesktopHandCollision.Overlaps(left.Shape, right.Shape, right.Origin - left.Origin),
                Is.False, "The baked display meshes must have separated skin envelopes.");
        }

        private static DisplayedSkin ReadDisplayedSkin(SkinnedMeshRenderer palm, Transform board)
        {
            FirstPersonWrist wrist = palm.GetComponentInParent<FirstPersonWrist>();
            var renderers = wrist.GetComponentsInChildren<SkinnedMeshRenderer>().Where(skin => skin.enabled).ToArray();
            Assert.That(renderers.Length, Is.EqualTo(2), "Read the visible palm and separate bare forearm.");
            var baked = new Mesh();
            var points = new Vector3[renderers.Sum(skin => skin.sharedMesh.vertexCount)];
            var bounds = new Bounds();
            var palmBounds = new Bounds();
            int offset = 0;
            foreach (SkinnedMeshRenderer skin in renderers)
            {
                skin.BakeMesh(baked, true);
                Matrix4x4 toBoard = board.worldToLocalMatrix * skin.transform.localToWorldMatrix;
                Vector3[] vertices = baked.vertices;
                if (skin == palm)
                    palmBounds = new Bounds(toBoard.MultiplyPoint3x4(vertices[0]), Vector3.zero);
                foreach (Vector3 vertex in vertices)
                {
                    Vector3 point = toBoard.MultiplyPoint3x4(vertex);
                    if (offset == 0) bounds = new Bounds(point, Vector3.zero);
                    else bounds.Encapsulate(point);
                    if (skin == palm) palmBounds.Encapsulate(point);
                    points[offset++] = point;
                }
            }
            Object.Destroy(baked);
            Vector3 origin = board.InverseTransformPoint(wrist.transform.position);
            var shape = new DesktopHandCollision.SkinBounds(renderers);
            shape.Read(points, origin);
            return new DisplayedSkin(shape, bounds, palmBounds, origin);
        }

        // Called only after a failed piano observation window. Evaluate the
        // captured skins at hypothetical offsets without moving either hand.
        // This is a broad-phase feasibility check, never contact or score.
        internal static void LogChordClearance(HostContactBatchRouter router,
            GraspGeometryTarget leftKey, FingerContactFinger leftDigit,
            GraspGeometryTarget rightKey, FingerContactFinger rightDigit)
        {
            var board = router.board;
            var ls = router.handSamplers[0];
            var rs = router.handSamplers[1];
            if (!ls.TryGetTipTransform(leftDigit, out var lt, out _) ||
                !rs.TryGetTipTransform(rightDigit, out var rt, out _)) return;
            var l = ReadDisplayedSkin(ls.skinRenderer,board);
            var r = ReadDisplayedSkin(rs.skinRenderer,board);
            var desired = r.Origin - l.Origin + board.InverseTransformVector(
                rightKey.transform.position-rt.position - (leftKey.transform.position-lt.position));
            var along = board.InverseTransformVector(rightKey.transform.forward);
            float halfDepth = rightKey.boxSizeM.z*.5f;
            int span = Mathf.FloorToInt((halfDepth+leftKey.boxSizeM.z*.5f)*1000f);
            int nearest=span+1, first=-1, last=-1, count=0;
            for (int i=-span; i<=span; ++i)
            {
                if (DesktopHandCollision.Overlaps(l.Shape,r.Shape,desired+along*(i*.001f))) continue;
                if (count == 0) first=i;
                if (Mathf.Abs(i) < Mathf.Abs(nearest)) nearest=i;
                last=i;
                count++;
            }
            Debug.Log($"[ChordClearance] centerDeltaMm={desired*1000:F3} tested=±{span}mm " +
                $"clearOffsets={count} firstMm={first} lastMm={last} closestMm={nearest} oneKeyHalfMm={halfDepth*1000:F2}");
        }

        private static IEnumerator Press(IntegratedDexterousInputLabDriver driver, char character,
            FingerContactHand hand, string screenshot)
        {
            HostContactBatchRouter router = driver.contactRouter;
            bool numeric = router.UsesNineKey;
            var descriptors = numeric ? router.nineKeyTargetDescriptors : router.keyboardTargetDescriptors;
            KeyboardTargetDescriptor descriptor = descriptors.Single(key =>
                key.Label == char.ToUpperInvariant(character).ToString());
            GraspGeometryTarget target = router.targets.Single(key => key.objectId == descriptor.ObjectId);
            var visuals = numeric ? driver.nineKeyVisuals : driver.keyboardVisuals;
            Renderer cap = visuals.Single(v => v.ObjectId == target.objectId).KeyRenderer;
            var sampler = router.handSamplers[(int)hand];
            InteractiveHandPoseController.HandControls controls = hand == FingerContactHand.Left
                ? driver.softwarePoseSource.left : driver.softwarePoseSource.right;
            var board = router.board;

            // Aim once while hovering. Below this point the stroke is driven
            // only by the software Height control, including deliberate overtravel.
            controls.wristLocalEuler = new Vector3(30f, hand == FingerContactHand.Left ? -8f : 8f, 0f);
            controls.wristLocalPosition = board.InverseTransformPoint(target.transform.position) +
                new Vector3(0f, 0.19f, -0.10f);
            for (int digit = 2; digit < 5; digit++)
            {
                controls.SetJointCurl(digit, 0, 0.65f);
                controls.SetJointCurl(digit, 1, 0.80f);
                controls.SetJointCurl(digit, 2, 0.60f);
            }
            controls.SetJointCurl(1, 0, 0.06f);
            controls.SetJointCurl(1, 1, 0.14f);
            controls.SetJointCurl(1, 2, 0.22f);
            yield return WaitFrames(6);
            Assert.That(sampler.TryGetTipTransform(FingerContactFinger.Index, out var tip, out _), Is.True);
            Vector3 hover = target.transform.position + board.up * 0.038f;
            controls.wristLocalPosition += board.InverseTransformVector(hover - tip.position);
            yield return WaitFrames(6);
            float raisedHeight = controls.wristLocalPosition.y;
            Assert.That(controls.wristLocalPosition.x, Is.InRange(-0.32f, 0.38f));
            Assert.That(controls.wristLocalPosition.z, Is.InRange(-0.21f, 0.38f));
            Assert.That(raisedHeight, Is.InRange(0.052f, 0.28f));
            float crownAtRest = cap.bounds.max.y;
            string prefix = driver.keyboard.Text;
            int traceStart = driver.keyboard.Trace.Count;
            for (int step = 1; step <= 18; step++)
            {
                controls.wristLocalPosition.y = raisedHeight - step * 0.004f;
                yield return WaitFrames(2);
            }
            yield return WaitFrames(10);

            Bounds[] visibleSurfaces = visuals.Select(v => v.KeyRenderer.bounds)
                .Append((numeric ? router.nineKeyHousing : router.keyboardHousing).bounds).ToArray();
            float clearance = MinimumClearance(sampler.skinRenderer, visibleSurfaces);
            float travel = crownAtRest - cap.bounds.max.y;
            var outcomes = driver.keyboard.Trace.Skip(traceStart).Where(e => e.Kind == "Down").ToArray();
            Debug.Log($"[R24 keyboards] {descriptor.Label} {hand}: text={driver.keyboard.Text}, " +
                $"crownTravelM={travel:F6}, minimumSurfaceClearanceM={clearance:F6}, " +
                $"Down={string.Join(",", outcomes.Select(e => e.Target + "/" + e.Tip))}");
            Assert.That(clearance, Is.GreaterThanOrEqualTo(-0.00015f), "Skin passed through a cap or housing.");
            Assert.That(travel, Is.GreaterThan(0.00065f),
                $"A held {descriptor.Label} must travel visibly. Requested wrist: {controls.wristLocalPosition}, " +
                $"displayed wrist: {board.InverseTransformPoint(sampler.handDriver.transform.parent.position)}");
            Assert.That(outcomes.Select(e => e.Target), Is.EqualTo(new[] { descriptor.Label }));
            Assert.That(outcomes[0].Tip.Finger, Is.EqualTo(FingertipIdentity.Kind.Index));
            Assert.That(driver.keyboard.Text, Is.EqualTo(prefix + character));
            if (screenshot != null) SaveCamera(driver.firstPersonCamera, screenshot);

            controls.wristLocalPosition.y = raisedHeight;
            yield return WaitFrames(9);
            Assert.That(router.GetActiveHolders(descriptor.ObjectId), Is.Zero);
            Assert.That(cap.bounds.max.y, Is.EqualTo(crownAtRest).Within(0.00005f));
            Assert.That(driver.keyboard.Text, Is.EqualTo(prefix + character));
            ParkHand(controls, hand, numeric);
            yield return WaitFrames(5);
        }

        private static void ParkBothHands(IntegratedDexterousInputLabDriver driver)
        {
            bool numeric = driver.contactRouter.UsesNineKey;
            ParkHand(driver.softwarePoseSource.left, FingerContactHand.Left, numeric);
            ParkHand(driver.softwarePoseSource.right, FingerContactHand.Right, numeric);
        }

        private static void ParkHand(InteractiveHandPoseController.HandControls controls,
            FingerContactHand hand, bool numeric)
        {
            bool left = hand == FingerContactHand.Left;
            // A parked forearm must leave room for the opposite hand to reach
            // the middle of the compact keypad during single-finger trials.
            float across = numeric ? (left ? -0.115f : 0.356f) : (left ? -0.086f : 0.278f);
            controls.wristLocalPosition = new Vector3(across, 0.111f, -0.155f);
            controls.wristLocalEuler = new Vector3(14f, left ? -9f : 9f, 0f);
        }

        private static void AssertLayoutGeometry(IntegratedDexterousInputLabDriver driver, bool numeric)
        {
            var visuals = numeric ? driver.nineKeyVisuals : driver.keyboardVisuals;
            if (!numeric) AssertQwertyOrder(driver.contactRouter);
            foreach (var visual in visuals)
            {
                var geometry = driver.contactRouter.targets.Single(target => target.objectId == visual.ObjectId);
                var bounds = visual.KeyRenderer.bounds;
                var legend = visual.Keycap.legend.GetComponent<Renderer>().bounds;
                Assert.That(bounds.size.x, Is.EqualTo(geometry.boxSizeM.x).Within(0.0001f));
                Assert.That(bounds.size.z, Is.EqualTo(geometry.boxSizeM.z).Within(0.0001f));
                Assert.That(bounds.max.y, Is.EqualTo(driver.contactRouter.board.position.y).Within(0.0001f));
                Assert.That(legend.min.x, Is.GreaterThan(bounds.min.x));
                Assert.That(legend.max.x, Is.LessThan(bounds.max.x));
                Assert.That(legend.min.z, Is.GreaterThan(bounds.min.z));
                Assert.That(legend.max.z, Is.LessThan(bounds.max.z));
                Assert.That(geometry.sceneCollider, Is.Null);
                Assert.That(visual.KeyRenderer.GetComponent<Collider>(), Is.Null);
            }
        }

        private static void AssertQwertyOrder(HostContactBatchRouter router)
        {
            Vector3 Center(string label)
            {
                int id = router.keyboardTargetDescriptors.Single(key => key.Label == label).ObjectId;
                return router.board.InverseTransformPoint(router.targets.Single(key => key.objectId == id).transform.position);
            }

            Assert.That(Center("Q").z, Is.GreaterThan(Center("A").z));
            Assert.That(Center("A").z, Is.GreaterThan(Center("Z").z));
            Assert.That(Center("Z").z, Is.GreaterThan(Center("Space").z));
            Assert.That(Center("Backspace").z, Is.EqualTo(Center("P").z).Within(0.0001f));
            Assert.That(Center("Backspace").x, Is.GreaterThan(Center("P").x));
            Assert.That(Center("Enter").z, Is.EqualTo(Center("L").z).Within(0.0001f));
            Assert.That(Center("Enter").x, Is.GreaterThan(Center("L").x));
            Assert.That(Center("Shift").x, Is.LessThan(Center("Z").x));
            Assert.That(Center("Right Shift").x, Is.GreaterThan(Center("M").x));
        }

        private static IEnumerator WaitFrames(int count)
        {
            for (int i = 0; i < count; i++) yield return null;
        }

        private static float MinimumClearance(SkinnedMeshRenderer skin, Bounds[] surfaces)
        {
            var baked = new Mesh();
            skin.BakeMesh(baked, true);
            float minimum = float.PositiveInfinity;
            foreach (Vector3 local in baked.vertices)
            {
                Vector3 v = skin.transform.TransformPoint(local);
                foreach (Bounds surface in surfaces)
                {
                    if (v.x < surface.min.x || v.x > surface.max.x || v.z < surface.min.z || v.z > surface.max.z)
                        continue;
                    minimum = Mathf.Min(minimum, v.y - surface.max.y);
                }
            }
            Object.Destroy(baked);
            return minimum;
        }

        private static void SaveCamera(Camera camera, string name)
        {
            string directory = Environment.GetEnvironmentVariable("NEURALIFE_R24_KEYBOARD_EVIDENCE");
            if (string.IsNullOrEmpty(directory)) return;
            const int width = 1600;
            const int height = 900;
            var previous = camera.targetTexture;
            var active = RenderTexture.active;
            float aspect = camera.aspect;
            var shot = new RenderTexture(width, height, 24);
            var picture = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = shot;
                camera.aspect = width / (float)height;
                camera.Render();
                RenderTexture.active = shot;
                picture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                picture.Apply();
                File.WriteAllBytes(Path.Combine(directory, name), picture.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = previous;
                camera.aspect = aspect;
                RenderTexture.active = active;
                Object.Destroy(picture);
                Object.Destroy(shot);
            }
        }
    }
}
