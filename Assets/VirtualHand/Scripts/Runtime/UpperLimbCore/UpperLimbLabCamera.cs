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
        [SerializeField] UpperLimbLabPanel armPanel;
        [SerializeField] SkinnedMeshRenderer bodyTemplate;
        SkinnedMeshRenderer[] heads;
        bool? headVisible;

        // Replace only the desktop observer's visual shell. The source scene's
        // arm-only mesh remains available to the offline PICO rig builder.
        internal void PrepareBody(FullBodyPoseController body, SkinnedMeshRenderer skin)
        {
            if (!bodyTemplate || body != orbitArmFocus || !bodyTemplate.sharedMesh || heads != null) return;
            var visibility = body.GetComponent<FirstPersonVisibility>();
            if (!visibility || visibility.isActiveAndEnabled || visibility.HiddenRenderers.Length == 0 ||
                bodyTemplate.sharedMesh.bindposes.Length != skin.bones.Length) return;
            SkinnedMeshRenderer top = null, clothing = null, shoes = null;
            foreach (var r in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.name == "Torso garment") top = r;
                if (r.name == "Clothing") clothing = r;
                if (r.name == "Shoes") shoes = r;
            }
            if (!top || !clothing || !shoes || !top.sharedMesh || !clothing.sharedMesh || !shoes.sharedMesh)
                return;
            top.enabled = clothing.enabled = shoes.enabled = true;
            skin.sharedMaterials = bodyTemplate.sharedMaterials;
            skin.sharedMesh = bodyTemplate.sharedMesh;
            skin.localBounds = bodyTemplate.localBounds;
            heads = visibility.HiddenRenderers;
        }

        void ShowHead(bool show)
        {
            if (heads == null || headVisible == show) return;
            foreach (var head in heads) if (head) head.enabled = show;
            headVisible = show;
        }

        bool _hasArmCenter;
        Vector3 _armCenter;
        float orbitFov;

        public bool IsFirstPerson { get; private set; }

        void Start()
        {
            if (!controlledCamera) controlledCamera = GetComponent<Camera>();
            if (controlledCamera) orbitFov = controlledCamera.fieldOfView;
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
            ShowHead(!IsFirstPerson || !firstPersonAnchor);
            Transform cameraTransform = controlledCamera.transform;
            if (IsFirstPerson && firstPersonAnchor)
            {
                var rotation = firstPersonAnchor.rotation;
                var eye = firstPersonAnchor.position;
                if (bodyTemplate && orbitArmFocus && orbitArmFocus.leftWrist && orbitArmFocus.rightWrist)
                {
                    Vector3 target = .5f * (orbitArmFocus.leftWrist.position + orbitArmFocus.rightWrist.position);
                    // The imported head bone is scaled. The lab anchor stores
                    // a metric eye offset; never multiply it by FBX unit scale.
                    var head = firstPersonAnchor.parent;
                    if (head) eye = head.position + head.TransformDirection(firstPersonAnchor.localPosition);
                    // Aim at the working area of the palms, beyond the wrist pivots.
                    Transform space = orbitArmFocus.bodySpace ? orbitArmFocus.bodySpace : orbitArmFocus.transform;
                    Vector3 gaze = target + space.forward * .075f - eye;
                    if (gaze.sqrMagnitude > .01f && Vector3.Cross(gaze, Vector3.up).sqrMagnitude > .0001f)
                        rotation = Quaternion.LookRotation(gaze, Vector3.up);
                    controlledCamera.fieldOfView = 64f;
                }
                cameraTransform.SetPositionAndRotation(eye, rotation);
                return;
            }
            if (bodyTemplate && orbitFov > 0f && controlledCamera.fieldOfView != orbitFov)
                controlledCamera.fieldOfView = orbitFov;
            if (!orbitTarget)
                return;

            Vector3 lookAt = _hasArmCenter ? _armCenter : orbitTarget.position + Vector3.up * 0.85f;
            if (heads != null) lookAt += Vector3.up * .10f;
            Quaternion orbit = Quaternion.Euler(pitchDegrees, yawDegrees, 0f);
            Vector3 offset = orbit * (Vector3.back * Mathf.Max(1f, distanceMeters));
            cameraTransform.position = lookAt + offset;
            cameraTransform.rotation = Quaternion.LookRotation(lookAt - cameraTransform.position, Vector3.up);
            // Leave an expanded control panel to the left of both hands.
            // No displacement for the uncluttered view or narrow windows.
            if (armPanel && armPanel.OccupiedWidth > 0 && Screen.width >= 1100)
            {
                float extent = offset.magnitude * Mathf.Tan(.5f * controlledCamera.fieldOfView * Mathf.Deg2Rad);
                float shift = extent * armPanel.OccupiedWidth / Mathf.Max(1, Screen.height);
                cameraTransform.position -= cameraTransform.right * shift;
            }
        }
    }
}
