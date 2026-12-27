using System;
using System.Collections.Generic;
using System.IO;
using GooseCove.Sorting;
using Neuralife.VirtualHand;
using UnityEngine;
using UnityEngine.XR;

namespace GooseCove.Workshop
{
    [DisallowMultipleComponent]
    public sealed class FreeHandSandbox : MonoBehaviour
    {
        public enum InputMode { Demonstration, W02, Replay }
        public InputMode input;
        public Bench task;
        public bool alternateLayout, swapDemoHands, overrideTool;
        [Range(1,15)] public int ticksPerReplayFrame=4;
        public ToolSetup custom = new ToolSetup { axis=ToolAxis.Y, travel=65, radius=.023f };
        public Transform trackingOrigin;
        public Camera rigCamera;
        [Tooltip("An authorized free-hand/1 NDJSON exported as a .txt asset in a local test project.")]
        public TextAsset replay;
        [Tooltip("Off by default. Contains hand trajectories. Use authorized local synthetic/engineering sessions only.")]
        public bool recordLocal;
        public readonly WorkshopCore Core = new WorkshopCore();
        readonly Transform[] parts = new Transform[5], pads = new Transform[4];
        readonly int[] colors = { 0xff9757, 0x83dfc7, 0xe5c950, 0xf9ce68, 0x70b7ee };
        readonly Dictionary<int,Material> materials = new Dictionary<int,Material>();
        readonly GooseFrameClock clock = new GooseFrameClock();
        Transform desk, door, rail, arrow, tool;
        TextMesh heading, status;
        W02SphereGrip sensor;
        Camera eye;
        List<WorkshopFrame> frames;
        StreamWriter output;
        int cursor, waitTicks;
        bool advanceOne;
        bool paused, focused=true, positioned, live, ownCamera, broken;
        Vector3 oldPosition;
        Quaternion oldRotation;
        string message, actions;
        bool interrupted;
        static Vector3 V(Point p) => new Vector3(p.x,p.y,p.z);
        static Point P(Vector3 v) => new Point(v.x,v.y,v.z);

        Material Paint(int rgb)
        {
            if (!materials.TryGetValue(rgb,out var m))
            {
                m=new Material(Resources.Load<Shader>("GooseCove/Lagoon")) { color=GooseArt.Tone(rgb) };
                materials.Add(rgb,m);
            }
            return m;
        }

        Transform Shape(string label, PrimitiveType type, Vector3 at, Vector3 size, int color, Transform parent=null)
        {
            var go=GameObject.CreatePrimitive(type);
            go.name=label;
            go.transform.SetParent(parent ? parent : desk,false);
            go.transform.localPosition=at;
            go.transform.localScale=size;
            go.GetComponent<Collider>().enabled=false;
            go.GetComponent<Renderer>().sharedMaterial=Paint(color);
            return go.transform;
        }

        TextMesh Label(float y, float scale, int color)
        {
            var text=new GameObject("Label").AddComponent<TextMesh>();
            text.transform.SetParent(desk,false);
            text.transform.localPosition=new Vector3(0,y,.201f);
            text.anchor=TextAnchor.MiddleCenter;
            text.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.GetComponent<Renderer>().sharedMaterial=text.font.material;
            text.characterSize=scale;
            text.fontSize=48;
            text.color=GooseArt.Tone(color);
            return text;
        }

