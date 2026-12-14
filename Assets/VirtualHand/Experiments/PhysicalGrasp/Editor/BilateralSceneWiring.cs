// One-shot scene wiring for the bilateral suite (work order):
// adds BilateralTaskMenu next to PhysicalGraspLabDriver, binds the
// same practice-table collider the manual desk uses, and creates two
// editor hand-target transforms over the desk. Run once:
//   Unity -batchmode -executeMethod ...BilateralSceneWiring.Wire
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public static class BilateralSceneWiring
    {
        const string ScenePath =
            "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity";

        public static void Wire()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath,
                OpenSceneMode.Single);
            var driver = Object.FindObjectOfType
                <PhysicalGraspLabDriver>();
            if (driver == null)
            {
                Debug.LogError("[BilateralWiring] no driver in scene");
                EditorApplication.Exit(3);
                return;
            }
            Bind(driver);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[BilateralWiring] scene wired");
            EditorApplication.Exit(0);
        }

        internal static void Bind(PhysicalGraspLabDriver driver)
        {
            var menu = driver.GetComponent<BilateralTaskMenu>() ??
                       driver.gameObject.AddComponent<BilateralTaskMenu>();
            menu.lab = driver;
            // the table collider: prefer the driver's own reference, fall
            // back to the Builder-built StaticTable in the merged scene
            Collider table = null;
            var so = new SerializedObject(driver);
            var tableProp = so.FindProperty("practiceTable");
            if (tableProp != null &&
                tableProp.objectReferenceValue is Collider bound)
                table = bound;
            if (table == null)
            {
                var staticTable = GameObject.Find("StaticTable");
                if (staticTable != null)
                    table = staticTable.GetComponent<Collider>();
            }
            if (table != null)
            {
                menu.deskTable = table;
                if (tableProp != null &&
                    tableProp.objectReferenceValue == null)
                {
                    tableProp.objectReferenceValue = table;
                    so.ApplyModifiedProperties();
                }
            }
            else
                Debug.LogWarning(
                    "[BilateralWiring] no practiceTable or StaticTable; " +
                    "bind deskTable by hand");

            var rig = GameObject.Find("Bilateral Hand Targets") ??
                      new GameObject("Bilateral Hand Targets");
            rig.transform.SetParent(driver.transform, false);
            rig.transform.SetPositionAndRotation(
                menu.deskTable != null
                    ? menu.deskTable.bounds.center
                    : Vector3.zero,
                Quaternion.identity);
            if (!menu.leftHandTarget) menu.leftHandTarget=EnsureTarget(rig, "Left", -0.14f);
            if (!menu.rightHandTarget) menu.rightHandTarget=EnsureTarget(rig, "Right", 0.16f);
        }

        static Transform EnsureTarget(GameObject rig, string name,
            float offsetX)
        {
            var t = rig.transform.Find(name) ??
                    new GameObject(name).transform;
            t.SetParent(rig.transform, false);
            t.localPosition = new Vector3(offsetX, 0.25f, 0.20f);
            return t;
        }
    }
}
#endif
