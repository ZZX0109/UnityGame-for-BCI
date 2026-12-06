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
        bool _dragging;
        Vector3 _initialWorldPosition;
        bool _hasInitialWorldPosition;
        bool _liveHomeInitialized;
        public Vector3 InitialWorldPosition => _initialWorldPosition;

        void Awake()
        {
            _initialWorldPosition = transform.position;
            _hasInitialWorldPosition = true;
        }

        FingertipTargetLab ResolveLab()
        {
            var bridge = GetComponentInParent<FingertipTargetLabBridge>();
            return bridge != null ? bridge.GetLab(Side) : null;
        }

        void OnMouseDrag()
        {
            var cam = Camera.main;
            if (cam == null) return;

            // ScreenToWorldPoint's z is camera-forward depth, not Euclidean
            // distance from the camera. Preserve the clicked point on the
            // handle so the first drag frame does not snap the target.
            float depth = cam.WorldToScreenPoint(transform.position).z;
            if (!(depth > 0f)) return;
            Vector3 screen = Input.mousePosition;
            screen.z = depth;
            Vector3 cursorWorld = cam.ScreenToWorldPoint(screen);
            if (!_dragging)
            {
                _dragging = true;
                _dragOffset = transform.position - cursorWorld;
            }
            ApplyPosition(cursorWorld + _dragOffset);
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
            // SetTarget rejects non-finite or invalid input before the
            // visible marker moves, keeping the target and marker atomic.
            lab.SetTarget(Digit, worldPosition);
            transform.position = worldPosition;
        }

        /// <summary>Synchronizes the visible marker with the accepted lab target.</summary>
        public void SetMarkerPosition(Vector3 worldPosition)
        {
            transform.position = worldPosition;
        }

        /// <summary>Adopts the rig's bind-pose tip as this marker's reset location once.</summary>
        public void InitializeHomePosition(Vector3 worldPosition)
        {
            if (_liveHomeInitialized) return;
            _initialWorldPosition = worldPosition;
            _hasInitialWorldPosition = true;
            _liveHomeInitialized = true;
            transform.position = worldPosition;
        }

        /// <summary>Returns an un-targeted marker to its saved-scene position.</summary>
        public void ResetMarkerPosition()
        {
            if (_hasInitialWorldPosition)
                transform.position = _initialWorldPosition;
        }

        /// <summary>Target release: the digit loses its target and the
        /// remaining fingers re-solve independently.</summary>
        public void Release()
        {
            var lab = ResolveLab();
            if (lab == null) return;
            lab.ClearTarget(Digit);
            ResetMarkerPosition();
        }
    }
}
