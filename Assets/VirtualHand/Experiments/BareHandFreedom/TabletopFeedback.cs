using UnityEngine;
using UnityEngine.UI;

namespace Neuralife.VirtualHand.TrackedTasks
{
    // Pure view. No colliders, ownership changes or scoring input.
    internal sealed class TabletopFeedback
    {
        readonly BilateralTaskSuite task;
        readonly Transform root;
        readonly Text prompt,metric;
        readonly Transform stream,aim;
        bool aimInside=true;
        readonly Transform[] cuts=new Transform[3];
        readonly Text[] menu=new Text[4];
        readonly Color navy=new Color(.023f,.062f,.12f,.97f);
        readonly Color milk=new Color(1.32f,1.29f,1.22f);
        readonly Color mint=new Color(.39f,1,.78f);
        readonly Liquid source,received;

        static Transform Mark(Transform parent,PrimitiveType type,string name,Vector3 p,Vector3 scale,Color color)
        {
            var obj=GameObject.CreatePrimitive(type);
            Object.DestroyImmediate(obj.GetComponent<Collider>());
            obj.name=name;
            var t=obj.transform;
            t.SetParent(parent,false);
            t.localPosition=p;
            t.localScale=scale;
            Paint(t,color);
            return t;
        }
        static void Paint(Transform t,Color color)
        {
            var block=new MaterialPropertyBlock();
            block.SetColor("_Color",color);
            t.GetComponent<Renderer>().SetPropertyBlock(block);
        }

        // Fill fraction is a calibrated volume indicator. Clip the horizontal
        // free surface against both ends of the tilted inner cylinder.
        sealed class Liquid
        {
            const int Steps=24;
            readonly Vector3[] vertices=new Vector3[2*(Steps+1)];
            readonly Mesh surface;
            readonly Transform vessel,gauge;
            readonly float radius,half;
            public Liquid(BilateralProp p,Color color)
            {
                vessel=p.Root.transform;
                radius=p.Size.x*.5f-.003f;
                half=p.Size.y*.5f-.003f;
                gauge=Mark(vessel,PrimitiveType.Cube,"Volume",Vector3.zero,Vector3.zero,color);
                var o=Mark(vessel,PrimitiveType.Quad,"Milk surface",Vector3.zero,Vector3.one,color);
                surface=new Mesh{name="Milk cross section"};
                surface.MarkDynamic();
                o.GetComponent<MeshFilter>().sharedMesh=surface;
                var faces=new int[Steps*12];
                for(int k=0;k<Steps;k++)
                {
                    int j=2*k;
                    int[] indices={j,j+1,j+2,j+2,j+1,j+3,j+2,j+1,j,j+3,j+1,j+2};
                    indices.CopyTo(faces,12*k);
                }
                surface.vertices=vertices;
                surface.triangles=faces;
                var normals=new Vector3[vertices.Length];
                for(int i=0;i<normals.Length;i++) normals[i]=Vector3.up;
                surface.normals=normals;
            }
            public void Show(float fraction)
            {
                var height=.77f*(half+.003f);
                gauge.localPosition=new Vector3(0,height*(fraction-1),-radius-.0042f);
                gauge.localScale=new Vector3(.009f,2*height*fraction,.001f);
                var normal=vessel.InverseTransformDirection(Vector3.up);
                var radial=Vector3.ProjectOnPlane(normal,Vector3.up);
                float s=radial.magnitude,c=normal.y;
                radial=s>.00001f?radial/s:Vector3.right;
                var lateral=Vector3.Cross(radial,Vector3.up);
                float level=Mathf.Lerp(-half,half,Mathf.Clamp01(fraction)) * Mathf.Abs(c);
                level=Mathf.Min(level,half*c-radius*s);
                // The visible free surface collapses to the lower lip when pouring.
                float lo=-radius,hi=radius;
                if(s>.00001f)
                {
                    lo=Mathf.Max(lo,(level-half*Mathf.Abs(c))/s);
                    hi=Mathf.Min(hi,(level+half*Mathf.Abs(c))/s);
                }
                for(int j=0;j<=Steps;j++)
                {
                    float x=Mathf.Lerp(lo,hi,(float)j/Steps);
                    float y=Mathf.Abs(c)>.00001f?(level-x*s)/c:0;
                    var centre=x*radial+Vector3.up*y;
                    var span=lateral*Mathf.Sqrt(Mathf.Max(0,radius*radius-x*x));
                    if(fraction<=0 || c<=0 || hi<=lo) centre=span=Vector3.zero;
                    vertices[2*j]=centre-span;
                    vertices[2*j+1]=centre+span;
                }
                surface.vertices=vertices;
                surface.RecalculateBounds();
            }
            public void Dispose() => Object.Destroy(surface);
        }

