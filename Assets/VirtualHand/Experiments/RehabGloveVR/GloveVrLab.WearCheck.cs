#if UNITY_STANDALONE_WIN || UNITY_EDITOR
using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;
using Neuralife.VirtualHand.Interaction.Geometry;

namespace Neuralife.VirtualHand.GloveVR
{
    public sealed partial class GloveVrLab
    {
        IEnumerator WearCheck(){
            yield return new WaitForEndOfFrame();
            Directory.CreateDirectory(Root+"/frames");
            Note("WEAR "+revision+" "+Root);
            yield return Run("Right ball",RightBall());
            yield return Run("Geometry",GeometryViews());
            foreach(Exercise ex in new[]{Exercise.Ball,Exercise.Finger,Exercise.Opposition,Exercise.Cup,Exercise.Both})
                yield return Run(ex+" right",Parity(ex,1));
            yield return Run("Ball left",Parity(Exercise.Ball,0));
            Test("Visibility, dwell, recenter and mirror",Recovery);
            Note("finished failures="+failed);
            Application.Quit(failed==0?0:2);
        }
        void SelectModel(GloveView view){
            for(int i=0;i<3&&View!=view;i++)Act("visual");
            Expect(View==view,"missing model "+note);LateUpdate();
        }
        void Inspect(string name,int hand)
        {
            var camera=head.transform;var p=camera.position;var rot=camera.rotation;
            var w=wrist[hand];var focus=w.TransformPoint(new Vector3(0,.005f,.044f));
            // Keep the resting hand from occluding the close-up. The main camera
            // and all measurements retain both hands, including the wrist poses.
            var others=wrist[1-hand].GetComponentsInChildren<Renderer>(true)
                .Where(r=>!r.forceRenderingOff).ToArray();
            try{
                foreach(var r in others)r.forceRenderingOff=true;
                foreach(var dir in new[]{Vector3.up,Vector3.down,new Vector3(hand==1?-1:1,.38f,.08f)}){
                    camera.position=focus+(name.EndsWith("-roll")?dir:w.TransformDirection(dir))*.415f;
                    camera.LookAt(focus,w.forward);
                    Photo(name+(dir.y==1?"-back":dir.y==-1?"-palm":"-side"));
                }
            }finally{camera.SetPositionAndRotation(p,rot);foreach(var r in others)r.forceRenderingOff=false;}
        }
        IEnumerator GeometryViews(){
            Setup(Exercise.Both);
            SelectModel(GloveView.Worn);
            for(int i=0;i<2;i++){
                var w=wrist[i];
                var other=wrist[1-i];
                other.position=Vector3.right*3;
                w.position=new Vector3(30,20,30);
                w.rotation=Quaternion.identity;
                foreach(string key in new[]{"open","half","fist","single","pinch","roll"}){
                    var frame=GloveFrame.Neutral(Hand(i),0,GloveProvenance.Preset,"visual-check");
                    for(int d=0;d<5;d++)frame.Bend[d]=key=="fist"?1:key=="half"?.5f:
                        key=="single"&&d==1||key=="pinch"&&d<2?1:0;
                    Display(i,frame);
                    if(key=="roll")w.rotation=Quaternion.Euler(0,0,160);
                    yield return new WaitForEndOfFrame();
                    string id=(i==0?"L-":"R-")+key;
                    Inspect(id,i);
                    if(i==1){
                        var shell=wear[i].GetComponent<SkinnedMeshRenderer>();
                        shell.enabled=false;
                        try{Inspect("bare-"+id,i);}finally{shell.enabled=true;}
                    }
                }
            }
            Setup();
        }
        // Compare semantics at every host tick. Ignore log paths, wall time and session IDs.
        sealed class Measured {
            public float[] left,right;
            public PadContact[] pads;
            public Pose a,b;
            public (int,int,int,int,Phase,double,string) events;
        }
        // Visual clearance only. Neither mesh feeds the training state here.
        static float BallGap(SkinnedMeshRenderer r,Mesh sample,Transform target,float radius,List<Vector3> points,out int nearest)
        {
            r.BakeMesh(sample,true);
            sample.GetVertices(points);
            Vector3 center=Quaternion.Inverse(r.transform.rotation)*(target.position-r.transform.position);
            float sq=float.PositiveInfinity;
            nearest=-1;
            for(int i=0;i<points.Count;i++){
                float d=(points[i]-center).sqrMagnitude;
                if(d<sq){sq=d;nearest=i;}
            }
            return 1000*(Mathf.Sqrt(sq)-radius);
        }
        IEnumerator Parity(Exercise ex,int hand)
        {
            var baseline=new List<Measured>();
            var skins=new[]{GloveVisualBinder.Body(Driver(0)),GloveVisualBinder.Body(Driver(1))};
            foreach(GloveView view in Enum.GetValues(typeof(GloveView))){
                now=100;
                Setup(ex,ex==Exercise.Ball||ex==Exercise.Opposition,DigitInput.Demo,hand);
                SelectModel(view);Expect(Begin(),"begin");
                int k=0,closest=-1;
                float gap=float.PositiveInfinity,skinGap=float.PositiveInfinity;
                var sampler=Driver(hand).GetComponent<ElenaSkinContactSampler>();
                var sample=contact&&view==GloveView.Worn?new Mesh():null;
                var verts=new List<Vector3>();
                try{
                    for(;k<1250&&page==ScreenMode.Live;k++){
                        if(k==74 && hand==0){
                            Interrupt("wrist");LateUpdate();
                            Expect(VisualMask(hand)==0&&score.Held==0&&score.Interruptions==1,"lost input");
                            now+=.25;Resume();
                        }
                        Tick();LateUpdate();
                        if(sample && wear[hand].gameObject.activeInHierarchy && k<210){
                            Expect(sampler.TryReadBakedSkin(out var pts,out _),"screen skin");
                            var center=desk.target.transform.position;
                            float distance=Mathf.Sqrt(pts.Min(v=>(v-center).sqrMagnitude));
                            skinGap=Mathf.Min(skinGap,(distance-desk.target.sphereRadiusM)*1000);
                            var surface=wear[hand].GetComponent<SkinnedMeshRenderer>();
                            float current=BallGap(surface,sample,desk.target.transform,desk.target.sphereRadiusM,verts,out int index);
                            if(current<gap){gap=current;closest=index;}
                        }
                        if(k==74){yield return new WaitForEndOfFrame();Photo($"{ex}-{hand}-{view}");}
                        for(int i=0;i<2;i++)
                            Expect(Driver(i).GetComponent<ElenaSkinContactSampler>().skinRenderer==skins[i],"wrong body");
                        var events=(liveWrites,score.Done,score.Interruptions,score.Support.Mask,score.Stage,score.Held,Reason);
                        Pose At(int i)=>new Pose(wrist[i].position,wrist[i].rotation);
                        if(view==GloveView.Bare){
                            baseline.Add(new Measured{left=Driver(0).LastControls.ToArray(),right=Driver(1).LastControls.ToArray(),
                                a=At(0),b=At(1),pads=contact?desk.Pads.ToArray():null,events=events});
                            continue;
                        }
                        var prev=baseline[k];
                        Expect(prev.events.Equals(events),"events "+k);
                        Expect(prev.left.SequenceEqual(Driver(0).LastControls)&&prev.right.SequenceEqual(Driver(1).LastControls),"channels "+k);
                        Expect(prev.a==At(0)&&prev.b==At(1),"wrist "+k);
                        if(contact)for(int d=0;d<desk.Pads.Length;d++){
                            var p=prev.pads[d];var q=desk.Pads[d];
                            Expect(p.valid==q.valid&&p.digit==q.digit&&p.side==q.side&&p.target==q.target&&
                                (!p.valid||Mathf.Abs(p.gap-q.gap)<1e-5f&&p.point==q.point&&p.normal==q.normal),"pad "+d+" step "+k);
                        }
                    }
                    if(sample){
                        Note($"Shell {ex} side={hand} first 210 ticks min_mm={gap:F3} skin_min_mm={skinGap:F3} vertex={closest}");
                        Expect(float.IsFinite(gap)&&gap>=0f,"shell clearance "+gap);
                    }
                }finally{if(sample)Destroy(sample);}
                Note($"{ex} side={hand} {view} steps={k} done={score.Done}/{score.Info.goal} interrupted={score.Interruptions} contact={contact}");
                Expect(k==baseline.Count&&score.Done==score.Info.goal&&page==ScreenMode.Result,"incomplete");
                VrRecord.Review(Last);
            }
            Replay(Last);Playback(1.35f);LateUpdate();
            if(hand==0){
                Expect(VisualMask(0)==0&&!wear[0].gameObject.activeInHierarchy,"dropout replay");
                Playback(.85f);LateUpdate();
            }
            Expect(VisualMask(hand)==31,"replay mask");
            if(hand==0)Photo("left-replay");
            Playback(100);Expect(timeline.Verified,"replay");
        }
        void Recovery()
        {
            Setup(Exercise.Both,false,DigitInput.Demo,1,WristInput.Optical);
            SelectModel(GloveView.Bare);DwellOn("visual");
            Expect(View==GloveView.Worn,"head selection");
            void ObservePair(int tracked){
                optical.DynamicSequence++;
                optical.LeftFresh=optical.RightFresh=false;
                for(int i=0;i<2;i++){
                    Optical(i).Clear();
                    if((tracked&(1<<i))!=0)Feed(i,now+.02,false);
                }
                Tick(.02);LateUpdate();
                for(int i=0;i<2;i++)Expect(wear[i].gameObject.activeInHierarchy==((tracked&(1<<i))!=0),"visibility "+i);
            }
            ObservePair(3);Expect(Begin(),"both");
            for(int j=0;j<60;j++)ObservePair(3);
            int writes=liveWrites;
            DwellOn("visual");Expect(View==GloveView.Diagnostic&&writes==liveWrites,"dwell during hold");
            ObservePair(1);ObservePair(0);
            Expect(page==ScreenMode.Paused&&score.Held==0&&liveWrites==writes,"dropout");
            ObservePair(3);Resume();ObservePair(3);Recenter(null);
            Expect(!Aligned&&page==ScreenMode.Align,"recenter");
            Act("set");ObservePair(3);Resume();ObservePair(3);
            Expect(page==ScreenMode.Live&&score.Done==0,"unexpected count");
            Finish("recovered");VrRecord.Review(Last);
            Setup(Exercise.Ball,false,DigitInput.Mirror,0);
            SelectModel(GloveView.Worn);
            Expect(GloveVisualBinder.Body(Driver(1)).sharedMaterial==blue,"mirror material");
            Setup();
            for(int i=0;i<2;i++)Expect(GloveVisualBinder.Body(Driver(i)).sharedMaterial!=blue,"restore");
        }
        IEnumerator RightBall()
        {
            Setup(Exercise.Ball,true);Expect(Begin(),"start");
            for(int i=0;i<2;i++){
                var skin=GloveVisualBinder.Body(Driver(i));
                var s=Driver(i).GetComponent<ElenaSkinContactSampler>();
                Expect(s.skinRenderer==skin&&s.TryResolve(out _)&&s.skinRenderer==skin,"skin");
                Note($"{Hand(i)} {wrist[i].name}/{Driver(i).name}/{skin.name} {skin.sharedMesh.name} {skin.bones.Length} bones {skin.sharedMaterial.name}");
            }
            for(int j=0;j<210&&page==ScreenMode.Live;j++){
                Tick();
                if(j==0||j==74||j==155){
                    SelectModel(GloveView.Bare);Photo("bare-"+j);Inspect("bare-"+j,1);
                    SelectModel(GloveView.Worn);Photo("worn-"+j);Inspect("worn-"+j,1);
                }
                if(j==94)SelectModel(GloveView.Diagnostic);
                if(j==138)SelectModel(GloveView.Worn);
                if(j%2==0){yield return new WaitForEndOfFrame();Clip();}
                if(j%10==0)Note($"step {j} {View} {score.Stage} {score.Support.Mask} {score.Done} {desk.Gap:F3}");
            }
            Expect(score.Done==1&&score.Interruptions==0,"first release");
            Finish("visual cycle");
            VrRecord.Review(Last);
        }
    }
}
#endif