using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Neuralife.Wheelchair;

[InitializeOnLoad]
public static class OrbitRiderPreview
{
    const string Key="Neuralife.OrbitRiderPreview";
    static OrbitRiderPreview() => EditorApplication.playModeStateChanged+=Entered;

    [MenuItem("Neuralife/Orbit/Preview seated rider")]
    public static void Open()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
        EditorSceneManager.OpenScene("Assets/Neuralife/Wheelchair/WheelchairIndoor.unity");
        SessionState.SetBool(Key,true);
        EditorApplication.isPlaying=true;
    }

    static void Entered(PlayModeStateChange state)
    {
        if(state!=PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key,false))return;
        SessionState.EraseBool(Key);
        var lab=Object.FindObjectOfType<WheelchairIndoor>();
        if(!lab)return;
        lab.SetPerspective(WheelchairIndoor.ViewMode.Rider);
        EditorApplication.delayCall+=()=> {
            var game=EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            game.maximized=true;game.Focus();
        };
        Debug.Log("[Orbit] Preview "+lab.Perspective+" "+lab.gameObject.scene.path);
    }
}
