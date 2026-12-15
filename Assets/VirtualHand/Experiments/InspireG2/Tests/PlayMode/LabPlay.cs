using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using System.Collections;
using System.Linq;
using System.IO;
using UnityEngine.SceneManagement;
namespace Neuralife.G2.Play
{
    public class LabPlay
    {
        const string Lab="Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity";
        IEnumerator Open()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(Lab,new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync("InspireG2Lab");
#endif
            yield return null;
        }
        [UnityTest] public IEnumerator Operate()
        {
            yield return Open();
            var l=Object.FindObjectOfType<InspireLab>();
            Assert.AreEqual(1,Object.FindObjectsOfType<Camera>().Length);
            Assert.AreEqual(32,l.stand.Cast<Transform>().Count(t=>t.name.StartsWith("Actual ")));
            l.Switch(Feed.Points);l.paused=true;l.Step();Assert.AreEqual(1,l.cursor);
            l.TogglePause();Assert.False(l.paused);l.TogglePause();Assert.True(l.paused);
            for(int i=0;i<45;i++)l.Advance();
            Assert.AreEqual("B",l.shown.target.algorithm);
            yield return null;
            l.LoadDB(1,true);l.paused=true;l.Advance();
            Assert.AreEqual("DB8_LEFT_MIRRORED",l.shown.input.source);
            l.Switch(Feed.OpenXR);yield return null;yield return null;
            Assert.False(l.shown.target.valid);
            l.Switch(Feed.Manual);Assert.IsFalse(l.paused);Assert.IsNull(l.shown);l.setup.fixture=Fixture.Foam;l.BeginLog();l.paused=true;
            var tip=l.stand.Find("Actual right_index_tip");var a=tip.position;
            bool start=false,release=false,both=false;
            for(int i=0;i<220;i++)
            {
                l.SetPinch(Mathf.Min(i/80f,(190-i)/60f));l.Advance();
                var f=l.shown.feedback;start|=f.zones[0].state=="start";release|=f.zones[0].state=="release";both|=f.bilateral;
                if(i==110){yield return null;Assert.Greater(Vector3.Distance(a,tip.position),.008f);}
            }
            l.StopLog();Assert.True(start&&release&&both);
            l.Switch(Feed.Original);l.paused=true;for(int i=0;i<120;i++)l.Advance();
            Assert.True(l.shown.feedback.bilateral);
            l.Switch(Feed.Recompute);l.paused=true;for(int i=0;i<120;i++)l.Advance();
            Assert.True(l.shown.feedback.bilateral);
            yield return Open();
            Assert.AreEqual(1,Object.FindObjectsOfType<InspireLab>().Length);
            Assert.AreEqual(1,Object.FindObjectsOfType<Camera>().Length);
        }
    }
}
