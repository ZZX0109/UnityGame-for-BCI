#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.Integration
{
    // Only installed by the offline desktop build with explicit capture flags.
    // Observe the player after rendering. No score, pose or input is written here.
    internal sealed class DemoCapture : MonoBehaviour
    {
        string output, revision;
        StreamWriter trace;
        Texture2D pixels;
        RenderTexture target;
        Camera eye;
        E50Demo drive;
        AdlPresetPlayer slicer;
        BilateralTaskMenu cutMenu;
        int image, last, started, errors;
        bool cut, stopping, complete, passed;
        float timeout;
        string phase="menu", caption="";
        GUIStyle title, details;
        Font font;

        internal static bool Begin(UnifiedDesk owner, HandTaskShelf shelf, string[] args, Font font)
        {
            int path=Array.IndexOf(args,"--a-record");
            if(path<0)return false;
            int order=Array.IndexOf(args,"--e50-demo");
            bool cut=Array.IndexOf(args,"--a-cut-demo")>=0;
            bool chair=Array.IndexOf(args,"--e50")>=0;
            if(path+1>=args.Length || !Path.IsPathRooted(args[path+1]) ||
               Directory.Exists(args[path+1]) || File.Exists(args[path+1]) ||
               Array.IndexOf(args,"-neuralifeSmoke")>=0 || Array.IndexOf(args,"-g2-arm")>=0 ||
               Array.IndexOf(args,"--wheelchair-replay")>=0 ||
               (cut ? chair || order>=0 : !chair || order<0 || order+1>=args.Length ||
                      Array.IndexOf(new[]{"B","K","L","retry"},args[order+1])<0))
            {
                Debug.LogError("[A-Record] Need new absolute directory and exactly one desktop demo");
                Application.Quit(2);
                return true;
            }
            var monitor=owner.gameObject.AddComponent<DemoCapture>();
            monitor.output=args[path+1];
            monitor.cut=cut;
            monitor.revision=owner.revision;
            monitor.font=font;
            monitor.Prepare();
            if(cut)monitor.StartCoroutine(monitor.RunCut(owner,shelf));
            return cut;
        }

        void Prepare()
        {
            Directory.CreateDirectory(output);
            trace=new StreamWriter(Path.Combine(output,"frames.tsv"),false,System.Text.Encoding.UTF8);
            trace.WriteLine("image\tunityFrame\tfixedTime\tsourceFrame\tphase\tcaption\tcursorX\tcursorY\theld");
            Application.runInBackground=true;
            Application.logMessageReceived+=Check;
            QualitySettings.vSyncCount=0;
            Application.targetFrameRate=-1;
            Time.captureDeltaTime=Time.fixedDeltaTime;
            timeout=Time.realtimeSinceStartup+420;
            started=Time.frameCount;
            Debug.Log("[A-Record] "+revision+" input="+(cut?"ADL preset":"synthetic desktop")+
                " dt="+Time.captureDeltaTime.ToString("R",CultureInfo.InvariantCulture));
            StartCoroutine(Capture());
        }

        IEnumerator RunCut(UnifiedDesk owner,HandTaskShelf shelf)
        {
            yield return null;
            yield return owner.OpenCaptureDesk();
            shelf.Choose("CutPotato");
            while(shelf.Loading)yield return null;
            yield return new WaitForSeconds(1.2f);
            slicer=FindObjectOfType<AdlPresetPlayer>();
            var lab=FindObjectOfType<PhysicalGraspLabDriver>();
            if(shelf.Error.Length>0 || shelf.Current!="CutPotato" || !lab || !lab.ManualContactReady ||
               !slicer || slicer.Running || !slicer.Play())
            {
                Finish(false,"cut startup failed "+shelf.Error+" current="+shelf.Current+
                    " ready="+(lab && lab.ManualContactReady)+" player="+(slicer?slicer.Message:"absent"));
                yield break;
            }
            cutMenu=slicer.GetComponent<BilateralTaskMenu>();
            eye=lab.experimentCamera;
            while(slicer && slicer.Running && !slicer.Completed)yield return null;
            passed=slicer && slicer.Completed && slicer.Scored && slicer.Frame==slicer.Total &&
                lab.executor.ActiveBindingCount==0 && cutMenu &&
                cutMenu.CutSliceCount==3;
            complete=true;
            Debug.Log("[A-Record] cut complete="+passed+" step="+(slicer?slicer.Frame:-1));
        }

        void Check(string text,string stack,LogType type)
        {
            if(type==LogType.Error || type==LogType.Exception || type==LogType.Assert)errors++;
        }

        void Update()
        {
            if(stopping)return;
            if(Time.realtimeSinceStartup>timeout || Time.frameCount-started>16000)
            {
                Finish(false,"timeout");
                return;
            }
            if(!cut && !drive)drive=FindObjectOfType<E50Demo>();
            if(drive)
            {
                complete=drive.Completed;
                passed=drive.Passed;
                phase=drive.Phase;
                caption=drive.Caption;
            }
            if(slicer && cutMenu)
            {
                int count=cutMenu.CutSliceCount;
                bool bound=cutMenu.HasAnyBinding;
                phase=complete?"end":"slice-"+count+(bound?"-bound":"-free");
                caption=complete?slicer.Message:
                    (count==0 && !bound?"双手接近土豆与刀柄":
                    count<3?"已切 "+count+" / 3 片，观察刀刃与土豆":
                    bound?"已切 3 / 3 片，放回刀具":"双手已松开，观察切片与砧板");
            }
        }

        void OnGUI()
        {
            if(!drive && !slicer)return;
            if(title==null)
            {
                title=new GUIStyle(GUI.skin.label){font=font,fontSize=17,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleLeft};
                details=new GUIStyle(title){fontSize=15,fontStyle=FontStyle.Normal,clipping=TextClipping.Clip};
            }
            int depth=GUI.depth;
            var color=GUI.color;
            GUI.depth=-200;
            float width=Mathf.Min(508f,Screen.width*.39f);
            var box=new Rect(cut?Screen.width-width-18:(Screen.width-width)*.5f,16,width,67);
            GUI.color=new Color(.025f,.09f,.13f,.96f);
            GUI.DrawTexture(box,Texture2D.whiteTexture);
            GUI.color=new Color(.29f,.90f,.78f);
            GUI.DrawTexture(new Rect(box.x,box.y,4,box.height),Texture2D.whiteTexture);
            string tag=cut?"切土豆   /   双手预设回放":"E50   /   未标定   /   合成输入 · "+drive.Route;
            GUI.Label(new Rect(box.x+16,box.y+5,width-22,27),tag,title);
            GUI.color=Color.white;
            GUI.Label(new Rect(box.x+16,box.y+32,width-22,28),caption,details);
            GUI.color=color;
            GUI.depth=depth;
        }

        IEnumerator Capture()
        {
            var end=new WaitForEndOfFrame();
            int tail=0;
            while(!stopping)
            {
                yield return end;
                if(stopping)yield break;
                if(!drive && !slicer)continue;
                if(last!=0 && Time.frameCount!=last+1){Finish(false,"frame discontinuity");yield break;}
                last=Time.frameCount;
                if(!eye)eye=Camera.main;
                if(!eye || !eye.isActiveAndEnabled){Finish(false,"missing camera");yield break;}
                if(!pixels)
                {
                    pixels=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
                    target=new RenderTexture(pixels.width,pixels.height,24,RenderTextureFormat.ARGB32);
                    target.Create();
                    Debug.Log($"[A-Record] camera={eye.name} size={pixels.width}x{pixels.height} source=offscreen");
                }
                if(pixels.width!=Screen.width || pixels.height!=Screen.height)
                {
                    Finish(false,"screen resized");yield break;
                }
                // Hidden Windows swap chains have no readable back buffer.
                // Capture the actual camera once per step, preserving the
                // live pointer coordinates for the separate caption track.
                var prev=RenderTexture.active;
                var surface=eye.targetTexture;
                try
                {
                    eye.targetTexture=target;
                    eye.Render();
                    RenderTexture.active=target;
                    pixels.ReadPixels(new Rect(0,0,pixels.width,pixels.height),0,0,false);
                }
                finally { eye.targetTexture=surface; RenderTexture.active=prev; }
                File.WriteAllBytes(Path.Combine(output,image.ToString("D6")+".jpg"),pixels.EncodeToJPG(92));
                trace.WriteLine(string.Join("\t",image,last,Time.fixedTimeAsDouble.ToString("R",CultureInfo.InvariantCulture),
                    cut?slicer.Frame:drive.Frame,phase,(caption??"").Replace('\n',' ').Replace('\r',' ').Replace('\t',' '),
                    drive && drive.CursorVisible ? Mathf.RoundToInt(drive.Cursor.x) : -1,
                    drive && drive.CursorVisible ? Screen.height-Mathf.RoundToInt(drive.Cursor.y) : -1,
                    drive && drive.CursorHeld ? 1 : 0));
                image++;
                if(image%50==0)trace.Flush();
                if(complete && ++tail>=50){Finish(passed,"done");yield break;}
            }
        }

        void Finish(bool ok,string reason)
        {
            if(stopping)return;
            stopping=true;
            Application.logMessageReceived-=Check;
            trace?.Dispose();
            trace=null;
            ok &= errors==0 && image>50;
            Debug.Log("[A-Record] "+(ok?"PASS":"FAIL")+" frames="+image+" errors="+errors+" reason="+reason);
            Application.Quit(ok?0:2);
        }
        void OnDestroy()
        {
            Application.logMessageReceived-=Check;
            trace?.Dispose();
            if(pixels)Destroy(pixels);
            if(target){target.Release();Destroy(target);}
        }
    }
}
#endif
