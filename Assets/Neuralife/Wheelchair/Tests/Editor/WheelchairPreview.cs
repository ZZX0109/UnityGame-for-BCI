using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    public static class WheelchairPreview
    {
        [MenuItem("Neuralife/Wheelchair/First person")]
        public static void Open()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode ||
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/Neuralife/Wheelchair/WheelchairIndoor.unity");
            EditorApplication.delayCall += () =>
            {
                var game = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
                game.Focus();
                game.maximized = true;
                EditorApplication.EnterPlaymode();
            };
        }
    }
}
