using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Neuralife.EyeTracking
{
    // One world-space instrument panel. The same colliders are hit on desktop and in stereo.
    internal sealed class EyeLabBoard : IDisposable
    {
        internal sealed class Item
        {
            internal Image Image;
            internal Text Label;
            internal Action Press;
            internal string Id;
            internal Color Base;
            internal BoxCollider Collider;
            internal Transform Transform => Image.transform;
            internal void Show(bool show) => Image.gameObject.SetActive(show);
            internal void Move(float x, float y) => Image.rectTransform.anchoredPosition = new Vector2(x,y);
            internal void Tint(Color c) => Image.color = Base = c;
        }

        internal static readonly Color Ink = Hex(0x132d3e), Dim = Hex(0x66808c), Sea = Hex(0x007c75),
            Pale = Hex(0xe0f3ef), White = Color.white, Field = Hex(0x102839), Gold = Hex(0xffbd58);
        internal readonly Transform Root;
        internal readonly Item[] Targets = new Item[9], Tabs = new Item[4];
        internal readonly Item Start, Method, Value, Source, Permission, Calibration, Filter;
        internal readonly Text Title, Hint, Values, State, Notice, Help, Summary, Device;
        internal readonly Image Progress;
        readonly Image cursor, headDot, focus, fingerDot, menuFill;
        readonly Text taskLabel, optionsLabel, checkSteps, metricsLabel;
        readonly List<Item> items = new List<Item>();
        readonly Dictionary<Collider,Item> hits = new Dictionary<Collider,Item>();
        readonly Font font;
        readonly Sprite disc, ring;
        internal readonly bool Chinese;
        internal string T(string cn, string en) => Chinese ? cn : en;

        internal EyeLabBoard(Transform parent, Camera view, Action<int> tab, Action start, Action source,
            Action mode, Action value, Action permission, Action calibration, Action filter)
        {
            var go = new GameObject("Eye lab • world panel", typeof(RectTransform), typeof(Canvas));
            Root = go.transform;
            Root.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = view;
            ((RectTransform)Root).sizeDelta = new Vector2(1560, 900);
            Root.localScale = Vector3.one * .0015f;
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Noto Sans CJK SC", "Noto Sans CJK", "DengXian", "Arial", "Roboto" }, 36);
            if (!font) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            font.RequestCharactersInTexture("眼", 28);
            Chinese = font.HasCharacter('眼');
            disc = Round(false); ring = Round(true);
            Panel("Base", 0,0,1560,900,Hex(0xf1f6f7));
            Panel("Header",0,393,1560,114,White);
            Panel("Brand",-735,393,12,54,Sea);
            Label("NEURALIFE",-605,401,208,48,33,Ink,true);
            Label("EYE TRACKING LAB",-595,366,228,26,17,Sea,true);
            Label(T("眼动追踪与交互","Gaze & interaction"),-312,392,314,62,36,Ink,true);
            Filter = Button("",243,392,252,60,filter);
            Device = Label("",482,393,202,70,21,Dim,false,TextAnchor.MiddleRight);
            State = Label("",673,393,192,72,23,Sea,true,TextAnchor.MiddleCenter);
            taskLabel=Label(T("训练项目","TASKS"),-614,286,244,42,23,Dim,true);
            string[] names = { T("九点精度","Nine points"), T("平滑追踪","Pursuit"), T("视觉搜索","Search"), T("注视选择","Selection") };
            for (int i=0;i<4;i++)
            {
                int index = i;
                Tabs[i] = Button("0" + (i+1) + "   " + names[i],-623,213-i*79,246,65,()=>tab(index));
            }
            checkSteps=Label("",-614,102,248,282,24,Ink,false,TextAnchor.UpperLeft);
            Label(T("设备与输入","DEVICE"),-614,-112,244,42,23,Dim,true);
            Source = Button("",-623,-175,246,62,source);
            Permission = Button(T("申请设备权限","Request access"),-623,-248,246,62,permission);
            Calibration = Button(T("12 点校准","Calibration"),-623,-321,246,62,calibration);

            Panel("Experiment",-34,-20,880,660,Field);
            Title=Label("",-117,258,626,62,32,White,true,TextAnchor.MiddleCenter);
            Hint=Label("",-34,-289,818,75,22,Hex(0xbfd8df),false,TextAnchor.MiddleCenter);
            Panel("Track",-34,-346,880,8,Hex(0x274355));
            Progress=Panel("Progress",-474,-346,0,8,Hex(0x36dbc1));
            Progress.rectTransform.pivot = new Vector2(0,.5f);
            Panel("Metrics",589,-20,314,660,White);
            metricsLabel=Label(T("实时指标","MEASUREMENTS"),592,263,254,48,25,Sea,true);
            Values=Label("",591,118,253,234,21,Ink,false,TextAnchor.UpperLeft);
            optionsLabel=Label(T("任务设置","OPTIONS"),591,-22,253,48,22,Dim,true);
            Method=Button("",590,-86,262,62,mode);
            Value=Button("",590,-159,262,62,value);
            Summary=Label("",591,-222,258,52,19,Dim,false,TextAnchor.MiddleCenter);
            Start=Button("",590,-293,262,72,start);
            Start.Tint(Sea); Start.Label.color=White;
            Notice=Label("",-280,-402,933,58,21,Sea,true);
            Help=Label("",471,-402,558,58,20,Dim,false,TextAnchor.MiddleRight);
            focus=Panel("Attention",0,0,100,100,Gold,ring);
            for(int i=0;i<9;i++)
            {
                Targets[i] = Button("",0,0,76,76,null);
                Targets[i].Id = (i+1).ToString();
                Targets[i].Label.fontSize=26;
                Targets[i].Label.color=Ink;
                Targets[i].Show(false);
            }
            menuFill = Panel("Menu dwell",0,0,0,7,Gold);
            menuFill.rectTransform.pivot = new Vector2(0,.5f);
            menuFill.enabled=false;
            cursor = Panel("Gaze point",0,0,28,28,Color.white,ring);
            headDot = Panel("Head pointer",0,0,18,18,Gold,disc);
            fingerDot=Panel("Finger midpoint",0,0,40,40,Hex(0x68f5d3),ring);
            fingerDot.enabled=false;
            Cursor(null,null,null);
        }

        internal void AddGraspButton(Action open) => Button(T("手眼抓握  →","Grasp lab  >"),-27,392,222,60,open);
        internal Item AddProfile(Action toggle) => Button("",287,259,185,48,toggle);

        internal void Shape(Item target, int style, float size)
        {
            target.Image.sprite = style == 0 ? disc : null;
            target.Image.rectTransform.localRotation = Quaternion.Euler(0,0,style == 2 ? 45 : 0);
            target.Label.rectTransform.localRotation = Quaternion.Inverse(target.Transform.localRotation);
            target.Image.rectTransform.sizeDelta = new Vector2(size,size);
            target.Collider.size = new Vector3(size,size,4);
        }

        internal Item Hit(Ray ray)
        {
            if (!Physics.Raycast(ray, out var hit, 10, 1 << 5, QueryTriggerInteraction.Collide) ||
                !hits.TryGetValue(hit.collider,out var item)) return null;
            if (item.Image.sprite == disc && ((Vector2)item.Transform.InverseTransformPoint(hit.point)).magnitude >
                item.Collider.size.x * .5f) return null;
            return item;
        }

        internal Vector3? Intersection(Ray ray) =>
            new Plane(Root.forward, Root.position).Raycast(ray,out float d) ? ray.GetPoint(d) : (Vector3?)null;
        internal void Cursor(Vector3? gaze, Vector3? head, Item hover)
        {
            SetDot(cursor, gaze); SetDot(headDot, head);
            foreach(var item in items)
                item.Image.color = item == hover ? Color.Lerp(item.Base, Gold, .36f) : item.Base;
            focus.enabled = hover?.Id != null;
            if (focus.enabled) focus.rectTransform.anchoredPosition = hover.Image.rectTransform.anchoredPosition;
        }
        internal void AlignmentLayout(bool active)
        {
            foreach(var tab in Tabs) tab.Show(!active);
            Start.Show(!active);
            Method.Show(!active);
            Value.Show(!active);
            Filter.Show(!active);
            taskLabel.text=active ? T("视线校准","GET READY") : T("训练项目","TASKS");
            metricsLabel.text=active ? T("操作提示","INSTRUCTIONS") : T("实时指标","MEASUREMENTS");
            optionsLabel.enabled=!active;
            checkSteps.text=active ? T("1   戴稳头显\n\n2   注视 12 个亮点\n\n3   验证 5 个新点\n\n通过后进入训练",
                "1   Adjust headset\n\n2   Follow 12 dots\n\n3   Verify on 5 dots\n\nThen select a task") : "";
            Calibration.Label.text=active ? T("重新校准","Restart") : T("12 点校准","Calibrate");
            Calibration.Move(-623,-321);
            menuFill.transform.SetAsLastSibling();
            cursor.transform.SetAsLastSibling();
            headDot.transform.SetAsLastSibling();
        }

        internal void MenuProgress(Item item,float amount)
        {
            menuFill.enabled=item!=null && amount>0;
            if (!menuFill.enabled) return;
            var rect=item.Image.rectTransform;
            menuFill.rectTransform.anchoredPosition=rect.anchoredPosition-rect.sizeDelta*.5f+Vector2.up*4;
            menuFill.rectTransform.sizeDelta=new Vector2(rect.sizeDelta.x*amount,7);
        }

        internal void Finger(Vector3? point) => SetDot(fingerDot,point);
        void SetDot(Image dot, Vector3? point)
        {
            Vector3 p = point.HasValue ? Root.InverseTransformPoint(point.Value) : Vector3.one * 9999;
            dot.enabled = Mathf.Abs(p.x)<780 && Mathf.Abs(p.y)<450;
            if (dot.enabled) dot.rectTransform.anchoredPosition = p;
        }

        internal static Color Hex(int rgb) => new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
        Item Button(string text,float x,float y,float w,float h,Action action)
        {
            var image = Panel(text,x,y,w,h,Pale);
            var label=Label(text,0,0,w-8,h,23,Ink,true,TextAnchor.MiddleCenter,image.transform);
            var box=image.gameObject.AddComponent<BoxCollider>();
            box.isTrigger=true; box.size=new Vector3(w,h,4);
            image.gameObject.layer=5;
            var item=new Item { Image=image,Label=label,Collider=box,Press=action,Base=Pale };
            items.Add(item); hits.Add(box,item);
            return item;
        }
        Image Panel(string name,float x,float y,float w,float h,Color color,Sprite sprite=null)
        {
            var panel=Rect(name,x,y,w,h,Root).gameObject.AddComponent<Image>();
            panel.raycastTarget=false; panel.color=color; panel.sprite=sprite;
            return panel;
        }
        Text Label(string text,float x,float y,float w,float h,int size,Color color,bool bold=false,
            TextAnchor align=TextAnchor.MiddleLeft,Transform parent=null)
        {
            var t=Rect("Label",x,y,w,h,parent?parent:Root).gameObject.AddComponent<Text>();
            t.raycastTarget=false; t.font=font; t.fontSize=size; t.text=text; t.alignment=align; t.color=color;
            t.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            t.resizeTextForBestFit=true; t.resizeTextMinSize=15; t.resizeTextMaxSize=size;
            return t;
        }
        static RectTransform Rect(string name,float x,float y,float w,float h,Transform parent)
        {
            var rect=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
            rect.SetParent(parent,false); rect.sizeDelta=new Vector2(w,h);
            rect.anchoredPosition=new Vector2(x,y);
            return rect;
        }
        static Sprite Round(bool outline)
        {
            var tex=new Texture2D(128,128,TextureFormat.RGBA32,true) { wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Trilinear };
            for(int y=0;y<128;y++) for(int x=0;x<128;x++)
            {
                float r=new Vector2(x-63.5f,y-63.5f).magnitude;
                float a=Mathf.Clamp01(63-r)*(outline?Mathf.Clamp01(r-52):1);
                tex.SetPixel(x,y,new Color(1,1,1,a));
            }
            tex.Apply(true,true);
            return Sprite.Create(tex,new Rect(0,0,128,128),Vector2.one*.5f);
        }
        public void Dispose()
        {
            foreach (var sprite in new[] { disc, ring })
                if (sprite) { UnityEngine.Object.Destroy(sprite.texture); UnityEngine.Object.Destroy(sprite); }
            if (Root) UnityEngine.Object.Destroy(Root.gameObject);
        }
    }
}
