#if UNITY_EDITOR
using System.Collections;
using System.Reflection;
using Neuralife.XR;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
namespace ClawMachine.Tests.PlayMode
{
 public sealed class VRMenuTests
 {
  [UnityTest] public IEnumerator StartAndResumeWithoutRay()
  {
   bool preview=SessionState.GetBool(PicoXR.PreviewKey,false);
   try {
    SessionState.SetBool(PicoXR.PreviewKey,true);
    yield return SceneManager.LoadSceneAsync("ClawMachineScene",LoadSceneMode.Single);
    foreach(var runtime in Object.FindObjectsOfType<PicoXR>()) { runtime.StopAllCoroutines(); runtime.enabled=false; }
    typeof(PicoXR).GetProperty("HeadTracked").SetValue(null,true);
    var game=Object.FindObjectOfType<ClawGameManager>();
    Assert.NotNull(game); yield return null; yield return null;
    var menu=PicoMenuNavigation.Current; Assert.IsTrue(menu && menu.HasMenu);
    menu.ProcessInput(Vector2.zero,false,false); menu.ProcessInput(Vector2.zero,true,true);
    Assert.IsFalse(game.InMenu,"A must start the selected challenge.");
    yield return null; yield return null;
    Assert.IsFalse(menu.HasMenu);
    game.Pause(true); yield return null; yield return null;
    Assert.IsTrue(menu.HasMenu);
    menu.ProcessInput(Vector2.zero,false,false); menu.ProcessInput(Vector2.zero,true,true);
    Assert.IsFalse(game.IsPaused,"A must resume without aiming.");
   } finally {
    foreach(var runtime in Object.FindObjectsOfType<PicoXR>()) Object.DestroyImmediate(runtime.gameObject);
    typeof(PicoXR).GetProperty("HeadTracked").SetValue(null,false);
    SessionState.SetBool(PicoXR.PreviewKey,preview); Time.timeScale=1;
   }
  }
 }
}
#endif
