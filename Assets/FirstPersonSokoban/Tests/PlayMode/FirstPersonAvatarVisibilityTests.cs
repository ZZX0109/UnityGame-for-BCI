using System;
using System.Collections;
using System.IO;
using System.Linq;
using FirstPersonSokoban.Core;
using Neuralife.VirtualHand.Body;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FirstPersonSokoban.Tests.PlayMode
{
    public sealed class FirstPersonAvatarVisibilityTests
    {
        [UnityTest]
        public IEnumerator GameCamera_HidesFaceAndShowsBothDesktopHands()
        {
            PuzzleGameManager.AutoPauseOnFocusLoss = false;
            Time.timeScale = 1f;
            PuzzleGameManager game = UnityEngine.Object.FindObjectOfType<PuzzleGameManager>();
            if (game == null)
            {
                new GameObject("Avatar visibility test bootstrap", typeof(GameBootstrap));
                yield return null;
                game = UnityEngine.Object.FindObjectOfType<PuzzleGameManager>();
            }
            Assert.IsNotNull(game);
            game.StartLevel(0);
            yield return null;
            yield return null;

            var player = game.Loader.Player;
            Assert.IsNotNull(player);
            Camera camera = player.PlayerCamera;
            Assert.IsNotNull(camera);
            var body = GameObject.Find("SokobanFullBody");
            Assert.IsNotNull(body, "Runtime binding did not create the avatar.");
            foreach (GameObject gestureRoot in Resources.FindObjectsOfTypeAll<GameObject>()
                .Where(go => go.name == "SokobanVirtualHandRoot" && go.scene.IsValid()))
                foreach (Renderer renderer in gestureRoot.GetComponentsInChildren<Renderer>(true))
                    Assert.IsFalse(renderer.enabled, "Tracking input rig draws duplicate hands.");
            var pose = body.GetComponent<FullBodyPoseController>();
            var visibility = body.GetComponent<FirstPersonVisibility>();
            Assert.IsNotNull(pose);
            Assert.IsNotNull(visibility);
            Assert.AreEqual(FullBodyPoseController.PoseDesktopHandsVisible, pose.CurrentPoseName);
            Assert.IsTrue(visibility.FirstPersonActive);
            Assert.GreaterOrEqual(visibility.HiddenRenderers.Length, 1);
            foreach (Renderer head in visibility.HiddenRenderers)
            {
                var skin = head as SkinnedMeshRenderer;
                Assert.IsNotNull(skin);
                Assert.IsNotNull(skin.sharedMesh);
                Assert.Greater(skin.sharedMesh.triangles.Length, 0);
                Assert.IsFalse(head.enabled, "Avatar head is drawn in first person.");
            }

            Transform eye = body.transform.Find("BodyRoot/EyeCenter");
            Assert.IsNotNull(eye);
            Assert.Less(Mathf.Abs(camera.transform.position.y - eye.position.y), 0.03f);
            AssertHandInView(camera, pose.leftWrist, "left");
            AssertHandInView(camera, pose.rightWrist, "right");
            Capture(camera, "sokoban-first-person.png");

            var appearance = body.GetComponent<FullBodyAppearanceController>();
            Assert.IsNotNull(appearance);
            var leftHand = pose.leftWrist.GetComponentsInChildren<Renderer>(true)
                .FirstOrDefault(r => r.enabled && r.sharedMaterials.Length > 0);
            var rightHand = pose.rightWrist.GetComponentsInChildren<Renderer>(true)
                .FirstOrDefault(r => r.enabled && r.sharedMaterials.Length > 0);
            Assert.IsNotNull(leftHand, "Visible left hand renderer missing.");
            Assert.IsNotNull(rightHand, "Visible right hand renderer missing.");
            Material leftRealistic = leftHand.sharedMaterial;
            Material rightRealistic = rightHand.sharedMaterial;
            appearance.SetMode(FullBodyAppearanceMode.Blue);
            Assert.AreNotSame(leftRealistic, leftHand.sharedMaterial);
            Assert.AreNotSame(rightRealistic, rightHand.sharedMaterial);
            Capture(camera, "sokoban-blue-first-person.png");
            appearance.SetMode(FullBodyAppearanceMode.Realistic);
            Assert.AreSame(leftRealistic, leftHand.sharedMaterial);
            Assert.AreSame(rightRealistic, rightHand.sharedMaterial);

            player.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            player.SetLookPitch(30f);
            yield return null;
            game.TryPush();
            float timeout = 2f;
            while (game.Phase == GamePhase.Animating && timeout > 0f)
            {
                timeout -= Time.deltaTime;
                yield return null;
            }
            Assert.AreEqual(GamePhase.Victory, game.Phase, "First level push should still complete.");
            Assert.AreEqual(FullBodyPoseController.PoseDesktopHandsVisible, pose.CurrentPoseName,
                "Hands must return to their desktop pose after the push.");
            PuzzleGameManager.AutoPauseOnFocusLoss = true;
        }

        static void AssertHandInView(Camera camera, Transform wrist, string side)
        {
            Assert.IsNotNull(wrist, side + " wrist binding missing");
            Vector3 p = camera.WorldToViewportPoint(wrist.position);
            Debug.Log($"[Game01Avatar] {side} wrist viewport={p:F3} world={wrist.position:F3} camera={camera.transform.position:F3} local={camera.transform.InverseTransformPoint(wrist.position):F3} fov={camera.fieldOfView:F1}");
            Assert.Greater(p.z, camera.nearClipPlane, side + " wrist is behind the camera");
            Assert.That(p.x, Is.InRange(0.05f, 0.95f), side + " wrist is offscreen");
            Assert.That(p.y, Is.InRange(0.15f, 0.85f), side + " wrist overlaps the HUD or ceiling");
            Debug.Log($"[Game01Avatar] {side} wrist viewport: {p:F3}");
        }

        static void Capture(Camera camera, string fileName)
        {
            string dir = Environment.GetEnvironmentVariable("NEURALIFE_GAME01_CAPTURE_DIR");
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            var target = new RenderTexture(960, 540, 24);
            var pixels = new Texture2D(960, 540, TextureFormat.RGB24, false);
            RenderTexture oldActive = RenderTexture.active;
            RenderTexture oldTarget = camera.targetTexture;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
                pixels.Apply();
                File.WriteAllBytes(Path.Combine(dir, fileName), pixels.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = oldTarget;
                RenderTexture.active = oldActive;
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
