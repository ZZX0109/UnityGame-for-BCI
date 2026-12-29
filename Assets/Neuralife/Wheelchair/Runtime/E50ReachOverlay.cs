using UnityEngine;
using UnityEngine.UI;

namespace Neuralife.Wheelchair
{
    // Non-interactive screen overlay. UI layer only, no colliders, input actions
    // or extra cameras. The map is a plan view with the driver at the bottom.
    internal sealed class E50ReachOverlay
    {
        const int W=266,H=81;
        const float MinZ=4.064f, MaxZ=4.616f, MinX=1.995f, MaxX=2.163f;
        readonly WheelchairIndoor room;
        readonly GameObject root;
        readonly RectTransform panel;
        readonly CanvasScaler scaler;
        readonly Font font;
        readonly bool ownsFont;
        readonly Texture2D map;
        readonly Color32[] pixels=new Color32[W*H];
        readonly Image accent;
        readonly Text heading,title,reason,action,legend;
        readonly RawImage graph;
        readonly Text[] markers=new Text[6];
        static readonly Color32 Teal=new Color32(81,232,194,255),Orange=new Color32(255,182,96,255),
            Paper=new Color32(238,248,252,255),Soft=new Color32(170,195,213,255);
        int lastCheck=-1;
        ReachState lastState;
        bool lastLocked,lastBatch;

