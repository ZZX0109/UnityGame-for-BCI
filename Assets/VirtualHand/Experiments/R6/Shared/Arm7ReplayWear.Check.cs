#if UNITY_STANDALONE_WIN
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.Integration
{
    public sealed partial class Arm7ReplayWear
    {
        // Automated evidence is opt-in and restricted to the bundled Windows simulation.
        static void SaveView(string path,Camera camera,RenderTexture image=null)
        {
            if(!camera)throw new InvalidDataException("No simulation camera "+path);
            var previous=RenderTexture.active;
            var target=camera.targetTexture;
            var rt=image?image:RenderTexture.GetTemporary(1280,800,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default,2);
            var pixels=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            try
            {
                if(!image){camera.targetTexture=rt;camera.Render();}
                RenderTexture.active=rt;
                pixels.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);pixels.Apply();
                var data=pixels.GetRawTextureData<byte>();
                bool varied=false;
                for(int k=3;k<data.Length;k+=921)if(Math.Abs(data[k]-data[0])>10){varied=true;break;}
                if(!varied)throw new InvalidDataException("Blank render "+path);
                File.WriteAllBytes(path,pixels.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture=target;RenderTexture.active=previous;
                if(!image)RenderTexture.ReleaseTemporary(rt);
                Destroy(pixels);
            }
        }

        IEnumerator Check(string dir)
        {
            bool ok=true;
            bool film=Environment.GetCommandLineArgs().Contains("-arm7WearFilm");
            if(film)Directory.CreateDirectory(Path.Combine(dir,"motion"));
            Directory.CreateDirectory(dir);
            void Expect(bool pass,string note)
            {
                if(!pass)ok=false;
                Debug.Log("[BReplay] "+(pass?"PASS ":"FAIL ")+note);
            }
            int Count(int i)=>mounts[i]?.Items.Values.Count(x=>x&&x.enabled)??0;
            void Capture(string name,bool active)
            {
                Debug.Log($"[BReplay] {name} {states[0]} / {states[1]} active={Count(0)},{Count(1)}");
                Expect(active?Count(0)>0&&Count(1)>0:Count(0)+Count(1)==0,name);
                try
                {
                    SaveView(Path.Combine(dir,name+".png"),Camera.main?Camera.main:Camera.allCameras.FirstOrDefault());
                    if(replayScene)SaveView(Path.Combine(dir,name+"-zoom.png"),lens,detail);
                }
                catch(Exception ex){Expect(false,ex.Message);}
            }
            var end=new WaitForEndOfFrame();
            var p=Player;
            if(!p||!p.TryLoad(out _)){Debug.LogError("[BReplay] missing demo");Application.Quit(2);yield break;}
            Expect(p.FrameCount==12&&p.HandControlFrameCount==0,"original records="+p.FrameCount+" hand="+p.HandControlFrameCount);
            yield return end;Capture("01-original",true);
            Expect(surfaces.All(s=>s!=null&&s.Fine.vertexCount>s.Original&&!s.Active&&s.CameraReady),"refined mesh restored after camera");
            mode=0;fineHand=false;yield return null;yield return end;Capture("00-original-skin",false);
            fineHand=true;yield return null;yield return end;Capture("00-fine-skin",false);
            mode=2;
            for(int k=0;k<p.FrameCount;k++)
            {
                if(!p.Step()){Expect(false,p.Status);break;}
                yield return null;yield return end;
                if(k==5)Capture("02-original-step",true);
            }
            mode=0;yield return null;yield return end;Capture("03-bare",false);
            var sample=Arm7HandSample.JsonLines();
            File.WriteAllText(Path.Combine(dir,"synthetic.jsonl"),sample);
            mode=2;
            bool loaded=p.TryLoadJsonl(sample,out string fault);
            Expect(loaded&&p.HandControlFrameCount==Arm7HandSample.Pairs*2,"synthetic hand="+p.HandControlFrameCount+" "+fault);
            var angle=new Quaternion[2];
            var excursion=new float[2];
            int lost=0,outside=0;
            float margin=1;
            for(int tick=0;loaded&&tick<Arm7HandSample.Pairs;tick++)
            {
                if(!p.Step()||!p.Step()){Expect(false,p.Status);break;}
                yield return null;yield return end;
                if(Count(0)*Count(1)==0)lost++;
                for(int i=0;i<2;i++)if(mounts[i]!=null)
                {
                    var joint=mounts[i].Fingers[1,1].localRotation;
                    if(tick==0)angle[i]=joint;
                    excursion[i]=Mathf.Max(excursion[i],Quaternion.Angle(angle[i],joint));
                }
                if(hasDetail&&mounts[1]!=null)
                {
                    for(int i=0;i<5;i++)
                    {
                        var tip=lens.WorldToViewportPoint(mounts[1].Fingers[i,3].position);
                        float edge=Mathf.Min(Mathf.Min(tip.x,1-tip.x),Mathf.Min(tip.y,1-tip.y));
                        margin=Mathf.Min(margin,edge);
                        if(edge<0||tip.z<lens.nearClipPlane||tip.z>lens.farClipPlane)outside++;
                    }
                }
                else outside++;
                if(film)
                {
                    try
                    {
                        SaveView(Path.Combine(dir,"motion","wide-"+tick.ToString("000")+".png"),Camera.main);
                        SaveView(Path.Combine(dir,"motion","hand-"+tick.ToString("000")+".png"),lens,detail);
                    }
                    catch(Exception ex){Expect(false,ex.Message);film=false;}
                }
                if(tick%Arm7HandSample.Rate==0)Capture("04-pose-"+(tick/Arm7HandSample.Rate).ToString("00"),true);
                if(tick==0)
                {
                    mode=1;yield return null;yield return end;Capture("05-fingers",true);
                    side=1;yield return null;yield return end;Expect(Count(0)==0&&Count(1)>0,"right only");
                    side=0;yield return null;yield return end;Expect(Count(1)==0&&Count(0)>0,"left only");
                    mode=2;side=2;
                }
            }
            Expect(outside==0,"tip clipping="+outside+" viewport margin="+margin);
            Expect(lost==0&&p.NextFrameIndex==Arm7HandSample.Pairs*2,"trace cursor="+p.NextFrameIndex+" invalid pairs="+lost);
            Expect(excursion.Min()>5,"index bend L/R degrees="+excursion[0]+"/"+excursion[1]);
            bool live=p.TryLoadJsonl(sample,out _)&&p.Play();
            for(int i=0;i<12&&live&&p.NextFrameIndex==0;i++)yield return null;
            Expect(live&&p.NextFrameIndex>0,"play via original player");
            p.Stop();
            yield return SceneManager.LoadSceneAsync(UnifiedDesk.Paths[0],LoadSceneMode.Single);
            for(int i=0;i<8;i++)yield return null;
            var shelf=FindObjectOfType<HandTaskShelf>();
            if(shelf)
            {
                shelf.Choose("PourMilk");
                float deadline=Time.realtimeSinceStartup+40;
                while(shelf.Loading&&Time.realtimeSinceStartup<deadline)yield return null;
                for(int i=0;i<20;i++)yield return null;
                yield return end;
                Expect(!shelf.Loading&&shelf.Current=="PourMilk"&&desk&&desk.ManualMode&&desk.ManualContactReady,"task idle "+shelf.Current);
                Capture("06-task-idle",true);
                for(int j=0;j<10;j++)
                {
                    marks=true;yield return null;yield return end;
                    Expect(observed&&observed==desk,"observer attach "+j);
                    marks=false;yield return null;yield return end;
                    Expect(!observed&&touch.Count==0,"observer release "+j);
                }
                mode=0;yield return null;yield return end;Capture("07-task-bare",false);
            }
            else Expect(false,"task shelf");
            yield return SceneManager.LoadSceneAsync(0,LoadSceneMode.Single);
            for(int i=0;i<5;i++)yield return null;
            Expect(!GameObject.Find("B39 Left")&&!GameObject.Find("B39 Right")&&!lens&&!fill&&mounts.All(x=>x==null),"menu cleanup");
            for(int j=0;j<10;j++)
            {
                yield return SceneManager.LoadSceneAsync(UnifiedDesk.Paths[1],LoadSceneMode.Single);
                for(int i=0;i<6;i++)yield return null;
                var replay=Player;
                bool ready=replay&&replay.TryLoadJsonl(sample,out _)&&replay.Play();
                Expect(ready,"re-enter replay "+j);
                mode=2;fineHand=true;yield return null;yield return end;
                Expect(Count(0)>0&&Count(1)>0&&surfaces.All(s=>s!=null&&s.CameraReady),"rebind "+j);
                if(replay)replay.Stop();
                mode=0;fineHand=false;yield return null;yield return end;
                Expect(Count(0)+Count(1)==0&&skins.All(s=>s&&!s.forceRenderingOff),"cancel "+j);
                yield return SceneManager.LoadSceneAsync(0,LoadSceneMode.Single);
                for(int i=0;i<5;i++)yield return null;
                Expect(!lens&&!fill&&!detail&&surfaces.All(s=>s==null)&&mounts.All(m=>m==null)&&
                    !GameObject.Find("B39 Left")&&!GameObject.Find("B39 Right")&&
                    !GameObject.Find("B · 精细掌指显示")&&FindObjectsOfType<Arm7ReplayWear>().Length==1,
                    "return "+j+" native reserved bytes "+UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong());
            }
            Debug.Log("[BReplay] complete "+ok);Application.Quit(ok?0:1);
        }
    }
}
#endif
