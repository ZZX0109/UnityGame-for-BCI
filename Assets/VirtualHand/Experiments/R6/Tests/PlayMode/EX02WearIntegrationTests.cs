#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Reflection;
using Neuralife.Integration;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.R6.Tests
{
    public sealed class EX02WearIntegrationTests
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        static FieldInfo Field(object instance, string name)
        {
            var info = instance.GetType().GetField(name, Private);
            Assert.NotNull(info, instance.GetType().Name + "." + name);
            return info;
        }

        static T Read<T>(object instance, string name) => (T)Field(instance,name).GetValue(instance);
        static BPractice Practice(DualPanel panel) => Read<BPractice>(panel,"practice");
        static BWearPanel Wear(BPractice p) => Read<BWearPanel>(p,"wearable");
        static BWearPreview Preview(BWearPanel ui) => Read<BWearPreview>(ui,"preview");

        static void SetWear(BPractice p, bool enabled)
        {
            var method = typeof(BPractice).GetMethod("SetWear",Private,null,new[]{typeof(bool)},null);
            Assert.NotNull(method,"EX02 must use the same preview gate as the desk");
            method.Invoke(p,new object[]{enabled});
        }

        static int Difference(Color32 a, Color32 b) =>
            Mathf.Abs(a.r-b.r)+Mathf.Abs(a.g-b.g)+Mathf.Abs(a.b-b.b);

        // Resolve the actual private preview, even in batch mode. No second camera, fake scene
        // or WaitForEndOfFrame. Screenshots are optional, but checking pixels is mandatory.
        static Color32[] Capture(BWearPreview view, int mode, bool seated, string name)
        {
            var before = view.BoneState();
            view.Render(mode,seated);
            CollectionAssert.AreEqual(before,view.BoneState(),name+" moved a replicated bone");
            var source = view.Image;
            Assert.IsTrue(source && source.IsCreated(),name);
            var prior = RenderTexture.active;
            var resolved = RenderTexture.GetTemporary(source.width,source.height,0,RenderTextureFormat.ARGB32);
            var image = new Texture2D(source.width,source.height,TextureFormat.RGB24,false);
            try
            {
                Graphics.Blit(source,resolved);
                RenderTexture.active=resolved;
                image.ReadPixels(new Rect(0,0,source.width,source.height),0,0);
                image.Apply(false);
                string output=System.Environment.GetEnvironmentVariable("NL_HAND_OUTPUT");
                if(!string.IsNullOrEmpty(output))
                {
                    var folder=Path.Combine(output,"R6","EX02");
                    Directory.CreateDirectory(folder);
                    using(var file=new FileStream(Path.Combine(folder,name+".png"),FileMode.CreateNew))
                    {
                        var png=image.EncodeToPNG();
                        file.Write(png,0,png.Length);
                    }
                }
                var pixels=image.GetPixels32();
                int visible=0;
                foreach(var pixel in pixels)
                    if(Difference(pixel,pixels[0])>40)visible++;
                Assert.Greater(visible,3000,name+" is empty or nearly uniform");
                return pixels;
            }
            finally
            {
                RenderTexture.active=prior;
                RenderTexture.ReleaseTemporary(resolved);
                Object.Destroy(image);
            }
        }

        static void Distinct(Color32[] a, Color32[] b, string message)
        {
            Assert.AreEqual(a.Length,b.Length);
            int changed=0;
            for(int i=0;i<a.Length;i++)if(Difference(a[i],b[i])>40)changed++;
            Assert.Greater(changed,a.Length/500,message);
        }

        [UnityTest]
        public IEnumerator InstalledPreviewRendersTheActualRightArmAndBrace()
        {
            var go=new GameObject("EX02 private camera test");
            var desk=go.AddComponent<UnifiedDesk>();
            try
            {
                desk.OpenDual(1);
                var p=Practice(desk.Panel);
                SetWear(p,true);
                var ui=Wear(p);
                Assert.IsTrue(ui);
                var view=Preview(ui);
                var root=Read<GameObject>(view,"root");
                var camera=Read<Camera>(view,"camera");
                Assert.IsTrue(root && root.activeInHierarchy);
                Assert.IsTrue(camera && !camera.enabled && camera.transform.IsChildOf(root.transform));
                Assert.AreSame(view.Image,camera.targetTexture);
                Assert.AreEqual(1<<BWearPreview.Layer,camera.cullingMask);
                Assert.AreEqual(0,root.GetComponentsInChildren<Collider>(true).Length);
                Assert.AreEqual(0,root.GetComponentsInChildren<Rigidbody>(true).Length);
                var skins=root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Assert.AreEqual(2,skins.Length,"Expect the hand and forearm on the private rig");
                foreach(var skin in skins)
                {
                    Assert.IsTrue(skin.sharedMesh && skin.sharedMesh.vertexCount>1000);
                    Assert.AreEqual(BWearPreview.Layer,skin.gameObject.layer);
                    Assert.IsTrue(skin.sharedMaterial && skin.sharedMaterial.shader.isSupported);
                }
                yield return null;
                Assert.AreSame(ui,Wear(p));
                var snapshot=JsonUtility.ToJson(desk.Panel.State);
                view.Sample(0);
                var bare=Capture(view,0,false,"Open-Bare");
                var open=Capture(view,1,false,"Open-Brace");
                var links=Capture(view,2,false,"Open-Mechanism");
                Distinct(bare,open,"Brace missing from the composite");
                Distinct(links,open,"Mechanism mode still contains the hand");
                view.Sample(1);
                Capture(view,1,false,"Turn-Brace");
                view.Sample(2);
                Capture(view,1,false,"Index-Brace");
                view.Sample(3);
                var grip=Capture(view,1,false,"Grip-Brace");
                var seated=Capture(view,1,true,"Grip-Seated");
                Distinct(open,grip,"Open and grip did not move");
                Distinct(grip,seated,"Seated view did not switch");
                view.Sample(4);
                var release=Capture(view,1,false,"Release-Brace");
                Distinct(grip,release,"Opening did not release the displayed grip");
                foreach(var r in root.GetComponentsInChildren<Renderer>(true))
                    Assert.IsFalse(r.enabled,"An EX02 renderer leaked into the scene camera");
                Assert.AreEqual(snapshot,JsonUtility.ToJson(desk.Panel.State),"Display changed desk input or score");
            }
            finally
            {
                desk.ReturnHome();
                Object.Destroy(go);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator FocusStopRestartAndReturnDisposeBothIndependentRoots()
        {
            var go=new GameObject("EX02 lifecycle test");
            var desk=go.AddComponent<UnifiedDesk>();
            try
            {
                desk.OpenDual(1);
                var owner=desk.Panel;
                var p=Practice(owner);
                SetWear(p,true);
                var first=Wear(p);
                Assert.IsTrue(first);
                var preview=Preview(first);
                var root=Read<GameObject>(preview,"root");
                var image=preview.Image;
                SetWear(p,true);
                Assert.AreSame(first,Wear(p),"Repeated enable created another viewport");
                go.SendMessage("OnApplicationFocus",false,SendMessageOptions.RequireReceiver);
                Assert.IsTrue(owner.State.stopped);
                Assert.IsNull(Wear(p));
                Assert.IsFalse(root.activeSelf);
                Assert.IsFalse(image.IsCreated());
                owner.Stop();
                SetWear(p,false);
                SetWear(p,true);
                Assert.IsNull(Wear(p),"A stopped session reopened the display");
                yield return null;
                yield return null;
                Assert.IsFalse(first || root || image,"Deferred destruction left a stale panel, root or texture");
                desk.OpenDual(1);
                Assert.AreNotEqual(owner.State.session,desk.Panel.State.session);
                var fresh=Practice(desk.Panel);
                SetWear(fresh,true);
                var second=Wear(fresh);
                Assert.IsTrue(second);
                var next=Read<GameObject>(Preview(second),"root");
                desk.OpenDual(1);
                Assert.IsNull(Wear(fresh));
                yield return null;
                Assert.IsFalse(second || next,"Reopen kept the previous private arm");
                var last=Practice(desk.Panel);
                SetWear(last,true);
                var finalPanel=Wear(last);
                Assert.IsTrue(finalPanel);
                var finalRoot=Read<GameObject>(Preview(finalPanel),"root");
                desk.ReturnHome();
                Assert.IsNull(Wear(last));
                yield return null;
                Assert.IsFalse(finalPanel || finalRoot,"Returning home retained the preview");
            }
            finally
            {
                desk.ReturnHome();
                Object.Destroy(go);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator OnlyAnAvailableRightSideCanShowTheReplica()
        {
            var owner=new DualPanel(1,"EX02-test");
            var p=Practice(owner);
            var fit=Read<BFit>(p,"fit");
            var other=new DualPanel(0,"EX01-test");
            try
            {
                SetWear(Practice(other),true);
                Assert.IsNull(Wear(Practice(other)),"EX01 must not start the EX02 camera");
                owner.State.side=1;
                fit.side=0;
                SetWear(p,true);
                Assert.IsNull(Wear(p),"Main panel selected left");
                typeof(BPractice).GetProperty("Visible").SetValue(p,true);
                SetWear(p,true);
                Assert.IsTrue(Wear(p),"The specialist panel must follow the fitting side");
                owner.State.missing=true;
                SetWear(p,true);
                Assert.IsNull(Wear(p),"Missing input retained the previous pose");
                owner.State.missing=false;
                Field(p,"glove").SetValue(p,true);
                Field(p,"mirror").SetValue(p,true);
                SetWear(p,true);
                Assert.IsNull(Wear(p),"A mirrored right fit selects the unsupported left side");
                fit.side=1;
                SetWear(p,true);
                Assert.IsTrue(Wear(p),"A mirrored left fit must select the right side");
                Assert.AreEqual(1,fit.side,"Preview changed the original fit");
                Field(p,"drop").SetValue(p,true);
                SetWear(p,true);
                Assert.IsNull(Wear(p),"An incomplete glove sample retained the right hand");
                Field(p,"drop").SetValue(p,false);
                Field(p,"mirror").SetValue(p,false);
                SetWear(p,true);
                Assert.IsNull(Wear(p),"Unmirrored fit still represents the left side");
                fit.side=0;
                SetWear(p,true);
                Assert.IsTrue(Wear(p));
                SetWear(p,false);
                SetWear(p,false);
                Assert.IsNull(Wear(p));
            }
            finally { owner.Stop(); other.Stop(); }
            yield return null;
        }
    }
}
#endif
