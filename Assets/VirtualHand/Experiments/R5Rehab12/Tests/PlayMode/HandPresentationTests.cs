#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.Rehab.Tests
{
    public sealed class HandPresentationTests
    {
        const BindingFlags Members = BindingFlags.NonPublic | BindingFlags.Instance;

        static Color32[] Read(RenderTexture source, string name)
        {
            var previous = RenderTexture.active;
            var image = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = source;
                image.ReadPixels(new Rect(0,0,source.width,source.height),0,0);
                image.Apply();
                var folder = System.Environment.GetEnvironmentVariable("NL_HAND_OUTPUT");
                if (!string.IsNullOrEmpty(folder))
                {
                    var dir = Directory.CreateDirectory(Path.Combine(folder, "R5"));
                    using var output = new FileStream(Path.Combine(dir.FullName, name+".png"), FileMode.CreateNew);
                    var data = image.EncodeToPNG();
                    output.Write(data,0,data.Length);
                }
                var pixels = image.GetPixels32();
                int skin = 0, pink = 0, white = 0;
                foreach (var pixel in pixels)
                {
                    if (pixel.a > 128 && pixel.r > 40 && pixel.g > 20) skin++;
                    if (pixel.a > 128 && pixel.r >= 245 && pixel.g >= 245 && pixel.b >= 245) white++;
                    if (pixel.r > 220 && pixel.b > 220 && pixel.g < 40) pink++;
                }
                Assert.Greater(skin, 1800, name+" empty skin");
                Assert.Less(white, skin / 10, name+" clipped highlights");
                Assert.Less(pink, 40, name+" unsupported shader");
                return pixels;
            }
            finally { RenderTexture.active = previous; Object.Destroy(image); }
        }

        [UnityTest]
        public IEnumerator PortraitKeepsItsSkinUnderForeignDeskLight()
        {
            var go = new GameObject("R5 portrait isolation");
            var foreign = new GameObject("Unrelated desk light");
            var lamp = foreign.AddComponent<Light>();
            lamp.enabled = false;
            lamp.type = LightType.Directional;
            lamp.intensity = 3f;
            lamp.cullingMask = ~0;
            lamp.transform.rotation = Quaternion.Euler(26f, -28f, 0f);
            var view = go.AddComponent<RehabView>();
            view.module = "M02";
            view.SaveReports = false;
            try
            {
                yield return null;
                var type = typeof(RehabView);
                var canvas = (Canvas)type.GetField("canvas", Members).GetValue(view);
                var begin = type.GetMethod("BeginHands", Members);
                var render = type.GetMethod("RenderHand", Members);
                Color32[] Snapshot(string tag)
                {
                    canvas.Items.Clear();
                    begin.Invoke(view, new object[] {true});
                    view.Current.Draw(canvas);
                    foreach (var mark in canvas.Items)
                    {
                        if (mark.Type != "hand") continue;
                        var target = (RenderTexture)render.Invoke(view, new object[]{mark});
                        var pixels = Read(target, tag);
                        // Force a fresh draw on the next call despite the same controls.
                        target.Release();
                        return pixels;
                    }
                    Assert.Fail("Expected M02 hand");
                    return null;
                }
                var normal = Snapshot("M02-local");
                lamp.enabled = true;
                var bright = Snapshot("M02-foreign");
                Assert.IsTrue(lamp.enabled);
                Assert.AreEqual(~0, lamp.cullingMask);
                Assert.AreEqual(3f, lamp.intensity);
                Assert.AreEqual(normal.Length, bright.Length);
                for (int i = 0; i < normal.Length; i++)
                    if (!normal[i].Equals(bright[i])) Assert.Fail("Changed portrait pixel "+i);
            }
            finally
            {
                lamp.enabled = false;
                Object.Destroy(foreign);
                Object.Destroy(go);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator ActualSkinsRespectVisibilityAndLeaveReportsAlone()
        {
            var go = new GameObject("R5 hand presentation test");
            var view = go.AddComponent<RehabView>();
            view.module = "M02";
            view.SaveReports = false;
            yield return null;
            var type = typeof(RehabView);
            var canvas = (Canvas)type.GetField("canvas", Members).GetValue(view);
            var begin = type.GetMethod("BeginHands", Members);
            var render = type.GetMethod("RenderHand", Members);
            RenderTexture last = null;
            Color32[] Check(string tag, int expected)
            {
                var before = view.Current.Json("render",1);
                canvas.Items.Clear();
                begin.Invoke(view, new object[] {true});
                view.Current.Draw(canvas);
                int count = 0;
                Color32[] pixels = null;
                foreach(var mark in canvas.Items)
                {
                    if(mark.Type!="hand")continue;
                    last = (RenderTexture)render.Invoke(view, new object[]{mark});
                    Assert.IsTrue(last && last.IsCreated(), tag);
                    pixels = Read(last, tag+"-"+count++);
                }
                Assert.AreEqual(expected,count,tag);
                Assert.AreEqual(before,view.Current.Json("render",1),tag);
                return pixels;
            }
            try
            {
                var opened = Check("M02-open",3);
                foreach(var key in new[]{"left","mirror","open","roll","reach","close"})view.Send(key);
                var closed = Check("M02-closed",3);
                int different = 0;
                for(int i=0;i<opened.Length;i++)if(opened[i].a!=closed[i].a)different++;
                Assert.Greater(different,800);
                view.Send("loss");
                Check("M02-loss",0);
                view.module="M05";view.ResetTrial();
                Check("M05-ready",0);
                view.Send("mirror");view.Send("show");
                Check("M05-reference",1);
                view.Send("hide");Check("M05-hide",0);
                view.module="M11";view.ResetTrial();
                Check("M11-human",1);
                view.Send("gripper");Check("M11-gripper",0);
                view.module="M12";view.ResetTrial();
                Check("M12-visible",1);
                view.Send("imagine");Check("M12-imagine",0);
                view.enabled=false;
                Assert.IsTrue(!last || !last.IsCreated());
            }
            finally { Object.Destroy(go); }
            yield return null;
        }
    }
}
#endif
