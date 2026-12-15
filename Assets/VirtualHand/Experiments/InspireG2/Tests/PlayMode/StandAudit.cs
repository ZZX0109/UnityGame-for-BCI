using NUnit.Framework;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
namespace Neuralife.G2.Play
{
    public class StandAudit
    {
        [UnityTest]public IEnumerator HeadsetPlacement()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity",new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return null;
            var l=Object.FindObjectOfType<InspireLab>();l.Switch(Feed.Manual);l.setup.fixture=Fixture.Foam;
            l.stand.position=new Vector3(0,-.15f,.66f);
            yield return null;yield return null;
            var baseLink=l.stand.Find("Actual right_hand_base");
            Assert.Less(Vector3.Distance(baseLink.position,l.stand.position),.000001f);
            var foam=l.stand.Find("Cube");
            Assert.Less(Vector3.Distance(foam.position,new Vector3(.036f,.002f,.55f)),.00001f);
            l.stand.rotation=Quaternion.Euler(20,33,15);l.stand.localScale=new Vector3(2,.9f,1.2f);
            yield return null;
            Assert.Less(Vector3.Distance(foam.position,l.stand.TransformPoint(new Vector3(.036f,.152f,-.11f))),.00001f);
            l.paused=true;
            var frozen=l.shown;
            l.setup.fixture=Fixture.Air;l.setup.thickness=.037f;
            yield return null;yield return null;
            Assert.AreSame(frozen,l.shown);
            Assert.True(foam.gameObject.activeSelf);
            Assert.AreEqual(.026f,foam.localScale.z,1e-6);
            l.Step();yield return null;yield return null;
            Assert.False(foam.gameObject.activeSelf);
            Assert.AreEqual(Fixture.Foam,frozen.setup.fixture);
        }

        [UnityTest]public IEnumerator TrialButtonsAndRelease()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity",new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return null;
            var l=Object.FindObjectOfType<InspireLab>();
            foreach(var action in new[]{"Edge","Pinch","Tripod","Wrap"})
            {
                l.Switch(Feed.Manual);l.paused=true;
                l.Trial(action=="Edge"?"Approach":action=="Wrap"?"Open":"Start");
                for(int i=0;i<36;i++)l.Step();
                l.Trial(action);
                for(int i=0;i<64;i++)l.Step();
                yield return null;
                var f=l.shown.feedback;
                Assert.True(f.valid&&f.supported);
                if(action=="Edge")Assert.AreEqual(.001603f,f.contacts[1].gap,.00001);
                if(action=="Pinch")Assert.True(f.bilateral&&!f.tripod);
                if(action=="Tripod")Assert.True(f.tripod);
                if(action=="Wrap")Assert.True(f.wrapContact);
                l.Trial("Release");
                for(int i=0;i<48;i++)l.Step();
                f=l.shown.feedback;
                Assert.False(f.bilateral||f.tripod||f.wrapContact);
                Assert.False(System.Array.Exists(f.contacts,c=>c.finger<5&&c.touching)),action+" still touching");
                Assert.True(f.arrived,action+" did not return to neutral");
            }
        }

        [UnityTest]public IEnumerator ExplicitOfflineHeadsetRecording()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity",new LoadSceneParameters(LoadSceneMode.Single));
#endif
            yield return null;
            var l=Object.FindObjectOfType<InspireLab>();l.Switch(Feed.OpenXR);
            Assert.False(l.RecordingActive);l.HeadCommand(1);Assert.False(l.RecordingActive);
            l.HeadCommand(0);Assert.True(l.Armed);Assert.False(l.RecordingActive);
            l.HeadCommand(1);Assert.True(l.RecordingActive);
            var path=l.inputPath;
            try
            {
                l.HeadCommand(2);Assert.AreEqual(Fixture.Foam,l.setup.fixture);
                yield return null;yield return null;
                l.HeadCommand(0);Assert.False(l.RecordingActive);
                var rows=Recording.Load(path,l.model);
                Assert.Greater(rows.Length,0);
                Assert.False(rows[0].target.valid);
                Assert.AreEqual("OPENXR_RIGHT",rows[0].input.source);
                l.HeadCommand(2);Assert.AreEqual(Fixture.Air,l.setup.fixture);
            }
            finally{l.StopLog();System.IO.File.Delete(path);}
        }
    }
}
