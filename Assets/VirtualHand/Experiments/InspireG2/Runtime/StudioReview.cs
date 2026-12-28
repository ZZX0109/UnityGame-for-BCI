using System.Collections;
using System.IO;
using UnityEngine;
namespace Neuralife.G2 {
    public sealed partial class EEGStudio {
        IEnumerator Review(){
            yield return new WaitForSecondsRealtime(.7f);Snap("Idle");yield return new WaitForSecondsRealtime(.35f);record=true;
            Begin();yield return Ready();
            foreach(float v in new[]{9f,5f,2.7f,5f}){knobs.amp=v;yield return new WaitForSecondsRealtime(1.85f);Snap("RH"+v+"-"+requested);}
            knobs.amp=2.7f;yield return new WaitForSecondsRealtime(.85f);
            Stop("断流");var stopped=Numbers(motion.q);yield return new WaitForSecondsRealtime(.4f);Snap("Gap");Debug.Log("[Studio] gap-held="+(Numbers(motion.q)==stopped));yield return new WaitForSecondsRealtime(.25f);
            Select(2,2,1);knobs.amp=2.7f;Begin();yield return Ready();yield return new WaitForSecondsRealtime(1.8f);Snap("Arm");yield return new WaitForSecondsRealtime(.35f);
            locks=127;motion.setup.armLocks=locks;motion.Halt("lock");yield return new WaitForSecondsRealtime(.8f);Snap("Lock");yield return new WaitForSecondsRealtime(.25f);
            motion.setup.armLocks=locks=0;motion.Halt("release");yield return new WaitForSecondsRealtime(.5f);Snap("Unlock");yield return new WaitForSecondsRealtime(.25f);
            Select(0,0,1);Begin();yield return Ready();yield return new WaitForSecondsRealtime(1.8f);Snap("Human");yield return new WaitForSecondsRealtime(.35f);
            Select(0,1,2);Begin();yield return Ready();yield return new WaitForSecondsRealtime(1.7f);Snap("Fingers");yield return new WaitForSecondsRealtime(.25f);
            if(proc!=null)proc.Kill();yield return new WaitForSecondsRealtime(.5f);Snap("Killed");yield return new WaitForSecondsRealtime(.2f);
            string gdf=System.Environment.GetEnvironmentVariable("STUDIO_REVIEW_GDF");
            if(!string.IsNullOrEmpty(gdf)){
                Select(1,0,1);history=true;file=gdf;record=false;Begin();yield return Ready();yield return new WaitForSecondsRealtime(3.65f);Snap("History");
                Debug.Log("[Studio] historical "+row?.seq+" score="+row?.score+" ms="+row?.ms+" elapsedSinceSubmitMs="+((motion.current?.feedback-motion.current?.apply)*1000));
            }
            yield return new WaitForSecondsRealtime(.35f);Application.Quit();
        }
        IEnumerator Ready(){double t=Now;while(!ready&&proc!=null&&Now-t<20)yield return null;}
        void Snap(string name){Debug.Log("[Studio] "+name+" "+state+" "+result+" "+Advice()+" "+Numbers(feedback?.actual)+" "+motion.Tcp+" "+body.IsReady+" "+body.LastAdmissionError);ScreenCapture.CaptureScreenshot(Path.Combine(review,name+".png"));}
    }
}
