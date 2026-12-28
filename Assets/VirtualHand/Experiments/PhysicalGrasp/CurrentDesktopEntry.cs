using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // The external launcher and editor use the same saved scenes, with no second hand host.
    public sealed class CurrentDesktopEntry : MonoBehaviour
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-nlScene");
            var selected = index >= 0 && index + 1 < args.Length ? args[index + 1] : "PhysicalGraspLab";
            bool smoke = Array.IndexOf(args, "-nlSmoke") >= 0;
            // The all-in-one player owns its startup menu. Explicit legacy commands still work.
            if (index < 0 && !smoke && SceneUtility.GetScenePathByBuildIndex(0)
                    .StartsWith("Assets/UnifiedBuildScenes", StringComparison.Ordinal)) return;
            for (int i = 0; i < SceneManager.sceneCountInBuildSettings; ++i)
            {
                if (!String.Equals(Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(i)),
                        selected, StringComparison.OrdinalIgnoreCase)) continue;
                if (i == 0 && !smoke) return;
                var entry = new GameObject("Desktop scene selector").AddComponent<CurrentDesktopEntry>();
                DontDestroyOnLoad(entry.gameObject);
                entry.StartCoroutine(entry.Open(i, smoke));
                return;
            }
            Debug.LogError("Unknown desktop scene: " + selected);
            if (smoke) Application.Quit(2);
        }

        IEnumerator Open(int index, bool smoke)
        {
            if (index != SceneManager.GetActiveScene().buildIndex)
                yield return SceneManager.LoadSceneAsync(index, LoadSceneMode.Single);
            if (!smoke) { Destroy(gameObject); yield break; }
            for (int i = 0; i < 15; i++) yield return null;
            var active = SceneManager.GetActiveScene();
            int missing = 0;
            foreach (var root in active.GetRootGameObjects())
                foreach (var part in root.GetComponentsInChildren<Component>(true))
                    if (!part) missing++;
            bool ok = active.buildIndex == index && missing == 0 && Camera.allCamerasCount > 0;
            if (active.name == "PhysicalGraspLab")
            {
                var lab = FindObjectOfType<PhysicalGraspLabDriver>();
                var eeg = lab ? lab.GetComponent<EegHandPlayback>() : null;
                ok &= eeg && !eeg.enabled && lab.GetComponent<PhysicalGraspGaze>() && lab.StartManualMode();
                if (ok)
                {
                    eeg.enabled = true;
                    ok &= eeg.LoadFile("Replays/eeg/eeg_S002_predictions.jsonl", "R12") && eeg.Play();
                    var until = Time.realtimeSinceStartup + 20;
                    while (ok && (eeg.Waiting || eeg.HasControl) && eeg.Position < 0.2 &&
                           Time.realtimeSinceStartup < until) yield return null;
                    ok &= eeg.HasControl && eeg.Position >= 0.2;
                    Debug.Log("[NL] R12 " + eeg.Status + " seconds=" + eeg.Position);
                    eeg.StopPlayback();
                    ok &= !lab.EegOwnsRightFingers;
                }
            }
            if (active.name == "InHandManipulationLab")
            {
                var replay = FindObjectOfType<InHandManipulationLabDriver>();
                float timeout = Time.realtimeSinceStartup + 42f;
                while (replay && !replay.AutoComplete && Time.realtimeSinceStartup < timeout &&
                       !replay.Records.Any(row => row.manipulation_counted))
                    yield return new WaitForFixedUpdate();
                ok &= replay && replay.Records.Any(row => row.manipulation_counted);
                if (replay) replay.StopAutoDemo();
            }
            var folder=Environment.GetEnvironmentVariable("NL_SMOKE_CAMERA");
            if(ok && !string.IsNullOrEmpty(folder))
            {
                yield return new WaitForSecondsRealtime(.65f);
                Directory.CreateDirectory(folder);
                var camera=Camera.main ?? Camera.allCameras[0];
                var before=camera.targetTexture;
                var previous=RenderTexture.active;
                var rt=RenderTexture.GetTemporary(1280,800,24);
                var pixels=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                try
                {
                    camera.targetTexture=rt;
                    camera.Render();
                    RenderTexture.active=rt;
                    pixels.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                    pixels.Apply();
                    File.WriteAllBytes(Path.Combine(folder,active.name+".png"),pixels.EncodeToPNG());
                }
                finally
                {
                    camera.targetTexture=before;
                    RenderTexture.active=previous;
                    Destroy(pixels);
                    RenderTexture.ReleaseTemporary(rt);
                }
            }
            Debug.Log($"[NL] scene={active.name} missing={missing} cameras={Camera.allCamerasCount} ok={ok}");
            Application.Quit(ok ? 0 : 3);
        }
#endif
    }
}
