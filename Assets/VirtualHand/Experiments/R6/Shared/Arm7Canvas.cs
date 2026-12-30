using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Neuralife.Integration
{
    // Offline recorder for a minimized desktop. Shared layout, data and live camera with Arm7Desk.
    internal sealed class Arm7Canvas : IDisposable
    {
        readonly GameObject root;
        readonly Canvas canvas;
        readonly Font font;
        readonly Camera camera;
        readonly RenderTexture target;
        readonly Texture2D pixels;
        readonly List<RawImage> sprites=new List<RawImage>();
        readonly List<Text> texts=new List<Text>();
        int n,m;
        public Arm7Canvas(Font typeface){
            font=typeface;
            root=new GameObject("Arm7 offline capture");
            camera=root.AddComponent<Camera>();
            camera.enabled=false;camera.cullingMask=1<<30;camera.orthographic=true;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
            camera.stereoTargetEye=StereoTargetEyeMask.None;
            camera.targetTexture=target=new RenderTexture(1280,800,24);
            pixels=new Texture2D(1280,800,TextureFormat.RGB24,false);
            canvas=new GameObject("Arm7 evidence",typeof(RectTransform),typeof(Canvas)).GetComponent<Canvas>();
            canvas.gameObject.layer=30;canvas.transform.SetParent(root.transform,false);
            canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=1;
        }
        public void Begin(){n=m=0;}
        T Place<T>(List<T> pool,int i,Rect r,float angle=0) where T:Graphic
        {
            if(i==pool.Count){
                var o=new GameObject("element",typeof(RectTransform));o.layer=30;
                o.transform.SetParent(canvas.transform,false);
                var element=o.AddComponent<T>();element.raycastTarget=false;pool.Add(element);
            }
            var x=pool[i];x.enabled=true;
            var tr=x.rectTransform;
            tr.SetAsLastSibling();
            tr.pivot=tr.anchorMin=tr.anchorMax=new Vector2(0,1);
            tr.anchoredPosition=new Vector2(r.x,-r.y);tr.sizeDelta=r.size;
            tr.localRotation=Quaternion.Euler(0,0,angle);
            return x;
        }
        public void Fill(Rect r,Color c,Texture src=null,float angle=0)
        {
            var x=Place(sprites,n++,r,angle);
            x.color=c;x.texture=src?src:Texture2D.whiteTexture;
        }
        public void Label(Rect r,string value,int size,Color c,bool centre,bool bold){
            var text=Place(texts,m++,r);
            text.font=font;text.fontSize=size;text.color=c;text.text=value;
            text.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            text.alignment=centre?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft;
            text.horizontalOverflow=HorizontalWrapMode.Overflow;text.verticalOverflow=VerticalWrapMode.Overflow;
        }
        public void Save(string path)
        {
            for(int i=n;i<sprites.Count;i++)sprites[i].enabled=false;
            for(int i=m;i<texts.Count;i++)texts[i].enabled=false;
            Canvas.ForceUpdateCanvases();
            var old=RenderTexture.active;
            try{
                camera.Render();RenderTexture.active=target;
                pixels.ReadPixels(new Rect(0,0,1280,800),0,0);pixels.Apply();
                var png=pixels.EncodeToPNG();
                if(png.Length<25000)throw new IOException("empty render "+path);
                File.WriteAllBytes(path,png);
            }finally{RenderTexture.active=old;}
        }
        public void Dispose(){
            camera.targetTexture=null;target.Release();BWearPreview.Release(target);
            BWearPreview.Release(pixels);BWearPreview.Release(root);
        }
    }
}
