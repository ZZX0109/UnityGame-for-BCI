using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Neuralife.VirtualHand.GloveVR.VrDesk;

namespace Neuralife.VirtualHand.GloveVR
{
    public sealed class VrPanel
    {
        readonly GloveVrLab lab;
        readonly RectTransform panel;
        readonly Text title,source,prompt,detail,count;
        readonly Image progress,cursor,hover,plate;
        readonly Dwell dwell=new();
        readonly List<(string key,Image image,Text label)> buttons=new();
        readonly Sprite round,ring;
        public bool Hovering {get;private set;}
        public Transform Find(string key)=>buttons.Find(b=>b.key==key).image.transform;
        static Sprite SpriteFor(bool circle)
        {
            var tex=new Texture2D(96,96,TextureFormat.RGBA32,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear};
            for(int y=0;y<96;y++)for(int x=0;x<96;x++){
                var p=new Vector2(Mathf.Abs(x-47.5f),Mathf.Abs(y-47.5f));
                float d=circle?Mathf.Abs(p.magnitude-40)-6:(Vector2.Max(p-Vector2.one*28,Vector2.zero)).magnitude-19;
                tex.SetPixel(x,y,new Color(1,1,1,Mathf.Clamp01(.5f-d)));
            }
            tex.Apply(true,true);
            return Sprite.Create(tex,new Rect(0,0,96,96),Vector2.one*.5f,100,0,SpriteMeshType.FullRect,new Vector4(22,22,22,22));
        }
        static RectTransform Node(Transform parent,string name,float x,float y,float w,float h)
        {
            var r=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent,false);r.sizeDelta=new Vector2(w,h);r.anchoredPosition=new Vector2(x,y);
            return r;
        }
        Image Box(Transform p,string name,float x,float y,float w,float h,int color,bool circular=false)
        {
            var img=Node(p,name,x,y,w,h).gameObject.AddComponent<Image>();
            img.color=Ink(color);img.sprite=circular?ring:round;
            img.type=circular?Image.Type.Filled:Image.Type.Sliced;img.raycastTarget=false;return img;
        }
        Text Label(Transform p,float x,float y,float w,float h,int size,int color,TextAnchor align=TextAnchor.MiddleCenter)
        {
            var text=Node(p,"Label",x,y,w,h).gameObject.AddComponent<Text>();
            text.alignment=align;text.font=lab.font;text.fontSize=size;text.color=Ink(color);text.raycastTarget=false;
            text.resizeTextForBestFit=true;text.resizeTextMaxSize=size;text.resizeTextMinSize=14;return text;
        }
        public VrPanel(GloveVrLab l)
        {
            lab=l;round=SpriteFor(false);ring=SpriteFor(true);
            panel=Node(null,"Glove | head direction",0,0,1120,528);
            var c=panel.gameObject.AddComponent<Canvas>();c.renderMode=RenderMode.WorldSpace;c.worldCamera=lab.head;
            panel.localScale=Vector3.one*.00064f;
            plate=Box(panel,"Surface",0,0,1120,528,0xF5FAFF);
            Box(panel,"Header",0,206,1120,116,0x103957);
            Label(panel,-379,210,306,62,34,0xA0E8F6).text="NEURALIFE    /    VR";
            source=Label(panel,154,210,700,58,30,0xFFFFFF,TextAnchor.MiddleRight);
            title=Label(panel,-180,91,660,76,48,0x103957,TextAnchor.MiddleLeft);
            prompt=Label(panel,-130,23,760,62,35,0x1A6589,TextAnchor.MiddleLeft);
            Box(panel,"Track",405,76,123,123,0xDAE5F2,true);
            progress=Box(panel,"Hold",405,76,123,123,0x008A9C,true);
            progress.fillMethod=Image.FillMethod.Radial360;progress.fillOrigin=2;
            count=Label(panel,405,76,92,44,30,0x123953);
            detail=Label(panel,0,-223,1030,50,26,0x395F75);
            var reticle=Node(l.head.transform,"Head pointer",0,0,40,40);
            reticle.localPosition=Vector3.forward*.30f;reticle.localScale=Vector3.one*.00022f;
            var canvas=reticle.gameObject.AddComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;canvas.worldCamera=l.head;
            cursor=Box(reticle,"Central",0,0,13,13,0xFC974C,true);
            hover=Box(reticle,"Dwell",0,0,40,40,0xFF8D35,true);
            hover.fillMethod=Image.FillMethod.Radial360;
            reticle.gameObject.SetActive(!l.simulation);
        }
        public void Place(bool faceHead=false)
        {
            var head=lab.head.transform;
            var yaw=faceHead?Quaternion.Euler(0,head.eulerAngles.y,0):lab.desk.root.rotation;
            panel.position=head.position+yaw*new Vector3(0,-.207f,.835f);
            panel.rotation=yaw*Quaternion.Euler(14,0,0);
        }
        public void Refresh()
        {
            foreach(var b in buttons){b.image.gameObject.SetActive(false);UnityEngine.Object.Destroy(b.image.gameObject);}
            buttons.Clear();header=default;
            void Row(int row,params string[] pairs){
                int n=pairs.Length/2;float w=1044f/n;
                for(int i=0;i<n;i++){
                    bool main=pairs[2*i].StartsWith("+");
                    string key=pairs[2*i].TrimStart('+');
                    var img=Box(panel,key,(i-(n-1)*.5f)*w,(lab.page==ScreenMode.Live?-97:-59)-90*row,w-15,75,main?0x0769CF:0xDFEDF8);
                    var label=Label(img.transform,0,0,w-30,65,31,main?0xFFFFFF:0x164967);
                    label.text=pairs[2*i+1];buttons.Add((key,img,label));
                }
            }
            switch(lab.page){
                case ScreenMode.Grip:
                    Row(0,"+reach","伸手抓球 · 虚拟接触","stationary","定腕握球 · 只看屈伸");
                    Row(1,"gripSide","切换手侧 · "+lab.SideName,"settings","五指标定","visual","模型","home","更多训练");break;
                case ScreenMode.Tasks:
                    Row(0,"t0","握球训练","t1","单指训练","t2","拇食协同");
                    Row(1,"t3","固定持杯","t4","双手协作","home","返回");break;
                case ScreenMode.Setup:
                    Row(0,"task","选择项目","ball","快速握球","side",lab.SideName,"mode",lab.contact?"虚拟接触":"屈伸训练","settings","标定与位置","visual","模型");
                    Row(1,"wrist",lab.WristName,"digits",lab.DigitName,"replay",lab.Last==null?"示例回放":"上次回放","+align","坐姿对齐");break;
                case ScreenMode.Align:Row(0,"+set","保持面向正前方，确认定位");
                    if(lab.score==null)Row(1,"home","返回");break;
                case ScreenMode.Confirm:Row(0,"+begin","确认开始");Row(1,"home","取消");break;
                case ScreenMode.Live:Row(0,"+pause","暂停训练","visual","模型","debug","详情");break;
                case ScreenMode.Paused:Row(0,"+resume","确认恢复","align","重新定位","end","结束训练");break;
                case ScreenMode.Stop:Row(0,"cancel","取消","+stop","确认结束");break;
                case ScreenMode.Result:Row(0,"home","返回","ball","快速握球","replay","回放","export","导出记录","+again","再试一次");break;
                case ScreenMode.Replay:Row(0,"freeze","暂停或继续","fast","倍速","repeat","从头回放","visual","模型","home","返回");break;
                case ScreenMode.Settings:Row(0,"higher","升高","lower","降低","near","拉近","far","推远","resetFit","恢复默认","visual","模型");
                    Row(1,"fit","标定手腕","open","采集张开","closed","采集握合","example","示例回放","ball","快速握球","+home","返回");break;
            }
            Draw();
        }
        public void Input()
        {
            // One ray and one dwell state. A held gaze cannot activate the next page.
            var ray=lab.simulation?lab.head.ScreenPointToRay(UnityEngine.Input.mousePosition):new Ray(lab.head.transform.position,lab.head.transform.forward);
            Point(ray,Time.unscaledDeltaTime,lab.simulation,UnityEngine.Input.GetMouseButtonDown(0));
        }
        internal void Point(Ray ray,float dt,bool mouse=false,bool click=false)
        {
            string key=null;
            if(new Plane(panel.forward,panel.position).Raycast(ray,out var dist)){
                foreach(var b in buttons){
                    bool hit=b.image.rectTransform.rect.Contains(b.image.transform.InverseTransformPoint(ray.GetPoint(dist)));
                    if(hit)key=b.key;
                    b.image.color=Ink(hit?0x3EDEE3:b.label.color.r>.9f?0x0769CF:0xDFEDF8);
                    if(hit&&b.label.color.r>.9f)b.image.color=Ink(0x008692);
                }
            }
            
            bool pressed=mouse?click:dwell.Step(key,dt);
            Hovering=dwell.Selecting&&key!="visual";
            hover.fillAmount=key==null?0:dwell.Fill;
            if(pressed&&key!=null)lab.Act(key);
        }
        (ScreenMode,DigitInput,WristInput,int,bool,bool,int) header;
        public void Draw()
        {
            var s=lab.score;
            title.text=lab.page switch{ScreenMode.Paused=>"已暂停",ScreenMode.Result=>"本次结果",ScreenMode.Align=>"坐姿对齐",
                ScreenMode.Live when lab.contact=>lab.ContactTitle,ScreenMode.Grip=>"快速握球",ScreenMode.Tasks=>"训练项目",ScreenMode.Settings=>"位置与标定",ScreenMode.Replay=>"记录回放",_=>lab.NameTask};
            var key=(lab.page,lab.digits,lab.wristMode,lab.side,lab.Dual,lab.contact,(int)lab.View+1);
            if(key!=header){
                header=key;
                foreach(var b in buttons)if(b.key=="visual")b.label.text="模型 · "+lab.ModelName;
                var extra=lab.View==Neuralife.VirtualHand.RehabGlove.GloveView.Bare?"":lab.digits==DigitInput.Device?"   示意 · 只读":"   示意 · 未连接设备";
                source.text=(lab.page==ScreenMode.Replay?"回放   /   ":"")+lab.SourceName+extra;
            }
            bool inspect=lab.View==Neuralife.VirtualHand.RehabGlove.GloveView.Diagnostic&&
                (lab.page==ScreenMode.Live||lab.page==ScreenMode.Replay);
            float h=inspect&&lab.Dual?92:50;
            if(detail.rectTransform.sizeDelta.y!=h){
                detail.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,h);
                detail.rectTransform.anchoredPosition=new Vector2(0,h==92?-200:-223);
            }
            bool contact=lab.page==ScreenMode.Live&&lab.contact;
            title.color=Ink(contact&&lab.ContactInk==0xF38321?0xA64008:0x103957);
            progress.color=Ink(contact?lab.ContactInk:0x008A9C);
            prompt.text=lab.Prompt;detail.text=inspect?lab.VisualDetail():lab.Detail;
            count.text=s==null||lab.page==ScreenMode.Replay?"VR":s.Done+" / "+s.Info.goal;
            progress.fillAmount=lab.page==ScreenMode.Result||contact&&s.Stage==Neuralife.VirtualHand.RehabGlove.Phase.Release?1:s?.Fraction??0;
        }
    }
}
