using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// Task-owned runtime data and the hand contact grant cannot survive a script reload.
[InitializeOnLoad]
internal static class AdlPlaySession
{
    const string Root="Assets/VirtualHand/Experiments/";
    static bool locked;
    static AdlPlaySession()
    {
        if(Application.isBatchMode)return;
        EditorApplication.playModeStateChanged+=OnState;
        SceneManager.activeSceneChanged+=OnScene;
        EditorApplication.quitting+=Release;
    }
    static void OnScene(Scene previous,Scene current)
    {
        if(!EditorApplication.isPlaying || !EditorApplication.isPlayingOrWillChangePlaymode || locked)return;
        switch(current.path)
        {
            case Root+"PhysicalGrasp/PhysicalGraspLab.unity":
            case Root+"InHandManipulation/InHandManipulationLab.unity":
            case Root+"DexterousInputLab/Scenes/DexterousInputLab.unity":
            case Root+"UpperLimbCore/NeuralifeUpperLimbLab.unity":
                EditorApplication.LockReloadAssemblies();
                locked=true;
                Debug.Log("[ADL Session] Deferring script reload until Play stops");
                break;
        }
    }
    static void OnState(PlayModeStateChange state)
    {
        if(state==PlayModeStateChange.EnteredPlayMode)OnScene(default,SceneManager.GetActiveScene());
        if(state==PlayModeStateChange.ExitingPlayMode || state==PlayModeStateChange.EnteredEditMode)
            Release();
    }
    static void Release()
    {
        if(!locked)return;
        locked=false;
        Debug.Log("[ADL Session] Releasing script reload lock");
        EditorApplication.UnlockReloadAssemblies();
    }
}