        static T Element<T>(Transform parent,string name,int x,int y,int w,int h) where T:Graphic
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(CanvasRenderer),typeof(T));
            go.layer=5;
            var t=go.GetComponent<RectTransform>();
            t.SetParent(parent,false); t.anchorMin=t.anchorMax=t.pivot=new Vector2(0,1);
            t.anchoredPosition=new Vector2(x,-y); t.sizeDelta=new Vector2(w,h);
            var graphic=go.GetComponent<T>();graphic.raycastTarget=false;return graphic;
        }
        Text Label(string name,int x,int y,int w,int h,int size,Color color)
        {
            var text=Element<Text>(panel,name,x,y,w,h);
            text.font=font;text.fontSize=size;text.color=color;text.alignment=TextAnchor.MiddleLeft;
            text.horizontalOverflow=HorizontalWrapMode.Wrap;
            text.verticalOverflow=VerticalWrapMode.Truncate;
            return text;
        }

        internal E50ReachOverlay(WheelchairIndoor owner,Camera camera)
        {
            room=owner;
            root=new GameObject("E50 reach practice",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler));
            root.layer=5;
            root.transform.SetParent(room.transform,false);
            var canvas=root.GetComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceCamera;
            canvas.worldCamera=camera;canvas.planeDistance=.16f;canvas.sortingOrder=80;
            scaler=root.GetComponent<CanvasScaler>();
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei"},16);
            ownsFont=font!=null;
            if(!font)font=Resources.Load<Font>("Fonts/NotoSansCJK_Subset");
            var bg=Element<Image>(root.transform,"Practice only",12,195,294,249);
            bg.color=new Color32(9,25,41,247);panel=bg.rectTransform;
            accent=Element<Image>(panel,"State",0,0,4,249);
            heading=Label("Layout",14,6,275,22,13,Soft);
            title=Label("Readiness",14,28,270,28,18,Paper);
            reason=Label("Clearance",14,55,273,23,14,Paper);
            map=new Texture2D(W,H,TextureFormat.RGBA32,false){filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            graph=Element<RawImage>(panel,"Reach at tray height",14,84,W,H);graph.texture=map;
            for(int i=0;i<markers.Length;i++)
            {
                var t=markers[i]=Label("Target "+i,0,0,24,22,14,Paper);
                t.alignment=TextAnchor.MiddleCenter;t.fontStyle=FontStyle.Bold;
                t.gameObject.AddComponent<Outline>().effectColor=new Color(0,.08f,.12f,.95f);
            }
            legend=Label("Legend",14,167,274,21,12,Soft);
            action=Label("Next step",14,190,270,53,14,Paper);
        }

        internal void Hide() { if(root && root.activeSelf)root.SetActive(false); }
        internal void Dispose()
        {
            if(root)Object.Destroy(root);
            if(map)Object.Destroy(map);
            if(ownsFont && font)
                Object.Destroy(font);
        }
        static string Phase(ReachStage phase) => phase==ReachStage.Pickup?"抓取":phase==ReachStage.Lift?"抬起":
            phase==ReachStage.Transport?"搬运":"放低";
        static string Distance(float metres) => (1000*Mathf.Abs(metres)).ToString("0.0")+" mm";
        string Suggest(ReachAdvice hint)
        {
            var delta=room.Axle.InverseTransformPoint(hint.SuggestedAxle);
            float turn=Mathf.DeltaAngle(room.Axle.eulerAngles.y,hint.SuggestedYaw);
            string dir=Mathf.Abs(turn)>.1f?(turn>0?"右转 ":"左转 ")+Mathf.Abs(turn).ToString("0.#")+"°":
                Mathf.Abs(delta.x)>.001f?(delta.x>0?"停车位向右移 ":"停车位向左移 ")+Distance(delta.x):
                (delta.z>0?"向前 ":"后退 ")+Distance(delta.z);
            return "建议重新停车  ·  "+dir+"\n预计最小余量 "+Distance(hint.SuggestedMargin)+"，到位后复核";
        }
        void Marker(int index,Vector3 point,string label,Color color)
        {
            var t=markers[index];
            t.enabled=true;
            float x=(MaxZ-point.z)/(MaxZ-MinZ)*W;
            float y=(MaxX-point.x)/(MaxX-MinX)*H;
            t.rectTransform.anchoredPosition=new Vector2(14+x-12,-84-y+11);
            t.text=label;t.color=color;
        }

        void Map(E50Workspace ws,ReachAdvice hint)
        {
            var shoulder=room.Axle.TransformPoint(E50Workspace.ShoulderLocal(room.profile));
            var desk=room.Cup;
            var bounds=desk.TableBounds;
            var start=desk.SingleStart;
            for(int y=0;y<H;y++)
            {
                var x=Mathf.Lerp(MinX,MaxX,(y+.5f)/H);
                bool raised=hint.Batch && x>=2.081f;
                float surface=raised?desk.LayoutPad(1,true).y+desk.PadRestHeight:start.y;
                for(int i=0;i<W;i++)
                {
                    var z=Mathf.Lerp(MaxZ,MinZ,(i+.5f)/W);
                    var v=new Vector3(x,surface,z);
                    float m=E50Workspace.Margin(shoulder,v,room.tableReachMetres);
                    v.y=ws.Routes[0].LiftY;
                    m=Mathf.Min(m,E50Workspace.Margin(shoulder,v,room.tableReachMetres));
                    var c=x<bounds.min.x+desk.Radius || z+TableCup.GripOffset.z<bounds.min.z+.012f?
                        new Color32(21,39,56,255):Mathf.Abs(m)<.0009f?Paper:
                        m<0?new Color32(117,55,49,255):m<.008f?new Color32(129,96,49,255):
                        new Color32(21,95,88,255);
                    if(i%32==0 || y%20==0){c.r+=6;c.g+=6;c.b+=3;}
                    pixels[y*W+i]=c;
                }
            }
            map.SetPixels32(pixels);map.Apply(false,false);
            for(int i=0;i<ws.Count;i++)
            {
                var r=ws.Routes[i]; var check=ws.Checks[i];
                var tint=check.State==ReachState.Ready?Teal:check.State==ReachState.Complete?Soft:Orange;
                if(!r.Done)Marker(2*i,r.Start,(i+1).ToString(),Paper);
                Marker(2*i+1,r.End,r.Done?"✓":TableCup.PadName(r.Slot),tint);
            }
        }

        internal void Show(E50Workspace ws,ReachAdvice hint)
        {
            if(hint.State==ReachState.Off){Hide();return;}
            if(!root.activeSelf)root.SetActive(true);
            float scale=Mathf.Clamp(Mathf.Min(Screen.width/900f,Screen.height/640f),.78f,1.45f);
            scaler.scaleFactor=scale;
            panel.anchoredPosition=new Vector2(12,-Mathf.Min(196/scale,Screen.height/scale-257));
            if(lastCheck==room.ReachChecks && lastState==hint.State && lastLocked==hint.Locked && lastBatch==hint.Batch)return;
            lastCheck=room.ReachChecks;lastState=hint.State;lastLocked=hint.Locked;lastBatch=hint.Batch;
            bool waiting=hint.State==ReachState.NotParked;
            bool ok=hint.State==ReachState.Ready || hint.State==ReachState.Complete;
            heading.text=(hint.Batch?"三杯":"单杯")+(hint.Locked?"练习":"预览")+"     F7 关闭    "+(hint.Locked?"驾驶已锁定":"F8 切换布局");
            title.color=accent.color=waiting?Soft:ok?Teal:Orange;
            title.text=hint.State switch {
                ReachState.NotParked=>"未停稳 · 等待驻车",
                ReachState.Occluded=>"看不清目标",
                ReachState.Blocked=>"取放路径有遮挡",
                ReachState.EndpointOut=>"目标超出手臂范围",
                ReachState.PathOut=>"搬运途中超距",
                ReachState.Complete=>"已放稳全部杯子",
                _=>"当前位置可尝试"
            };
            reason.text=waiting?"通过门口，在桌前稳停 0.5 秒":hint.State==ReachState.Complete?"本轮取放完成":
                "垫 "+TableCup.PadName(hint.Slot)+" · "+Phase(hint.Stage)+"   "+
                (hint.Obstacle!=null?(hint.Obstacle=="outside_view"?"不在视野内":"存在遮挡"):
                (hint.Margin<0?"还差 ":"最小余量 ")+Distance(hint.Margin));
            foreach(var t in markers)t.enabled=false;
            graph.enabled=legend.enabled=!waiting;
            panel.sizeDelta=new Vector2(294,waiting?88:249);
            accent.rectTransform.sizeDelta=new Vector2(4,waiting?88:249);
            action.enabled=!waiting;
            if(waiting)return;
            Map(ws,hint);
            legend.text="桌面距离   绿 范围内   黄 临界   红 超距";
            action.text=hint.Locked?(room.Cup.Holding?"持杯中，保持驻车。\n按桌面任务提示放稳或取消。":
                ok?"驾驶已锁定，按任务提示操作。":"先结束或取消任务。\n退出桌面后再评估停车位置。"):
                hint.HasSuggestion?Suggest(hint):ok?"已检查参考路径，实际取放仍需验证。\nC 进入桌面"+(hint.Batch?"，N 开始三杯":""):
                hint.Obstacle=="outside_view"?"按 Home 恢复驾驶视角，再复核。":"附近未找到合适位置。\n退出任务后重新停车并检查遮挡。";
        }
    }
}
