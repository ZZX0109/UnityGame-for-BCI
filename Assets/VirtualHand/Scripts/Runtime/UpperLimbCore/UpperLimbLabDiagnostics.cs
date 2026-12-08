using Neuralife.VirtualHand.Body;
using UnityEngine;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Optional joint axes, reachable envelopes, targets and recent wrist trajectories.</summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Lab Diagnostics")]
    [DisallowMultipleComponent]
    public sealed class UpperLimbLabDiagnostics : MonoBehaviour
    {
        public FullBodyPoseController bodyController;
        public BilateralUpperLimbController controller;
        public Transform leftTargetMarker;
        public Transform rightTargetMarker;
        [Min(4)] public int trajectorySamples = 80;
        [SerializeField] bool showDiagnostics;

        Vector3[] _leftHistory;
        Vector3[] _rightHistory;
        int _historyIndex;
        int _historyCount;

        public bool ShowDiagnostics
        {
            get => showDiagnostics;
            set
            {
                showDiagnostics = value;
                ApplyMarkerVisibility();
            }
        }

        void Start()
        {
            if (!controller) controller = GetComponent<BilateralUpperLimbController>();
            if (!bodyController && controller) bodyController = controller.bodyController;
            int capacity = Mathf.Max(4, trajectorySamples);
            _leftHistory = new Vector3[capacity];
            _rightHistory = new Vector3[capacity];
            ApplyMarkerVisibility();
        }

        void ApplyMarkerVisibility()
        {
            void Set(Transform marker)
            {
                if (marker && marker.TryGetComponent(out Renderer renderer)) renderer.enabled = showDiagnostics;
            }
            Set(leftTargetMarker);
            Set(rightTargetMarker);
            if (!controller) return;
            Set(controller.leftSpatialTarget);
            Set(controller.rightSpatialTarget);
        }

        void LateUpdate()
        {
            if (!controller || !bodyController || !bodyController.bodySpace)
                return;
            if (controller.TryGetMotionFrame(SeatedHandSide.Left, out UpperLimbMotionFrame left))
            {
                Vector3 world = UpperLimbCoordinateFrames.BodyToWorldPosition(
                    bodyController.bodySpace, left.solvedWristBodyM);
                if (leftTargetMarker) leftTargetMarker.position = world;
                _leftHistory[_historyIndex] = world;
            }
            if (controller.TryGetMotionFrame(SeatedHandSide.Right, out UpperLimbMotionFrame right))
            {
                Vector3 world = UpperLimbCoordinateFrames.BodyToWorldPosition(
                    bodyController.bodySpace, right.solvedWristBodyM);
                if (rightTargetMarker) rightTargetMarker.position = world;
                _rightHistory[_historyIndex] = world;
                _historyIndex = (_historyIndex + 1) % _leftHistory.Length;
                _historyCount = Mathf.Min(_historyCount + 1, _leftHistory.Length);
            }
        }

        void OnDrawGizmos()
        {
            if (!showDiagnostics || !bodyController)
                return;
            DrawArm(SeatedHandSide.Left, new Color(0.12f, 0.78f, 0.95f));
            DrawArm(SeatedHandSide.Right, new Color(1f, 0.58f, 0.16f));
            DrawHistory(_leftHistory, new Color(0.12f, 0.78f, 0.95f, 0.65f));
            DrawHistory(_rightHistory, new Color(1f, 0.58f, 0.16f, 0.65f));
        }

        void DrawArm(SeatedHandSide side, Color color)
        {
            Transform upper = side == SeatedHandSide.Left ? bodyController.leftUpperArm : bodyController.rightUpperArm;
            Transform elbow = side == SeatedHandSide.Left ? bodyController.leftElbow : bodyController.rightElbow;
            Transform wrist = side == SeatedHandSide.Left ? bodyController.leftWrist : bodyController.rightWrist;
            if (!upper || !elbow || !wrist)
                return;

            Gizmos.color = color;
            Gizmos.DrawLine(upper.position, elbow.position);
            Gizmos.DrawLine(elbow.position, wrist.position);
            Gizmos.DrawSphere(upper.position, 0.024f);
            Gizmos.DrawSphere(elbow.position, 0.020f);
            Gizmos.DrawSphere(wrist.position, 0.018f);
            DrawAxes(upper, 0.09f);
            DrawAxes(elbow, 0.07f);
            DrawAxes(wrist, 0.055f);

            if (controller && controller.bodyController.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry))
            {
                Transform space = controller.bodySpace ? controller.bodySpace : bodyController.transform;
                Gizmos.color = new Color(color.r, color.g, color.b, 0.2f);
                Gizmos.DrawWireSphere(upper.position, geometry.upperArmLengthM + geometry.forearmLengthM);
                if (geometry.supportsClavicleArticulation)
                {
                    Vector3 pivotWorld = UpperLimbCoordinateFrames.BodyToWorldPosition(
                        space, geometry.claviclePivotPositionBodyM);
                    Gizmos.color = color;
                    Gizmos.DrawLine(pivotWorld, upper.position);
                    Gizmos.DrawSphere(pivotWorld, 0.012f);
                    DrawBodyAxis(space, pivotWorld, geometry.clavicleProtractionAxisBody,
                        new Color(0.95f, 0.25f, 0.75f), 0.075f);
                    DrawBodyAxis(space, pivotWorld, geometry.clavicleElevationAxisBody,
                        new Color(0.98f, 0.80f, 0.18f), 0.075f);
                    DrawBodyAxis(space, pivotWorld, geometry.clavicleAxialRotationAxisBody,
                        new Color(0.75f, 0.95f, 0.35f), 0.075f);
                }
            }
        }

        static void DrawBodyAxis(Transform bodySpace, Vector3 originWorld,
            Vector3 directionBody, Color color, float length)
        {
            Gizmos.color = color;
            Vector3 directionWorld = bodySpace.rotation * directionBody.normalized;
            Gizmos.DrawLine(originWorld, originWorld + directionWorld * length);
        }

        static void DrawAxes(Transform joint, float length)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawLine(joint.position, joint.position + joint.right * length);
            Gizmos.color = Color.green;
            Gizmos.DrawLine(joint.position, joint.position + joint.up * length);
            Gizmos.color = Color.blue;
            Gizmos.DrawLine(joint.position, joint.position + joint.forward * length);
        }

        static void DrawHistory(Vector3[] points, Color color)
        {
            if (points == null || points.Length < 2)
                return;
            Gizmos.color = color;
            for (int i = 1; i < points.Length; i++)
            {
                int a = (i - 1) % points.Length;
                int b = i % points.Length;
                if (points[a] != Vector3.zero && points[b] != Vector3.zero)
                    Gizmos.DrawLine(points[a], points[b]);
            }
        }
    }
}
