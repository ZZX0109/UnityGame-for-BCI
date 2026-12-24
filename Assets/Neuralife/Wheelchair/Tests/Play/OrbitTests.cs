#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.Wheelchair.Tests
{
    public sealed class OrbitTests
    {
        [Test]
        public void IndependentAxlesAndFootSupports()
        {
            var origin=new GameObject("Rig test");
            try
            {
                var p=new WheelchairProfile();
                var driver=new SeatedDriver(origin.transform,p);
                var rig=driver.Rig;
                Assert.That(rig.seat.position.y,Is.EqualTo(p.seatHeight).Within(.0001));
                Assert.That(rig.eye.position.y,Is.EqualTo(p.eyeHeight).Within(.0001));
                Assert.That(Vector3.Distance(rig.drives[0].position,rig.drives[1].position),Is.EqualTo(p.track).Within(.0001));
                Assert.That(rig.drives[0].position.y,Is.EqualTo(p.radius).Within(.0001));
                var left=rig.drives[0].rotation; var right=rig.drives[1].rotation;
                var caster=rig.swivels[0].rotation; var roll=rig.rollers[0].localRotation;
                driver.Roll(new Vector2(.4f,0));
                Assert.That(Quaternion.Angle(left,rig.drives[0].rotation),Is.EqualTo(.4f*Mathf.Rad2Deg).Within(.01));
                Assert.Less(Quaternion.Angle(right,rig.drives[1].rotation),.01);
                Assert.Greater(Quaternion.Angle(caster,rig.swivels[0].rotation),5);
                Assert.Greater(Quaternion.Angle(roll,rig.rollers[0].localRotation),5);
                driver.Steer(Vector2.right);
                var shaft=rig.handle.Find("Stem");
                Assert.Less(Vector3.Distance(shaft.position,rig.controller.position),.0001f);
                Assert.That(rig.handle.position.x-rig.controller.position.x,Is.EqualTo(.007f).Within(.0001));
                Assert.Greater(Quaternion.Angle(shaft.rotation,rig.handle.rotation),4);
                var h=rig.soles[1].position;
                rig.TiltPlate(0,10);
                Assert.Greater(rig.soles[0].position.y,h.y+.01f);
                Assert.AreEqual(h,rig.soles[1].position);
                rig.TiltPlate(0,0);
                Assert.That(rig.soles[0].position.y,Is.EqualTo(h.y).Within(.0001));
            }
            finally { Object.DestroyImmediate(origin); }
        }

        [UnityTest]
        public IEnumerator FitAndCompare()
        {
            yield return SceneManager.LoadSceneAsync("WheelchairIndoor");
            yield return null;
            var room=Object.FindObjectOfType<WheelchairIndoor>();
            var rig=room.Seating;
            var camera=Camera.main;
            var levels=rig.GetComponent<LODGroup>();
            Assert.AreEqual(2,levels.lodCount);
            foreach (var level in levels.GetLODs())
            {
                Assert.AreEqual(1,level.renderers.Select(m=>m.sharedMaterial).Distinct().Count());
                var bounds=level.renderers[0].bounds;
                foreach (var m in level.renderers) bounds.Encapsulate(m.bounds);
                Debug.Log("[Orbit] size "+bounds.size.ToString("F4")+" min "+bounds.min.ToString("F4")+" max "+bounds.max.ToString("F4"));
                Assert.LessOrEqual(bounds.size.x,room.profile.width+.001f);
                Assert.LessOrEqual(bounds.size.z,room.profile.length+.001f);
                Assert.That(bounds.min.y,Is.EqualTo(0).Within(.001));
            }
            foreach(var t in rig.rollers)
                Assert.IsTrue(room.Guard.Envelope.Any(b=>b.name.ToLower().Contains("caster") &&
                    new Bounds(b.position,b.localScale).Contains(t.position)));
            room.SetPerspective(WheelchairIndoor.ViewMode.Follow);
            yield return null;
            Assert.Less(room.Axle.InverseTransformPoint(camera.transform.position).z,0);
            room.SetPerspective(WheelchairIndoor.ViewMode.Mechanism);
            yield return null;
            Assert.Greater(room.Axle.InverseTransformPoint(camera.transform.position).z,0);
            room.SetPerspective(WheelchairIndoor.ViewMode.Driver);
            yield return null;
            Assert.Less(Vector3.Distance(camera.transform.position,rig.eye.position),.001);
            room.enabled=false;
            const string dir="BuildOutput/Wheelchair/";
            if(!Directory.Exists(dir)) yield break;
            foreach(var hand in room.Axle.GetComponentsInChildren<Renderer>())
                if(!hand.transform.IsChildOf(rig.transform)) hand.enabled=false;
            var old=Object.Instantiate(Resources.Load<GameObject>("RehabChair"),room.Axle,false);
            old.transform.localRotation=Quaternion.Euler(0,180,0)*old.transform.localRotation;
            camera.fieldOfView=44;
            camera.transform.position=new Vector3(1.16f,1.12f,1.59f);
            camera.transform.LookAt(new Vector3(0,.53f,.11f));
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.82f,.86f,.89f);
            foreach(var renderer in room.GetComponentsInChildren<Renderer>())
                if(!renderer.transform.IsChildOf(room.Axle)) renderer.enabled=false;
            void Save(string name)
            {
                var target=RenderTexture.GetTemporary(1100,1150,24);
                var original=RenderTexture.active;
                camera.targetTexture=target;camera.Render();RenderTexture.active=target;
                var rgb=new Texture2D(1100,1150,TextureFormat.RGB24,false);
                rgb.ReadPixels(new Rect(0,0,1100,1150),0,0);
                File.WriteAllBytes(dir+name+".png",rgb.EncodeToPNG());
                RenderTexture.active=original; camera.targetTexture=null;
                RenderTexture.ReleaseTemporary(target); Object.Destroy(rgb);
            }
            rig.gameObject.SetActive(false);Save("baseline");
            old.SetActive(false);rig.gameObject.SetActive(true);levels.ForceLOD(0);Save("orbit");
            levels.ForceLOD(1);Save("far");levels.ForceLOD(0);
            camera.transform.position=new Vector3(-1.15f,1.22f,-1.48f);
            camera.transform.LookAt(new Vector3(0,.55f,.08f));Save("rear");
        }
    }
}
#endif
