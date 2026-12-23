// Task-owned H05-104 r13: the draggable handle lives in its OWN file so
// Unity's scene serializer can bind it by script GUID (a MonoBehaviour in a
// file whose name differs from the class binds to the file's main class —
// the r12-and-earlier embedded-MonoScript workaround silently dropped the
// Target_R_Index instance on reload).
using UnityEngine;

namespace Neuralife.VirtualHand
{
    /// <summary>
    /// Draggable target handle: dragging (editor drag, mouse drag, or an
    /// interaction layer) applies each position to the owning lab. The
    /// handle survives a scene reopen by RE-RESOLVING its lab lazily from
    /// the owning bridge through the serialized side/digit identity.
    /// </summary>
    public class FingertipTargetHandle : MonoBehaviour
    {
        public const float MarkerVisualScale = 0.028f;
        public const float MarkerColliderRadius = 0.019f;
        public const float MarkerForwardOffset = 0.04f;

        static readonly Color[] MarkerColors =
        {
            new Color(0.12f, 0.78f, 1.00f), // thumb: cyan
            new Color(0.24f, 0.92f, 0.39f), // index: green
            new Color(1.00f, 0.82f, 0.16f), // middle: yellow
            new Color(1.00f, 0.45f, 0.16f), // ring: orange
            new Color(0.92f, 0.28f, 0.72f), // little: magenta
        };

        /// <summary>"L" or "R" — which side lab owns this handle.</summary>
        [SerializeField] public string Side;
        /// <summary>0..4 finger digit.</summary>
        [SerializeField] public int Digit;

        Vector3 _dragOffset;
        Vector3 _dragPlanePoint;
        bool _dragging;

        void Awake() => ConfigureMarker();

        void OnValidate() => ConfigureMarker();

        /// <summary>
        /// Keeps the visible marker, the single drag collider, and per-digit
        /// presentation aligned. The marker is fanned away from neighboring
        /// fingertips and slightly toward the default scene camera so it is
        /// visible and independently hittable in the saved lab scene.
        /// </summary>
        public void ConfigureMarker()
        {
            Vector3 offset = MarkerOffset(Side, Digit);
            var hitCollider = GetComponent<SphereCollider>();
            if (hitCollider != null)
            {
                hitCollider.center = offset;
                hitCollider.radius = MarkerColliderRadius;
            }

            Transform body = transform.Find("body");
            if (body == null) return;
            body.localPosition = offset;
            body.localScale = Vector3.one * MarkerVisualScale;

            var renderer = body.GetComponent<Renderer>();
            if (renderer == null) return;
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            Color color = MarkerColor(Digit);
            block.SetColor("_Color", color);
            block.SetColor("_BaseColor", color);
            renderer.SetPropertyBlock(block);
        }

        /// <summary>Screen-plane fanning keeps adjacent fingertip handles
        /// separately clickable while retaining their true solver targets.</summary>
        public static Vector3 MarkerOffset(string side, int digit)
        {
            float mirror = side == "L" ? -1f : 1f;
            switch (digit)
            {
                case 0: return new Vector3(0.070f * mirror, -0.035f, -MarkerForwardOffset);
                case 1: return new Vector3(0.035f * mirror,  0.015f, -MarkerForwardOffset);
                case 2: return new Vector3(0f,               0.055f, -MarkerForwardOffset);
                case 3: return new Vector3(-0.035f * mirror, 0.015f, -MarkerForwardOffset);
                case 4: return new Vector3(-0.070f * mirror,-0.035f, -MarkerForwardOffset);
                default: return new Vector3(0f, 0f, -MarkerForwardOffset);
            }
        }

        public static Color MarkerColor(int digit) =>
            digit >= 0 && digit < MarkerColors.Length
                ? MarkerColors[digit] : Color.white;

        FingertipTargetLab ResolveLab()
        {
            var bridge = GetComponentInParent<FingertipTargetLabBridge>();
            return bridge != null ? bridge.GetLab(Side) : null;
        }

        void OnMouseDrag()
        {
            var cam = Camera.main;
            Vector3 position;
            if (TryGetDragPosition(cam, Input.mousePosition, out position))
                ApplyPosition(position);
        }

        void OnMouseDown()
        {
            // Capture the grab point on pointer-down, before the first
            // OnMouseDrag update can arrive at a different cursor position.
            // This matters for short drags and high-frame-time inputs where
            // Unity may process the first drag callback after the cursor has
            // already moved.
            BeginDrag(Camera.main, Input.mousePosition);
        }

        internal bool BeginDrag(Camera cam, Vector3 screenPosition)
        {
            if (cam == null) return false;

            _dragPlanePoint = transform.position;
            Vector3 pointerOnPlane;
            if (!TryProjectScreenPoint(cam, screenPosition,
                _dragPlanePoint, out pointerOnPlane)) return false;
            _dragOffset = transform.position - pointerOnPlane;
            _dragging = true;
            return true;
        }

        internal bool TryGetDragPosition(Camera cam, Vector3 screenPosition,
            out Vector3 worldPosition)
        {
            worldPosition = Vector3.zero;
            if (cam == null) return false;

            // Fallback for callers that do not receive the pointer-down
            // callback. Normal Unity mouse drags initialize in OnMouseDown.
            if (!_dragging && !BeginDrag(cam, screenPosition)) return false;

            Vector3 draggedPoint;
            if (!TryProjectScreenPoint(cam, screenPosition,
                _dragPlanePoint, out draggedPoint)) return false;

            worldPosition = draggedPoint + _dragOffset;
            return true;
        }

        internal static bool TryProjectScreenPoint(Camera cam,
            Vector3 screenPosition, Vector3 planePoint, out Vector3 worldPosition)
        {
            worldPosition = Vector3.zero;
            if (cam == null) return false;

            var plane = new Plane(cam.transform.forward, planePoint);
            Ray ray = cam.ScreenPointToRay(screenPosition);
            float distance;
            if (!plane.Raycast(ray, out distance) || distance < 0f)
                return false;

            worldPosition = ray.GetPoint(distance);
            return true;
        }

        void OnMouseUp()
        {
            _dragging = false;
        }

        /// <summary>Applied by the editor drag or an interaction layer.</summary>
        public void ApplyPosition(Vector3 worldPosition)
        {
            var lab = ResolveLab();
            if (lab == null) return;

            lab.SetTarget(Digit, worldPosition);
            transform.position = worldPosition;
        }

        /// <summary>Target release: the digit loses its target and the
        /// remaining fingers re-solve independently.</summary>
        public void Release()
        {
            ResolveLab()?.ClearTarget(Digit);
        }
    }
}
