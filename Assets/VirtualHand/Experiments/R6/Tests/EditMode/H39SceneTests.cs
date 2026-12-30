using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand;

public class H39SceneTests
{
    [Test] public void PublishedArmsBindWithoutAdditionalProviders()
    {
        const string path="Assets/VirtualHand/Experiments/BareHandFreedom/BareHandDualArmsLab.unity";
        var scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
        try
        {
            var lab=Object.FindObjectOfType<BareHandFreedomLab>();
            Assert.IsNotNull(lab);Assert.AreEqual(1,Object.FindObjectsOfType<BareHandTrackingSource>().Length);
            int cam=Object.FindObjectsOfType<Camera>().Length,audio=Object.FindObjectsOfType<AudioListener>().Length;
            var go=new GameObject("B39 test observer");
            SceneManager.MoveGameObjectToScene(go,scene);
            var preview=go.AddComponent<H39XR>();preview.lab=lab;
            try
            {
                preview.Bind();
                foreach(var key in new[]{1,2,3,4,5,6,7,0})preview.Choose(key);
                Assert.AreEqual(cam,Object.FindObjectsOfType<Camera>().Length);
                Assert.AreEqual(audio,Object.FindObjectsOfType<AudioListener>().Length);
                Assert.AreEqual(1,Object.FindObjectsOfType<BareHandTrackingSource>().Length);
            }
            finally{preview.Release();}
        }
        finally{EditorSceneManager.CloseScene(scene,true);}
    }
}