        void Start()
        {
            if ((transform.lossyScale-Vector3.one).sqrMagnitude>1e-6f)
                throw new InvalidOperationException("Workshop requires unit scale");
            desk=new GameObject("Free hand workbench").transform;
            desk.SetParent(transform,false);
            eye=rigCamera;
            ownCamera=!eye;
            if (ownCamera)
            {
                eye=new GameObject("Workshop camera").AddComponent<Camera>();
                eye.transform.SetParent(transform,false);
                eye.transform.localPosition=new Vector3(0,.49f,-.63f);
                eye.transform.LookAt(transform.TransformPoint(Vector3.up*.055f));
                eye.nearClipPlane=.015f;
                eye.clearFlags=CameraClearFlags.SolidColor;
                eye.backgroundColor=GooseArt.Tone(0xe0f0f2);
            }
            if (!trackingOrigin) trackingOrigin=eye.transform.parent;
            var top=Shape("Bench",PrimitiveType.Cube,new Vector3(0,-.018f,0),new Vector3(.68f,.036f,.46f),0x1b5869);
            Shape("Panel",PrimitiveType.Cube,new Vector3(0,.205f,.21f),new Vector3(.70f,.127f,.014f),0x0d3445);
            heading=Label(.23f,.004f,0xf3db8d);
            status=Label(.18f,.003f,0xe6fff9);
            for (int i=0;i<5;i++)
            {
                var type=i==1?PrimitiveType.Cube:i==2||i==4?PrimitiveType.Cylinder:PrimitiveType.Sphere;
                parts[i]=Shape("Item "+i,type,Vector3.zero,Vector3.one,colors[i]);
            }
            for (int i=0;i<4;i++) pads[i]=Shape("Pad "+i,PrimitiveType.Sphere,Vector3.zero,
                Vector3.one*.014f,i<2?0xf49cc3:0xc6f778);
            sensor=new W02SphereGrip(top.GetComponent<BoxCollider>());
            Core.Changed+=OnChange;
            Restart();
        }

        void BuildTool()
        {
            if (tool) { tool.gameObject.SetActive(false); Destroy(tool.gameObject); }
            tool=new GameObject("Fixture").transform;
            tool.SetParent(desk,false);
            if (Core.Task==Bench.Sort)
            {
                for (int i=0;i<3;i++)
                    Shape("Pocket "+i,PrimitiveType.Cylinder,V(Core.Pockets[i]),new Vector3(.09f,.002f,.09f),colors[i],tool);
            }
            var grip=Core.Parts[WorkshopCore.Handle];
            rail=Shape("Rail",PrimitiveType.Cube,Vector3.zero,
                new Vector3(Core.Task==Bench.Sort?.46f:.17f,.012f,.15f),0x377a87,tool);
            door=Shape("Panel",PrimitiveType.Cube,Vector3.zero,new Vector3(.113f,.118f,.014f),0x42849a,tool);
            arrow=Shape("Mark",PrimitiveType.Cube,Vector3.zero,new Vector3(.008f,.006f,grip.Radius),
                0x7a5025,tool);
            rail.gameObject.SetActive(Core.Task==Bench.Drawer || Core.Task==Bench.Sort);
            door.gameObject.SetActive(Core.Task==Bench.Door);
            arrow.gameObject.SetActive(Core.Task==Bench.Dial || Core.Task==Bench.Lid);
            if (Core.Task==Bench.Lid || Core.Task==Bench.Peg)
            {
                Point pivot=grip.Rest-Core.Tool.Setup.Axis*.054f;
                Transform stem=Shape("Socket",PrimitiveType.Cylinder,V(pivot),
                    new Vector3(grip.Radius*1.7f,.023f,grip.Radius*1.7f),0x6298ae,tool);
                stem.localRotation=Quaternion.FromToRotation(Vector3.up,V(Core.Tool.Setup.Axis));
                Shape("Clamp",PrimitiveType.Cube,new Vector3(-.017f,.047f,.02f),
                    new Vector3(.185f,.018f,.05f),0x42849a,tool);
            }
        }

        public void Restart()
        {
            if (!desk) return;
            paused=false;
            output?.Dispose(); output=null;
            live=input==InputMode.W02;
            sensor.Listening=live;
            sensor.Clear();
            clock.Reset(sensor.Epoch,sensor.Sequence);
            broken=interrupted=false;
            advanceOne=false;
            cursor=waitTicks=0;
            frames=null;
            if (input==InputMode.Replay)
            {
                if (!replay) throw new InvalidDataException("Assign a single free-hand/1 run");
                frames=new List<WorkshopFrame>();
                using var reader = new StringReader(replay.text);
                string line;
                while ((line=reader.ReadLine())!=null)
                {
                    var row=JsonUtility.FromJson<WorkshopFrame>(line);
                    if (row==null || row.schema!="free-hand/1" || row.setup==null ||
                        (row.source!="W02" && row.source!="synthetic") || row.step!=frames.Count+1 ||
                        !(row.time>=0 && row.time<double.MaxValue) || (frames.Count>0 &&
                        (row.generation!=frames[0].generation || row.source!=frames[0].source ||
                         row.task!=frames[0].task || row.alternate!=frames[0].alternate ||
                         JsonUtility.ToJson(row.setup)!=JsonUtility.ToJson(frames[0].setup))))
                        throw new InvalidDataException("Invalid or mixed replay");
                    frames.Add(row);
                }
                if (frames.Count==0) throw new InvalidDataException("Empty replay");
            }
            else if (!live) frames=WorkshopDemo.Build(task,alternateLayout,swapDemoHands);
            if (frames!=null) Core.Reset(frames[0].task,frames[0].alternate,frames[0].setup);
            else Core.Reset(task,alternateLayout,overrideTool ? custom : null);
            if (recordLocal && input!=InputMode.Replay)
            {
                string path=Path.Combine(Application.persistentDataPath,"sandbox-"+Guid.NewGuid().ToString("N")+".txt");
                output=new StreamWriter(path) { AutoFlush=true };
            }
            BuildTool();
            Draw(default,default);
        }

