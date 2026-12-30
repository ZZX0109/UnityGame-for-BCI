using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Neuralife.Integration
{
    // The sole input is a read-only snapshot of solved bones. All parts live under
    // an independent unit-scale root. No physics components, scores or input providers.
    public sealed partial class H39Mount : IDisposable
    {
        public readonly H39Chain[] Chains=new H39Chain[4];
        public readonly Transform[,] Fingers=new Transform[5,4];
        public readonly Transform Palm,Fore,Upper;
        public readonly bool Left;
        public readonly int Level;
        public Quaternion Frame=>Palm.rotation*basis;
        public Vector3 Centre=>Palm.position+Frame*new Vector3(S*.007f,.0265f,ShortSocket?.031f:.043f);
        public readonly Dictionary<string,MeshRenderer> Items=new Dictionary<string,MeshRenderer>();
        readonly Dictionary<int,Mesh> stock=new Dictionary<int,Mesh>();
        readonly Dictionary<string,Mesh> sections=new Dictionary<string,Mesh>();
        readonly HashSet<string> hidden=new HashSet<string>();
        readonly List<Material> finishes=new List<Material>();
        readonly GameObject rig;
        readonly Quaternion basis;
        readonly Material shell,steel,ink,amber,teal,red,pad;
        readonly float S;
        int layer;
        bool debug;
        public string Fault{get;private set;}
        public int Triangles{get;private set;}
        public int Draws{get;private set;}
        public Vector3[] Anchors=new Vector3[4];
        public static Transform Find(Transform root,string name)
        {
            foreach(var t in root.GetComponentsInChildren<Transform>(true))if(t.name==name)return t;
            throw new InvalidDataException("缺少骨点 "+name);
        }
        Material Mat(string name,Color c,float sheen)
        {
            var shader=Resources.Load<Shader>("BWearStudio");
            if(!shader)throw new InvalidDataException("BWearStudio");
            var m=new Material(shader){name="H39 "+name,color=c};finishes.Add(m);
            m.SetFloat("_Metallic",sheen);m.SetFloat("_Glossiness",.22f+.5f*sheen);return m;
        }
        public H39Mount(Transform upper,Transform fore,Transform hand,bool left=false,int lod=0,int layerIndex=31)
        {
            Level=lod;Left=left;S=left?-1:1;Upper=upper;Fore=fore;layer=layerIndex;
            Palm=Find(hand,"hand.R_02");
            var all=hand.GetComponentsInChildren<Transform>(true);
            string[] names={"index","middle","ring","pinky","thumb"};
            for(int i=0;i<5;i++)for(int j=0;j<4;j++)
            {
                string prefix=names[i]+"_0"+(j==3?"3.R_end_":(j+1)+".R_");
                Fingers[i,j]=all.FirstOrDefault(t=>t.name.StartsWith(prefix,StringComparison.Ordinal));
                if(!Fingers[i,j])throw new InvalidDataException("缺少右/左手绑定 "+prefix);
            }
            var f=(Fingers[1,0].position-Palm.position).normalized;
            var u=Vector3.Cross(S*(Fingers[0,0].position-Fingers[3,0].position),f).normalized;
            basis=Quaternion.Inverse(Palm.rotation)*Quaternion.LookRotation(f,u);
            Thumb(false);
            rig=new GameObject(left?"B39 Left":"B39 Right");
            try
            {
                shell=Mat("ceramic",new Color(.83f,.88f,.9f),.14f);
                steel=Mat("alloy",new Color(.61f,.72f,.82f),.85f);
                ink=Mat("graphite",new Color(.115f,.18f,.235f),.34f);
                amber=Mat("brass",new Color(1,.62f,.17f),.55f);
                teal=Mat("blue",new Color(.04f,.59f,.62f),.47f);
                pad=Mat("liner",new Color(.07f,.096f,.145f),.02f);
                red=Mat("inspect",new Color(1,.14f,.05f),0);
                var blob=Resources.Load<TextAsset>("H39L"+lod);
                if(!blob)throw new InvalidDataException("缺少 Hand39 模型 "+lod);
                using var br=new BinaryReader(new MemoryStream(blob.bytes));
                if(br.ReadInt32()!=3901||br.ReadInt32()!=4||br.ReadInt32()!=35)throw new InvalidDataException("Hand39 版本");
                for(int i=0;i<4;i++)Chains[i]=new H39Chain(br);
                for(int i=0;i<35;i++)
                {
                    int id=br.ReadInt32(),n=br.ReadInt32(),k=br.ReadInt32();
                    var v=new Vector3[n];var ids=new int[k*3];
                    for(int j=0;j<n;j++)v[j]=new Vector3(S*br.ReadSingle(),br.ReadSingle(),br.ReadSingle());
                    for(int j=0;j<ids.Length;j++)ids[j]=br.ReadInt32();
                    if(left)Array.Reverse(ids);
                    var m=new Mesh{name="H39_"+id.ToString("00"),vertices=v,triangles=ids};
                    m.RecalculateNormals();m.RecalculateBounds();stock.Add(id,m);
                }
                if(br.BaseStream.Position!=br.BaseStream.Length)throw new InvalidDataException("Hand39 尾部");
            }
            catch{Dispose();throw;}
        }
        public void Hide(string name,bool value){if(value)hidden.Add(name);else hidden.Remove(name);}
        public void Clear(){foreach(var item in Items.Values)item.enabled=false;}
        void Part(string id,Mesh m,Material mat,Vector3 p,Quaternion rot,Vector3 size)
        {
            if(hidden.Contains(id)||(VisibleZones!=Zone.All&&(VisibleZones&Region(id))==0))return;
            if(!Items.TryGetValue(id,out var r))
            {
                var obj=new GameObject(id){layer=layer};obj.transform.SetParent(rig.transform,false);
                obj.AddComponent<MeshFilter>().sharedMesh=m;
                r=obj.AddComponent<MeshRenderer>();r.sharedMaterial=mat;
                r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                Items.Add(id,r);
            }
            var t=r.transform;t.SetPositionAndRotation(p,rot);t.localScale=size;
            r.enabled=true;Draws++;Triangles+=(int)m.GetIndexCount(0)/3;
        }
        void Cad(int id,Material mat,Vector3 p,Quaternion rot,float scale=1)
            =>Part(stock[id].name,stock[id],mat,p,rot,Vector3.one*scale);
        Mesh Shape(string name)
        {
            if(!sections.TryGetValue(name,out var m))
            {
                m=name=="pin"?RoundSection():BBrace.Section(name=="cuff"?2:0,Level==0?40:Level==1?16:9,Level==0?4:1);
                sections.Add(name,m);
            }
            return m;
        }
        void Rod(string id,Vector3 a,Vector3 b,float d,Material mat)
        {
            var axis=b-a;float length=axis.magnitude;
            if(length<.00001f)return;
            Part(id,Shape("pin"),mat,(a+b)/2,Quaternion.FromToRotation(Vector3.forward,axis),new Vector3(d,d,length));
        }
        void Box(string id,Vector3 a,Vector3 b,float w,float h,Vector3 up,Material m)
        {
            var axis=b-a;
            if(axis.sqrMagnitude<1e-10f)return;
            Part(id,Shape("box"),m,(a+b)/2,Quaternion.LookRotation(axis,up),new Vector3(w,h,axis.magnitude));
        }
        void Pin(string name,Vector3 position,Vector3 axis,float width,float diameter)
        {
            float span=width*.5f;
            Rod(name,position-axis*span,position+axis*span,diameter,steel);
            if(Level==2&&!debug)return;
            for(int sign=-1;sign<=1;sign+=2)
                Rod(name+sign,position+sign*axis*span,position+sign*axis*(span+.0013f),diameter*1.65f,amber);
            if(debug)Rod(name+" axis",position-axis*(span+.009f),position+axis*(span+.009f),.0015f,red);
        }
        public void Update(int count,bool inspect=false,bool arm=false)
        {
            Clear();Draws=Triangles=0;debug=inspect;Fault="";
            Cad(3,ink,Centre,Frame);
            for(int i=0;i<Math.Min(count,4);i++)Fit(i);
            Extras(count,arm);
        }
        partial void Extras(int count,bool arm);
        public bool LongSocket,ShortSocket;
        public bool NativeFit=Application.isPlaying;
        void Fit(int index)
        {
            var chain=Chains[index];var m=Fingers[index,0].position;
            var b=Fingers[index,1].position;var c=Fingers[index,2].position;
            var dir=(b-m).normalized;var normal=Vector3.Cross(dir,Frame*Vector3.right).normalized;
            var bone=Quaternion.LookRotation(dir,normal);
            var axis=bone*Vector3.right;
            float demand=Vector3.SignedAngle(dir,c-b,axis);
            if(!chain.Solve(Mathf.Max(0,demand)))
            {Fault="超出适配范围 · "+(index+1)+" / "+chain.Fault;return;}
            var basisNow=bone*Quaternion.AngleAxis(-chain.Angle,Vector3.right);
            // Separate the pinky from the ring link when it bends alone.
            float lateral=index==3?.004f:index==1?-.002f:index==2?.001f:0;
            float spacer=index==3?.020f:index==2?.0205f:.015f;
            if(ShortSocket){lateral+=index==0?-.0026f:index==2?.0014f:index==3?.0019f:0;}
            if(index==3)
            {
                var other=Fingers[2,1].position-Fingers[2,0].position;
                lateral+=.007f*Mathf.InverseLerp(18,42,Vector3.Angle(other,dir));
            }
            // L uses solid shims at the base and a longer lining. Both ends
            // move by the same offset, preserving the calibrated 55 mm travel.
            float lift=Detail&&LongSocket?(index==0?.005f:index==1?.007f:index==2?.009f:0):0;
            // The index standoff is also raked forward to clear the folded tip.
            var shim=Frame*new Vector3(0,lift,index==0&&lift>0?.0025f:0);
            var seat=b+shim+normal*spacer+S*lateral*(Frame*Vector3.right);
            var origin=seat-basisNow*H39Chain.Point(chain.Solved[8]);
            Vector3 PinAt(int j)=>origin+basisNow*H39Chain.Point(chain.Solved[j]);
            var original=Frame*Quaternion.AngleAxis(-S*chain.Yaw,Vector3.up);
            Vector3 BaseAt(int j)=>Centre+shim+original*(H39Chain.Point(chain.Rest[j])+Vector3.right*(S*chain.Lateral));
            // L has an extra rigid 20 mm barrel on each rotating shoe, ahead of the same 55 mm slide.
            float barrel=(ShortSocket?.005f:LongSocket?.020f:0)+(NativeFit&&!ShortSocket?(index==3?.009f:.015f):0);
            float d0=Vector3.Distance(BaseAt(0),PinAt(0)),d1=Vector3.Distance(BaseAt(1),PinAt(1));
            chain.Stroke=1000*(Mathf.Max(d0,d1)-barrel);
            if(!(chain.Stroke<=55&&Mathf.Min(d0,d1)>=barrel))
            {
                chain.Valid=false;chain.Fault="stroke";Fault="超出适配范围 · 滑座 "+(index+1);
                return;
            }
            int[] ids=chain.Ids;
            for(int k=0;k<7;k++)
            {
                int pivot=H39Chain.First[k];
                var q=basisNow*Quaternion.AngleAxis(chain.TurnDegrees(k),Vector3.right);
                var where=PinAt(pivot)-q*H39Chain.Point(chain.Rest[pivot]);
                Cad(ids[k],k==0||k==5?shell:k==1||k==6?teal:k==4?amber:steel,where,q);
            }
            var tag="D"+index+" ";
            Box(tag+"liner",b+normal*.008f,seat,.012f,.010f,dir,pad);
            var tipNormal=Vector3.Cross((c-b).normalized,axis).normalized;
            var under=Vector3.Lerp(b,c,.45f)+tipNormal*.007f;
            Box(tag+"distal liner",under,Vector3.Lerp(PinAt(8),PinAt(9),.64f),.0115f,.012f,(c-b).normalized,pad);
            for(int j=0;j<2;j++)
            {
                var a=BaseAt(j);
                if(lift>0)Rod(tag+"standoff"+j,a-shim,a,.006f,steel);
                var p=PinAt(j);
                var end=a+barrel*(p-a).normalized;
                if(barrel>0){
                    Rod(tag+"extension"+j,a,end,.0072f,teal);
                    Rod(tag+"ferrule"+j,end-.002f*(p-a).normalized,end,.0078f,steel);
                }
                var mid=Vector3.Lerp(end,p,.58f);
                Rod(tag+"socket"+j,end,mid,.0065f,ink);
                Rod(tag+"slide"+j,mid,p,.004f,steel);
                Pin(tag+"base"+j,a,original*Vector3.right,.012f,.0028f);
            }
            Anchors[index]=PinAt(0);
            for(int j=0;j<10;j++)
            {
                var pos=PinAt(j);
                if(j==7||j==9)pos+=axis*(S*.006f);
                Pin(tag+"P"+j,pos,axis,j==8?.015f:j==7||j==9?.006f:ShortSocket?.010f:.012f,j==8?.0017f:.003f);
            }
            chain.Residual=Vector3.Angle(c-b,basisNow*Quaternion.AngleAxis(chain.TurnDegrees(0),Vector3.right)*Vector3.forward);
            chain.AnatomyError=1000*Vector3.Distance(b,PinAt(8));
            chain.Gap=float.NaN;
        }
        public void Dispose()
        {
            if(!rig)return;
            rig.SetActive(false);BWearPreview.Release(rig);
            foreach(var x in stock.Values)BWearPreview.Release(x);
            foreach(var x in sections.Values)BWearPreview.Release(x);
            foreach(var x in finishes)BWearPreview.Release(x);
            Items.Clear();stock.Clear();sections.Clear();finishes.Clear();
        }
    }
}
