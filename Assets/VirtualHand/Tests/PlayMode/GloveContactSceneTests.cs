#if UNITY_EDITOR
using System;
using System.IO;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEditor.SceneManagement;
using UnityEngine.UI;
using Neuralife.VirtualHand.RehabGlove;

public class GloveContactSceneTests
{
    static void Click(string id)
    {
        var o=GameObject.Find(id);
        Assert.IsNotNull(o,id);
        ExecuteEvents.Execute(o,new PointerEventData(EventSystem.current),ExecuteEvents.pointerClickHandler);
    }
    static void Press(string id,bool value)
    {
        var obj=GameObject.Find(id);var e=new PointerEventData(EventSystem.current){pointerId=21};
        if(value) ExecuteEvents.Execute(obj,e,ExecuteEvents.pointerDownHandler);
        else ExecuteEvents.Execute(obj,e,ExecuteEvents.pointerUpHandler);
    }
    [UnityTest] public IEnumerator BilateralFixedContact()
    {
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/VirtualHand/Experiments/RehabGlove/NeuralifeRehabTrainingLab.unity",new LoadSceneParameters(LoadSceneMode.Single));
        yield return new WaitForSecondsRealtime(.35f);
        var h=UnityEngine.Object.FindObjectOfType<GloveHud>();
        int passes=0;
        for(int k=0;k<4;k++)
        {
            if(k%2==1)Click("Side");
            Click("Task"+(k<2?"0":"2"));Click("Contact");Click("Start");
            yield return new WaitForSecondsRealtime(.28f);
            var position=h.Stage.Center;
            Press("Thumb",true);yield return new WaitForSecondsRealtime(.85f);
            Debug.Log("THUMB "+k+" "+h.Stage.Contact+" mask="+h.Scoring.Support.Mask+" dent="+h.Stage.PeakMm);
            Assert.AreEqual(0,h.Stage.PeakMm);
            Assert.AreEqual(0,h.Count);
            Press("Thumb",false);yield return new WaitForSecondsRealtime(.65f);
            Click("Goal");
            Press("Hold",true);yield return new WaitForSecondsRealtime(1.95f);
            Debug.Log("FIXED "+k+" "+h.Current+" mask="+h.Scoring.Support.Mask+" min="+h.Stage.MinGap+
                " dent="+h.Stage.PeakMm+" "+string.Join(";",h.Stage.Pads.Select(p=>p.gap.ToString("F3")+" "+p.normal.ToString("F2"))));
            bool ok=h.Current==Phase.Release && h.Stage.PeakMm>0&&h.Stage.PeakMm<=1.1f;
            Assert.AreEqual(position,h.Stage.Center);
            Press("Hold",false);yield return new WaitForSecondsRealtime(.82f);
            Assert.AreEqual(0,h.Stage.PeakMm);
            if(h.Count==1 && ok)passes++;
            Click("End");
            Debug.Log($"END {k} count={h.Count} {h.Message}");
            using(var timeline=new Timeline(h.Folder,h.Stage))
            {
                timeline.Advance(60);
                Assert.IsTrue(timeline.Verified);Assert.IsTrue(timeline.GeometryVerified);
            }
            Click("Again");yield return null;
        }
        Assert.AreEqual(4,passes);
    }
}
#endif