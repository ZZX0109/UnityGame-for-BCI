using UnityEngine;
using NUnit.Framework;
using UnityEditor;
using System.Linq;

namespace Neuralife.VirtualHand.RehabGlove
{
    public class WearableAssets
    {
        [TestCase(true)]
        [TestCase(false)]
        public void CompleteAndPassive(bool left)
        {
            var pair=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab"));
            try {
                var d=pair.GetComponentsInChildren<HandRigDriver>(true).Single(x=>x.IsMirrored==left);
                var body=GloveVisualBinder.Body(d);
                var w=d.transform;
                while(!w.name.ToLowerInvariant().Contains("wrist"))w=w.parent;
                var bind=GloveVisualBinder.Mount(d,w);
                Assert.That(bind,Is.Not.Null);
                Assert.AreSame(bind,GloveVisualBinder.Mount(d,w));
                Assert.AreSame(body,GloveVisualBinder.Body(d));
                var r=bind.GetComponent<SkinnedMeshRenderer>();
                Assert.IsFalse(r.enabled);
                Assert.IsTrue(r.bones.SequenceEqual(body.bones));
                Assert.AreEqual(w,r.rootBone);
                Assert.AreEqual(body.quality,r.quality);
                Assert.AreEqual(Vector3.one,bind.transform.localScale);
                Assert.AreEqual(3,bind.GetComponentsInChildren<Component>(true).Length);
                var m=r.sharedMesh;
                Assert.AreEqual(left?"AirWeave_L":"AirWeave_R",m.name);
                Assert.That(m.vertices.All(p=>float.IsFinite(p.sqrMagnitude)&&p.magnitude<.35f));
                Assert.That(m.boneWeights.All(x=>Mathf.Abs(x.weight0+x.weight1+x.weight2+x.weight3-1)<1e-4f));
                Assert.That(m.boneWeights.Any(x=>x.weight1>.1f));
                Assert.AreEqual(6,m.colors32.Select(x=>x.a).Distinct().Count());
                Assert.AreEqual(1,m.subMeshCount);
                Assert.AreEqual("Neuralife/Pneumatic textile",r.sharedMaterial.shader.name);
                Debug.Log($"{m.name} {m.vertexCount} vertices {m.triangles.Length/3} triangles {m.bindposeCount} bones");
            } finally { Object.DestroyImmediate(pair); }
        }
    }
}