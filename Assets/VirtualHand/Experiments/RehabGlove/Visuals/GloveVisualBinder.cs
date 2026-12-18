using UnityEngine;
using System;
using System.Linq;

namespace Neuralife.VirtualHand.RehabGlove
{
    public enum GloveView { Bare, Worn, Diagnostic }

    [DisallowMultipleComponent,RequireComponent(typeof(SkinnedMeshRenderer))]
    public sealed class GloveVisualBinder : MonoBehaviour
    {
        [HideInInspector] public string[] boneNames;
        SkinnedMeshRenderer garment;
        MaterialPropertyBlock properties;
        static readonly int Mode=Shader.PropertyToID("_View");
        static readonly int[] Zones=Enumerable.Range(0,5).Select(i=>Shader.PropertyToID("_Digit"+i)).ToArray();
        public static string Key(HandRigDriver driver)=>driver.IsMirrored?"AirWeave_L":"AirWeave_R";
        public static SkinnedMeshRenderer Body(HandRigDriver driver)
        {
            return driver.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(r=>r.sharedMesh && !r.GetComponent<GloveVisualBinder>() &&
                    r.sharedMesh.name.StartsWith("Elena palms",StringComparison.Ordinal));
        }
        public static GloveVisualBinder Mount(HandRigDriver driver,Transform wrist)
        {
            string key=Key(driver);
            var existing=wrist.GetComponentInChildren<GloveVisualBinder>(true);
            if(existing)return existing;
            var skin=Body(driver);
            var prefab=Resources.Load<GloveVisualBinder>(key);
            GloveVisualBinder Fail(string reason){
                Debug.LogError(key+" · 裸手显示 · "+reason,wrist);
                return null;
            }
            if(!skin||!skin.rootBone)return Fail("Elena skin/rootBone");
            if(!prefab)return Fail("Missing prefab");
            var model=prefab.GetComponent<SkinnedMeshRenderer>();
            if(!model||!model.sharedMesh||!model.sharedMaterial||prefab.boneNames==null||model.sharedMesh.bindposeCount!=prefab.boneNames.Length)return Fail("Mesh/material/bindposes");
            var bones=skin.bones;
            if(bones.Length!=prefab.boneNames.Length)return Fail("Bone count "+bones.Length);
            for(int j=0;j<bones.Length;j++)if(!bones[j]||bones[j].name!=prefab.boneNames[j])return Fail("Missing bone "+prefab.boneNames[j]);
            var instance=Instantiate(prefab,wrist,false);
            instance.properties=new MaterialPropertyBlock();
            var r=instance.garment=instance.GetComponent<SkinnedMeshRenderer>();
            // The bindposes and bounds are in wrist space. Elena's internal left root reflects X.
            r.bones=bones;r.rootBone=wrist;r.quality=skin.quality;r.enabled=false;
            return instance;
        }
        // Sensor state only changes shader constants. No drivers, contacts or private material copies.
        public static string Diagnostics(int side,float[] bend,int valid,int support)
        {
            string s=(side==1?"右":"左")+" · 弯曲";
            for(int j=0;j<5;j++){
                int bit=1<<j;
                s+="   "+"拇食中环小"[j]+((valid&bit)==0?"未测":Mathf.RoundToInt(100*bend[j])+"%"+((support&bit)!=0&&support>=0?"●":""));
            }
            return s+(support<0?"   接触未测":"   ● 接触");
        }
        public void Show(GloveView view,float[] bends,int valid,int support,bool demo,bool mirror)
        {
            bool visible=view!=GloveView.Bare;
            if(garment.enabled!=visible)garment.enabled=visible;
            if(!visible)return;
            properties.SetFloat(Mode,view==GloveView.Diagnostic?2:mirror?1:0);
            if(view==GloveView.Diagnostic)
                for(int j=0;j<5;j++){
                    int mask=1<<j;
                    bool ok=bends!=null&&(valid&mask)!=0&&float.IsFinite(bends[j]);
                    properties.SetVector(Zones[j],new Vector4(ok?Mathf.Clamp01(bends[j]):0,ok?1:0,support>=0&&(support&mask)!=0?1:0,demo||mirror?1:0));
                }
            garment.SetPropertyBlock(properties);
        }
    }
}