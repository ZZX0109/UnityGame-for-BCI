using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System;
using System.Collections;
using System.IO;

namespace Neuralife.VirtualHand.RehabGlove
{
    // Opt-in standalone acceptance. Dispatch the same events as the pointer input module.
    public class PracticeReview : MonoBehaviour
    {
        GloveHud h;
        string folder;
        readonly System.Collections.Generic.List<float> samples = new System.Collections.Generic.List<float>();
        long peak;
        bool measure, failed;
        void Update()
        {
            if (!measure) return;
            samples.Add(Time.unscaledDeltaTime * 1000);
            if (samples.Count % 30 == 0) peak = Math.Max(peak, GC.GetTotalMemory(false));
        }
        void Report()
        {
            measure = false;
            if (samples.Count == 0) return;
            samples.Sort();
            Debug.Log($"PERF {Screen.width}x{Screen.height} frames={samples.Count} p50={samples[samples.Count / 2]:F2} p95={samples[samples.Count * 95 / 100]:F2} max={samples[samples.Count - 1]:F2} over20={samples.FindAll(t => t > 20).Count} managed_sampled={peak}");
        }
        IEnumerator Record()
        {
            string dir = Path.Combine(folder, "Frames");
            Directory.CreateDirectory(dir);
            double start = Time.realtimeSinceStartupAsDouble;
            int last = -1;
            while (true)
            {
                yield return new WaitForEndOfFrame();
                int tick = (int)((Time.realtimeSinceStartupAsDouble - start) * 10);
                if (tick <= last) continue;
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(dir, tick.ToString("D5") + ".jpg"), tex.EncodeToJPG(87));
                Destroy(tex);
                last = tick;
            }
        }
        void Click(string id)
        {
            var o = GameObject.Find(id);
            if (!o || !o.GetComponent<Button>().interactable) throw new Exception("Inactive " + id);
            ExecuteEvents.Execute(o, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
        }
        void Press(bool down)
        {
            var o = GameObject.Find("Hold");
            var e = new PointerEventData(EventSystem.current) { pointerId = 193 };
            if (down) ExecuteEvents.Execute(o, e, ExecuteEvents.pointerDownHandler);
            else ExecuteEvents.Execute(o, e, ExecuteEvents.pointerUpHandler);
        }
        IEnumerator Shot(string name)
        {
            yield return new WaitForSecondsRealtime(.18f);
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), tex.EncodeToPNG());
            Destroy(tex);
        }
        IEnumerator Start()
        {
            Application.runInBackground = true;
            Application.logMessageReceived += (message, trace, level) => { if (level == LogType.Exception) Application.Quit(3); };
            var args = Environment.GetCommandLineArgs();
            folder = args[Array.IndexOf(args, "-gloveReview") + 1];
            Directory.CreateDirectory(folder);
            h = GetComponent<GloveHud>();
            yield return new WaitForSecondsRealtime(.7f);
            if (Array.IndexOf(args, "-record") >= 0) StartCoroutine(Record());
            yield return Shot("open");
            if (Array.IndexOf(args, "-poses") >= 0)
            {
                Click("Goal"); yield return Shot("guide"); Click("Goal");
                Click("Debug"); yield return null; yield return null;
                Click("Timing"); yield return Shot("events");
                Click("CancelRequest"); yield return Shot("cancelled"); Click("SaveTiming"); Click("ReturnData");
                Click("OpenFit"); yield return new WaitForSecondsRealtime(.9f);
                Click("CloseFit"); h.Pressing = true; yield return new WaitForSecondsRealtime(1.6f); h.Pressing = false;
                yield return Shot("calibration"); Click("Close");
                Click("Side"); yield return Shot("left"); Click("Side");
                for (int k = 0; k < 5; k++)
                {
                    if (k > 0) Click("Task");
                    Click("Start"); yield return new WaitForSecondsRealtime(.3f);
                    if (k == 4) ExecuteEvents.Execute(GameObject.Find("Other"), new PointerEventData(EventSystem.current) { pointerId = 194 }, ExecuteEvents.pointerDownHandler);
                    Press(true);
                    yield return new WaitForSecondsRealtime(.8f);
                    yield return Shot("task" + k);
                    yield return new WaitForSecondsRealtime(.85f);
                    Press(false);
                    if (k == 4) ExecuteEvents.Execute(GameObject.Find("Other"), new PointerEventData(EventSystem.current) { pointerId = 194 }, ExecuteEvents.pointerUpHandler);
                    yield return new WaitForSecondsRealtime(1.65f);
                    Debug.Log("FIT task " + k + " " + h.Count);
                    if (h.Count != 1) { failed = true; Debug.LogError("Cycle failed " + k); }
                    Click("Reset");
                }
                Click("Task"); Click("Mode");
                for (int trial = 0; trial < 2; trial++)
                {
                    Click("Start"); yield return new WaitForSecondsRealtime(12.8f);
                    Debug.Log("STANDARD " + trial + " " + h.State + " " + h.Count);
                    if (h.State != GloveHud.Page.Result) { Click("End"); Application.Quit(2); yield break; }
                    if (trial == 0) Click("Baseline");
                    else { Click("Compare"); yield return Shot("comparison"); }
                    Click("Again");
                }
                Click("Example");
                yield return new WaitForSecondsRealtime(.7f);
                Click("StopReplay"); yield return Shot("pausedReplay"); Click("StopReplay");
                yield return new WaitForSecondsRealtime(12);
                Debug.Log($"SAMPLE replay {h.ReplayDone} {h.Count}");
                Application.Quit(!failed && h.ReplayDone && h.Count == 3 ? 0 : 2); yield break;
            }
            Click("Start"); measure = true;
            yield return new WaitForSecondsRealtime(.4f);
            for (int n = 0; n < 3; n++)
            {
                Press(true);
                if (n == 0)
                {
                    yield return Shot("close");
                    yield return new WaitForSecondsRealtime(.46f);
                    yield return Shot("hold");
                    Click("View"); yield return Shot("side");
                    Click("View"); yield return Shot("first"); Click("View");
                }
                yield return new WaitForSecondsRealtime(1.7f);
                Debug.Log("CYCLE release " + n + " " + h.Current);
                Press(false);
                if (n == 0) yield return Shot("release");
                yield return new WaitForSecondsRealtime(1.65f);
                Debug.Log("CYCLE open " + n + " " + h.Current + " " + h.Count);
            }
            Report();
            yield return Shot("result");
            Debug.Log($"REVIEW finish {h.State} {h.Count} {h.Folder}");
            if (h.Count != 3) { Click("End"); Application.Quit(2); yield break; }
            Click("Location"); Click("Export"); yield return Shot("export"); Click("Replay");
            yield return new WaitForSecondsRealtime(14);
            Debug.Log($"REVIEW replay {h.ReplayDone} {h.Count}");
            failed = !h.ReplayDone || h.Count != 3;
            Click("Back"); Click("Start"); yield return new WaitForSecondsRealtime(.45f);
            Press(true); yield return new WaitForSecondsRealtime(.77f); Click("Link");
            yield return Shot("disconnect");
            yield return new WaitForSecondsRealtime(4);
            Click("Link"); yield return new WaitForSecondsRealtime(.5f);
            Click("End"); Debug.Log($"REVIEW gap {h.Count} {h.Folder}");
            Click("Export"); Click("Replay"); yield return new WaitForSecondsRealtime(1.7f); yield return Shot("playback");
            yield return new WaitForSecondsRealtime(5.2f);
            Debug.Log($"REVIEW gap replay {h.ReplayDone} {h.Count}");
            Application.Quit(!failed && h.ReplayDone && h.Count == 0 ? 0 : 2);
        }
    }
}
