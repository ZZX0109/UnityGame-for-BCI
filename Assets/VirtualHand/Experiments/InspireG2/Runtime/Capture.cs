using System;
using System.IO;
using System.Collections;
using UnityEngine;
namespace Neuralife.G2
{
    public partial class InspireLab
    {
        IEnumerator Start()
        {
            if(Application.platform!=RuntimePlatform.WindowsPlayer)yield break;
            var args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-g2-capture");
            if(i<0||i+1>=args.Length)yield break;
            string path=args[i+1];Directory.CreateDirectory(path);
            Application.runInBackground=true;
            yield return new WaitForSecondsRealtime(4f);
            Switch(Feed.Manual);knobs=new float[13];paused=true;
            for(int j=0;j<50;j++)Advance();
            foreach(string name in new[]{"open","pinch","foam","offline","points"})
            {
                if(name=="pinch")SetPinch(.97f);
                if(name=="foam")
                {
                    SetPinch(0);
                    for(int j=0;j<45;j++)Advance();
                    setup.fixture=Fixture.Foam;
                    for(int j=0;j<70;j++){SetPinch(j/69f);Advance();}
                }
                if(name=="offline")setup.offline=true;
                if(name=="points"){setup=new Setup();Switch(Feed.Points);paused=true;for(int j=0;j<115;j++)Advance();}
                for(int j=0;j<45;j++)Advance();
                for(int k=0;k<8;k++)yield return null;
                yield return new WaitForEndOfFrame();
                var image=ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(path,name+".png"),image.EncodeToPNG());
                Debug.Log("[G2] "+name+" "+image.width+"x"+image.height+" gap="+fk.Gap+" bilateral="+shown.feedback.bilateral);
                Destroy(image);
            }
            Application.Quit();
        }
    }
}