        public TabletopFeedback(BilateralTaskSuite suite,Transform panel,Font font)
        {
            task=suite;
            root=new GameObject("Task guidance").transform;
            root.SetParent(panel,false);
            Text Row(string title,float x,float y,float width,float height,int size)
            {
                var go=new GameObject(title,typeof(RectTransform),typeof(Canvas),typeof(Image));
                go.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
                var rect=(RectTransform)go.transform;
                rect.SetParent(root,false);
                rect.sizeDelta=new Vector2(width,height);
                rect.localScale=Vector3.one*.00032f;
                rect.localPosition=new Vector3(x,y,0);
                go.GetComponent<Image>().color=navy;
                var txt=new GameObject("Label",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
                txt.rectTransform.SetParent(rect,false);
                txt.rectTransform.sizeDelta=rect.sizeDelta;
                txt.font=font;
                txt.fontSize=size;
                txt.alignment=TextAnchor.MiddleCenter;
                txt.raycastTarget=false;
                txt.text=title;
                return txt;
            }
            menu[0]=Row("上一项",-.074f,.016f,218,86,50);
            menu[1]=Row("重试",0,.016f,210,86,50);
            menu[2]=Row("下一项",.074f,.016f,218,86,50);
            menu[3]=Row("诊断",.148f,.016f,210,86,50);
            prompt=Row("提示",0,-.018f,1190,108,54);
            metric=Row("进度",0,-.049f,1190,90,44);
            metric.color=mint;
            metric.resizeTextForBestFit=true;
            metric.resizeTextMinSize=26;
            metric.resizeTextMaxSize=44;

            if(task.ActiveTask==BilateralTaskId.PourMilk)
            {
                source=new Liquid(task.Jug,milk);
                received=new Liquid(task.Cup,milk);
                stream=Mark(root,PrimitiveType.Cylinder,"Milk stream",Vector3.zero,Vector3.one,milk);
                aim=Mark(root,PrimitiveType.Cylinder,"Pour aim",Vector3.zero,Vector3.one,mint);
                stream.gameObject.SetActive(false);
                aim.gameObject.SetActive(false);
                // Colour bands identify the vessels even while the grip tint is active.
                foreach(var p in new[]{task.Cup,task.Jug})
                {
                    var band=Mark(p.Root.transform,PrimitiveType.Cube,"Vessel stripe",
                        new Vector3(0,0,-p.Size.z*.5f),new Vector3(.018f,p.Size.y*.77f,.002f),
                        p==task.Jug?new Color(1,.44f,.06f):new Color(.1f,.44f,.96f));
                    Mark(p.Root.transform,PrimitiveType.Cube,"Fill mark",band.localPosition+Vector3.back*.0019f,
                        new Vector3(.018f,.002f,.001f),navy);
                }
            }
            else if(task.ActiveTask==BilateralTaskId.CutPotato)
            {
                for(int i=0;i<16;i++)
                {
                    float y=1-(i+.5f)/8;
                    float r=Mathf.Sqrt(1-y*y);
                    var n=new Vector3(r*Mathf.Sin(i*2.4f),y,r*Mathf.Cos(i*2.4f));
                    var eye=Mark(task.Potato.Root.transform,PrimitiveType.Sphere,"Skin",
                        n*.0323f,new Vector3(.004f,.001f,.0027f),new Color(.4f,.22f,.07f));
                    eye.localRotation=Quaternion.FromToRotation(Vector3.up,n);
                }
                for(int i=0;i<3;i++)
                {
                    cuts[i]=Mark(task.Potato.Root.transform,PrimitiveType.Cylinder,"Cut mark",
                        Vector3.forward*((i-1)*.012f),new Vector3(i==1?.066f:.0615f,.0013f,i==1?.066f:.0615f),new Color(1,.89f,.49f));
                    cuts[i].localRotation=Quaternion.Euler(90,0,0);
                    cuts[i].gameObject.SetActive(false);
                }
                Mark(task.Knife.Root.transform,PrimitiveType.Cube,"Blade edge",new Vector3(-.035f,-.014f,0),
                    new Vector3(.089f,.0018f,.0021f),new Color(.23f,.31f,.4f));
            }
            else if(task.ActiveTask==BilateralTaskId.UnscrewLid)
            {
                Mark(task.Lid.Root.transform,PrimitiveType.Cube,"Turn indicator",new Vector3(0,.0144f,.009f),
                    new Vector3(.006f,.001f,.028f),navy);
                Mark(task.Jar.Root.transform,PrimitiveType.Cube,"Jar index",new Vector3(0,.0553f,.034f),
                    new Vector3(.005f,.001f,.014f),milk);
            }
            else if(task.ActiveTask==BilateralTaskId.CarryTray)
            {
                float diameter=task.TrayTargetRadiusM*2;
                var goal=Mark(root,PrimitiveType.Cylinder,"Tray destination",Vector3.zero,
                    new Vector3(diameter,.0002f,diameter),mint);
                goal.SetPositionAndRotation(task.TrayTargetCenter+Vector3.up*.0005f,task.Tray.InitialRotation);
            }
        }
        public void Dispose()
        {
            if(root)
            {
                root.gameObject.SetActive(false);
                Object.Destroy(root.gameObject);
            }
            source?.Dispose();
            received?.Dispose();
        }

        public void Refresh(int hover,float dwell,string debug=null)
        {
            for(int i=0;i<menu.Length;i++)
                menu[i].transform.parent.GetComponent<Image>().color=i==hover && dwell>=0?new Color(.05f,.5f,.45f):navy;
            var status=task.StatusLine;
            if(source!=null)
            {
                source.Show((BilateralTaskSuite.JugCapacityL-task.MilkInCupL-task.MilkSpilledL)/BilateralTaskSuite.JugCapacityL);
                received.Show(task.MilkInCupL/BilateralTaskSuite.CupCapacityL);
                bool guide=task.GuideVisible && !task.PourSuccess;
                aim.gameObject.SetActive(guide && !task.Flowing);
                stream.gameObject.SetActive(task.Flowing);
                if(guide || task.Flowing)
                {
                    var line=task.Flowing?stream:aim;
                    var end=task.Impact;
                    if(task.Flowing && task.OnTarget) end-=Vector3.up*(task.Cup.Size.y*(1-task.MilkInCupL/BilateralTaskSuite.CupCapacityL));
                    float width=task.Flowing?2*BilateralTaskSuite.StreamRadiusM:.002f;
                    line.SetPositionAndRotation((task.Lip+end)*.5f,Quaternion.identity);
                    line.localScale=new Vector3(width,(task.Lip-end).magnitude*.5f,width);
                    if(!task.Flowing && task.OnTarget!=aimInside)
                    {
                        aimInside=task.OnTarget;
                        Paint(aim,task.OnTarget?mint:new Color(1,.36f,.1f));
                    }
                }
                int split=status.LastIndexOf("   ",System.StringComparison.Ordinal);
                prompt.text="倒牛奶   "+(split>0?status.Substring(split+3):status);
                metric.text=split>0?status.Substring(0,split):"左手蓝杯   右手橙壶";
            }
            else if(task.ActiveTask==BilateralTaskId.CutPotato)
            {
                for(int i=0;i<3;i++) cuts[i].gameObject.SetActive(i<task.SliceThicknessesM.Count);
                prompt.text="切土豆   左手扶土豆，右手握刀柄";
                metric.text=status;
            }
            else if(task.ActiveTask==BilateralTaskId.UnscrewLid)
            {
                prompt.text=task.LidLiftedOff?"拧瓶盖   已完成":task.Unlocked?"拧瓶盖   向上提起瓶盖":
                    "拧瓶盖   左手握瓶身，右手逆时针转";
                metric.text=status;
            }
            else if(task.ActiveTask==BilateralTaskId.CapPen)
            {
                prompt.text="盖笔帽   双手分别拿笔与帽，从开口外对准";
                metric.text=status;
            }
            else
            {
                prompt.text="端托盘   握住两端，抬离桌面，移到绿圈并停稳";
                metric.text=status;
            }
            if(debug!=null) metric.text=debug;
        }
    }
}
