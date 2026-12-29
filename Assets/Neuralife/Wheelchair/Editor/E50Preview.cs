using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Neuralife.Wheelchair.Editor
{
    public static class E50Preview
    {
        [MenuItem("Neuralife/E50/Preview in virtual wheelchair")]
        public static void Play()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode ||
                !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            EditorSceneManager.OpenScene("Assets/Neuralife/Wheelchair/WheelchairIndoor.unity");
            SessionState.SetBool("Neuralife.E50Once",true);
            EditorApplication.EnterPlaymode();
        }
    }
}
