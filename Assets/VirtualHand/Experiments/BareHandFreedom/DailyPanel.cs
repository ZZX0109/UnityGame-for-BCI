using UnityEngine;
using UnityEngine.UI;

namespace Neuralife.VirtualHand
{
    internal sealed class DailyPanel
    {
        readonly RectTransform face;
        readonly Image[] tabs = new Image[6];
        readonly Text hint, state;
        readonly Image progress;
        readonly Font font;
        int hovered = -1;
        int lastStatus=-1;
        string lastFeedback;
        float dwell;
        static readonly Color Ink = new Color(.05f,.11f,.17f,.96f);
        static readonly Color Active = new Color(.01f,.44f,.43f);

        public DailyPanel(Transform table, Camera view, Font font)
        {
            this.font = font;
            var canvas = new GameObject("Task panel",typeof(RectTransform),typeof(Canvas)).GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = view;
            face = (RectTransform)canvas.transform;
            face.SetParent(table,false);
            face.localPosition = new Vector3(0,.315f,.29f);
            face.localScale = Vector3.one*.00048f;
            face.sizeDelta = new Vector2(1100,266);
            Block<Image>(0,0,1100,266).color = Ink;
            string[] names = { "套笔帽", "旋瓶盖", "倒牛奶", "切土豆", "端托盘", "重置" };
            for (int i=0; i<6; i++)
            {
                float x = (i-2.5f)*178f;
                tabs[i] = Block<Image>(x,85,168,66);
                Label(x,85,160,62,34).text = names[i];
            }
            hint = Label(0,-1,1060,74,42);
            state = Label(0,-85,1060,53,29);
            state.color = new Color(.68f,.87f,.95f);
            progress = Block<Image>(0,50,0,6);
            progress.color = Color.yellow;
        }

        T Block<T>(float x,float y,float w,float h) where T:Graphic
        {
            var item = new GameObject(typeof(T).Name,typeof(RectTransform),typeof(T)).GetComponent<T>();
            item.rectTransform.SetParent(face,false);
            item.rectTransform.anchoredPosition = new Vector2(x,y);
            item.rectTransform.sizeDelta = new Vector2(w,h);
            item.raycastTarget = false;
            return item;
        }

        Text Label(float x,float y,float w,float h,int size)
        {
            var text = Block<Text>(x,y,w,h);
            text.font = font;
            text.fontSize = text.resizeTextMaxSize = size;
            text.resizeTextMinSize = 20;
            text.resizeTextForBestFit = true;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            return text;
        }

        public int Point(Transform view,float dt)
        {
            var ray = new Ray(view.position,view.forward);
            int idx = -1;
            if (new Plane(face.forward,face.position).Raycast(ray,out float t))
            {
                var p = face.InverseTransformPoint(ray.GetPoint(t));
                int i = Mathf.RoundToInt(p.x/178f+2.5f);
                if (i>=0 && i<6 && Mathf.Abs(p.y-85f)<33 && Mathf.Abs(p.x-(i-2.5f)*178f)<84) idx=i;
            }
            if (idx!=hovered) dwell=0;
            hovered=idx;
            float before = dwell;
            if (idx>=0) dwell+=Mathf.Min(.1f,dt);
            progress.rectTransform.anchoredPosition = new Vector2((idx-2.5f)*178f,50);
            progress.rectTransform.sizeDelta = new Vector2(168*Mathf.Clamp01(dwell/1.3f),6);
            return before<1.3f && dwell>=1.3f ? idx : -1;
        }

        public void Show(DailyTaskLab.Activity activity,TaskResult result,DailyWorld world,bool offline,string error,string feedback=null,bool practice=false,string notice=null)
        {
            for (int i=0; i<6; i++)
                tabs[i].color = i==hovered ? new Color(.14f,.37f,.6f) :
                    i==(int)activity ? Active : new Color(.12f,.21f,.30f);
            hint.text = error ?? notice ?? result.hint;
            hint.color = error==null && notice!=null ? new Color(1f,.8f,.42f) :
                result.success ? Color.cyan : Color.white;
            int status=(offline?1:0)|(world.Tracked(true)?2:0)|(world.Tracked(false)?4:0)|
                (world.Held(1)?8:0)|(world.Held(2)?16:0)|(world.Tray?32:0)|(practice?64:0);
            if(status==lastStatus && lastFeedback==feedback)return;
            lastStatus=status;
            lastFeedback=feedback;
            string grip = world.Tray ? (world.Held(1) ? "左边已抓取" : "左边未抓取") +
                (world.Held(2) ? "    右边已抓取" : "    右边未抓取") :
                world.BothHeld ? "双手已抓取" : world.Held(1)||world.Held(2) ? "单手已抓取" : "未抓取";
            state.text = (offline ? "回放" : "实时") +
                (world.Tracked(true) ? "    左手已跟踪" : "    等待左手") +
                (world.Tracked(false) ? "    右手已跟踪" : "    等待右手") +
                "    " + (feedback??grip) + (practice?"  Practice":"  Strict") +
                (offline ? "" : "    对准按钮停留切换");
        }
    }
}
