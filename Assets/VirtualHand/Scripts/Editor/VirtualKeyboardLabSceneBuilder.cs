using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand.Editor
{
    /// <summary>
    /// GLM-H12-151: builds the isolated virtual-keyboard geometry lab —
    /// 26 visibly labelled key objects derived EXACTLY from the frozen
    /// virtual-keyboard-geometry/v1 integer micrometer table, a manual
    /// probe marker with its source label, and automatic highlighting of
    /// exactly one candidate key or none. SetProbe inverse-transforms the
    /// world probe point through the board transform and visualises the
    /// classification; TryGetCandidate is the typed entry.
    /// Run via Neuralife.VirtualHand.Editor.VirtualKeyboardLabSceneBuilder.GenerateProject.
    /// </summary>
    public static class VirtualKeyboardLabSceneBuilder
    {
        public const string ScenePath = "Assets/VirtualHand/Scenes/Diagnostics/VirtualKeyboardLab.unity";

        const float KeyVisualThickness = 0.006f;   // 6 mm key cap
        const float SlabVisualThickness = 0.012f;  // 12 mm slab (±6000 um)

        static GameObject _board;
        static readonly Dictionary<char, Renderer> _keyRenderers = new Dictionary<char, Renderer>();
        static GameObject _probe;
        static TextMesh _probeLabel;

        /// <summary>Menu entry: build and save the lab scene.</summary>
        [MenuItem("Neuralife/Build/Virtual Keyboard Lab (H12-151)")]
        public static void GenerateProject() => BuildScene(saveToScenePath: true);

        /// <summary>
        /// Builds the lab scene: board root at the origin with 26 labelled
        /// key caps positioned from the frozen table, a probe marker, a
        /// camera and a light. When <paramref name="saveToScenePath"/>, the
        /// scene is saved to <see cref="ScenePath"/>.
        /// Returns the board root transform.
        /// </summary>
        public static Transform BuildScene(bool saveToScenePath = false)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            _keyRenderers.Clear();

            // ---- board root: u → X, v → Z, n → Y (contract plane mapping).
            // The ROOT stays at unit scale — the world TryGetCandidate entry
            // refuses non-unit lossyScale, so the slab visual lives on a
            // child and the root carries the contract transform only. ----
            _board = new GameObject("VirtualKeyboardBoard");
            _board.transform.position = Vector3.zero;
            _board.transform.rotation = Quaternion.identity;

            var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slab.name = "SlabVisual";
            slab.transform.SetParent(_board.transform, worldPositionStays: false);
            Object.DestroyImmediate(slab.GetComponent<Collider>());

            // slab base sized to the frozen table: 3 rows deep, top row
            // staggered 14250 um + 10 keys wide
            long boardUMax = VirtualKeyboardGeometry.KeyLeftUM(0, 9) + VirtualKeyboardGeometry.KeyExtentUM;
            long boardVMax = VirtualKeyboardGeometry.KeyBottomUM(2) + VirtualKeyboardGeometry.KeyExtentUM;
            float boardUM = (boardUMax + VirtualKeyboardGeometry.PitchUM) * 1e-6f;
            float boardVM = (boardVMax + VirtualKeyboardGeometry.PitchUM) * 1e-6f;
            slab.transform.localPosition = new Vector3(boardUM * 0.5f, 0f, boardVM * 0.5f);
            slab.transform.localScale = new Vector3(boardUM, SlabVisualThickness, boardVM);
            slab.GetComponent<Renderer>().sharedMaterial = SlabMaterial();

            for (int r = 0; r < VirtualKeyboardGeometry.Rows.Length; r++)
            {
                string row = VirtualKeyboardGeometry.Rows[r];
                for (int c = 0; c < row.Length; c++)
                {
                    float u = VirtualKeyboardGeometry.KeyLeftUM(r, c) * 1e-6f
                            + VirtualKeyboardGeometry.KeyExtentUM * 1e-6f * 0.5f;
                    float v = VirtualKeyboardGeometry.KeyBottomUM(r) * 1e-6f
                            + VirtualKeyboardGeometry.KeyExtentUM * 1e-6f * 0.5f;

                    var key = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    key.name = $"Key_{row[c]}";
                    key.transform.SetParent(_board.transform, worldPositionStays: false);
                    key.transform.localPosition = new Vector3(u, 0f, v);
                    key.transform.localScale = new Vector3(
                        VirtualKeyboardGeometry.KeyExtentUM * 1e-6f,
                        KeyVisualThickness,
                        VirtualKeyboardGeometry.KeyExtentUM * 1e-6f);
                    Object.DestroyImmediate(key.GetComponent<Collider>());
                    key.GetComponent<Renderer>().sharedMaterial = KeyMaterial();

                    // visible key label (source: asset-derived frozen table)
                    var labelGo = new GameObject($"Label_{row[c]}");
                    labelGo.transform.SetParent(key.transform, false);
                    labelGo.transform.localPosition = new Vector3(0f, -1f, 0f);
                    var label = labelGo.AddComponent<TextMesh>();
                    label.text = row[c].ToString();
                    label.fontSize = 64;
                    label.anchor = TextAnchor.MiddleCenter;
                    label.characterSize = 0.9f;
                    label.color = Color.black;

                    _keyRenderers[row[c]] = key.GetComponent<Renderer>();
                }
            }

            // ---- manual probe marker (source-labelled: manually driven) ----
            _probe = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _probe.name = "ManualProbe";
            _probe.transform.localScale = Vector3.one * 0.004f;
            Object.DestroyImmediate(_probe.GetComponent<Collider>());
            _probe.GetComponent<Renderer>().sharedMaterial = ProbeMaterial();
            _probeLabel = new GameObject("ManualProbeLabel").AddComponent<TextMesh>();
            _probeLabel.transform.SetParent(_probe.transform, false);
            _probeLabel.fontSize = 48;
            _probeLabel.characterSize = 0.004f;
            _probeLabel.anchor = TextAnchor.MiddleLeft;
            SetProbe(_board.transform, Vector3.zero, "manual");

            // ---- viewing ----
            var camGo = new GameObject("MainCamera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.transform.position = new Vector3(boardUM * 0.5f, 0.45f, -0.35f);
            cam.transform.LookAt(new Vector3(boardUM * 0.5f, 0f, boardVM * 0.4f));
            var lightGo = new GameObject("KeyLight");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            if (saveToScenePath)
            {
                if (!AssetDatabase.IsValidFolder("Assets/VirtualHand/Scenes"))
                    AssetDatabase.CreateFolder("Assets/VirtualHand", "Scenes");
                if (!AssetDatabase.IsValidFolder("Assets/VirtualHand/Scenes/Diagnostics"))
                    AssetDatabase.CreateFolder("Assets/VirtualHand/Scenes", "Diagnostics");
                EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), ScenePath);
            }
            return _board != null ? _board.transform : null;
        }

        /// <summary>
        /// Moves the manual probe to <paramref name="worldProbe"/> and
        /// highlights EXACTLY one candidate key or none. The probe label
        /// records its declared source ("manual"/"synthetic"/…) plus the
        /// board-local classification evidence.
        /// </summary>
        public static void SetProbe(Transform board, Vector3 worldProbe, string sourceLabel)
        {
            if (board == null || _probe == null)
                return;

            _probe.transform.position = worldProbe;

            bool hit = VirtualKeyboardGeometry.TryGetCandidate(worldProbe, board, out var c);
            HighlightOnly(hit ? c.Key : (char?)null);

            string classification = hit ? $"key {c.Key} (r{c.Row}c{c.Column})" : "NONE";
            if (_probeLabel != null)
                _probeLabel.text = $"probe [{sourceLabel}]\n{classification}";

            if (!hit)
                return;

            // board-local evidence line (u,v,n in um, exact integers)
            Vector3 local = board.InverseTransformPoint(worldProbe);
            long u = VirtualKeyboardGeometry.MetersToUM(local.x);
            long v = VirtualKeyboardGeometry.MetersToUM(local.z);
            long n = VirtualKeyboardGeometry.MetersToUM(local.y);
            if (_probeLabel != null)
                _probeLabel.text += $"\nu={u}um v={v}um n={n}um";
        }

        /// <summary>Typed classification entry (delegates to the frozen geometry).</summary>
        public static bool TryGetCandidate(Vector3 worldPoint, Transform board, out VirtualKeyboardGeometry.Candidate candidate)
            => VirtualKeyboardGeometry.TryGetCandidate(worldPoint, board, out candidate);

        static void HighlightOnly(char? key)
        {
            foreach (var kv in _keyRenderers)
            {
                if (kv.Value == null || kv.Value.sharedMaterial == null)
                    continue;
                kv.Value.sharedMaterial.SetColor("_EmissionColor", Color.black);
                kv.Value.sharedMaterial.DisableKeyword("_EMISSION");
            }
            if (key.HasValue && _keyRenderers.TryGetValue(key.Value, out var r) && r != null)
            {
                r.sharedMaterial.SetColor("_EmissionColor", new Color(0f, 0.7f, 0.2f));
                r.sharedMaterial.EnableKeyword("_EMISSION");
            }
        }

        static Material SlabMaterial()
        {
            var m = new Material(Shader.Find("Standard")) { color = new Color(0.15f, 0.15f, 0.17f) };
            m.SetFloat("_Smoothness", 0.2f);
            return m;
        }

        static Material KeyMaterial()
        {
            var m = new Material(Shader.Find("Standard")) { color = new Color(0.85f, 0.85f, 0.9f) };
            m.SetFloat("_Smoothness", 0.4f);
            return m;
        }

        static Material ProbeMaterial()
        {
            var m = new Material(Shader.Find("Standard")) { color = new Color(1f, 0.55f, 0f) };
            m.SetFloat("_Smoothness", 0.1f);
            return m;
        }
    }
}
