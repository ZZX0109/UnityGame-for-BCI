using System;
using System.Reflection;
using UnityEngine;

namespace Neuralife.Rehab
{
    public sealed partial class RehabView
    {
        Camera portrait;
        SkinnedMeshRenderer skin;
        RenderTexture texture;
        GameObject bust;
        bool reverse;
        AudioSource sound;
        double sampleTime;
        int[] channel;
        string draft="";
        object voice;
        // SAPI uses a local installed voice only. Force plain text and asynchronous synthesis.
        bool Speak(string value)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try
            {
                var type=Type.GetTypeFromProgID("SAPI.SpVoice");
                if(type==null) return false;
                if(voice==null) voice=Activator.CreateInstance(type);
                type.InvokeMember("Speak",BindingFlags.InvokeMethod,null,voice,new object[]{value,19});
                return true;
            }
            catch(Exception) {warn="本机语音不可用"; }
#endif
            return false;
        }
        void Silence()
        {
            if(sound) sound.Stop();
            if(voice==null) return;
            try { voice.GetType().InvokeMember("Speak",BindingFlags.InvokeMethod,null,voice,new object[]{"",3}); }
            catch(Exception) {warn="语音停止未确认";}
            voice=null;
        }
        void ReleaseDevice()
        {
            Silence();
            if(texture) {portrait.targetTexture=null;texture.Release();Destroy(texture);}
            if(sound && sound.clip) Destroy(sound.clip);
            if(bust)Destroy(bust);
        }
        partial void ResetDevice()
        {
            Silence();draft="";sampleTime=0;
            if(Current is SpeechBoard board) board.LocalVoice=Speak;
            if(Current is Face && !bust)
            {
                var asset=Resources.Load<GameObject>("M10Face");
                if(asset) bust=Instantiate(asset);
                skin=bust?bust.GetComponentInChildren<SkinnedMeshRenderer>():null;
                if(!skin) {warn="形变网格缺失 · 使用示意图";return;}
                var mesh=skin.sharedMesh;
                channel=Array.ConvertAll(Face.Channels,name=>mesh.GetBlendShapeIndex(name));
                if(Array.Exists(channel,i=>i<0)) {warn="形变通道缺失 · 使用示意图";skin=null;return;}
                bust.transform.position=new Vector3(0,10,0);
                portrait=new GameObject("Face camera").AddComponent<Camera>();
                portrait.transform.SetParent(transform);
                portrait.orthographic=true;portrait.orthographicSize=skin.bounds.extents.y*1.12f;
                portrait.backgroundColor=new Color(.067f,.15f,.224f);
                portrait.clearFlags=CameraClearFlags.SolidColor;
                portrait.nearClipPlane=.001f;portrait.farClipPlane=20;
                texture=new RenderTexture(512,512,24);portrait.targetTexture=texture;
                var lamp=new GameObject("Soft key").AddComponent<Light>();
                lamp.type=LightType.Directional;lamp.intensity=1.15f;
                lamp.transform.SetParent(portrait.transform,false);
                lamp.transform.localRotation=Quaternion.Euler(25,-20,0);
            }
            PoseFace();
        }
        void PoseFace()
        {
            if(!(Current is Face face) || !skin || !portrait) return;
            portrait.transform.position=skin.bounds.center+Vector3.forward*(reverse?-2:2);
            portrait.transform.LookAt(skin.bounds.center);
            for(int i=0;i<5;i++)skin.SetBlendShapeWeight(channel[i],100*(float)(face.Values[i]??0));
        }
        partial void AfterInput()
        {
            if(Current.Locked) Silence();
            PoseFace();
            if(Current.Event!="audio") return;
            if(!sound)
            {
                sound=gameObject.AddComponent<AudioSource>();
                sound.spatialBlend=0;
                const int hz=24000;
                float[] pcm=new float[3600];
                for(int i=0;i<pcm.Length;i++)pcm[i]=.15f*Mathf.Sin(i*440*Mathf.PI*2/hz)*Mathf.Sin(i*Mathf.PI/pcm.Length);
                sound.clip=AudioClip.Create("Edge cue",pcm.Length,1,hz,false);
                sound.clip.SetData(pcm,0);
            }
            sound.panStereo=((Search)Current).Current.Body<0?-.85f:.85f;
            sound.Play();
        }
        partial void AdapterTick()
        {
            if(Current is SpeechBoard b && b.Source=="mouse" && b.Selected<0 && Now>=sampleTime)
            {
                float scale=Math.Min(Screen.width/1200f,Screen.height/720f);
                var p=Input.mousePosition;
                float x=(p.x-Screen.width*.5f)/scale+576,y=(Screen.height*.5f-p.y)/scale+256;
                int ms=(int)((Now-began)*1000);
                int previous=b.Gate.Candidate;
                b.Gaze(b.Hit(x,y),ms,true,"mouse");sampleTime=Now+.04;
                if(previous!=b.Gate.Candidate) Log();
            }
            if(Input.GetKeyDown(KeyCode.Space) && Current is SpeechBoard) Send("confirm");
            if(Current is Home h && h.Pending) Send("tick");
            if(Current is Navigation)
            {
                if(Input.GetKeyDown(KeyCode.UpArrow))Send("north");
                if(Input.GetKeyDown(KeyCode.DownArrow))Send("south");
                if(Input.GetKeyDown(KeyCode.LeftArrow))Send("west");
                if(Input.GetKeyDown(KeyCode.RightArrow))Send("east");
                if(Input.GetKeyDown(KeyCode.Return))Send("pick");
            }
            if(Current is Pedals pedal)
            {
                if(pedal.Replay)
                {
                    if(Now>=sampleTime){pedal.GaitFrame(pedal.Time+50);sampleTime=Now+.10;RecordSample();}
                    return;
                }
                if(Input.GetKeyDown(KeyCode.A)) Send("left");
                if(Input.GetKeyDown(KeyCode.D)) Send("right");
                if(Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.D)) Send("hold");
                if(Input.GetKeyUp(KeyCode.A) || Input.GetKeyUp(KeyCode.D)) Send("lift");
            }
        }
        partial void ExtraUI()
        {
            if(Current is SpeechBoard b)
            {
                Text(850,334,"鼠标驻留后按空格确认",Canvas.Blue,17,330);
                draft=GUI.TextField(new Rect(850,384,205,44),draft,6,new GUIStyle(GUI.skin.textField){font=font,fontSize=20});
                if(GUI.Button(new Rect(1064,384,106,44),"编辑",button) && !string.IsNullOrWhiteSpace(draft))
                {
                    int i=b.Scan>=0?b.Scan:0;
                    b.Phrases[i]=draft;draft="";Send("clear");
                }
                Text(850,440,"编辑扫描格，默认为第一格",Canvas.White,16,330);
            }
            if(Current is Face f && texture)
            {
                GUI.DrawTextureWithTexCoords(new Rect(34,130,376,352),texture,new Rect(f.Mirror?1:0,0,f.Mirror?-1:1,1));
                if(GUI.Button(new Rect(850,370,144,44),"切换视角",button)){reverse=!reverse;PoseFace();}
            }
        }
    }
}
