using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.Piano.Editor
{
    /// <summary>
    /// GLM-H12-105: builds the isolated VirtualPianoLab scene — two visible
    /// key rows (C4..B4 left row, C5..B5 right row) whose key objects carry
    /// unique target object ids matching <see cref="VirtualPianoLabDriver"/>
    /// DefaultKeyMap, a camera and a light. Contact authorization stays with
    /// the existing runtime; this lab only renders keys and replays software
    /// feedback. Run via
    /// Neuralife.VirtualHand.Experiments.Piano.Editor.VirtualPianoLabBuilder.GenerateScene
    /// or the Neuralife/Build menu.
    /// </summary>
    public static class VirtualPianoLabBuilder
    {
        public const string ScenePath = "Assets/VirtualHand/Experiments/Piano/VirtualPianoLab.unity";

        const float KeySize = 0.02f;      // 20 mm key cap
        const float RowDepth = 0.035f;    // row spacing in Z
        const float RowOffsetX = 0.15f;   // right row shifted in X

        /// <summary>Menu entry: build and save the piano lab scene.</summary>
        [MenuItem("Neuralife/Build/Virtual Piano Lab (H12-105)")]
        public static void GenerateScene() => BuildScene(saveToScenePath: true);

        /// <summary>
        /// Builds the lab scene deterministically. Returns the root transform.
        /// </summary>
        public static Transform BuildScene(bool saveToScenePath = false)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var root = new GameObject("VirtualPianoLabRoot");
            root.transform.position = Vector3.zero;

            var keyMap = VirtualPianoLabDriver.DefaultKeyMap();

            // Left row: ids 100..106 (C4..B4), right row: ids 200..206 (C5..B5).
            for (int row = 0; row < 2; row++)
            {
                for (int i = 0; i < 7; i++)
                {
                    int objectId = (row == 0 ? 100 : 200) + i;
                    var key = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    key.name = $"Key_{keyMap[objectId]}_{objectId}";
                    key.transform.SetParent(root.transform, worldPositionStays: false);
                    key.transform.localPosition = new Vector3(
                        i * (KeySize + 0.004f) + (row == 1 ? RowOffsetX : 0f),
                        0f,
                        row * RowDepth);
                    key.transform.localScale = new Vector3(KeySize, KeySize * 0.6f, KeySize);

                    var mr = key.GetComponent<Renderer>();
                    var hue = (row * 7 + i) / 14f;
                    mr.sharedMaterial = new Material(Shader.Find("Standard"))
                    {
                        color = Color.HSVToRGB(hue, 0.55f, 0.95f),
                    };

                    // Per-key label: unique target id + note name, always visible.
                    var label = new GameObject($"Label_{keyMap[objectId]}_{objectId}");
                    label.transform.SetParent(key.transform, worldPositionStays: false);
                    label.transform.localPosition = new Vector3(0f, 1f, 0f);
                    var tm = label.AddComponent<TextMesh>();
                    tm.text = $"{keyMap[objectId]}\n#{objectId}";
                    tm.fontSize = 32;
                    tm.anchor = TextAnchor.MiddleCenter;
                    tm.characterSize = 0.05f;
                }
            }

            // r2: the SCENE-OWNED driver + audio feedback — the piano path
            // is executable end to end from this scene.
            var driver = root.gameObject.AddComponent<PianoLabSceneDriver>();
            var audio = root.gameObject.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            driver.audioSource = audio;

            // r5 (hb-20261202-2020): the REAL host sits on the SAME root as
            // the bridge — VirtualHandHost enumerates IHostFrameTick with
            // GetComponents (same GameObject), so the reviewed Update chain
            // (host Update -> bridge.HostTick) is what the scene runs.
            var host = root.gameObject.AddComponent<VirtualHandHost>();
            host.IsEnabled = true;

            // r3: the PRODUCTION caller — a host bridge whose engine-truth
            // proximity queries step the contact machines and deliver
            // authorized batches into the driver.
            var bridge = root.gameObject.AddComponent<PianoContactHostBridge>();
            bridge.driver = driver;
            bridge.keysRoot = root.transform;
            // r7 (hb-20261202-2219 review): the bridge consumes the HOST-OWNED
            // contact FSM (the same instance the host's SubmitFingerContact
            // path steps — never a second, never-ticked pair). The isolated
            // lab has no tracking rig: TryGetContactFrame refuses every
            // frame, so requireAuthorizedFrame stays false and the
            // engine-truth probes remain the DECLARED software source;
            // bridge.hostFrameSource is still bound so a rig-bearing scene
            // (or an r7 test) can flip the gate and prove unauthorized
            // frames emit zero notes.
            bridge.InjectMachines(host.ContactsStateMachine, host.ContactsStateMachine);
            bridge.hostFrameSource = host;
            // r5: probes REST HOVERING ABOVE the keys (no contact) — the
            // scene must start with NO touching truth; a key press moves a
            // probe down into the 6 mm query shell (variable truth, never a
            // constant touched probe).
            for (int slot = 0; slot < bridge.fingerProbes.Length; slot++)
            {
                var probeGo = new GameObject($"FingerProbe_{slot}");
                probeGo.transform.SetParent(root.transform, worldPositionStays: false);
                probeGo.transform.localPosition = new Vector3(
                    -0.2f + 0.04f * slot, 0.05f, -0.05f); // 5 cm above the key plane
                bridge.fingerProbes[slot] = probeGo.transform;
            }

            var camGo = new GameObject("MainCamera");
            camGo.transform.SetParent(root.transform, worldPositionStays: false);
            camGo.transform.localPosition = new Vector3(RowOffsetX * 0.5f, 0.35f, -0.35f);
            camGo.transform.localRotation = Quaternion.Euler(45f, 0f, 0f);
            camGo.AddComponent<Camera>();

            var lightGo = new GameObject("KeyLight");
            lightGo.transform.SetParent(root.transform, worldPositionStays: false);
            lightGo.transform.localPosition = new Vector3(0.1f, 0.5f, -0.1f);
            lightGo.transform.localRotation = Quaternion.Euler(60f, 0f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;

            if (saveToScenePath)
                EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), ScenePath);

            return root.transform;
        }
    }
}
