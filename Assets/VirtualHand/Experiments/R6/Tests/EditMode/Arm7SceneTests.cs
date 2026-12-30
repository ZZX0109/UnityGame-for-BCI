using System.IO;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;
using UnityEditor.SceneManagement;
public class Arm7SceneTests
{
    [Test] public void Standalone()
    {
        const string path="Assets/VirtualHand/Experiments/R6/Arm7Review.unity";
        if(File.Exists(path)){
            var original=EditorSceneManager.OpenScene(path,UnityEditor.SceneManagement.OpenSceneMode.Single);
            try{
                var root=System.Array.Find(original.GetRootGameObjects(),x=>x.GetComponent<Arm7Desk>());
                Assert.IsNotNull(root);
                string dst=Path.ChangeExtension(path,"prefab");
                if(!File.Exists(dst)&&System.Environment.GetEnvironmentVariable("ARM7_CREATE_SCENE")=="1")
                    UnityEditor.PrefabUtility.SaveAsPrefabAsset(root,dst);
                Assert.IsNotNull(UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(dst));
            }
            finally{EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);}
            return;
        }
        Assert.AreEqual("1",System.Environment.GetEnvironmentVariable("ARM7_CREATE_SCENE"));
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var obj=new GameObject("Arm7 - synthetic / software review");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(obj,scene);
        obj.AddComponent<Arm7Desk>();var cam=obj.AddComponent<Camera>();cam.cullingMask=0;cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=Color.black;
        Assert.True(EditorSceneManager.SaveScene(scene,path));
    }
}