        void OnChange(string reason,int id,int owner)
        {
            message=reason+"   "+(owner<0?"":owner==0?"L":"R");
            actions += reason + "/" + id + "/" + owner + " ";
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.R)) Restart();
            if (Input.GetKeyDown(KeyCode.Space))
            {
                paused=!paused;
                if (paused && live) Break();
            }
            if (Input.GetKeyDown(KeyCode.Period) && !live) { paused=true; advanceOne=true; }
            if (Input.GetKeyDown(KeyCode.C)) { positioned=false; Break(); }
            if (Input.GetKeyDown(KeyCode.N) && input!=InputMode.Replay)
            {
                task=(Bench)(((int)task+1)%8);
                Restart();
            }
            if (XRSettings.isDeviceActive)
            {
                var head=InputDevices.GetDeviceAtXRNode(XRNode.Head);
                if (!trackingOrigin || !head.TryGetFeatureValue(CommonUsages.isTracked,out bool tracked) || !tracked)
                {
                    Break(); positioned=false; return;
                }
                if (ownCamera)
                {
                    if (!head.TryGetFeatureValue(CommonUsages.devicePosition,out var p) ||
                        !head.TryGetFeatureValue(CommonUsages.deviceRotation,out var q))
                    { Break(); positioned=false; return; }
                    eye.transform.SetPositionAndRotation(trackingOrigin.TransformPoint(p),trackingOrigin.rotation*q);
                }
            }
            if (!positioned)
            {
                if (XRSettings.isDeviceActive || rigCamera)
                {
                    Vector3 f=Vector3.ProjectOnPlane(eye.transform.forward,Vector3.up);
                    if (f.sqrMagnitude<.04f) return;
                    desk.SetPositionAndRotation(eye.transform.position+f.normalized*.45f-Vector3.up*.31f,
                        Quaternion.LookRotation(f,Vector3.up));
                }
                positioned=true;
            }
        }

        Pads Read(int hand,double now)
        {
            if (!sensor.Read(hand,trackingOrigin,now)) return default;
            Vector3 axis=V(Core.Tool.Setup.Axis)*Core.Tool.Setup.direction;
            Quaternion q=Quaternion.Inverse(desk.rotation)*sensor.PalmRotation;
            Vector3 arm=Mathf.Abs(axis.z)<.5f ? Vector3.forward : Vector3.right;
            Vector3 projected=Vector3.ProjectOnPlane(q*arm,axis);
            if (projected.sqrMagnitude<.001f) return default;
            return new Pads { valid=true,thumb=P(desk.InverseTransformPoint(sensor.Thumb)),
                index=P(desk.InverseTransformPoint(sensor.Index)),thumbRadius=sensor.ThumbRadius,
                indexRadius=sensor.IndexRadius,degrees=Vector3.SignedAngle(arm,projected,axis) };
        }

        void FixedUpdate()
        {
            if (!positioned || !focused || (paused && !advanceOne) || !desk || (frames!=null && cursor>=frames.Count)) return;
            if (!live && !advanceOne && waitTicks-- > 0) return;
            advanceOne=false;
            waitTicks=ticksPerReplayFrame-1;
            WorkshopFrame row;
            if (live)
            {
                if (!trackingOrigin || (trackingOrigin.lossyScale-Vector3.one).sqrMagnitude>1e-6f)
                { Break(); return; }
                double now=Time.realtimeSinceStartupAsDouble;
                var status=clock.Accept(sensor.Epoch,sensor.Sequence,sensor.Timestamp,now);
                bool moved=oldPosition!=trackingOrigin.position || oldRotation!=trackingOrigin.rotation;
                oldPosition=trackingOrigin.position; oldRotation=trackingOrigin.rotation;
                if (status==GooseSample.Lost || moved) { Break(); return; }
                if (status!=GooseSample.Fresh) return;
                row=new WorkshopFrame { source="W02", task=Core.Task, alternate=Core.Alternate, setup=Core.Tool.Setup,
                    generation=Core.Generation, step=Core.Step+1, time=sensor.Timestamp, left=Read(0,now),right=Read(1,now) };
            }
            else row=frames[cursor++];
            if (live) row.interrupted=interrupted;
            else if (row.interrupted) Core.Interrupt();
            broken=interrupted=false;
            actions="";
            Core.Observe(Core.Generation,row.step,row.time,row.left,row.right);
            if (input==InputMode.Replay && ((row.actions??"")!=actions || row.operatorHand!=Core.Parts[WorkshopCore.Handle].Owner ||
                row.baseHand!=Core.Parts[WorkshopCore.Base].Owner || Math.Abs(row.value-Core.Tool.Value)>.0001f))
            {
                paused=true;
                message="Replay differs at step " + row.step;
            }
            if (output!=null)
            {
                row.generation=Core.Generation;
                row.actions=actions;
                row.operatorHand=Core.Parts[WorkshopCore.Handle].Owner;
                row.baseHand=Core.Parts[WorkshopCore.Base].Owner;
                row.value=Core.Tool.Value;
                row.relativeDegrees=Core.Tool.RelativeDegrees;
                row.axialM=Core.Tool.AxialM;
                row.lateralM=Core.Tool.LateralM;
                output.WriteLine(JsonUtility.ToJson(row));
            }
            Draw(row.left,row.right);
        }

        void Draw(Pads left, Pads right)
        {
            for (int i=0;i<5;i++)
            {
                var p=Core.Parts[i];
                parts[i].gameObject.SetActive(p.Visible);
                parts[i].localPosition=V(p.Center);
                parts[i].localScale=p.Radius*(p.Shape==Solid.Cylinder?new Vector3(2,1,2):Vector3.one*2);
                parts[i].GetComponent<Renderer>().sharedMaterial=Paint(p.Owner<0?colors[i]:0xeaff99);
            }
            for (int i=0;i<4;i++)
            {
                var hand=i<2?left:right;
                pads[i].gameObject.SetActive(hand.Usable);
                pads[i].localPosition=V(i%2==0?hand.thumb:hand.index);
            }
            var handle=Core.Parts[WorkshopCore.Handle];
            var axis=V(Core.Tool.Setup.Axis);
            rail.localPosition=V(handle.Center)+new Vector3(0,-.05f,.078f);
            door.localRotation=arrow.localRotation=Quaternion.AngleAxis(Core.Tool.Value,axis);
            door.localPosition=V(handle.Center)+door.localRotation*new Vector3(-.05f,0,.024f);
            arrow.localPosition=V(handle.Center)+arrow.localRotation*new Vector3(0,handle.Radius,-handle.Radius*.4f);
            heading.text=$"{input}    /    {Core.Task}    /    {Core.Step}";
            status.text=$"{message}    {Core.Tool.Value:F2}    {Core.Places} placed";
        }

        void Break()
        {
            if (broken || !desk || Core.Tool==null) return;
            broken=true;
            interrupted=true;
            Core.Interrupt();
            Draw(default,default);
        }

        void OnApplicationFocus(bool value) { focused=value; if (!value && live) Break(); }
        void OnApplicationPause(bool value) { if (value && live) Break(); }
        void OnDisable() { if (sensor!=null) sensor.Listening=false; Break(); }
        void OnEnable() { if (sensor!=null && live) sensor.Listening=true; }

        void OnDestroy()
        {
            sensor?.Dispose();
            output?.Dispose();
            if (desk) Destroy(desk.gameObject);
            if (ownCamera && eye) Destroy(eye.gameObject);
            foreach (var m in materials.Values) Destroy(m);
        }
    }
}
