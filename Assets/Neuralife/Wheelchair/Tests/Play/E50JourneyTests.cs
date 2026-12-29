using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public partial class IndoorTests
    {
        string evidence => System.Environment.GetEnvironmentVariable("NEURALIFE_CHAIR_REPORT");
        // Capture from a temporary camera, never steering or moving a body for the shot.
        void CapturePose(string name, Vector3 eye, Vector3 target, bool boxes=false, float fov=51)
        {
            if(string.IsNullOrEmpty(evidence) || SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)return;
            Directory.CreateDirectory(evidence);
            var cam = new GameObject("Review").AddComponent<Camera>();
            cam.enabled=false;
            cam.fieldOfView=fov;
            cam.nearClipPlane=.015f;
            cam.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(target-eye));
            var old=RenderTexture.active;
            var rt=RenderTexture.GetTemporary(1440,960,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default,4);
            var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            Material mat=null;
            bool wasTop=room.TopView;
            try
            {
                // The doorway camera is external even during a first-person grip.
                if(boxes) { room.TopView=true; room.SendMessage("LateUpdate"); }
                cam.targetTexture=rt;
                cam.Render();
                RenderTexture.active=rt;
                if(boxes)
                {
                    mat=new Material(Shader.Find("Hidden/Internal-Colored"));
                    mat.SetInt("_ZTest",(int)UnityEngine.Rendering.CompareFunction.Always);
                    mat.SetInt("_ZWrite",0);
                    GL.PushMatrix();GL.LoadOrtho();mat.SetPass(0);GL.Begin(GL.LINES);
                    GL.Color(new Color(.06f,.96f,.92f));
                    foreach(var t in room.Guard.Envelope)
                    {
                        Vector3 Corner(int i) {
                            var v=cam.WorldToViewportPoint(t.TransformPoint(new Vector3((i&1)-.5f,((i>>1)&1)-.5f,((i>>2)&1)-.5f)));
                            return new Vector3(v.x,v.y,0);
                        }
                        for(int i=0;i<8;i++)for(int j=1;j<8;j*=2)
                            if((i&j)==0){GL.Vertex(Corner(i));GL.Vertex(Corner(i|j));}
                    }
                    GL.End(); GL.PopMatrix();
                }
                tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(evidence,name+".png"),tex.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active=old;cam.targetTexture=null;
                RenderTexture.ReleaseTemporary(rt);
                if(mat) Object.Destroy(mat);
                Object.Destroy(tex);Object.Destroy(cam.gameObject);
                if(boxes) { room.TopView=wasTop; room.SendMessage("LateUpdate"); }
            }
        }

        void Side(string name)
        {
            room.SetPerspective(WheelchairIndoor.ViewMode.Rider);
            room.SendMessage("LateUpdate");
            CapturePose(name,new Vector3(.90f,1.23f,1.64f),new Vector3(0,.675f,.13f),false,53);
            room.SetPerspective(WheelchairIndoor.ViewMode.Driver);
            room.SendMessage("LateUpdate");
        }

        [UnityTest]
        public IEnumerator E50RiderChangesKeepGripAndEye()
        {
            yield return LoadE50();
            room.enabled=false;
            room.SendMessage("LateUpdate");
            var grip=room.Seating.grip.position;
            var eye=Camera.main.transform.position;
            var fixture=new InputTestFixture();
            fixture.Setup();
            try
            {
                InputSystem.AddDevice<Mouse>();
                var keys=InputSystem.AddDevice<Keyboard>();
                void Tap(Key key)
                {
                    InputSystem.Update();
                    InputState.Change(keys,new KeyboardState(key));
                    room.SendMessage("Update");
                    room.SendMessage("LateUpdate");
                    InputSystem.Update();
                    InputState.Change(keys,default(KeyboardState));
                    room.SendMessage("Update");
                    room.SendMessage("LateUpdate");
                }
                Tap(Key.H);
                Assert.IsTrue(axle.GetComponentsInChildren<Transform>().Any(t=>t.name.StartsWith("IrisRider")));
                Side("Iris");
                Tap(Key.J);
                Assert.IsTrue(axle.GetComponentsInChildren<SkinnedMeshRenderer>().Any(r=>r.name=="Form"));
                foreach(var view in new[]{WheelchairIndoor.ViewMode.Follow,WheelchairIndoor.ViewMode.Mechanism,
                    WheelchairIndoor.ViewMode.Rider,WheelchairIndoor.ViewMode.Driver})
                {
                    Tap(Key.V);
                    Assert.AreEqual(view,room.Perspective);
                    Assert.Less(Vector3.Distance(grip,room.Seating.grip.position),.0001f);
                }
                Assert.Less(Vector3.Distance(eye,Camera.main.transform.position),.0001f);
                Assert.IsFalse(room.Authorized);
            }
            finally { fixture.TearDown(); }
        }

        [UnityTest]
        public IEnumerator E50ThreeCupsAndWrongPadCorrection()
        {
            yield return LoadE50();
            yield return RunMultiPad(false,true);
            Assert.AreEqual(1,room.DeparturesAfterTable);
        }

        IEnumerator LoadE50()
        {
            Assert.IsFalse(room.profile.IsE50);
            Assert.IsTrue(room.SwitchVehicle());
            for(int i=0;room && i<240;i++)yield return null;
            room=Object.FindObjectOfType<WheelchairIndoor>();
            Assert.IsTrue(room && room.profile.IsE50);
            axle=room.Axle;
        }

        [UnityTest]
        public IEnumerator E50JourneyRegripAndReverse()
        {
            Side("Orbit");
            yield return LoadE50();
            Assert.IsTrue(room.TryGear(2));
            Assert.IsFalse(room.TryGear(0));
            Assert.IsTrue(room.TryGear(5));
            Side("E50");
            CapturePose("driver",Camera.main.transform.position,Camera.main.transform.position+Camera.main.transform.forward,false,82);
            PhysicalCarryAndRedrive("placed");
            Assert.AreEqual(1,room.TableEntries);
            Assert.AreEqual(1,room.RegripsAfterTable);
            Assert.AreEqual(1,room.DeparturesAfterTable);
            Assert.IsFalse(room.SwitchVehicle());
            Assert.IsFalse(room.TryGear(4));
            Assert.IsTrue(room.Authorized);
            StringAssert.Contains(",post_table_motion,",ReadLog("events.csv"));
            StringAssert.Contains("\"cup_placements\": 1",ReadLog("summary.json"));
            var folder=room.TrialFolder;
            string copy=Path.Combine(string.IsNullOrEmpty(evidence)?"BuildOutput/Wheelchair":evidence,
                "Trial",Path.GetFileName(folder));
            Directory.CreateDirectory(copy);
            foreach(string path in Directory.GetFiles(folder))
                File.WriteAllText(Path.Combine(copy,Path.GetFileName(path)),ReadLog(Path.GetFileName(path)));
            Assert.DoesNotThrow(()=>new TrialReplay(copy,room.profile,room.Task.Target,Time.fixedDeltaTime));
        }
    }
}
