using Neuralife.VirtualHand;
using UnityEngine;

namespace Neuralife.R6
{
    // A display-only instance of the published Elena rig. EMG decisions, timing
    // and all eight channel measurements remain owned by R6Lab.
    [DisallowMultipleComponent]
    public sealed class R6HandView : MonoBehaviour
    {
        public const string PrefabPath = "Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab";
        public GameObject handPrefab;
        public bool Ready => !failed && driver && skin && mount && driver.HasNativeProfileBindings;

        readonly float[] controls = new float[20];
        HandRigDriver driver;
        SkinnedMeshRenderer skin;
        Transform mount;
        Vector3 neutral;
        float lastCurl = -1f;
        bool failed;

        public void Show(float curl, float offset=0f)
        {
            if (!isActiveAndEnabled || float.IsNaN(curl) || float.IsInfinity(curl))
            {
                Hide();
                return;
            }
            if (!Ready && (failed || !Bind())) return;
            if (!mount.gameObject.activeSelf) mount.gameObject.SetActive(true);
            mount.position=neutral+Vector3.right*offset;
            curl = Mathf.Clamp01(curl);
            if (curl == lastCurl) return;
            var open = driver.ProfileOpen;
            var fist = driver.ProfileFist;
            for (int i = 0; i < controls.Length; ++i)
                controls[i] = Mathf.Lerp(open[i], fist[i], curl);
            driver.SetControls(controls);
            lastCurl = curl;
        }

        public void Hide()
        {
            if (mount && mount.gameObject.activeSelf) mount.gameObject.SetActive(false);
            lastCurl = -1f;
        }

        void OnDisable() => Hide();
        void OnDestroy()
        {
            if (mount) Destroy(mount.gameObject);
        }

        bool Reject(string reason)
        {
            failed = true;
            Hide();
            Debug.LogError("[R6 EMG] Cannot display Elena hand. " + reason, this);
            return false;
        }

        bool Bind()
        {
#if UNITY_EDITOR
            // Open Lab creates a temporary scene without going through UnifiedBuild.
            if (!handPrefab)
                handPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
#endif
            if (!handPrefab) return Reject("Bind " + PrefabPath + " on the R6 scene root.");
            mount = new GameObject("R6 EMG hand display").transform;
            mount.SetParent(transform, false);
            var instance = Instantiate(handPrefab, mount, false);
            driver = instance.GetComponentInChildren<HandRigDriver>(true);
            skin = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (!driver || !driver.HasNativeProfileBindings ||
                !HandRigDriver.IsValidControlArray(driver.ProfileOpen) ||
                !HandRigDriver.IsValidControlArray(driver.ProfileFist))
                return Reject("The native open and fist controls are required.");
            if (!skin || !skin.sharedMesh || !skin.sharedMaterial)
                return Reject("Missing skinned mesh or material.");

            // Fit the parent in display units. Preserve the prefab's signed scale,
            // native bone lengths, calibrated joint axes and original skin weights.
            driver.SetControls(driver.ProfileOpen);
            var bones = instance.GetComponentsInChildren<Transform>(true);
            Transform Bone(string segment)
            {
                foreach (var bone in bones)
                    if (ElenaNativeRigProfile.MatchesBone(bone.name, segment)) return bone;
                return null;
            }
            var wrist = Bone("hand.R_02");
            var middle = Bone("middle_01");
            var index = Bone("index_01");
            var little = Bone("pinky_01");
            var tip = Bone("middle_03.R_end");
            if (!wrist || !middle || !index || !little || !tip)
                return Reject("Missing wrist, knuckle or fingertip landmarks.");
            Vector3 Local(Transform t) => mount.InverseTransformPoint(t.position);
            var wristOffset = Local(wrist);
            var up = Local(middle) - wristOffset;
            var normal = Vector3.Cross(Local(little) - Local(index), up);
            float openLength = (Local(tip) - wristOffset).magnitude;
            if (!(normal.sqrMagnitude > 1e-12f && openLength > 1e-4f))
                return Reject("Degenerate rest pose.");
            var restFrame = Quaternion.Inverse(Quaternion.LookRotation(normal, up));
            mount.localScale = Vector3.one * (1.08f / openLength);
            mount.SetPositionAndRotation(new Vector3(0f, .40f, 0f), restFrame);
            mount.position -= mount.TransformVector(wristOffset);
            neutral=mount.position;
            skin.enabled = true;
            skin.updateWhenOffscreen = true;
            return true;
        }

    }
}
