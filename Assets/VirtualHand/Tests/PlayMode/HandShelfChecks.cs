#if UNITY_EDITOR
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;
using UnityEngine.TestTools;
using NUnit.Framework;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
public class HandShelfChecks {
    [UnityTest,Timeout(300000)] public IEnumerator Routes(){
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode(HandTaskShelf.Desk,new LoadSceneParameters(LoadSceneMode.Single));
        yield return null;
        var shelf=new GameObject().AddComponent<HandTaskShelf>();
        try {
        string errors="";
        foreach(var item in HandTaskShelf.Items){
            Debug.Log("[Route] "+item.action);
            shelf.Choose(item.action);
            while(shelf.Loading)yield return null;
            yield return null;
            if(item.path==HandTaskShelf.Desk){
                var lab=Object.FindObjectOfType<PhysicalGraspLabDriver>();
                if(!lab||lab.ManualMode==item.action.EndsWith("Demo")||lab.autoRun)errors+="mode "+item.action+"; ";
                if(item.group==1&&!Object.FindObjectOfType<FunctionalAssessment>().Open)errors+="assessment closed; ";
            }
            if(shelf.Error!=""||shelf.Current!=item.action||SceneManager.GetActiveScene().path!=item.path)errors+=item.action+":"+shelf.Error+"; ";
        }
        shelf.Choose("BlueLeft");while(shelf.Loading)yield return null;
        Assert.AreEqual("BlueLeft",shelf.Current);
        shelf.Choose("NoSuchRoute");
        Assert.AreEqual("BlueLeft",shelf.Current);
        Assert.IsNotEmpty(shelf.Error);
        Assert.IsEmpty(errors);
        } finally { if (shelf) Object.Destroy(shelf.gameObject); }
    }
}
#endif