using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace ClawMachine.Tests.PlayMode
{
    /// <summary>Native scene and Canvas renders, not desktop/DPI or XR acceptance.</summary>
    public sealed class ClawOrangeThemeTests
    {
        private sealed class QuietInput : IClawInputSource
        { public ClawInputFrame Read() => default(ClawInputFrame); }

        [UnityTest, Category("OrangeTheme"), Timeout(180000)]
        public IEnumerator ThreeChallengesKeepOrangeThemeAndReadableCanvas()
        {
            bool oldFocus = ClawGameManager.AutoPauseOnFocusLoss;
            float oldTime = Time.timeScale;
            ClawGameManager game = null;
            float oldTextScale = 1;
            string folder = Path.GetFullPath(Environment.GetEnvironmentVariable("CLAW_CAPTURE_DIR") ?? "BuildOutput/GrabStatus/Visual");
            Directory.CreateDirectory(folder);
            try
            {
                ClawGameManager.AutoPauseOnFocusLoss = false;
                Time.timeScale = 1;
#if UNITY_EDITOR
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/ClawMachine/Scenes/ClawMachineScene.unity", new LoadSceneParameters(LoadSceneMode.Single));
#else
                yield return SceneManager.LoadSceneAsync("ClawMachineScene", LoadSceneMode.Single);
#endif
                yield return null;
                game = UnityEngine.Object.FindObjectOfType<ClawGameManager>();
                var ui = UnityEngine.Object.FindObjectOfType<ClawGameUI>();
                Assert.NotNull(game); Assert.IsTrue(ui && ui.IsReady, ui ? ui.BootstrapError : "Missing UI");
                oldTextScale = game.TextScale;
                game.SetInputSource(new QuietInput()); game.Cameras.Smooth = false; game.Cameras.SetPipEnabled(false);
                game.SetTextScale(1); yield return null; yield return null;
                WriteFrame(game, ui, folder, "menu-centered-1920x1080", 1920, 1080);
                game.SetTextScale(1.2f); yield return null; yield return null;
                WriteFrame(game, ui, folder, "menu-centered-1280x720-text120", 1280, 720);
                for (int challenge = 0; challenge < game.Challenges.Count; challenge++)
                {
                    Time.timeScale = 1;
                    game.ReturnToMenu(); Assert.IsTrue(game.SelectChallenge(challenge)); game.StartGame();
                    game.SetTextScale(1);
                    yield return null; yield return null;
                    Time.timeScale = 0;
                    Assert.IsTrue(ui.CompactPlay);
                    foreach (Renderer renderer in UnityEngine.Object.FindObjectsOfType<Renderer>())
                    {
                        if (renderer.name != "Challenge rear display card") continue;
                        var block = new MaterialPropertyBlock(); renderer.GetPropertyBlock(block);
                        Color color = block.GetColor("_Color");
                        Assert.Greater(color.r, color.g); Assert.Greater(color.g, color.b);
                    }
                    WriteFrame(game, ui, folder, "C0" + (challenge + 1) + "-1920x1080", 1920, 1080);
                }
                game.SetTextScale(1.2f); yield return null; yield return null;
                WriteFrame(game, ui, folder, "C03-1280x720-text120", 1280, 720);
                game.Cameras.SetPipEnabled(true); yield return null; yield return null;
                WriteFrame(game, ui, folder, "C03-1920x1080-pip-text120", 1920, 1080);
                game.Cameras.SetPipEnabled(false);
                game.Pause(true); yield return null;
                WriteFrame(game, ui, folder, "C03-pause", 1920, 1080);
                File.WriteAllText(Path.Combine(folder, "capture-method.txt"), "Actual Unity Camera.Render with the existing runtime Canvas temporarily bound as ScreenSpaceCamera; original mode restored after each image. Not a desktop screenshot, hardware/DPI test or AI image. Renderer: " + SystemInfo.graphicsDeviceName);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                if (game) { game.SetTextScale(oldTextScale); game.ReturnToMenu(); }
                ClawGameManager.AutoPauseOnFocusLoss = oldFocus; Time.timeScale = oldTime;
            }
        }

        private static void WriteFrame(ClawGameManager game, ClawGameUI ui, string folder, string name, int width, int height)
        {
            Camera camera = game.Cameras.CurrentCamera;
            Canvas canvas = ui.OwnedCanvas;
            Rect oldRect = camera.rect; float oldAspect = camera.aspect;
            RenderMode oldMode = canvas.renderMode; Camera oldCamera = canvas.worldCamera;
            float oldPlane = canvas.planeDistance;
            RenderTexture oldTarget = camera.targetTexture, oldActive = RenderTexture.active;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D pixels = null;
            try
            {
                Assert.IsTrue(target.Create()); camera.targetTexture = target;
                camera.rect = new Rect(0, 0, 1, 1); camera.aspect = (float)width / height;
                canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera; canvas.planeDistance = 0.5f;
                Canvas.ForceUpdateCanvases();
                typeof(ClawGameUI).GetMethod("ApplyLayout", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(ui, null);
                Canvas.ForceUpdateCanvases();
                if (game.InMenu)
                {
                    var panel = canvas.transform.Find("Safe area/Ivory control panel") as RectTransform;
                    var viewport = panel.Find("Scrollable viewport") as RectTransform;
                    Assert.AreEqual(Vector2.zero, panel.anchoredPosition);
                    foreach (Button button in panel.GetComponentsInChildren<Button>())
                    {
                        TMP_Text label = button.GetComponentInChildren<TMP_Text>(); label.ForceMeshUpdate();
                        Assert.LessOrEqual(label.preferredHeight, label.rectTransform.rect.height + 1, button.name);
                        if (button.name != "开始挑战") continue;
                        var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, button.transform);
                        Assert.GreaterOrEqual(bounds.min.y, viewport.rect.yMin - 1, "Start must be visible without scrolling.");
                        Assert.LessOrEqual(bounds.max.y, viewport.rect.yMax + 1);
                    }
                }
                if (ui.CompactPlay)
                {
                    var card = (RectTransform)canvas.transform.Find("Safe area/Grab status");
                    Assert.AreEqual(new Vector2(0, 1), card.anchorMin);
                    Assert.AreEqual(card.anchorMin, card.anchorMax);
                    var label = card.GetComponentInChildren<TMP_Text>(); label.ForceMeshUpdate();
                    Assert.AreEqual("抓取目标：" + game.Task.Prize.DisplayName + "\n剩余机会：" + game.Task.Session.Remaining + " 次", label.text);
                    Assert.LessOrEqual(label.preferredHeight, label.rectTransform.rect.height + 1);
                    Assert.LessOrEqual(label.preferredWidth, label.rectTransform.rect.width + 1);
                    Assert.IsEmpty(canvas.GetComponentsInChildren<Button>(false));
                }
                camera.Render(); RenderTexture.active = target;
                pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0); pixels.Apply();
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), pixels.EncodeToPNG());
            }
            finally
            {
                canvas.renderMode = oldMode; canvas.worldCamera = oldCamera; canvas.planeDistance = oldPlane;
                camera.targetTexture = oldTarget; camera.rect = oldRect; camera.aspect = oldAspect;
                RenderTexture.active = oldActive; target.Release(); UnityEngine.Object.Destroy(target);
                if (pixels) UnityEngine.Object.Destroy(pixels);
            }
        }
    }
}
