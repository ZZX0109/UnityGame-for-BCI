#if UNITY_EDITOR
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using UnityEditor.SceneManagement;
using NUnit.Framework;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;
public class GloveExperienceTests
{
    const string Root="Assets/VirtualHand/Experiments/RehabGlove/";
    static void Click(string id)
    {
        var go=GameObject.Find(id);
        Assert.IsTrue(go.GetComponent<Button>().interactable);
        ExecuteEvents.Execute(go,new PointerEventData(EventSystem.current),ExecuteEvents.pointerClickHandler);
    }
    [UnityTest] public IEnumerator Entry()
    {
        foreach(string name in new[]{"NeuralifeGloveLab","NeuralifeHandAssessmentLab","NeuralifeRehabTrainingLab"})
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(Root+name+".unity",new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var h=Object.FindObjectOfType<GloveHud>();
            yield return new WaitForSecondsRealtime(.2f);
            Assert.AreEqual(0,Object.FindObjectOfType<GloveAssessmentController>().FramesObserved);
            Click("Start");yield return new WaitForSecondsRealtime(.2f);
            Assert.AreEqual(GloveHud.Page.Live,h.State);
            Assert.IsNull(GameObject.Find("Start"));
            var pad=GameObject.Find("Hold");
            ExecuteEvents.Execute(pad,new PointerEventData(EventSystem.current),ExecuteEvents.pointerDownHandler);
            yield return new WaitForSecondsRealtime(1.65f);
            Assert.AreEqual(Phase.Release,h.Current);
            ExecuteEvents.Execute(pad,new PointerEventData(EventSystem.current),ExecuteEvents.pointerUpHandler);
            yield return new WaitForSecondsRealtime(1.65f);
            Assert.AreEqual(1,h.Count);
            Click("Pause");
            var a=Object.FindObjectOfType<GloveAssessmentController>();
            int n=a.FramesObserved;
            yield return new WaitForSecondsRealtime(.2f);
            Assert.AreEqual(n,a.FramesObserved);
            Click("Pause");Click("Reset");Assert.AreEqual(0,h.Count);
        }
    }
    [UnityTest] public IEnumerator ReadOnlyContract()
    {
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode(Root+"NeuralifeGloveLab.unity",new LoadSceneParameters(LoadSceneMode.Single));
        yield return new WaitForSecondsRealtime(.3f);
        var h=Object.FindObjectOfType<GloveHud>();
        var input=new ReadOnlyGlove("test-only-decoded");
        h.UseReadOnly(input,"synthetic-"+System.Guid.NewGuid().ToString("N"));
        Click("Start");
        Assert.AreEqual(GloveHud.Page.Ready,h.State);
        input.Connect();
        long seq=0;
        IEnumerator Feed(float value,float duration)
        {
            double until=Time.unscaledTimeAsDouble+duration;
            do
            {
                var sample=GloveFrame.Neutral(SeatedHandSide.Right,Time.unscaledTimeAsDouble,
                    GloveProvenance.Measured,input.Name);
                sample.ReceivedS=sample.TimeS;
                sample.Sequence=++seq;
                System.Array.Fill(sample.Bend,value);
                Assert.IsTrue(input.Submit(sample));
                yield return null;
            }while(Time.unscaledTimeAsDouble<until);
        }
        Click("OpenFit");yield return Feed(.1f,1.1f);
        Click("CloseFit");yield return Feed(.88f,1.1f);
        Click("Start");Assert.AreEqual(GloveHud.Page.Live,h.State);
        yield return Feed(.1f,.3f);
        yield return Feed(.88f,.55f);
        Assert.AreEqual(Phase.Hold,h.Current);
        input.Disconnect();yield return null;yield return null;
        Assert.AreEqual(Phase.Open,h.Current);
        Assert.IsNull(h.runtime.Processed[1]);
        Assert.AreSame(input,h.runtime.DataSource);
        seq = 0; // A reconnect can restart the device counter.
        input.Connect();yield return Feed(.88f,1.4f);
        Assert.AreEqual(Phase.Open,h.Current);
        yield return Feed(.1f,.35f);
        yield return Feed(.88f,1.35f);
        yield return Feed(.1f,1.35f);
        Assert.AreEqual(1,h.Count);
        Click("End");
        using var replay=new Timeline(h.Folder);
        replay.Advance(60);
        Assert.AreEqual(1,replay.Session.Done);
        Assert.AreEqual(1,replay.Session.Interruptions);
    }
    [UnityTest] public IEnumerator MeshProbe()
    {
        yield return EditorSceneManager.LoadSceneAsyncInPlayMode(Root+"NeuralifeRehabTrainingLab.unity",new LoadSceneParameters(LoadSceneMode.Single));
        yield return new WaitForSecondsRealtime(.5f);
        var h=Object.FindObjectOfType<GloveHud>();
        var runtime=h.runtime;
        var camera=Object.FindObjectOfType<Camera>();
        var original=camera.transform.localToWorldMatrix;
        float fov=camera.fieldOfView;
        camera.transform.SetPositionAndRotation(new Vector3(0,.18f,-.45f),Quaternion.Euler(12,0,0));
        camera.fieldOfView=60;
        var previous=RenderTexture.active;
        var rt=RenderTexture.GetTemporary(1280,720,24);
        var capture=new Texture2D(1280,720,TextureFormat.RGB24,false);
        camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;
        capture.ReadPixels(new Rect(0,0,1280,720),0,0);capture.Apply();
        Directory.CreateDirectory("evidence/GLM-GLOVE-REHAB/FirstPass");
        File.WriteAllBytes("evidence/GLM-GLOVE-REHAB/FirstPass/after-same-camera.png",capture.EncodeToPNG());
        camera.targetTexture=null;RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt);Object.Destroy(capture);
        camera.transform.SetPositionAndRotation(original.GetColumn(3),original.rotation);
        camera.fieldOfView=fov;
        var target=Object.FindObjectOfType<Neuralife.VirtualHand.Interaction.Geometry.GraspGeometryTarget>();
        var mesh=new Mesh();
        float worst=0;
        foreach(var side in new[]{SeatedHandSide.Right,SeatedHandSide.Left})
        {
            if(side==SeatedHandSide.Left){Click("Side");Click("Task");Click("Task");}
            var hand=side==SeatedHandSide.Right?runtime.rightDriver:runtime.leftDriver;
            var skin=hand.GetComponentInChildren<SkinnedMeshRenderer>(true);
            for(int task=0;task<4;task++)
            {
                if(task!=0)Click("Task");
                if(task==1)continue;
                float min=100;
                int deepest=0;
                Vector3 where=Vector3.zero;
                for(int k=0;k<=20;k++)
                {
                    float x=k*.05f,y=task==2?0:x;
                    runtime.Display(new GloveFrame{Hand=side,Bend=new[]{x,x,y,y,y}});
                    h.Stage.Draw(new[]{x,x,y,y,y});
                    skin.BakeMesh(mesh,true);
                    float nearest=float.PositiveInfinity;
                    foreach(var v in mesh.vertices)
                    {
                        var p=skin.transform.TransformPoint(v);
                        if(!target.TryProject(p,out var hit))Assert.Fail("Missing training surface");
                        nearest=Mathf.Min(nearest,hit.SignedDistanceM);
                        if(hit.SignedDistanceM<min)
                        {
                            min=hit.SignedDistanceM;deepest=k;
                            where=hand.transform.parent.InverseTransformPoint(p)*1000;
                        }
                    }
                    if(task==0 && k==0)
                    {
                        Debug.Log($"FOAM open {side} {nearest*1000:F3} mm");
                        Assert.That(nearest,Is.InRange(-.0005f,.001f),"resting ball must be supported by the palm");
                    }
                }
                Debug.Log($"SKIN {side} {(Exercise)task} min_mm={min*1000:F3} k={deepest} at={where}");
                worst=Mathf.Min(min,worst);
            }
        }
        Object.Destroy(mesh);
        Assert.GreaterOrEqual(worst,-.0005f,"mesh must stay outside within 0.5 mm sampling tolerance");
    }
}
#endif
