using UnityEngine;
using Neuralife.VirtualHand.Diagnostics;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// GLM-H12-101 (rework 7): renders the frozen 19 mm keyboard as VISIBLE
    /// geometry — a base board slab plus 26 key cuboids at the canonical
    /// key centers. Pure procedural meshes (no external assets); the key
    /// count and positions come from the same <see cref="VirtualKeyboardGeometry"/>
    /// contract the contact seam classifies against, so what you see is
    /// exactly what the seam scores.
    /// </summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Keyboard Board Mesh Builder")]
    [DisallowMultipleComponent]
    public sealed class KeyboardBoardMeshBuilder : MonoBehaviour
    {
        [Tooltip("Key cuboid height (metres, board-local +Z... up axis of the board).")]
        public float keyHeightMeters = 0.004f;

        [Tooltip("Board slab thickness (metres).")]
        public float boardThicknessMeters = 0.006f;

        [Tooltip("Material for the keys; a default diffuse is created when null.")]
        public Material keyMaterial;

        private Transform _keysRoot;

        /// <summary>Root holding the generated key meshes (created on demand).</summary>
        public Transform KeysRoot
        {
            get
            {
                EnsureBuilt();
                return _keysRoot;
            }
        }

        /// <summary>Number of key meshes generated (26 for the frozen layout).</summary>
        public int GeneratedKeyCount
        {
            get
            {
                EnsureBuilt();
                return _keysRoot == null ? 0 : _keysRoot.childCount;
            }
        }

        private void Awake()
        {
            EnsureBuilt();
        }

        /// <summary>Builds the board slab and all key meshes exactly once.</summary>
        public void EnsureBuilt()
        {
            if (_keysRoot != null) return;

            _keysRoot = new GameObject("Keys").transform;
            _keysRoot.SetParent(transform, false);

            foreach (var letter in KeyboardLab.ExpectedLetters)
            {
                Vector2 center = KeyboardLab.KeyCenterMeters(letter);
                var key = GameObject.CreatePrimitive(PrimitiveType.Cube);
                key.name = "Key_" + char.ToUpperInvariant(letter);
                // Undo the primitive's 1 m scale to the frozen mm pitch.
                key.transform.SetParent(_keysRoot, false);
                key.transform.localPosition = new Vector3(center.x, center.y, keyHeightMeters * 0.5f);
                key.transform.localScale = new Vector3(
                    Diagnostics.VirtualKeyboardGeometry.KeyExtentUM * 0.8f * 1e-6f,
                    Diagnostics.VirtualKeyboardGeometry.KeyExtentUM * 0.8f * 1e-6f,
                    keyHeightMeters);
                if (keyMaterial != null) key.GetComponent<MeshRenderer>().sharedMaterial = keyMaterial;
            }

            var boardMesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
            boardMesh.name = "BoardSlab";
            boardMesh.transform.SetParent(transform, false);
            float span = Diagnostics.VirtualKeyboardGeometry.KeyExtentUM * 12f * 1e-6f; // ~3 rows + margins
            boardMesh.transform.localScale = new Vector3(span, span, boardThicknessMeters);
            boardMesh.transform.localPosition = new Vector3(
                Diagnostics.VirtualKeyboardGeometry.KeyExtentUM * 2.5f * 1e-6f, 0f, -boardThicknessMeters * 0.5f);
        }
    }
}
