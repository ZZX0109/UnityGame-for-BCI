using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    [DisallowMultipleComponent]
    public sealed class KeyboardSampleKeycap : MonoBehaviour
    {
        public Transform board;
        public Transform legend;

        // This acts on the two render transforms only. The analytic key never moves.
        private const float TravelMeters = 0.001f;
        private Vector3 _capRest;
        private Vector3 _legendRest;
        private bool _pressed;

        private void Awake()
        {
            _capRest = transform.localPosition;
            _legendRest = legend.localPosition;
        }

        public void SetPressed(bool pressed)
        {
            if (_pressed == pressed) return;
            _pressed = pressed;
            Vector3 travel = pressed ? -board.up * TravelMeters : Vector3.zero;
            transform.localPosition = _capRest + transform.parent.InverseTransformVector(travel);
            legend.localPosition = _legendRest + legend.parent.InverseTransformVector(travel);
        }
    }
}
