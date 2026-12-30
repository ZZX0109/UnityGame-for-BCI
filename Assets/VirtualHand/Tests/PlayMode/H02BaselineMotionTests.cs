#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

namespace Neuralife.LowerLimb.H02.Tests
{
    // Only the two original LL01 prefabs are loaded here. Candidate avatars have
    // their own tests and must not inherit a passing result from these meshes.
    public sealed class H02BaselineMotionTests
    {
        const string Scene="Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/NeuralifeLowerLimbLab.unity";
        const BindingFlags Instance=BindingFlags.NonPublic|BindingFlags.Instance;
        const BindingFlags Static=BindingFlags.NonPublic|BindingFlags.Static;
        static readonly Type Lab=typeof(LowerLimbLab);
        LowerLimbLab lab;
        string folder;

        // The baseline runner has private controls. Keep test-only access in the
        // editor assembly and run its real methods, including its CSV writer.
        T Get<T>(string name)=>(T)Lab.GetField(name,Instance).GetValue(lab);
        void Set(string name,object value)=>Lab.GetField(name,Instance).SetValue(lab,value);
        object Invoke(string name,params object[] args)=>Lab.GetMethod(name,Instance).Invoke(lab,args);
        static string Millimetres(float value)=>(value*1000).ToString("F5",CultureInfo.InvariantCulture);

