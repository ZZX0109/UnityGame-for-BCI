using Neuralife.VirtualHand.Body;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Neuralife.VirtualHand.UpperLimb
{
    /// <summary>Switchable head-anchored and orbiting observation camera for the lab.</summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Lab Camera")]
    [DisallowMultipleComponent]
    public sealed class UpperLimbLabCamera : MonoBehaviour
    {
        public Camera controlledCamera;
        public Transform firstPersonAnchor;
        public Transform orbitTarget;
        [Range(-80f, 80f)] public float pitchDegrees = 12f;
        [Range(-180f, 180f)] public float yawDegrees = 0f;
        [Range(1f, 6f)] public float distanceMeters = 3.2f;
        public bool startInFirstPerson;
        [SerializeField] FullBodyPoseController orbitArmFocus;

        bool _hasArmCenter;
        Vector3 _armCenter;

        public bool IsFirstPerson { get; private set; }

        void Start()
        {
            if (!controlledCamera) controlledCamera = GetComponent<Camera>();
            IsFirstPerson = startInFirstPerson && firstPersonAnchor;
            ApplyView();
        }

        void LateUpdate()
        {
            if (!_hasArmCenter && orbitArmFocus &&
                orbitArmFocus.leftUpperArm && orbitArmFocus.rightUpperArm &&
                orbitArmFocus.leftElbow && orbitArmFocus.rightElbow &&
                orbitArmFocus.leftWrist && orbitArmFocus.rightWrist)
            {
                _armCenter = (orbitArmFocus.leftUpperArm.position + orbitArmFocus.rightUpperArm.position +
                    orbitArmFocus.leftElbow.position + orbitArmFocus.rightElbow.position +
                    orbitArmFocus.leftWrist.position + orbitArmFocus.rightWrist.position) / 6f;
                _hasArmCenter = true;
            }
            ApplyView();
        }

        void Update()
        {
            if (KeyboardHandPoseProvider.TaskMenuOpen || IsFirstPerson || Mouse.current == null)
                return;

            if (Mouse.current.rightButton.isPressed)
            {
                Vector2 delta = Mouse.current.delta.ReadValue();
                yawDegrees = Mathf.DeltaAngle(0f, yawDegrees + delta.x * 0.12f);
                pitchDegrees = Mathf.Clamp(pitchDegrees - delta.y * 0.12f, -80f, 80f);
            }

            float scroll = Mouse.current.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.001f)
                distanceMeters = Mathf.Clamp(distanceMeters - scroll * 0.002f, 1f, 6f);
        }

        public void ToggleView()
        {
            IsFirstPerson = !IsFirstPerson;
            ApplyView();
        }

        public void SetView(bool firstPerson)
        {
            IsFirstPerson = firstPerson && firstPersonAnchor;
            ApplyView();
        }

        void ApplyView()
        {
            if (!controlledCamera)
                return;
            Transform cameraTransform = controlledCamera.transform;
            if (IsFirstPerson && firstPersonAnchor)
            {
                cameraTransform.SetPositionAndRotation(firstPersonAnchor.position, firstPersonAnchor.rotation);
                return;
            }
            if (!orbitTarget)
                return;

            Vector3 lookAt = _hasArmCenter ? _armCenter : orbitTarget.position + Vector3.up * 0.85f;
            Quaternion orbit = Quaternion.Euler(pitchDegrees, yawDegrees, 0f);
            Vector3 offset = orbit * (Vector3.back * Mathf.Max(1f, distanceMeters));
            cameraTransform.position = lookAt + offset;
            cameraTransform.rotation = Quaternion.LookRotation(lookAt - cameraTransform.position, Vector3.up);
        }
    }
}
