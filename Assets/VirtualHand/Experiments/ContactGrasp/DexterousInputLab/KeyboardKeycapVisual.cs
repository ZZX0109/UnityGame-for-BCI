using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.ContactGrasp.DexterousInputLab
{
    [DisallowMultipleComponent]
    public sealed class KeyboardKeycapVisual : MonoBehaviour
    {
        public Transform board;
        public Transform legend;

        // This acts on the two render transforms only. The analytic key never moves.
        public const float MaxTravelM = 0.001f;
        private Vector3 _capRest;
        private Vector3 _legendRest;
        private float _travelM;

        private void Awake()
        {
            _capRest = transform.localPosition;
            _legendRest = legend.localPosition;
        }

        public void SetTravel(float travelM)
        {
            if (Mathf.Approximately(_travelM, travelM)) return;
            _travelM = travelM;
            Vector3 travel = -board.up * travelM;
            transform.localPosition = _capRest + transform.parent.InverseTransformVector(travel);
            legend.localPosition = _legendRest + legend.parent.InverseTransformVector(travel);
        }
    }
}
