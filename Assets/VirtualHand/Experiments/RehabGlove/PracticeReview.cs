using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using System;
using System.Collections;
using System.IO;

namespace Neuralife.VirtualHand.RehabGlove
{
    // Opt-in standalone acceptance. Dispatch the same events as the pointer input module.
    public partial class PracticeReview : MonoBehaviour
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
            File.WriteAllText(Path.Combine(folder,"video-clock.csv"),"tick10,wall_sec,page,phase,count,thumb_mm,index_mm,middle_mm,ring_mm,little_mm,dent_mm,mask,stable_s\n");
            while (true)
            {
                yield return new WaitForEndOfFrame();
                int tick = (int)((Time.realtimeSinceStartupAsDouble - start) * 10);
                if (tick <= last) continue;
                var tex = CaptureFrame();
                File.WriteAllBytes(Path.Combine(dir, tick.ToString("D5") + ".jpg"), tex.EncodeToJPG(87));
                Destroy(tex);
                var p=h.Stage.Pads;
                var g=h.Scoring?.Support;
                bool valid=h.State==GloveHud.Page.Live && p[0].valid && g!=null && g.State!=ContactSupport.Evidence.Cancelled;
                string gaps=valid?FormattableString.Invariant($"{p[0].gap},{p[1].gap},{p[2].gap},{p[3].gap},{p[4].gap}"):",,,,";
                File.AppendAllText(Path.Combine(folder,"video-clock.csv"),FormattableString.Invariant($"{tick},{Time.realtimeSinceStartupAsDouble-start},{h.State},{h.Current},{h.Count},{gaps},{h.Stage.PeakMm},{g?.Mask},{g?.StableSeconds}\n"));
                last = tick;
            }
        }
        void Click(string id)
        {
            var o = GameObject.Find(id);
            if (!o || !o.TryGetComponent<Button>(out var b) || !b.interactable) throw new Exception("Inactive " + id);
            ExecuteEvents.Execute(o, Pointer(o), ExecuteEvents.pointerClickHandler);
        }
        void Press(bool down)
        {
            var o = GameObject.Find("Hold");
            var e = new PointerEventData(EventSystem.current) { pointerId = 193 };
            if (down) ExecuteEvents.Execute(o, e, ExecuteEvents.pointerDownHandler);
            else ExecuteEvents.Execute(o, e, ExecuteEvents.pointerUpHandler);
        }
        // Hidden Windows players can present a stale swap chain. Render the actual
        // scene camera into a fresh target for the review harness only.
        Texture2D CaptureFrame()
        {
            var cam=Camera.main ?? Camera.allCameras[0];
            var previous=RenderTexture.active;
            var original=cam.targetTexture;
            var rt=RenderTexture.GetTemporary(Screen.width,Screen.height,24);
            var overlays=System.Array.FindAll(FindObjectsOfType<Canvas>(),c=>c.isRootCanvas && c.renderMode==RenderMode.ScreenSpaceOverlay);
            var previousCameras=System.Array.ConvertAll(overlays,c=>c.worldCamera);
            var planes=System.Array.ConvertAll(overlays,c=>c.planeDistance);
            try
            {
                cam.targetTexture=rt;
                foreach(var canvas in overlays)
                {
                    canvas.worldCamera=cam;
                    canvas.planeDistance=cam.nearClipPlane+.01f;
                    canvas.renderMode=RenderMode.ScreenSpaceCamera;
                }
                Canvas.ForceUpdateCanvases();
                cam.Render();
                RenderTexture.active=rt;
                var pixels=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                pixels.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                pixels.Apply();
                return pixels;
            }
            finally
            {
                for(int i=0;i<overlays.Length;i++)
                {
                    overlays[i].renderMode=RenderMode.ScreenSpaceOverlay;
                    overlays[i].worldCamera=previousCameras[i];
                    overlays[i].planeDistance=planes[i];
                }
                cam.targetTexture=original;
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
        IEnumerator Shot(string name,float delay=.18f)
        {
            yield return new WaitForSecondsRealtime(delay);
            yield return new WaitForEndOfFrame();
            var tex = CaptureFrame();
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
            if(Array.IndexOf(args,"-metrics")>=0)
            {
                yield return Benchmark(Array.IndexOf(args,"-soak")>=0?1800:24,Array.IndexOf(args,"-inspect")>=0);
                yield break;
            }
            if(Array.IndexOf(args,"-ioTest")>=0)
            {
                Click("Start");yield return new WaitForSecondsRealtime(60);Application.Quit(1);yield break;
            }
            yield return Shot("open");
            if(Array.IndexOf(args,"-recoverTest")>=0)
            {
                Debug.Log("RECOVERY "+h.Message);Application.Quit();yield break;
            }
            if (Array.IndexOf(args,"-contactReview")>=0)
            {
                yield return Survey(Array.IndexOf(args,"-leftHand")>=0,Array.IndexOf(args,"-smallBall")>=0);
                yield return new WaitForSecondsRealtime(.35f);Application.Quit(failed?2:0);yield break;
            }
            if (Array.IndexOf(args, "-poses") >= 0)
            {
                Click("Imports");yield return Shot("import");Click("Observe");yield return new WaitForSecondsRealtime(2f);yield return Shot("sampleGap",.01f);
                Click("NextFile");yield return Shot("predictions");Click("ReturnMenu");
                Click("Goal"); yield return Shot("guide"); Click("Goal");
                Click("Debug"); yield return null; yield return null;
                Click("Timing"); yield return Shot("events");
                Click("CancelRequest"); yield return Shot("cancelled"); Click("SaveTiming"); Click("ReturnData");
                Click("OpenFit"); yield return new WaitForSecondsRealtime(.9f);
                Click("CloseFit"); h.Pressing = true; yield return new WaitForSecondsRealtime(1.6f); h.Pressing = false;
                yield return Shot("calibration"); Click("Close");
                Click("Side"); yield return Shot("left"); Click("Side");yield return null;
                for (int k = 0; k < 5; k++)
                {
                    if(k>0)Click("Task"+k);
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
                    Click("Reset");yield return new WaitForSecondsRealtime(.12f);
                }
                Click("Task0"); Click("Mode");
                for (int trial = 0; trial < 2; trial++)
                {
                    Click("Start"); yield return new WaitForSecondsRealtime(12.8f);
                    Debug.Log("STANDARD " + trial + " " + h.State + " " + h.Count);
                    if (h.State != GloveHud.Page.Result) { Click("End"); Application.Quit(2); yield break; }
                    if (trial == 0)
                    {
                        Click("Baseline");
                        Expect(h.Message.Contains("基线"),"saved baseline");
                    }
                    else
                    {
                        Click("Pick");Click("Compare");yield return Shot("comparison");
                        Expect(GameObject.Find("Dismiss")!=null,"shown comparison");Click("Dismiss");
                    }
                    Click("Again");yield return new WaitForSecondsRealtime(.12f);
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
            Click("Back");yield return new WaitForSecondsRealtime(.12f); Click("Start"); yield return new WaitForSecondsRealtime(.45f);
            Press(true); yield return new WaitForSecondsRealtime(.77f); Click("Link");
            yield return Shot("disconnect");
            yield return new WaitForSecondsRealtime(4);
            Click("Link"); yield return new WaitForSecondsRealtime(.5f);
            Click("End");yield return new WaitForSecondsRealtime(.12f); Debug.Log($"REVIEW gap {h.Count} {h.Folder}");
            Click("Export"); Click("Replay"); yield return new WaitForSecondsRealtime(1.7f); yield return Shot("playback");
            yield return new WaitForSecondsRealtime(5.2f);
            Debug.Log($"REVIEW gap replay {h.ReplayDone} {h.Count}");
            Application.Quit(!failed && h.ReplayDone && h.Count == 0 ? 0 : 2);
        }
    }
}
