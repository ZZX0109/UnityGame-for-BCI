#if UNITY_EDITOR
using NUnit.Framework;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Neuralife.EyeTracking.Tests
{
    public class EyeStudyTests
    {
        static GazeFrame Eye(double t,Vector3 ray,bool ok=true,double? stamp=null)=>
            new GazeFrame(t,GazeSource.OpenXREye,new Ray(Vector3.zero,ray.normalized),Pose.identity,ok,true,"Synthetic",stamp??t);
        static Vector3 Bias(Vector3 v)=>new Vector3(v.x+.07f,v.y-.03f,1);
        static VrEyeCheck Fit(){
            var check=new VrEyeCheck();double t=0;
            for(int k=0;k<17;k++){
                Vector3 target=new Vector3(check.Point.x/1200,check.Point.y/1200,1);
                for(int j=0;j<60&&check.Index==k;j++)check.Observe(Eye(t+=.02,Bias(target)),target);
            }
            Assert.True(check.Correcting&&check.Strict);
            return check;
        }
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator ConfirmedOperatorWorksWithoutController(){
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                "Assets/NeuralifeEyeTracking/NeuralifeEyeTrackingLab.unity",
                new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
            yield return null;
            var lab=Object.FindObjectOfType<NeuralifeEyeTrackingLab>();
            lab.CaptureAnchor(true);
            lab.sensor.source=GazeSource.OpenXREye;
            lab.StartAlignment();
            var initial=lab.Alignment;
            lab.Operator("calibrate");
            Assert.AreSame(initial,lab.Alignment);
            lab.Operator("CONFIRM calibrate");
            Assert.AreNotSame(initial,lab.Alignment);
            var pending=lab.Alignment;
            lab.Operator("CONFIRM diagnose");
            lab.Operator("CONFIRM left");
            Assert.AreSame(pending,lab.Alignment);
            Assert.IsFalse(pending.Trimmed);
        }
        [Test] public void NoSubstitutionOrDoubleCredit(){
            var p=new EyeAblation(0);var v=Vector3.forward;
            bool Push(GazeFrame f)=>p.Push(f,null,v,_=>"1");
            Assert.True(Push(Eye(0,v)));
            for(int i=1;i<90;i++)Assert.False(Push(Eye(i*.01,v,true,0)));
            Assert.AreEqual(0,p.Channels[0].Seconds);
            Assert.False(Push(Eye(1,v,false)));
            Assert.False(Push(new GazeFrame(2,GazeSource.HeadDirection,new Ray(Vector3.zero,v),Pose.identity,true,true,"head",2)));
            Assert.True(Push(Eye(3,v)));Assert.IsNull(p.Channels[0].Event);
            Assert.False(Push(Eye(2,v)));Assert.AreEqual("out_of_order",p.Quality);
            Assert.AreEqual("no_usable_map",p.Channels[1].Reason);
            Assert.AreEqual(0,(int)p.Channels[5].Used);
        }
        [Test] public void LockNeverMovesRayOrConfirmsWithoutHit(){
            var p=new EyeAblation(Layers.Lock);
            for(int i=0;i<=100;i++){
                var v=new Vector3(.1f,0,1);
                p.Push(Eye(i*.01,v),null,Vector3.forward,_=>i>=75&&i<84?null:"2");
                var c=p.Channels[2];var d=p.Channels[3];
                Assert.AreEqual(c.Ray,d.Ray);Assert.Greater(d.Error,5);
                if(i==81){Assert.AreEqual("2",d.Locked);Assert.IsNull(d.Event);}
                Assert.IsNull(p.Channels[5].Event);
            }
            Assert.True(p.Channels[3].Seconds>.8&&p.Channels[2].Seconds<.2);
            p.Push(Eye(1.01,Vector3.forward,false),null,Vector3.forward,_=>"2");
            Assert.IsNull(p.Channels[3].Locked);
        }
        [Test] public void PrecontactConflictOcclusionAndLateSwitch(){
            var f=new PrecontactComparison();
            var h=PrecontactComparison.Project(Vector3.zero,Vector3.forward,new[]{("B",new Vector3(0,0,.22f))});
            f.Observe(.88,"A",h);f.Observe(.96,"B","B");f.Observe(1,"B","B");
            StringAssert.Contains("eye_only=A;hand_only=B;fusion=?",f.Freeze(1));
            f.Reset();StringAssert.Contains("fusion=-",f.Freeze(1));
            f.Observe(1.1,"B","B");StringAssert.Contains("fusion=B",f.Freeze(1.21));
            StringAssert.Contains("fusion=-",f.Freeze(1.4));
            var gate=new GazeSelection();
            gate.Step(Eye(1,Vector3.forward),"A",ConfirmMode.BCI,.8f,false);
            Assert.False(gate.Step(Eye(1.02,Vector3.forward),"B",ConfirmMode.BCI,.8f,true));
            Assert.False(gate.Step(Eye(1.04,Vector3.forward),"B",ConfirmMode.BCI,.8f,false));
        }
        [Test] public void RefitAfterRemovalStartsFromScratch(){
            var first=Fit();
            var f=Eye(100,Bias(Vector3.forward));
            var p=new EyeAblation(Layers.Score);
            p.Push(f,first,Vector3.forward,_=>"1");
            Assert.Less(p.Channels[1].Error,.05f);
            p.Break();
            p.Push(Eye(101,Bias(Vector3.forward)),new VrEyeCheck(),Vector3.forward,_=>"1");
            Assert.AreEqual("no_usable_map",p.Channels[1].Reason);
            Assert.AreEqual(p.Channels[0].Ray,p.Channels[1].Ray);
            Assert.IsNull(p.Channels[3].Locked);
            p.Push(Eye(102,Bias(Vector3.forward)),Fit(),Vector3.forward,_=>"1");
            Assert.Less(p.Channels[1].Error,.05f);
        }
        [Test] public void SyntheticMatchedReplay(){
            var map=Fit();var pipe=new EyeAblation(Layers.Smooth);
            var points=NeuralifeEyeTrackingLab.Holdout(31);
            Assert.AreEqual(12,points.Distinct().Count());
            double t=10;int seq=0;
            using var log=new GazeLog("Eye01Synthetic",Path.GetFullPath("BuildOutput/EyeLab"));
            log.Write(Eye(t,Vector3.forward),"Eye01","begin",result:
                "origin=Synthetic;participant=P000;session=synthetic31;protocol=AD;order=AD;seed=31;device_model=Fixture;build=Eye01;clock=synthetic;blind=True;hand=none"+map.Metadata);
            for(int k=0;k<17;k++){
                pipe.Break();
                bool dynamic=k==12,observe=k==14||k==16;
                string kind=k<12?"static":dynamic?"dynamic":observe?"observe":"select";
                string block=k<13?"0":k<15?"1":"2";
                string position=k<12?"p"+k:dynamic?"Horizontal":"1";
                log.Write(Eye(t,Vector3.forward),"Eye01","trial",expected:"1",
                    result:$"trial={k};kind={kind};arm={(k<15?"A":"D")};position={position};block={block};zone={(k%2==0?"center":"edge")}");
                for(int j=0;j<(dynamic?600:150);j++){
                    t+=.02;
                    Vector3 target=k<12?new Vector3(points[k].x/1200,points[k].y/1200,1):
                        new Vector3(dynamic?.28f*Mathf.Sin(j*.04f):0,0,1);
                    var raw=Bias(target);
                    if(dynamic)raw.x=.28f*Mathf.Sin((j-4)*.04f)+.07f;
                    if(k>=13&&j<40)raw.x-=.15f;
                    raw.x+=.006f*(j%2==0?1:-1);
                    var f=Eye(t,raw,j<62||j>65);
                    bool fresh=pipe.Push(f,map,target,ray=>{
                        float x=ray.direction.x/ray.direction.z;
                        return Mathf.Abs(x)<.035?"1":Mathf.Abs(x+.15f)<.052?"2":null;
                    });
                    if(fresh){
                        Assert.AreEqual(f.Ray,pipe.Channels[0].Ray);
                        Assert.AreEqual(pipe.Channels[2].Ray,pipe.Channels[3].Ray);
                    }
                    string result=$"trial={k};seq={++seq};quality={pipe.Quality}"+(fresh?pipe.Fields():"");
                    log.Write(f,"Eye01","sample",expected:"1",stimulus:target,result:result);
                    if(j==16){
                        Assert.False(pipe.Push(f,map,target,_=>null));
                        log.Write(f,"Eye01","sample",expected:"1",stimulus:target,result:$"trial={k};seq={++seq};quality=duplicate");
                    }
                }
                log.Write(Eye(t,Vector3.forward),"Eye01","trial_end",result:"trial="+k);
            }
            log.Write(Eye(t,Vector3.forward),"Eye01","end",result:"reason=complete");
            var empty=new VrEyeCheck();
            Assert.AreEqual(Vector3.forward,empty.Apply(Eye(45,Vector3.forward),new Ray(Vector3.zero,Vector3.forward)).direction);
        }
    }
}
#endif
