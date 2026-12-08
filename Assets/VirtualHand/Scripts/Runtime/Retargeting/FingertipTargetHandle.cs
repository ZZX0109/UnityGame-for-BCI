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

        FingertipTargetLab ResolveLab()
        {
            var bridge = GetComponentInParent<FingertipTargetLabBridge>();
            return bridge != null ? bridge.GetLab(Side) : null;
        }

        void OnMouseDrag()
        {
            if (!_dragging)
            {
                _dragging = true;
                var lab = ResolveLab();
                if (lab != null && lab.Targets.ContainsKey(Digit))
                {
                    Vector3 current = lab.Targets[Digit];
                    _dragOffset = current - Camera.main.transform.position;
                }
            }
            if (_dragging)
            {
                var cam = Camera.main;
                if (cam == null) return;
                float distance = Vector3.Distance(transform.position, cam.transform.position);
                Vector3 position = cam.ScreenToWorldPoint(new Vector3(
                    Input.mousePosition.x, Input.mousePosition.y, distance));
                ApplyPosition(position);
            }
        }

        void OnMouseUp()
        {
            _dragging = false;
        }

        /// <summary>Applied by the editor drag or an interaction layer.</summary>
        public void ApplyPosition(Vector3 worldPosition)
        {
            ResolveLab()?.UpdateTargetFromHandle(Digit, worldPosition);
        }

        /// <summary>Target release: the digit loses its target and the
        /// remaining fingers re-solve independently.</summary>
        public void Release()
        {
            ResolveLab()?.ClearTarget(Digit);
        }
    }
}
