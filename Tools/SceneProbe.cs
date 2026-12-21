using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Neuralife.Sdk;
using Neuralife.Samples;

// Loaded only by the clean-room verification project.
[InitializeOnLoad]
public static class SceneProbe
{
    const string Key = "Neuralife.Sdk04.Probe";
    static LocalExchange exchange;
    static SceneProbe()
    {
        EditorApplication.update += Tick;
    }

    public static void Run()
    {
        var paths = AssetDatabase.FindAssets("LocalReplay t:Scene", new[] { "Assets/Samples" });
        if (paths.Length != 1) throw new Exception("Sample scene missing or ambiguous");
        string path = AssetDatabase.GUIDToAssetPath(paths.Single());
        EditorSceneManager.OpenScene(path);
        var demo = UnityEngine.Object.FindObjectOfType<LocalReplayDemo>();
        if (!demo || !demo.recording) throw new Exception("Unresolved sample references");
        var checks = SdkChecks.Run(demo.recording.text);
        File.WriteAllLines("scene.txt", checks);
        if (checks.Any(s => !s.StartsWith("PASS "))) throw new Exception("Protocol failures");
        SessionState.SetFloat(Key+"Time",(float)EditorApplication.timeSinceStartup);
        SessionState.SetInt(Key,1);
        EditorApplication.EnterPlaymode();
    }

    static void Exit(int code,string message)
    {
        SessionState.SetInt(Key,0);
        File.AppendAllText("scene.txt", message + Environment.NewLine);
        Debug.Log("SDK04 " + message);
        EditorApplication.Exit(code);
    }

    static void Tick()
    {
        int step = SessionState.GetInt(Key,0);
        if (step == 0) return;
        try
        {
            if (EditorApplication.timeSinceStartup - SessionState.GetFloat(Key+"Time",0) > 80)
                throw new TimeoutException("PlayMode");
            if (!EditorApplication.isPlaying || EditorApplication.isCompiling) return;
            var demo = UnityEngine.Object.FindObjectOfType<LocalReplayDemo>();
            if (!demo) throw new Exception("Missing demo during Play");
            if (!string.IsNullOrEmpty(demo.Error)) throw new Exception(demo.Error);
            if (step == 1)
            {
                if (!demo.Finished) return;
                if (demo.EventCount != 5 || demo.LastCommand != "STOP") throw new Exception("Event order/count");
                File.AppendAllText("scene.txt","PASS imported_scene_in_play_mode events=5 terminal=STOP\n");
                exchange = new LocalExchange(Path.GetFullPath("Library/SDK04Exchange"));
                SessionState.SetInt(Key,2);
                File.WriteAllText("exchange.txt", exchange.DirectoryPath);
                return;
            }
            if (!exchange.Pump()) return;
            var result = exchange.Result;
            if (result.error != "" || result.state.running || result.state.intent != null ||
                !result.events.Select(f => f.command).SequenceEqual(new[] {"REST","CLOSE","HOLD","OPEN","STOP"}) ||
                !result.simulatedClosed.SequenceEqual(new bool?[] {false,true,true,false,null}))
                throw new Exception("File exchange " + result.error);
            Exit(0, "PASS Python_to_Unity events=5 state=stopped");
        }
        catch (Exception e) { Exit(2,"FAIL " + e.GetType().Name + " " + e.Message); }
    }
}
