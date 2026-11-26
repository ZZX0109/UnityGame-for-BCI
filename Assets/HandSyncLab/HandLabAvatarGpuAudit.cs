using System;
using System.IO;
using System.Collections;
using Neuralife.VirtualHand.Body;
using UnityEngine;
using UnityEngine.Rendering;

namespace HandSyncLab
{
    /// <summary>
    /// On-device GPU audit for the "still segmented with Bone4" report. A trigger
    /// file (adb push to persistentDataPath/avatar-audit-request.txt) starts one
    /// audit run as a coroutine: an isolated clone of the body prefab is posed
    /// deterministically 1000 m away on layer 31, invisible to every other camera,
    /// and rendered by a dedicated mono camera into a 768² RenderTexture
    /// (player rendering path and ReadPixels readback, never BakeMesh).
    ///
    /// The three variants are separated by at least one full frame (yield null +
    /// WaitForEndOfFrame) so the GPU skinning buffers cannot be reused between
    /// different skinning-capability settings — each capture is its own frame.
    /// Variants isolate whether the global skinWeights override wins over
    /// per-renderer quality, or the mesh itself is broken: OneBone+Auto,
    /// OneBone+Bone4, FourBones+Bone4. PNGs plus a JSON evidence file land in
    /// persistentDataPath/AvatarGpuAudit. Global skinWeights, camera culling masks,
    /// RenderTexture.active and the scene are always restored in finally blocks on
    /// every exit path, including coroutine error unwinding.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HandLabAvatarGpuAudit : MonoBehaviour
    {
        const int AuditLayer = 31;
        const int CapturePixels = 768;
        const string TriggerFile = "avatar-audit-request.txt";
        const string OutputDir = "AvatarGpuAudit";
        const string BodyResource = "FirstPersonFullBody";

        float _nextCheck;
        bool _busy;
        IEnumerator _auditRoutine;

        void Update()
        {
            if (_busy || Time.unscaledTime < _nextCheck)
                return;
            _nextCheck = Time.unscaledTime + 1f;   // slow 1 Hz trigger polling

            string triggerPath = Path.Combine(Application.persistentDataPath, TriggerFile);
            if (!File.Exists(triggerPath))
                return;
            _nextCheck = Time.unscaledTime + 1f;
            try { File.Delete(triggerPath); }
            catch { /* best effort */ }
            _busy = true;
            StartCoroutine(WrapAudit());
        }

        /// <summary>Runs the audit and guarantees _busy resets even on coroutine failure.</summary>
        IEnumerator WrapAudit()
        {
            _auditRoutine = RunAudit();
            try
            {
                while (true)
                {
                    bool more;
                    object next = null;
                    try
                    {
                        more = _auditRoutine.MoveNext();
                        if (more) next = _auditRoutine.Current;
                    }
                    catch (Exception error)
                    {
                        Debug.LogError("[HandLabGpuAudit] failed: " + error, this);
                        more = false;
                    }
                    if (!more) break;
                    yield return next;
                }
            }
            finally
            {
                (_auditRoutine as IDisposable)?.Dispose();
                _auditRoutine = null;
                _busy = false;
            }
        }

        void OnDisable()
        {
            (_auditRoutine as IDisposable)?.Dispose();
            StopAllCoroutines();
            _auditRoutine = null;
            _busy = false;
        }

        IEnumerator RunAudit()
        {
            GameObject template = Resources.Load<GameObject>(BodyResource);
            if (!template)
            {
                Debug.LogError("[HandLabGpuAudit] " + BodyResource + " prefab not found.", this);
                yield break;
            }
            string dir = Path.Combine(Application.persistentDataPath, OutputDir);
            Directory.CreateDirectory(dir);

            SkinWeights originalGlobal = QualitySettings.skinWeights;
            Camera[] otherCameras = Camera.allCameras;   // snapshot before creating ours
            int[] originalMasks = new int[otherCameras.Length];
            for (int i = 0; i < otherCameras.Length; i++)
            {
                originalMasks[i] = otherCameras[i].cullingMask;
                otherCameras[i].cullingMask &= ~(1 << AuditLayer);   // HMD cannot see the clone
            }
            RenderTexture previousActive = RenderTexture.active;     // snapshot, restored on every exit

            GameObject clone = null;
            GameObject cameraGo = null;
            GameObject lightGo = null;
            RenderTexture target = null;
            Texture2D readback = null;
            var report = new Report
            {
                deviceModel = SystemInfo.deviceModel,
                unityVersion = Application.unityVersion,
                graphicsDevice = SystemInfo.graphicsDeviceName,
                globalQualityLevel = QualitySettings.GetQualityLevel(),
                globalQualityName = QualitySettings.names[QualitySettings.GetQualityLevel()]
            };

            try
            {
                clone = Instantiate(template);
                SetLayerRecursive(clone, AuditLayer);
                DisableNonRenderBehaviours(clone);
                ElenaWristAligner.HealBody(clone.transform);
                clone.AddComponent<AvatarWristCuffFit>().Apply();
                clone.transform.position = new Vector3(1000f, 0f, 1000f);

                // GPU skinning of far-offscreen SMRs is skipped unless updateWhenOffscreen
                // is set; every clone SMR must skin every frame for the captures to be real.
                foreach (SkinnedMeshRenderer smr in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    smr.updateWhenOffscreen = true;

                // Guarantee illumination at 1000 m: a dedicated directional limited to the
                // audit layer. Existing lab lighting stays exactly as-is; no geometry changes.
                lightGo = new GameObject("AuditLight");
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                lightGo.layer = AuditLayer;
                Light keyLight = lightGo.AddComponent<Light>();
                keyLight.type = LightType.Directional;
                keyLight.intensity = 1.1f;
                keyLight.cullingMask = 1 << AuditLayer;

                // Deterministic posing: component disabled (no Update racing) but the
                // solve itself is a synchronous call on the serialized bone bindings.
                FullBodyPoseController controller = clone.GetComponentInChildren<FullBodyPoseController>(true);
                if (!controller)
                {
                    Debug.LogError("[HandLabGpuAudit] no FullBodyPoseController on the clone.", this);
                    yield break;
                }
                controller.blendPoseTransitions = false;   // poses must apply immediately

                // The avatar faces +Z, so the camera sits in front (larger Z) looking
                // back at the chest height.
                cameraGo = new GameObject("AuditCamera");
                cameraGo.layer = AuditLayer;
                cameraGo.transform.position = new Vector3(1000f, 1.3f, 1002.5f);
                Camera auditCamera = cameraGo.AddComponent<Camera>();
                auditCamera.stereoTargetEye = StereoTargetEyeMask.None;   // mono
                auditCamera.cullingMask = 1 << AuditLayer;
                auditCamera.clearFlags = CameraClearFlags.SolidColor;
                auditCamera.backgroundColor = new Color(0.25f, 0.25f, 0.28f);
                auditCamera.enabled = false;                    // manual camera.Render only
                auditCamera.fieldOfView = 45f;
                auditCamera.nearClipPlane = 0.05f;
                auditCamera.farClipPlane = 10f;
                auditCamera.transform.LookAt(new Vector3(1000f, 1.1f, 1000f));   // chest/head area
                target = new RenderTexture(CapturePixels, CapturePixels, 24, RenderTextureFormat.ARGB32);
                auditCamera.targetTexture = target;
                readback = new Texture2D(CapturePixels, CapturePixels, TextureFormat.RGB24, false);

                string[] poses =
                {
                    FullBodyPoseController.PoseBothArmsForward,
                    FullBodyPoseController.PoseArmsCrossed
                };
                var variantGlobals = new[] { SkinWeights.OneBone, SkinWeights.OneBone, SkinWeights.FourBones, SkinWeights.FourBones };
                var variantSmr = new[] { SkinQuality.Auto, SkinQuality.Bone4, SkinQuality.Bone4, SkinQuality.Bone4 };
                string[] variantNames = { "onebone-auto", "onebone-bone4", "fourbones-bone4", "blue-human" };
                var appearance = clone.GetComponentInChildren<FullBodyAppearanceController>(true);

                foreach (string poseName in poses)
                {
                    controller.ApplyPose(poseName);   // synchronous solve + bone write

                    for (int v = 0; v < variantNames.Length; v++)
                    {
                        if (appearance) appearance.SetMode(v == 3
                            ? FullBodyAppearanceMode.Blue : FullBodyAppearanceMode.Realistic);
                        QualitySettings.skinWeights = variantGlobals[v];
                        foreach (SkinnedMeshRenderer smr in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                            smr.quality = variantSmr[v];
                        Debug.Log("[HandLabGpuAudit] variant " + poseName + "/" + variantNames[v] +
                                  " global=" + variantGlobals[v] + " smr=" + variantSmr[v], this);

                        // New frame before the capture: prevents reuse of the GPU skinning
                        // buffers from the previous variant's render.
                        yield return null;
                        yield return new WaitForEndOfFrame();

                        RenderTexture.active = target;
                        try
                        {
                            auditCamera.Render();                     // actual player-rendered pixels
                            readback.ReadPixels(new Rect(0, 0, CapturePixels, CapturePixels), 0, 0);
                        }
                        finally
                        {
                            RenderTexture.active = previousActive;    // snapshot restored per capture
                        }
                        readback.Apply();
                        string pngPath = Path.Combine(dir, poseName + "-" + variantNames[v] + ".png");
                        File.WriteAllBytes(pngPath, readback.EncodeToPNG());

                        report.AddVariant(poseName, variantNames[v], variantGlobals[v].ToString(),
                            clone, auditCamera.transform);
                    }
                }
                report.eyeCenterFound = clone.transform.Find("BodyRoot/EyeCenter") != null;
                report.eyeCenterWorld = report.eyeCenterFound
                    ? clone.transform.Find("BodyRoot/EyeCenter").position.ToString("F3") : "none";
                report.Save(dir);
                Debug.Log("[HandLabGpuAudit] complete: " + report.CaptureCount +
                          " captures in " + dir, this);
            }
            finally
            {
                QualitySettings.skinWeights = originalGlobal;   // always restore the global state
                for (int i = 0; i < otherCameras.Length; i++)   // always restore the masks
                    if (otherCameras[i])
                        otherCameras[i].cullingMask = originalMasks[i];
                RenderTexture.active = previousActive;          // restored even on error unwind
                if (clone) Destroy(clone);
                if (cameraGo) Destroy(cameraGo);
                if (lightGo) Destroy(lightGo);
                if (target) { target.Release(); Destroy(target); }
                if (readback) Destroy(readback);
            }
        }

        static void SetLayerRecursive(GameObject root, int layer)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = layer;
        }

        /// <summary>Stops every logic component on the clone; renderers keep rendering.</summary>
        static void DisableNonRenderBehaviours(GameObject root)
        {
            foreach (Behaviour behaviour in root.GetComponentsInChildren<Behaviour>(true))
                behaviour.enabled = false;
        }

        // -- evidence file -------------------------------------------------------

        [Serializable]
        class Report
        {
            public string deviceModel, unityVersion, graphicsDevice;
            public int globalQualityLevel;
            public string globalQualityName;
            public bool eyeCenterFound;
            public string eyeCenterWorld = "none";
            public PoseRecord[] poses = new PoseRecord[0];
            public int CaptureCount;

            readonly System.Collections.Generic.List<PoseRecord> _poses = new System.Collections.Generic.List<PoseRecord>();
            PoseRecord _current;

            internal void AddVariant(string poseName, string variantName, string globalSkinWeights,
                GameObject clone, Transform auditCamera)
            {
                if (_current == null || !string.Equals(_current.pose, poseName, StringComparison.Ordinal))
                {
                    _current = new PoseRecord { pose = poseName };
                    _poses.Add(_current);
                }
                var record = new VariantRecord { name = variantName, globalSkinWeights = globalSkinWeights };
                foreach (SkinnedMeshRenderer smr in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    record.renderers.Add(RendererRecord.From(smr));
                record.auditCameraWorld = auditCamera.position.ToString("F3");
                _current.variants.Add(record);
                CaptureCount++;
            }

            public void Save(string dir)
            {
                poses = _poses.ToArray();
                File.WriteAllText(Path.Combine(dir, "audit.json"), JsonUtility.ToJson(this, true));
            }
        }

        [Serializable]
        class PoseRecord
        {
            public string pose;
            public System.Collections.Generic.List<VariantRecord> variants = new System.Collections.Generic.List<VariantRecord>();
        }

        [Serializable]
        class VariantRecord
        {
            public string name;
            public string globalSkinWeights;
            public string auditCameraWorld;
            public System.Collections.Generic.List<RendererRecord> renderers = new System.Collections.Generic.List<RendererRecord>();
        }

        [Serializable]
        class RendererRecord
        {
            public string name;
            public string quality;
            public int boneCount;
            public int vertexCount;
            public bool meshReadable;
            public string bonesPerVertexHistogram = "unreadable";

            public static RendererRecord From(SkinnedMeshRenderer smr)
            {
                var record = new RendererRecord
                {
                    name = smr.name,
                    quality = smr.quality.ToString(),
                    boneCount = smr.bones != null ? smr.bones.Length : 0,
                    vertexCount = smr.sharedMesh ? (int)smr.sharedMesh.vertexCount : 0,
                    meshReadable = smr.sharedMesh && smr.sharedMesh.isReadable
                };
                if (record.meshReadable)
                {
                    try
                    {
                        var perVertex = smr.sharedMesh.GetBonesPerVertex();
                        var histogram = new int[9];
                        foreach (byte weightCount in perVertex)
                        {
                            int index = Mathf.Clamp(weightCount, 0, 8);
                            histogram[index]++;
                        }
                        record.bonesPerVertexHistogram = string.Join(",", histogram);
                    }
                    catch (Exception e)
                    {
                        record.bonesPerVertexHistogram = "error: " + e.GetType().Name;
                    }
                }
                return record;
            }
        }
    }
}
