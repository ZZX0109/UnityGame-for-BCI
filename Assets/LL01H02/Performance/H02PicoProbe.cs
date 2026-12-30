using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.SpatialTracking;
using UnityEngine.XR;

#if UNITY_ANDROID && !UNITY_EDITOR && LL01_H02_PROFILE
[assembly: UnityEngine.Scripting.AlwaysLinkAssembly]
#endif

namespace Neuralife.LowerLimb
{
    // Only the dedicated APK opts into this bootstrap. The desktop and the original
    // LL01 scenes neither start a trial nor register a camera/recorder.
    [DisallowMultipleComponent, RequireComponent(typeof(H02Studio)), DefaultExecutionOrder(500)]
    public sealed class H02PicoProbe : MonoBehaviour
    {
        public const string Scene = "Assets/LL01H02/H02Studio.unity";
        const int RecordBytes = 104;
        const string Prefix = "[LL01-H02 PERF] ";

        [Serializable]
        sealed class Report
        {
            public string version = "ll01-h02.1", status, startedUtc, endedUtc;
            public string buildGuid, applicationId, platform, unity, graphics, gpu, brand, manufacturer, model, xr;
            public int durationSeconds, eyeWidth, eyeHeight, frames;
            public double sampledSeconds;
            public bool frameTiming, runningDisplay, development;
        }

        readonly Report report = new Report();
        readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();
        readonly FrameTiming[] timings = new FrameTiming[1];
        H02Studio studio;
        XRDisplaySubsystem display;
        ProfilerRecorder drawCalls, triangles, memory;
        BinaryWriter log;
        string folder;
        LOD[] lods;
        int requested = -2, trial, lighting = -1, firstFrame;
        float distance;
        double origin, previous, flushAfter;
        ulong lastStamp;

#if UNITY_ANDROID && !UNITY_EDITOR && LL01_H02_PROFILE
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (SceneManager.GetActiveScene().path != Scene) return;
            var s = FindObjectOfType<H02Studio>();
            if (s && !s.TryGetComponent<H02PicoProbe>(out _))
                s.gameObject.AddComponent<H02PicoProbe>();
        }
#endif
        IEnumerator Start()
        {
            if (Application.platform != RuntimePlatform.Android) yield break;
            studio = GetComponent<H02Studio>();
            SetupCamera();
            if (!Requested(out int seconds)) yield break;
            double start = Time.realtimeSinceStartupAsDouble;
            while (!FindDisplay() && Time.realtimeSinceStartupAsDouble - start < 30) yield return null;
            if (!displayReady || !Application.isFocused)
            {
                Debug.LogWarning(Prefix + "No active XR display with focus. Nothing recorded.");
                yield break;
            }
            if (studio.prefabs == null || studio.prefabs.Length != 2 ||
                !studio.prefabs[0] || !studio.prefabs[1] || studio.prefabs[0] == studio.prefabs[1])
            {
                Debug.LogError(Prefix + "Two distinct H02 avatars required.");
                yield break;
            }

            // Warm-up is excluded from the measurement. Force a fresh baseline afterwards.
            yield return new WaitForSecondsRealtime(5);
            if (!displayReady || !Application.isFocused || !isActiveAndEnabled) yield break;
            try { Begin(seconds); }
            catch (Exception e) { Stop("initialization_error"); Debug.LogException(e); }
        }

        void SetupCamera()
        {
            var eye = GetComponent<Camera>();
            eye.orthographic = false;
            eye.stereoTargetEye = StereoTargetEyeMask.Both;
            eye.nearClipPlane = .05f;
            eye.farClipPlane = Mathf.Max(32, eye.farClipPlane);
            var originObject = new GameObject("H02 stationary XR origin").transform;
            originObject.SetPositionAndRotation(new Vector3(0, 0, 2.6f), Quaternion.Euler(0,180,0));
            transform.SetParent(originObject, false);
            transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            // A device-relative origin has no floor offset. Never animate the user's head.
            var inputs = new List<XRInputSubsystem>();
            SubsystemManager.GetInstances(inputs);
            bool floor = inputs.Exists(input => input.running &&
                (input.GetTrackingOriginMode() & TrackingOriginModeFlags.Floor) != 0);
            if (!floor) originObject.position += Vector3.up * 1.45f;
            if (!TryGetComponent<TrackedPoseDriver>(out var driver))
                driver = gameObject.AddComponent<TrackedPoseDriver>();
            driver.SetPoseSource(TrackedPoseDriver.DeviceType.GenericXRDevice, TrackedPoseDriver.TrackedPose.Center);
            driver.UseRelativeTransform = false;
            driver.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
        }

