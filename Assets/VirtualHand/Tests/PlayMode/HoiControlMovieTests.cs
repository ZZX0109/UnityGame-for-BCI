#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Globalization;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using NUnit.Framework;
using UnityEditor.Media;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Neuralife.VirtualHand.PlayTests
{
    // A second simulation from the recorded arm controls. Capture only after
    // the fixed step, with a sidecar for alignment. No state playback.
    public sealed class HoiControlMovieTests
    {
        [UnityTest] public IEnumerator CaptureFreeControlReplay() => Run(true);
        // The archived practice take releases the cup before the jug is
        // picked up. Exercise it separately under the unchanged formal rules.
        [UnityTest] public IEnumerator CaptureUnsupportedPourMustNotScore() => Run(false);

        [UnityTest,Timeout(900000)]
        public IEnumerator CapturePourControlReplay()
        {
            string trace=null;
            yield return new HoiAdlInputTests().RecordFormalPour(path=>trace=path);
            Assert.True(File.Exists(trace));
            yield return Run(false,trace);
        }

        IEnumerator Run(bool free,string trace=null)
        {
            yield return EditorSceneManager.LoadSceneInPlayMode(
                "Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var menu=Object.FindObjectOfType<BilateralTaskMenu>();
            Assert.True(menu.BeginClassicTask(BilateralTaskId.PourMilk,free));
            yield return new WaitForSeconds(1.2f);
            var lab=Object.FindObjectOfType<PhysicalGraspLabDriver>();
            Assert.True(lab.ManualContactReady);
            var rec=lab.GetComponent<HoiRecorder>();
            var id=free?"free-032319":trace==null?"pour-041549":"formal";
            var dir=Path.GetFullPath("evidence/HOI/replay-"+System.DateTime.UtcNow.ToString("HHmmss")+"-"+id);
            Directory.CreateDirectory(dir);
            var tmp=trace??"Temp/"+id+".ndjson";
            if(trace==null)
            {
                using var raw=File.OpenRead("evidence/HOI/"+id+"/events.ndjson.gz");
                using var zip=new GZipStream(raw,CompressionMode.Decompress);
                using var file=File.Create(tmp);
                zip.CopyTo(file);
            }
            rec.Replay(tmp);
            const int w=960,h=600;
            var cam=new GameObject("HOI playback recorder").AddComponent<Camera>();
            cam.CopyFrom(lab.experimentCamera);
            cam.transform.SetPositionAndRotation(lab.experimentCamera.transform.position,lab.experimentCamera.transform.rotation);
            cam.enabled=false;
            var rt=RenderTexture.GetTemporary(w,h,24);
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,false);
            int k=0,count=0;
            bool savedAction=false,scoredTogether=false,pausedTogether=false;
            bool anyConcurrent=false,anyScored=false,concurrentIntent=false;
            bool historical=!free && trace==null;
            bool gotCup=false,gotJug=false,released=false,lifted=false;
            try
            {
                cam.targetTexture=rt;
                var video=new VideoTrackAttributes{width=w,height=h,frameRate=new MediaRational(25,2),includeAlpha=false};
                using(var encoder=new MediaEncoder(Path.Combine(dir,"desktop.mp4"),video))
                using(var table=new StreamWriter(Path.Combine(dir,"timeline.csv")))
                {
                    table.WriteLine("video_frame,fixed_step,render_frame,cup_held,jug_held,received_l,paused_midway,scored");
                    while(rec.Replaying && k<2400)
                    {
                        yield return new WaitForFixedUpdate();
                        bool cup=lab.executor.TryGetBinding(601,out var left) && left.Valid;
                        bool jug=!free && lab.executor.TryGetBinding(602,out var right) && right.Valid;
                        anyConcurrent|=cup && jug;
                        concurrentIntent|=lab.contactDriver.ManualIntent[0] && lab.contactDriver.ManualIntent[1];
                        anyScored|=menu.HasScored;
                        if(trace!=null && cup && jug)
                        {
                            pausedTogether|=menu.PausedMidway && !menu.HasScored && !menu.ShowingMilk && menu.ReceivedL>0;
                            scoredTogether|=pausedTogether && menu.HasScored;
                        }
                        gotCup|=cup;
                        gotJug|=jug;
                        released|=gotCup && !cup;
                        lifted|=lab.TryGetManualGraspFeedback(601,out var fb) && fb.State==ManualGraspState.Lifted;
                        if(k++%4!=0 && rec.Replaying) continue;
                        var before=RenderTexture.active;
                        try
                        {
                            cam.Render();
                            RenderTexture.active=rt;
                            tex.ReadPixels(new Rect(0,0,w,h),0,0);
                            tex.Apply();
                            encoder.AddFrame(tex);
                            bool action = free ? lifted : menu.HasScored;
                            if(count==0 || (action && !savedAction))
                            {
                                File.WriteAllBytes(Path.Combine(dir,"preview.png"),tex.EncodeToPNG());
                                savedAction=action;
                            }
                        }
                        finally { RenderTexture.active=before; }
                        table.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4},{5:F5},{6},{7}",
                            count++,lab.ManualStep,Time.frameCount,cup,jug,menu.ReceivedL,menu.PausedMidway,menu.HasScored));
                    }
                }
            }
            finally
            {
                cam.targetTexture=null;
                RenderTexture.ReleaseTemporary(rt);
                Object.Destroy(tex);
                Object.Destroy(cam.gameObject);
            }
            Debug.Log($"HOI movie {id} {count} frames {rec.ReplayEndReason}, cup={gotCup} lifted={lifted} released={released} jug={gotJug} {menu.Status}");
            Assert.AreEqual("finished",rec.ReplayEndReason);
            Assert.True(gotCup && released && lifted);
            Assert.Greater(new FileInfo(Path.Combine(dir,"desktop.mp4")).Length,1024L);
            if(historical)
            {
                Assert.True(gotJug && !concurrentIntent && !anyConcurrent,menu.Status);
                Assert.AreEqual(2079+1,k,"Expected all archived control rows and end of replay");
                Assert.False(anyScored || menu.HasScored,menu.Status);
                Assert.Zero(menu.ReceivedL,menu.Status);
                yield break;
            }
            if(trace!=null)
            {
                Assert.True(concurrentIntent && pausedTogether && scoredTogether,menu.Status);
                Assert.That(menu.ReceivedL,Is.InRange(.2f,.3f));
            }
            if(!free) Assert.True(gotJug && menu.HasScored && menu.PausedMidway,menu.Status);
        }
    }
}
#endif
