#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

// Only the integration CLI uses this probe. A regular launch adds no GameObject.
internal sealed class NeuralifeGameEntry : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartFromArguments()
    {
        var args = Environment.GetCommandLineArgs();
        var smoke = Array.IndexOf(args, "-nlSmoke") >= 0;
        int index = Array.IndexOf(args, "-nlScene");
        if (index >= 0)
        {
            string scene = index + 1 < args.Length ? args[index + 1] : "";
            switch (scene)
            {
                case "StreetCrossingScene": break;
                case "HandSyncLab":
                case "UpperLimbMetricsLab":
                case "UpperLimbTaskLab":
                    if (Application.CanStreamedLevelBeLoaded(scene))
                    {
                        SceneManager.LoadScene(scene);
                        break;
                    }
                    goto default;
                default:
                    Debug.LogError("Unavailable Neuralife scene: " + scene);
                    Application.Quit(2);
                    return;
            }
        }
        if (!smoke) return;
        Application.runInBackground = true;
        var probe = new GameObject(nameof(NeuralifeGameEntry));
        DontDestroyOnLoad(probe);
        probe.AddComponent<NeuralifeGameEntry>();
    }

    private IEnumerator Start()
    {
        yield return new WaitForSecondsRealtime(2);
        yield return new WaitForEndOfFrame();
        var scene = SceneManager.GetActiveScene();
        string controller = "StreetGameManager";
        switch (scene.name)
        {
            case "HandSyncLab": controller = "HandLabRig"; break;
            case "UpperLimbMetricsLab": controller = "UpperLimbRuntimeMetricsRecorder"; break;
            case "UpperLimbTaskLab": controller = "UpperLimbTaskLabDriver"; break;
        }
        int missing = 0, active = 0;
        foreach (var root in scene.GetRootGameObjects())
        foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (component == null) ++missing;
            else if (component.isActiveAndEnabled && component.GetType().Name == controller) ++active;
        }
        var image = ScreenCapture.CaptureScreenshotAsTexture();
        var png = Path.Combine(Application.dataPath, "..", scene.name + "-smoke.png");
        File.WriteAllBytes(png, image.EncodeToPNG());
        Destroy(image);
        Debug.Log($"[NeuralifeSmoke] scene={scene.path} cameras={Camera.allCamerasCount} missing={missing} controller={controller} active={active}");
        Application.Quit(active == 1 && missing == 0 && Camera.allCamerasCount > 0 ? 0 : 1);
    }
}
#endif