        bool Requested(out int seconds)
        {
            seconds = 1800;
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var intent = activity.Call<AndroidJavaObject>("getIntent");
            if (intent == null || !intent.Call<bool>("getBooleanExtra", "h02Capture", false)) return false;
            seconds = Mathf.Clamp(intent.Call<int>("getIntExtra", "h02Seconds", seconds), 60, 7200);
            using var build = new AndroidJavaClass("android.os.Build");
            report.brand = build.GetStatic<string>("BRAND");
            report.manufacturer = build.GetStatic<string>("MANUFACTURER");
            report.model = build.GetStatic<string>("MODEL");
            if ((report.brand + " " + report.manufacturer + " " + report.model)
                .IndexOf("pico", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            Debug.LogWarning(Prefix + "Cannot verify PICO manufacturer, brand or model. No trial.");
            return false;
        }

        bool displayReady => display != null && display.running && XRSettings.isDeviceActive;
        bool FindDisplay()
        {
            displays.Clear();
            SubsystemManager.GetInstances(displays);
            display = displays.Find(d => d.running);
            return displayReady;
        }

        static ProfilerRecorder TryCounter(ProfilerCategory category, string name)
        {
            try { return ProfilerRecorder.StartNew(category, name, 1); }
            catch (Exception e) { Debug.LogWarning(Prefix + name + " unavailable. " + e.Message); return default; }
        }

        static long Value(ProfilerRecorder rec)
        {
            if (!rec.Valid || !rec.IsRunning || rec.Count == 0) return -1;
            return rec.LastValue > 0 ? rec.LastValue : -1;
        }

        void Begin(int seconds)
        {
            report.durationSeconds = seconds;
            report.startedUtc = DateTime.UtcNow.ToString("o");
            report.buildGuid = Application.buildGUID;
            report.applicationId = Application.identifier;
            report.unity = Application.unityVersion;
            report.graphics = SystemInfo.graphicsDeviceType.ToString();
            report.gpu = SystemInfo.graphicsDeviceName;
            report.platform = Application.platform.ToString();
            report.development = Debug.isDebugBuild;
            report.frameTiming = FrameTimingManager.IsFeatureEnabled();
            report.xr = XRSettings.loadedDeviceName;
            report.eyeWidth = XRSettings.eyeTextureWidth;
            report.eyeHeight = XRSettings.eyeTextureHeight;
            report.runningDisplay = displayReady;
            folder = Path.Combine(Application.persistentDataPath, "H02Performance", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            WriteStatus("running");
            log = new BinaryWriter(new FileStream(Path.Combine(folder, "frames.bin"), FileMode.CreateNew,
                FileAccess.Write, FileShare.Read, 65536), Encoding.UTF8, false);
            log.Write(0x54323048); // H02T
            log.Write(1);
            log.Write(RecordBytes);
            log.Write(0);
            drawCalls = TryCounter(ProfilerCategory.Render, "Draw Calls Count");
            triangles = TryCounter(ProfilerCategory.Render, "Triangles Count");
            memory = TryCounter(ProfilerCategory.Memory, "Total Used Memory");
            Drive(0);
            if (report.frameTiming) FrameTimingManager.CaptureFrameTimings();
            Debug.Log(Prefix + "Recording in " + folder);
            previous = origin = Time.realtimeSinceStartupAsDouble;
            firstFrame = Time.frameCount;
            flushAfter = 5;
        }

        void Drive(double elapsed)
        {
            // A 60-second cycle covers two bodies, 3 commanded LODs and an automatic
            // distance sweep per body. The subject moves. The XR origin never does.
            int body = (int)(elapsed / 30) % 2;
            float section = (float)(elapsed % 30);
            if (studio.Body != body) { studio.Select(body); requested = -2; }
            if (!studio.Avatar || !studio.Avatar.detail || studio.Avatar.detail.lodCount != 3)
                throw new InvalidDataException("Missing three-level LOD group.");
            int target = section < 18 ? (int)(section / 6) : -1;
            if (target != requested)
            {
                requested = target;
                studio.Avatar.detail.ForceLOD(target);
                lods = studio.Avatar.detail.GetLODs();
                foreach (var level in lods)
                    if (level.renderers == null || level.renderers.Length == 0 ||
                        Array.Exists(level.renderers, r => !r))
                        throw new InvalidDataException("Empty LOD in profile scene.");
            }
            int light = (int)(elapsed / 10) % 3;
            if (light != lighting) { lighting = light; studio.Lighting(light); }
            trial = (section % 6f < 3f) ? 11 : 10;
            studio.Show(trial, (section % 3f) / 3f);
            float travel = target == -1 ? 5.2f * (1 - Mathf.Cos((section - 18) * Mathf.PI / 6)) : 0;
            studio.Avatar.transform.position = Vector3.back * travel;
            distance = Vector3.Distance(transform.position, studio.Avatar.transform.position);
        }

        int PreviousVisibility()
        {
            int visible = 0;
            for (int i = 0; i < lods.Length; i++)
                foreach (var r in lods[i].renderers)
                    if (r && r.enabled && r.isVisible && r.gameObject.activeInHierarchy)
                    { visible |= 1 << i; break; }
            return visible;
        }

        static float Milliseconds(double ms) => ms > 0 && ms < float.MaxValue ? (float)ms : -1f;

        void LateUpdate()
        {
            if (log == null || Time.frameCount == firstFrame) return;
            try
            {
                if (!displayReady) { Stop("xr_lost"); return; }
                if (!Application.isFocused) { Stop("focus_lost"); return; }
                double now = Time.realtimeSinceStartupAsDouble;
                double elapsed = now - origin;
                if (now <= previous) { Stop("clock_error"); return; }
                float cpu = -1, gpu = -1, main = -1;
                ulong stamp = 0;
                // FrameTimingManager is asynchronous. Keep the provider timestamp and
                // independent valid counts. A repeated result is not another sample.
                if (report.frameTiming)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, timings) == 1 &&
                        timings[0].frameStartTimestamp > lastStamp)
                    {
                        var timing = timings[0];
                        lastStamp = stamp = timing.frameStartTimestamp;
                        cpu = Milliseconds(timing.cpuFrameTime);
                        main = Milliseconds(timing.cpuMainThreadFrameTime);
                        gpu = Milliseconds(timing.gpuFrameTime);
                    }
                }
                float xrGpu = display.TryGetAppGPUTimeLastFrame(out var appGpu) ? Milliseconds(appGpu * 1000.0) : -1;
                float hz = display.TryGetDisplayRefreshRate(out var refresh) && float.IsFinite(refresh)
                    && refresh > 0 ? refresh : -1;
                int dropped = display.TryGetDroppedFrameCount(out var drops) && drops >= 0 ? drops : -1;
                ulong textureBytes = Texture.currentTextureMemory;
                log.Write(++report.frames);
                log.Write(elapsed);
                log.Write((float)((now - previous) * 1000));
                log.Write(cpu);
                log.Write(main);
                log.Write(gpu);
                log.Write(xrGpu);
                log.Write(hz);
                log.Write(distance);
                log.Write(stamp);
                log.Write(Value(drawCalls));
                log.Write(Value(triangles));
                log.Write(textureBytes > 0 && textureBytes <= long.MaxValue ? (long)textureBytes : -1L);
                log.Write(Value(memory));
                log.Write(dropped);
                log.Write(studio.Body);
                log.Write(requested);
                log.Write(PreviousVisibility());
                log.Write(trial);
                log.Write(lighting);
                previous = now;
                report.sampledSeconds = elapsed;
                if (elapsed >= report.durationSeconds) { Stop("complete"); return; }
                if (elapsed >= flushAfter) { log.Flush(); flushAfter = elapsed + 5; }
                Drive(elapsed);
            }
            catch (Exception e) { Stop("capture_error"); Debug.LogException(e); }
        }

        void WriteStatus(string status)
        {
            report.status = status;
            string file = Path.Combine(folder, status == "running" ? "start.json" : "end.json");
            File.WriteAllText(file, JsonUtility.ToJson(report, true));
        }

        void Stop(string reason)
        {
            if (log == null && folder == null) return;
            try
            {
                log?.Dispose();
                log = null;
                report.endedUtc = DateTime.UtcNow.ToString("o");
                WriteStatus(reason);
                Debug.Log(Prefix + reason + " " + folder);
            }
            catch (Exception e) { Debug.LogException(e); }
            finally
            {
                if (drawCalls.Valid) drawCalls.Dispose();
                if (triangles.Valid) triangles.Dispose();
                if (memory.Valid) memory.Dispose();
                folder = null;
                log = null;
                if (studio && studio.Avatar && studio.Avatar.detail)
                {
                    studio.Avatar.detail.ForceLOD(-1);
                    studio.Avatar.transform.position = Vector3.zero;
                }
            }
        }

        void OnApplicationFocus(bool focus) { if (!focus) Stop("focus_lost"); }
        void OnApplicationPause(bool pause) { if (pause) Stop("paused"); }
        void OnApplicationQuit() => Stop("quit");
        void OnDisable() => Stop("disabled");
    }
}
