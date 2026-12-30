using System;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Editor;
public static class H39Build
{
    public const string Candidate="Assets/B39Preview.unity";
    public static void Android()
    {
        var scene=EditorSceneManager.OpenScene(BareHandFreedomLabBuilder.DualArmsScenePath);
        var lab=UnityEngine.Object.FindObjectOfType<BareHandFreedomLab>();
        if(!lab||!lab.dualArms||!lab.source||Camera.main==null||
           UnityEngine.Object.FindObjectsOfType<BareHandTrackingSource>().Length!=1)
            throw new InvalidOperationException("Dual arms source or primary camera");
        if(AssetDatabase.LoadAssetAtPath<SceneAsset>(Candidate))throw new InvalidOperationException("Build in a fresh clone");
        var host=new GameObject("Hand39 visual observer").AddComponent<H39XR>();
        host.lab=lab;
        if(!EditorSceneManager.SaveScene(scene,Candidate,true))throw new InvalidOperationException(Candidate);
        PlayerSettings.Android.bundleVersionCode=39;PlayerSettings.bundleVersion="0.3.9";
        BareHandFreedomLabBuilder.BuildPicoScene(Candidate,"com.neuralife.hand39.preview","Neuralife Hand39","Hand39.apk");
    }
}
