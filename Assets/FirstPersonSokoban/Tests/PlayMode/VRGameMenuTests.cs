#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Reflection;
using Neuralife.XR;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;

namespace VRUsability.Tests
{
    public sealed class VRGameMenuTests
    {
        [UnityTest]
        public IEnumerator RealMenuStartsAndResumesWithAWithoutControllerAim()
        {
            bool preview = SessionState.GetBool(PicoXR.PreviewKey, false);
            var previousStore = FirstPersonSokoban.SaveSystem.SaveManager.Store;
            try
            {
                FirstPersonSokoban.SaveSystem.SaveManager.Store = new FirstPersonSokoban.SaveSystem.InMemorySaveStore();
                SessionState.SetBool(PicoXR.PreviewKey, true);
                yield return SceneManager.LoadSceneAsync("PuzzleScene", LoadSceneMode.Single);
                var game = Object.FindObjectOfType<FirstPersonSokoban.Core.PuzzleGameManager>();
                FirstPersonSokoban.Core.PuzzleGameManager.AutoPauseOnFocusLoss = false;
                game.ShowMenu();
                // Simulated head tracking, intentionally no tracked controller pose/ray.
                foreach (var runtime in Object.FindObjectsOfType<PicoXR>()) { runtime.StopAllCoroutines(); runtime.enabled = false; }
                Set("Ready", false); Set("HeadTracked", true); Set("RightTracked", false);
                Set("HeadPosition", Vector3.up * 1.65f); Set("HeadRotation", Quaternion.identity); Set("FloorTracking", false);
                foreach (var rig in Object.FindObjectsOfType<PicoRig>()) rig.Recenter();
                yield return null;
                var menu = PicoMenuNavigation.Current;
                Assert.IsTrue(menu && menu.HasMenu);
                Canvas.ForceUpdateCanvases();
                var gameUI = game.GetComponent<FirstPersonSokoban.UI.GameUIController>();
                for (int i = 0; i < gameUI.LevelCardCount; i++)
                {
                    var card = gameUI.LevelCardRect(i);
                    var status = RectTransformUtility.CalculateRelativeRectTransformBounds(card, card.Find("Note"));
                    foreach (string name in new[] { "Title", "Subtitle" })
                        Assert.LessOrEqual(RectTransformUtility.CalculateRelativeRectTransformBounds(card, card.Find(name)).max.x,
                            status.min.x, "VR title and status must not overlap in canvas coordinates.");
                }
                yield return Capture("menu");
                menu.ProcessInput(Vector2.zero, false, false);
                menu.ProcessInput(Vector2.zero, true, true);
                Assert.AreEqual(FirstPersonSokoban.Core.GamePhase.Playing, game.Phase);
                Assert.NotNull(game.Loader.Player);
                Assert.AreEqual(0, game.Board.UndoCount, "A confirm must not undo on the same frame.");
                // Moving dismisses every gameplay plane, including the one-shot controls.
                PicoXR.Controls.Sample(true,true,true,Vector2.zero,Vector2.zero,false,false,false,false,false,false);
                PicoXR.Controls.Sample(true,true,true,Vector2.up,Vector2.zero,false,false,false,false,false,false);
                yield return null; yield return null;
                var gameplayHud = Object.FindObjectsOfType<Canvas>()[0].transform;
                foreach (var rect in Object.FindObjectsOfType<RectTransform>())
                    if (rect.name == "HUD") gameplayHud = rect;
                Assert.AreEqual("HUD", gameplayHud.name);
                foreach (Transform child in gameplayHud)
                    Assert.IsFalse(child.gameObject.activeSelf, "Moving VR gameplay must have no following HUD: " + child.name);
                PicoXR.Controls.Sample(true,true,true,Vector2.zero,Vector2.zero,false,false,false,false,false,false);
                game.Pause();
                yield return null;
                Assert.IsTrue(menu.HasMenu);
                yield return Capture("pause");
                menu.ProcessInput(Vector2.zero, false, false);
                menu.ProcessInput(Vector2.zero, true, true);
                Assert.AreEqual(FirstPersonSokoban.Core.GamePhase.Playing, game.Phase);
                yield return null;
                yield return Capture("play");

                var ui = game.GetComponent<FirstPersonSokoban.UI.GameUIController>();
                game.Pause();
                ui.ShowSettings();
                yield return null;
                Confirm(menu);
                Assert.IsFalse(ui.SettingsOpen);
                Assert.AreEqual(FirstPersonSokoban.Core.GamePhase.Paused, game.Phase);
                Confirm(menu);
                Assert.AreEqual(FirstPersonSokoban.Core.GamePhase.Playing, game.Phase);
                game.Pause();
                bool accepted = false;
                ui.ShowConfirmation("Restart?", () => accepted = true);
                yield return null;
                Confirm(menu);
                Assert.IsFalse(accepted, "The default confirmation action must cancel.");
                Assert.IsFalse(ui.ConfirmationOpen);

                // UI state fixture only: this does not claim a solved puzzle.
                game.Board.ApplyPush(new FirstPersonSokoban.Core.PushResult(game.Board.Boxes[0],
                    game.Board.Definition.Goals[0], game.Board.PlayerGrid));
                Assert.IsTrue(game.Board.IsComplete);
                typeof(FirstPersonSokoban.Core.PuzzleGameManager).GetProperty("Phase").SetValue(game, FirstPersonSokoban.Core.GamePhase.Victory);
                ui.ShowVictory(game.CurrentLevelIndex, FirstPersonSokoban.Core.PuzzleGameManager.LevelCount, 30, 3, 3, 0, 5, 1, 1);
                yield return null;
                int previousLevel = game.CurrentLevelIndex;
                yield return Capture("result");
                Confirm(menu);
                Assert.AreEqual(previousLevel + 1, game.CurrentLevelIndex, "A must enter the next level without aiming.");
                Assert.AreEqual(FirstPersonSokoban.Core.GamePhase.Playing, game.Phase);

            }
            finally
            {
                foreach (var owner in Object.FindObjectsOfType<FirstPersonSokoban.Core.PuzzleGameManager>()) Object.DestroyImmediate(owner.gameObject);
                foreach (var runtime in Object.FindObjectsOfType<PicoXR>()) Object.DestroyImmediate(runtime.gameObject);
                Time.timeScale = 1;
                FirstPersonSokoban.Core.PuzzleGameManager.AutoPauseOnFocusLoss = true;
                FirstPersonSokoban.SaveSystem.SaveManager.Store = previousStore;
                SessionState.SetBool(PicoXR.PreviewKey, preview);
                Set("Ready", false); Set("HeadTracked", false); Set("RightTracked", false);
            }
        }
        private static void Set(string name, object value) => typeof(PicoXR).GetProperty(name, BindingFlags.Public | BindingFlags.Static).SetValue(null, value);
        private static void Confirm(PicoMenuNavigation menu)
        {
            menu.ProcessInput(Vector2.zero, false, false);
            menu.ProcessInput(Vector2.zero, true, true);
        }
        private static IEnumerator Capture(string name)
        {
            // Let the 120 ms comfort fade finish before judging readable pixels.
            yield return new WaitForSecondsRealtime(0.25f);
            string directory = Path.GetFullPath("BuildOutput/VRComfort-20261119"); Directory.CreateDirectory(directory);
            var camera = Camera.main; Assert.NotNull(camera);
            var target = new RenderTexture(1600, 1000, 24);
            var image = new Texture2D(1600, 1000, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active, oldTarget = camera.targetTexture;
            try {
                camera.targetTexture = target; camera.Render(); RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 1600, 1000), 0, 0); image.Apply();
                File.WriteAllBytes(Path.Combine(directory, name + ".png"), image.EncodeToPNG());
            } finally { camera.targetTexture = oldTarget; RenderTexture.active = previous; Object.DestroyImmediate(target); Object.DestroyImmediate(image); }
        }
    }
}
#endif
