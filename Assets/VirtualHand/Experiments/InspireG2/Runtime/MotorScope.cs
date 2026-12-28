using System;
using System.Linq;
using UnityEngine;

namespace Neuralife.G2
{
    public partial class HandSyncLab
    {
        // Rasterize only on new samples, independent from the 40 Hz motion tick.
        Texture2D scopeImage;
        readonly Color32[] pixels=new Color32[256*216];
        int drawnSeq=-1;
        void Plot()
        {
            if(!scopeImage)scopeImage=new Texture2D(256,216,TextureFormat.RGBA32,false);
            for(int y=0;y<216;y++)
                for(int x=0;x<256;x++)pixels[y*256+x]=y%18==0||x%32==0?grid:bg;
            for(int k=0;k<3;k++)
            {
                var data=traces[k].ToArray();
                if(data.Length==0)continue;
                double mean=data.Average(), limit=Math.Max(data.Max()-mean,mean-data.Min());
                int last=0;
                for(int x=0;x<256;x++)
                {
                    int i=x*(data.Length-1)/255;
                    int y=180-72*k+(int)(27*(data[i]-mean)/Math.Max(1e-18,limit));
                    if(x==0)last=y;
                    for(int j=Math.Min(y,last);j<=Math.Max(y,last);j++)pixels[256*j+x]=k==1?cyan:blue;
                    last=y;
                }
            }
            scopeImage.SetPixels32(pixels);scopeImage.Apply(false);
            drawnSeq=lastScope;
        }
        void DrawScope(MotorPacket p)
        {
            Fill(new Rect(24,220,291,480),panel);
            Text(40,237,"EEG    /    C3    C4    Cz",18,cyan,260);
            bool available=motorReady && !Trial.Stopped && lastScope>=0;
            if(available)
            {
                if(drawnSeq!=lastScope || !scopeImage)Plot();
                GUI.DrawTexture(new Rect(41,280,256,216),scopeImage);
                Text(40,499,$"最近 {((double)traces[0].Count/p.hz.Value):F1} s    ·    {p.unit}    ·    独立缩放",14,muted,263);
            }
            else Text(45,355,"未提供原始通道",17,muted,240);
            Text(40,539,"平均功率谱    /    1 – 40 Hz",16,Color.white,263);
            if(available && spectrum!=null)
            {
                double peak=spectrum.Max();
                for(int i=0;i<40;i++)
                {
                    float h=(float)(68*spectrum[i]/Math.Max(peak,1e-32));
                    Fill(new Rect(42+i*6.35f,646-h,4.6f,h),i>=7 && i<30?cyan:blue);
                }
            }
            else Text(41,586,"频谱不可用",16,muted,254);
            Text(40,658,"信号质量    "+(p?.quality=="lost"?"丢失":available?"有效":"—"),16,available?cyan:gold,260);
        }
    }
}
