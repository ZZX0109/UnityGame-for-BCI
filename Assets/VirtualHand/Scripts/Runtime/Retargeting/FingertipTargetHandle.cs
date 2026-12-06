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
        /// <summary>"L" or "R" — which side lab owns this handle.</summary>
        [SerializeField] public string Side;
        /// <summary>0..4 finger digit.</summary>
        [SerializeField] public int Digit;

        Vector3 _dragOffset;
        Vector3 _dragPlanePoint;
        bool _dragging;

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

        internal bool TryGetDragPosition(Camera cam, Vector3 screenPosition,
            out Vector3 worldPosition)
        {
            worldPosition = Vector3.zero;
            if (cam == null) return false;

            if (!_dragging)
            {
                // Keep the pointer's original grab point relative to the
                // handle. Project onto a plane through the handle that's
                // parallel to the camera image plane; Euclidean camera
                // distance is not the same as ScreenToWorldPoint's depth
                // for off-centre targets.
                _dragPlanePoint = transform.position;
                Vector3 pointerOnPlane;
                if (!TryProjectScreenPoint(cam, screenPosition,
                    _dragPlanePoint, out pointerOnPlane)) return false;
                _dragOffset = transform.position - pointerOnPlane;
                _dragging = true;
            }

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
