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
        IEnumerator Check(string dir)
        {
            bool ok=true;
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
                var shot=ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(dir,name+".png"),shot.EncodeToPNG());Destroy(shot);
            }
            var end=new WaitForEndOfFrame();
            var p=Player;
            if(!p||!p.TryLoad(out _)){Debug.LogError("[BReplay] missing demo");Application.Quit(2);yield break;}
            Expect(p.FrameCount==12&&p.HandControlFrameCount==0,"original records="+p.FrameCount+" hand="+p.HandControlFrameCount);
            yield return end;Capture("01-original",true);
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
            int lost=0;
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
                if(tick%Arm7HandSample.Rate==0)Capture("04-pose-"+(tick/Arm7HandSample.Rate).ToString("00"),true);
                if(tick==0)
                {
                    mode=1;yield return null;yield return end;Capture("05-fingers",true);
                    side=1;yield return null;yield return end;Expect(Count(0)==0&&Count(1)>0,"right only");
                    side=0;yield return null;yield return end;Expect(Count(1)==0&&Count(0)>0,"left only");
                    mode=2;side=2;
                }
            }
            Expect(lost==0&&p.NextFrameIndex==Arm7HandSample.Pairs*2,"trace cursor="+p.NextFrameIndex+" invalid pairs="+lost);
            Expect(excursion.Min()>5,"index bend L/R degrees="+excursion[0]+"/"+excursion[1]);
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
                mode=0;yield return null;yield return end;Capture("07-task-bare",false);
            }
            else Expect(false,"task shelf");
            yield return SceneManager.LoadSceneAsync(0,LoadSceneMode.Single);
            for(int i=0;i<5;i++)yield return null;
            Expect(!GameObject.Find("B39 Left")&&!GameObject.Find("B39 Right")&&!lens&&mounts.All(x=>x==null),"menu cleanup");
            Debug.Log("[BReplay] complete "+ok);Application.Quit(ok?0:1);
        }
    }
}
#endif
