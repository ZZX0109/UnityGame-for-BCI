using UnityEngine;

namespace Neuralife.VirtualHand.Diagnostics
{
    /// <summary>Small camera controller dedicated to the isolated diagnostics scene.</summary>
    [DisallowMultipleComponent]
    public sealed class HandJointLabOrbitCamera : MonoBehaviour
    {
        public Transform target;
        public float distance = 0.75f;
        public float yaw;
        public float pitch = 32f;
        public bool autoOrbit;

        private void LateUpdate()
        {
            if (Input.GetKeyDown(KeyCode.R))
            {
                distance = 0.75f;
                yaw = 0f;
                pitch = 32f;
            }
            if (Input.GetMouseButton(1))
            {
                yaw += Input.GetAxis("Mouse X") * 3f;
                pitch -= Input.GetAxis("Mouse Y") * 3f;
            }
            if (autoOrbit) yaw += 12f * Time.unscaledDeltaTime;
            pitch = Mathf.Clamp(pitch, 10f, 80f);
            distance = Mathf.Clamp(distance - Input.mouseScrollDelta.y * 0.05f, 0.35f, 1.4f);

            Vector3 centre = target != null ? target.position : Vector3.zero;
            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.position = centre + rotation * new Vector3(0f, 0f, -distance);
            transform.LookAt(centre, Vector3.up);
        }
    }
}
