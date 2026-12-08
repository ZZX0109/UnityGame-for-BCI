// GLM-H13-101: one-shot editor bootstrap that builds and saves the
// calibration scene asset (test-fixture seeded; idempotent).
using UnityEditor.SceneManagement;

namespace Neuralife.VirtualHand.Experiments.SpatialKeyboardCalibration
{
    public static class SpatialKeyboardCalibrationSceneBoot
    {
        [UnityEditor.MenuItem("Neuralife/VirtualHand/Boot Spatial Keyboard Calibration Scene")]
        public static void Boot()
        {
            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SpatialKeyboardCalibrationLabBuilder.BuildInPlace();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene,
                SpatialKeyboardCalibrationLab.ScenePath);
        }
    }
}