        [UnitySetUp]
        public IEnumerator Enter()
        {
            var args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-llH02Evidence");
            folder=i>=0 && i+1<args.Length?Path.GetFullPath(args[i+1]):
                Path.Combine(Application.temporaryCachePath,"H02-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(Scene,new LoadSceneParameters(LoadSceneMode.Single));
            lab=Object.FindObjectOfType<LowerLimbLab>();
            Assert.IsNotNull(lab);
            Assert.IsNotNull(lab.Avatar);
            Assert.IsFalse(Get<bool>("recording"),"Do not combine the interactive -llStudy runner and PlayMode tests.");
            lab.enabled=false;
        }

        [UnityTearDown]
        public IEnumerator Leave()
        {
            if(lab){
                Set("recording",false);
                lab.InputSource=null;
                if(lab.Avatar)Object.Destroy(lab.Avatar.gameObject);
                Object.Destroy(lab.gameObject);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator OriginalStudySamplesAll32TrialsAndRecordsBothKneeFrames()
        {
            int shots=(int)Lab.GetProperty("ShotCount",Static).GetValue(null);
            var trials=(string[])Lab.GetField("Trials",Static).GetValue(null);
            Assert.AreEqual(16,trials.Length);
            string csv=Path.Combine(folder,"motion.csv");
            using(var writer=new StreamWriter(new FileStream(csv,FileMode.CreateNew,FileAccess.Write)))
                writer.WriteLine(LowerLimbLab.StudyHeader);
            Set("recording",true);Set("sequence",shots);Set("output",folder);Set("frame",-1);
            for(int sequence=0;sequence<trials.Length*2;sequence++)
            {
                Assert.AreEqual(shots+sequence,Get<int>("sequence"));
                for(int i=0;i<=60;i++)
                {
                    Assert.IsTrue((bool)Invoke("StudyTick"));
                    Invoke("ApplyPose");Invoke("ReadSoles");Invoke("SampleStudy");
                }
                yield return null;
            }
            Set("recording",false);
            string[] lines=File.ReadAllLines(csv);
            Assert.AreEqual(33,lines.Length);
            string[] columns=lines[0].Split(',');
            for(int i=1;i<lines.Length;i++)
            {
                string[] fields=lines[i].Split(',');
                Assert.AreEqual(columns.Length,fields.Length);
                string Cell(string name)=>fields[Array.IndexOf(columns,name)];
                float Number(string name)=>float.Parse(Cell(name),CultureInfo.InvariantCulture);
                string task=trials[(i-1)%trials.Length];
                Assert.AreEqual(((i-1)/trials.Length).ToString(),Cell("body"));
                Assert.AreEqual(task,Cell("trial"));
                Assert.AreEqual(61,Number("frames"));
                bool ik=task=="ik"||task=="walk"||task=="calibrated";
                Assert.AreEqual(ik?"IK":"FK",Cell("solver"),task);
                Assert.Less(Number("maxIKError_mm"),1f,task);
                Assert.Less(Number("maxKneeMismatch_deg"),.3f,task);
                if(task!="cross")Assert.LessOrEqual(Number("maxSupportGap_mm"),2f,task);
                if(task!="limit"&&task!="contact"&&task!="cross")
                    Assert.GreaterOrEqual(Number("minSole_mm"),-2f,task);
                if(task=="cross")Assert.Greater(Number("overlapFrames"),0);
                if(task=="contact")Assert.Less(Number("minSole_mm"),-2f,"Negative control should detect ground penetration");
                if(ik)
                {
                    Assert.IsEmpty(Cell("kneeRequestedL_deg"));
                    Assert.IsEmpty(Cell("kneeAppliedL_deg"));
                    Assert.IsEmpty(Cell("limitMaskL"));
                }
                if(task=="limit")
                {
                    Assert.AreEqual("True",Cell("limited"));
                    Assert.AreEqual(200,Number("kneeRequestedL_deg"));
                    Assert.AreEqual(130,Number("kneeAppliedL_deg"));
                    Assert.AreEqual(8,Number("limitMaskL"));
                    Assert.Greater(Number("knee_deg"),130,"Baseline includes its nonzero rest bend");
                }
                else Assert.AreEqual("False",Cell("limited"),task);
                Assert.AreEqual("False",Cell("limitedR"),task);
            }
            Debug.Log("[H02] Baseline 32-trial replay (numerical) "+csv);
        }

        sealed class Source : IBodySource
        {
            public BodyCommand value;
            public bool TrySample(double time,out BodyCommand result){result=value;return true;}
        }

        sealed class Sole
        {
            readonly int[] indices;
            int marker=-1;
            Vector2? anchor;
            public Sole(SkinnedMeshRenderer skin,LegChain leg)
            {
                var bones=skin.bones;
                var weights=skin.sharedMesh.boneWeights;
                indices=Enumerable.Range(0,weights.Length).Where(i=>{
                    var dominant=bones[weights[i].boneIndex0];
                    return dominant==leg.ankle||dominant==leg.toe;
                }).ToArray();
                Assert.IsNotEmpty(indices);
            }

            public void ResetLock()=>anchor=null;

            public float Sample(List<Vector3> vertices,Matrix4x4 world,bool support,float travel,out float slip)
            {
                float min=float.PositiveInfinity;
                int lowest=-1;
                foreach(int index in indices)
                {
                    float height=world.MultiplyPoint3x4(vertices[index]).y;
                    if(height<min){min=height;lowest=index;}
                }
                Assert.GreaterOrEqual(lowest,0);
                // Track a fixed material point, even when the lowest vertex changes.
                // The runway travels towards -Z, so add its travelled distance.
                if(marker<0)marker=lowest;
                var p=world.MultiplyPoint3x4(vertices[marker]);
                var xz=new Vector2(p.x,p.z+travel);
                slip=0;
                if(!support)anchor=null;
                else
                {
                    if(!anchor.HasValue)anchor=xz;
                    slip=Vector2.Distance(anchor.Value,xz);
                }
                return min;
            }
        }

        [UnityTest]
        public IEnumerator FourteenMotionsMeasureBakedBaselineFeetInEachSupportWindow()
        {
            var baked=new Mesh();
            var vertices=new List<Vector3>();
            var source=new Source();
            string csv=Path.Combine(folder,"baseline-feet.csv");
            string summaries=Path.Combine(folder,"baseline-summary.csv");
            float worstDrift=0,worstPenetration=0,worstGap=0,worstMismatch=0,worstIK=0;
            try
            {
                using var rows=new StreamWriter(new FileStream(csv,FileMode.CreateNew,FileAccess.Write));
                using var summary=new StreamWriter(new FileStream(summaries,FileMode.CreateNew,FileAccess.Write));
                rows.WriteLine("body,trial,driven,frame,foot,locked,bakedFloor_mm,probeFloor_mm,lockedSlipXZ_mm,ikError_mm,limitMask,overlapHint");
                summary.WriteLine("body,trial,driven,samples,lockedFootSamples,minAllFeet_mm,minLocked_mm,maxLockedGap_mm,maxSlipXZ_mm,maxProbeMismatch_mm,maxIKError_mm,overlapHintFrames,limitedFrames");
                for(int body=0;body<2;body++)
                {
                    lab.InputSource=null;
                    Invoke("SelectHuman",body,false);
                    var skin=lab.Avatar.surface;
                    var legs=Get<LegChain[]>("legs");
                    string model=body==0?"Atlas":"Iris";
                    Assert.IsTrue(lab.Avatar.name.StartsWith(model,StringComparison.Ordinal));
                    Assert.AreSame(legs[0].hip,lab.Avatar.left.hip);
                    Assert.AreSame(legs[1].hip,lab.Avatar.right.hip);
                    var soles=new[]{new Sole(skin,legs[0]),new Sole(skin,legs[1])};
                    for(int index=0;index<H02Motion.Count;index++)
                    {
                        bool single=index>=3&&index<=9||index==12||index==13;
                        for(int direction=0;direction<(single?2:1);direction++)
                        {
                            bool right=direction==1;
                            string trial=H02Motion.Name(index),driven=single?(right?"R":"L"):"both";
                            lab.InputSource=null;Invoke("ResetPose");
                            Set("mode",index==11?2:0);
                            if(index==11)Set("blend",1f);
                            else if(index==1||index==2||index==10)Set("motion",index==10?2:index==1?1:3);
                            else if(single)lab.InputSource=source;
                            int samples=0,overlap=0,limited=0;
                            float drift=0,minLocked=float.PositiveInfinity,minAll=minLocked,gap=0,mismatch=0,ikError=0;
                            foreach(var sole in soles)sole.ResetLock();
                            for(int f=0;f<=60;f++)
                            {
                                float t=f/60f;
                                var frame=H02Motion.Sample(index,t,right);
                                if(frame.ik)Set("phase",t);
                                else if(!single)
                                    Set("progress",index==1?1f:index==2?1-t:index==10?1-Mathf.Abs(2*t-1):0f);
                                source.value=frame.command;
                                Invoke("ApplyPose");Invoke("ReadSoles");
                                skin.BakeMesh(baked,false);
                                baked.GetVertices(vertices);
                                // BakeMesh(false) keeps the metric skinned offsets. Applying
                                // TransformPoint here would multiply the FBX scale a second time.
                                var world=Matrix4x4.TRS(skin.transform.position,skin.transform.rotation,Vector3.one);
                                if(lab.LegsOverlap)overlap++;
                                if(legs[0].limited||legs[1].limited)limited++;
                                for(int side=0;side<2;side++)
                                {
                                    var leg=legs[side];
                                    bool locked=side==0?frame.lockLeft:frame.lockRight;
                                    float y=soles[side].Sample(vertices,world,locked,frame.travel,out var slip);
                                    float probe=lab.ContactSensor.Measure(side,out _);
                                    Assert.IsTrue(float.IsFinite(y)&&float.IsFinite(probe)&&float.IsFinite(slip));
                                    minAll=Mathf.Min(minAll,y);
                                    mismatch=Mathf.Max(mismatch,Mathf.Abs(y-probe));
                                    ikError=Mathf.Max(ikError,leg.error);
                                    if(locked)
                                    {
                                        samples++;
                                        minLocked=Mathf.Min(minLocked,y);
                                        gap=Mathf.Max(gap,y);
                                        drift=Mathf.Max(drift,slip);
                                    }
                                    if(index==13&&f==60&&side==direction)
                                    {
                                        Assert.AreEqual(200,leg.requested[3]);
                                        Assert.AreEqual(130,leg.angles[3]);
                                        Assert.AreEqual(8,leg.limitMask);
                                    }
                                    rows.WriteLine($"{model},{trial},{driven},{f},{side},{locked},{Millimetres(y)},{Millimetres(probe)},{(locked?Millimetres(slip):"")},{(frame.ik?Millimetres(leg.error):"")},{(frame.ik?"":leg.limitMask.ToString())},{lab.LegsOverlap}");
                                }
                            }
                            summary.WriteLine($"{model},{trial},{driven},61,{samples},{Millimetres(minAll)},{Millimetres(minLocked)},{Millimetres(gap)},{Millimetres(drift)},{Millimetres(mismatch)},{Millimetres(ikError)},{overlap},{limited}");
                            Assert.GreaterOrEqual(samples,61);
                            worstPenetration=Mathf.Max(worstPenetration,-minLocked);
                            worstDrift=Mathf.Max(worstDrift,drift);
                            worstGap=Mathf.Max(worstGap,gap);
                            worstMismatch=Mathf.Max(worstMismatch,mismatch);
                            worstIK=Mathf.Max(worstIK,ikError);
                            yield return null;
                        }
                    }
                }
            }
            finally { Object.Destroy(baked); }
            Debug.Log($"[H02] Baseline baked soles: penetration {Millimetres(worstPenetration)}, gap {Millimetres(worstGap)}, slip {Millimetres(worstDrift)}, probe difference {Millimetres(worstMismatch)}, IK {Millimetres(worstIK)} mm. {summaries}");
            Assert.LessOrEqual(worstPenetration,.002f,"Locked support penetration");
            Assert.LessOrEqual(worstDrift,.005f,"Locked support drift XZ");
            Assert.LessOrEqual(worstGap,.002f,"Locked support clearance");
            Assert.Less(worstMismatch,.001f,"Baked foot vs ISoleProbe");
            Assert.Less(worstIK,.001f,"Ankle target error");
        }
    }
}
#endif
