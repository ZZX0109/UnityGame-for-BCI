using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;

namespace Neuralife.VirtualHand.TrackedTasks
{
    // One instance per contact-check session. Only measured joint frames can feed this desk.
    internal sealed class TrackedDesk : IDisposable
    {
        internal sealed class Contact
        {
            readonly FingerContactStateMachine fsm=new FingerContactStateMachine(.0008f,.0025f,2,1);
            readonly BimanualGraspCoordinator host=new BimanualGraspCoordinator();
            readonly Vector3[] normals=new Vector3[5],surface=new Vector3[5];
            readonly float[] gaps=new float[5];
            readonly bool[] blocked=new bool[2];
            readonly Vector3[] centres=new Vector3[2];
            readonly Quaternion[] attitude=new Quaternion[2];
            public readonly float[] projection=new float[2];
            public readonly float[] clearance=new float[2];
            public readonly int[] masks=new int[2];
            public readonly BilateralProp item;
            int owner=-1,previousMask;
            int simultaneous;
            Quaternion orientation;
            Vector3 offset;
            bool paired;
            readonly bool vessel;
            const int Probes=13; // tip centre, then four subdivisions per measured phalanx
            readonly bool[,,] outside=new bool[2,5,Probes];
            readonly Renderer[] walls;
            readonly MaterialPropertyBlock original,tint;
            int feedback;
            internal Text caption;
            internal int expectedHand;
            internal string SupportText(int side)
            {
                if(item.Held)
                {
                    string hand=item.Holder==SeatedHandSide.Left?"左手":"右手";
                    return Lift>.01f?$"{hand}  抬起 {Lift*1000:F0} mm":hand+"  已握持";
                }
                if(masks[0]!=0 || masks[1]!=0) return "未握  保持";
                if(float.IsNaN(clearance[side])) return "未追踪";
                if(blocked[side] || clearance[side]<-HandDisplayContacts.MaxPadPush) return "未握  请松开";
                return clearance[side]<=.0008f?"未握  请对准":"未握";
            }
            public Contact(BilateralProp p,bool vessel=false)
            {
                item=p;
                this.vessel=vessel;
                if(!vessel) return;
                walls=p.Root.GetComponentsInChildren<Renderer>();
                original=new MaterialPropertyBlock();
                walls[0].GetPropertyBlock(original);
                tint=new MaterialPropertyBlock();
            }

            // Distance from the lowest point of the tilted cylinder to the desk.
            internal float Lift
            {
                get
                {
                    float cosine=Mathf.Abs((item.Rotation*Vector3.up).y);
                    float extent=cosine*item.Size.y+Mathf.Sqrt(Mathf.Max(0,1-cosine*cosine))*item.Size.x;
                    return item.Position.y-item.Initial.y+(item.Size.y-extent)*.5f;
                }
            }
            internal void ShowSupport()
            {
                if(!vessel) return;
                int state=item.Held?(Lift>.01f?3:2):masks[0]!=0 || masks[1]!=0?1:0;
                if(caption)
                {
                    caption.text=SupportText(expectedHand);
                    caption.color=state==3?new Color(.38f,1,.62f):state==2?new Color(.46f,.86f,1):
                        state==1?new Color(1,.8f,.32f):Color.white;
                }
                if(state==feedback) return;
                feedback=state;
                tint.SetColor("_Color",state==3?new Color(.12f,.83f,.43f):
                    state==2?new Color(.08f,.65f,.98f):new Color(1,.69f,.15f));
                foreach(var wall in walls) wall.SetPropertyBlock(state==0?original:tint);
            }

            // Outer grasp envelope for fingers only. The physical vessel and pour opening stay hollow.
            public float Gap(Vector3 point,float radius,out Vector3 normal)
            {
                if(vessel)
                {
                    Vector3 up=item.Rotation*Vector3.up;
                    Vector3 offset=point-item.Position;
                    float y=Vector3.Dot(offset,up);
                    Vector3 lateral=offset-y*up;
                    float rho=lateral.magnitude;
                    Vector3 outward=rho>1e-6f?lateral/rho:item.Rotation*Vector3.right;
                    Vector3 vertical=y>=0?up:-up;
                    float side=rho-item.Size.x*.5f, cap=Mathf.Abs(y)-item.Size.y*.5f;
                    Vector3 edge=outward*Mathf.Max(side,0)+vertical*Mathf.Max(cap,0);
                    normal=side>0 && cap>0?edge.normalized:side>=cap?outward:vertical;
                    return edge.magnitude+Mathf.Min(0,Mathf.Max(side,cap))-radius;
                }
                normal=Vector3.zero;
                float nearest=float.PositiveInfinity;
                foreach(var col in item.Profile.colliders)
                {
                    Vector3 diff=point-col.ClosestPoint(point);
                    float distance=diff.magnitude;
                    if(distance>=nearest) continue;
                    nearest=distance;
                    normal=diff.normalized;
                }
                return nearest-radius;
            }
            public void Sample(int h,bool valid,Vector3[] tips,float[] radii,Quaternion palm,double time,bool available,bool tray,TrackedDesk desk,Vector3[] chain,Vector3 palmPosition)
            {
                var side=(FingerContactHand)h;
                masks[h]=0;
                clearance[h]=float.NaN;
                if(!valid)
                {
                    blocked[h]=true;
                    for(int j=0;j<5;j++) for(int k=0;k<Probes;k++) outside[h,j,k]=false;
                    fsm.CancelHand(side,time);
                    return;
                }
                float min=float.MaxValue;
                int a=-1,b=-1,c=-1;
                for(int j=0;j<5;j++)
                {
                    gaps[j]=1;
                    bool crossed=false;
                    int count=vessel && chain!=null?Probes:1;
                    for(int k=0;k<count;k++)
                    {
                        Vector3 point=tips[j];
                        float radius=radii[j];
                        if(k>0)
                        {
                            int segment=(k-1)/4;
                            int end=j*3+segment;
                            point=Vector3.Lerp(segment==0?tips[j]:chain[end-1],chain[end],((k-1)%4+1)*.25f);
                            radius*=segment==0?1:segment==1?1/.95f:1.1f/.95f;
                        }
                        // An occluded finger below the table cannot cancel another finger's contact.
                        if(desk.TablePush(point,radius)>HandDisplayContacts.MaxPadPush)
                        {
                            outside[h,j,k]=false;
                            continue;
                        }
                        float gap=Gap(point,radius,out var normal);
                        min=Mathf.Min(min,gap);
                        if(vessel)
                        {
                            if(gap>=0) outside[h,j,k]=true;
                            if(gap < -HandDisplayContacts.MaxPadPush)
                            {
                                outside[h,j,k]=false;
                                crossed=true;
                            }
                            if(gap<-.002f && !outside[h,j,k]) continue;
                            if(Mathf.Abs(Vector3.Dot(normal,item.Rotation*Vector3.up))>.65f) continue;
                        }
                        if(gap>=gaps[j]) continue;
                        gaps[j]=gap;
                        normals[j]=normal;
                        surface[j]=point-normal*(gap+radius);
                    }
                    // A phalanx passing through the shell is not a valid wrap.
                    if(vessel) gaps[j]=crossed?1:Mathf.Max(0,gaps[j]);
                    if(tray && Mathf.Abs(item.Root.transform.InverseTransformPoint(surface[j]).x-(h==0?-.115f:.115f))>.023f)
                        gaps[j]=1;
                }
                clearance[h]=min==float.MaxValue?1f:min;
                if(min>.006f && min<float.MaxValue) blocked[h]=false;
                if(!vessel && min<-.002f) blocked[h]=true;
                if(!blocked[h] && available)
                {
                    float limit=(owner==h || paired)?.0025f:.0008f;
                    for(int i=0;i<5;i++)
                    for(int j=i+1;j<5;j++)
                    {
                        if(gaps[i]>limit || gaps[j]>limit || Vector3.Dot(normals[i],normals[j])>-.4f) continue;
                        if(a<0) {a=i;b=j;}
                        masks[h]|=(1<<i)|(1<<j);
                    }
                    if(a>=0)
                    {
                        float sum=0; int count=0;
                        for(int k=0;k<5;k++) if((masks[h]&(1<<k))!=0)
                        { sum+=item.Root.transform.InverseTransformPoint(surface[k]).y; count++; }
                        projection[h]=sum/count;
                        // With a wrap grip the contact can roll from tip to phalanx.
                        // Keep the acquired offset in the tracked palm frame across support changes.
                        centres[h]=vessel && chain!=null?palmPosition:(tips[a]+tips[b])*.5f;
                        if(vessel) attitude[h]=palm;
                        else
                        {
                            Vector3 x=(tips[b]-tips[a]).normalized;
                            for(int j=0;j<5;j++)
                                if(j!=a && j!=b && (masks[h]&(1<<j))!=0) { c=j;break; }
                            Vector3 axis=c>=0?tips[c]-centres[h]:palm*Vector3.up;
                            Vector3 z=Vector3.Cross(x,axis);
                            attitude[h]=z.sqrMagnitude>1e-6f?Quaternion.LookRotation(z,x):palm;
                        }
                    }
                }
                for(int j=0;j<5;j++)
                    fsm.Step(new FingerContactSample{Hand=side,Finger=(FingerContactFinger)j,
                        Valid=true,Time=time,ObjectId=item.Id,Point=surface[j],Normal=normals[j],
                        SignedDistance=(masks[h]&(1<<j))!=0?gaps[j]:.01f,
                        TruthSource=FingerContactTruthSource.InferredContact});
            }
            public void Resolve(bool tray)
            {
                host.ConsumeAuthorizedFrame(fsm.DrainEvents());
                int next=host.TryGetOwner(item.Id,out var who)?(int)who:-1;
                if(next>=0 && masks[next]==0) next=-1;
                simultaneous=tray && masks[0]!=0 && masks[1]!=0?Math.Min(2,simultaneous+1):0;
                bool both=next>=0 && simultaneous==2;
                if(tray && !both) next=-1;
                item.ClearOwnership();
                if(next>=0)
                {
                    var anchor=both?(centres[0]+centres[1])*.5f:centres[next];
                    var q=both?Quaternion.FromToRotation(Vector3.right,centres[1]-centres[0]):attitude[next];
                    if(next!=owner || (!vessel && previousMask!=masks[next]) || both!=paired)
                    {
                        offset=Quaternion.Inverse(q)*(item.Body.position-anchor);
                        orientation=Quaternion.Inverse(q)*item.Body.rotation;
                    }
                    target=anchor+q*offset;
                    rotation=q*orientation;
                    previousMask=masks[next];
                    item.Holder=(SeatedHandSide)next;
                    item.SupportMask=previousMask;
                    if(both) item.SecondHolder=(SeatedHandSide)(1-next);
                    item.Held=true;
                }
                paired=both;
                owner=next;
            }
            Vector3 target;
            Quaternion rotation;
            public void Drive()
            {
                if(owner<0) return;
                var body=item.Body;
                var delta=target-body.position;
                if(delta.sqrMagnitude>.025f*.025f)
                {
                    host.ResetHand((FingerContactHand)owner);
                    blocked[owner]=true;
                    owner=-1;
                    item.ClearOwnership();
                    return;
                }
                // Semi-implicit Euler: use the discrete critical damping for the
                // vessel drive at the configured physics rate.
                float spring=2400f,damper=75f;
                if(vessel)
                {
                    float omega=Mathf.Min(Mathf.Sqrt(spring),1f/Time.fixedDeltaTime);
                    spring=omega*omega;
                    damper=2*omega-Time.fixedDeltaTime*spring;
                }
                body.AddForce(Vector3.ClampMagnitude(delta*spring-damper*body.velocity,35),ForceMode.Acceleration);
                var q=rotation*Quaternion.Inverse(body.rotation);
                q.ToAngleAxis(out float angle,out Vector3 axis);
                if(angle>180) angle-=360;
                var turn=angle==0?Vector3.zero:axis*(angle*Mathf.Deg2Rad);
                body.AddTorque(Vector3.ClampMagnitude(turn*800-34*body.angularVelocity,150),ForceMode.Acceleration);
            }
        }
        readonly List<Contact> objects=new List<Contact>();
        readonly BoxCollider desk;
        readonly TextMesh label;
        readonly TextWriter log;
        readonly Pose[] palms=new Pose[2];
        readonly Vector3[] tips=new Vector3[2];
        readonly bool[] tracked=new bool[2];
        readonly int[] claimed={-1,-1};
        readonly string[] names={"Pour 200-300 ml","Hold & press x3","Twist x3 + lift","Cap 24 mm","Carry tray","Roll to 3","Slide A to B"};
        internal BilateralTaskSuite Suite{get;private set;}
        internal IReadOnlyList<Contact> Objects=>objects;
        public int Mode{get;private set;}
        BilateralProp small;
        InHand.TrainingProgress progress;
        Quaternion initial,firstPalm;
        Vector3 start;
        int side=-1;
        float dwell;
        int hover=-1;
        bool done;
        readonly Vector3 front;
        readonly Quaternion frame;
        public TrackedDesk(BoxCollider table,TextWriter output,int mode=0,Font font=null)
        {
            desk=table;
            log=output;
            frame=desk.transform.rotation;
            front=desk.transform.TransformPoint(desk.center+new Vector3(0,desk.size.y*.5f,-desk.size.z*.5f));
            label=new GameObject("Training / touch for 0.8 s").AddComponent<TextMesh>();
            label.transform.SetPositionAndRotation(front+frame*new Vector3(0,.21f,.39f),frame*Quaternion.Euler(18,0,0));
            label.anchor=TextAnchor.MiddleCenter;
            label.alignment=TextAlignment.Center;
            if(font)
            {
                label.font=font;
                label.GetComponent<MeshRenderer>().sharedMaterial=font.material;
            }
            label.fontSize=56; label.characterSize=.0034f;
            Select(mode);
        }
        void Clear()
        {
            foreach(var c in objects) if(c.caption) Remove(c.caption.transform.parent.gameObject);
            objects.Clear();
            Suite?.DestroyAll();
            if(small!=null && small.Root) { small.Root.SetActive(false); Remove(small.Root); }
            small=null;
            progress=default;
            claimed[0]=claimed[1]=side=-1;
            done=false;
        }
        static void Remove(GameObject o)
        {
            if(Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }
        public void Dispose(){ Clear(); if(label) Remove(label.gameObject); }
        // Keep status above the work area and level even when the jug tilts.
        Text Caption(BilateralProp item)
        {
            var panel=new GameObject("Vessel status",typeof(RectTransform),typeof(Canvas),typeof(Image));
            panel.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
            var rect=(RectTransform)panel.transform;
            rect.sizeDelta=new Vector2(420,74);
            rect.localScale=Vector3.one*.00037f;
            rect.SetPositionAndRotation(item.Initial+frame*new Vector3(item==Suite.Cup?-.036f:.036f,.14f,.105f),frame*Quaternion.Euler(28,0,0));
            var bg=panel.GetComponent<Image>();
            bg.raycastTarget=false;
            bg.color=new Color(.018f,.046f,.091f,.94f);
            var text=new GameObject("Grip",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
            text.rectTransform.SetParent(rect,false);
            text.rectTransform.sizeDelta=rect.sizeDelta;
            text.font=Resources.Load<Font>("Fonts/NotoSansCJK_Subset");
            text.alignment=TextAnchor.MiddleCenter;
            text.fontSize=46;
            text.raycastTarget=false;
            return text;
        }
        public void Select(int index)
        {
            if(index<0 || index>=names.Length) return;
            Clear();
            Mode=index;
            Suite=new BilateralTaskSuite(desk,null){SimDeltaTime=Time.fixedDeltaTime};
            Suite.BuildAll();
            Suite.SelectTask((BilateralTaskId)index);
            if(index<5)
            {
                foreach(var p in Suite.ActiveProps)
                {
                    var contact=new Contact(p,p==Suite.Cup || p==Suite.Jug);
                    contact.expectedHand=p==Suite.Jug?1:0;
                    if(index==0 && Application.isPlaying) contact.caption=Caption(p);
                    objects.Add(contact);
                }
            }
            else
            {
                bool die=index==5;
                small=Suite.MakeProp(die?"Die":"Pen",die?PrimitiveType.Cube:PrimitiveType.Cylinder,
                    die?Vector3.one*.032f:new Vector3(.014f,.07f,.014f),
                    front+frame*new Vector3(.06f,die?.016f:.07f,.25f),new Color(.27f,.56f,.79f));
                objects.Add(new Contact(small));
                for(int n=0;n<(die?6:2);n++)
                {
                    var tag=new GameObject("Mark").AddComponent<TextMesh>();
                    tag.transform.SetParent(small.Root.transform,false);
                    tag.anchor=TextAnchor.MiddleCenter;
                    tag.fontSize=48; tag.characterSize=.002f;
                    tag.text=die?(n+1).ToString():n==0?"A":"B";
                    var normal=die?InHand.FaceNormal(n+1):Vector3.back;
                    tag.transform.localPosition=die?normal*.0161f:normal*.0071f+Vector3.up*(n==0?-.03f:.03f);
                    tag.transform.localRotation=Quaternion.LookRotation(-normal,Mathf.Abs(normal.y)>.5f?Vector3.forward:Vector3.up);
                }
            }
            Physics.SyncTransforms();
        }
        internal float TablePush(Vector3 point,float radius)
        {
            var local=desk.transform.InverseTransformPoint(point)-desk.center;
            if(Mathf.Abs(local.x)>desk.size.x*.5f || Mathf.Abs(local.z)>desk.size.z*.5f) return 0;
            return Mathf.Max(0,radius+(desk.size.y*.5f-local.y)*desk.transform.lossyScale.y);
        }
        internal float NearestGap(Vector3 point,float radius)
        {
            float gap=1;
            foreach(var c in objects) gap=Mathf.Min(gap,c.Gap(point,radius,out _));
            return gap;
        }
        public void Sample(int h,bool valid,Vector3[] fingers,float[] radii,Pose palm,double time,Vector3[] chain=null)
        {
            palms[h]=palm;
            tips[h]=fingers[1];
            tracked[h]=valid;
            int active=claimed[h];
            claimed[h]=-1;
            foreach(var c in objects)
            {
                var p=c.item;
                bool can=p!=Suite.Board && p!=Suite.CupOnTray && (active<0 || active==p.Id) && claimed[h]<0;
                c.Sample(h,valid,fingers,radii,palm.rotation,time,can,p==Suite.Tray,this,chain,palm.position);
                if(c.masks[h]!=0) claimed[h]=p.Id;
            }
        }
        [Serializable] sealed class Entry
        {
            public string schema="tracked-training/1",source="XRHands/inferred",status;
            public int step,mode,id,owner,left,right;
            public float leftGapMm,rightGapMm;
            public Vector3 position;
            public Quaternion orientation;
        }
        void InHandStep()
        {
            var p=small;
            int h=p.Held?(int)p.Holder.Value:-1;
            if(side!=h)
            {
                side=h;
                progress=default;
                if(h>=0)
                {
                    firstPalm=palms[h].rotation;
                    initial=Quaternion.Inverse(firstPalm)*p.Rotation;
                    start=Quaternion.Inverse(firstPalm)*(p.Position-palms[h].position);
                }
            }
            if(h<0) { status="Open and approach"; return; }
            var palm=palms[h];
            var turn=Quaternion.Angle(firstPalm,palm.rotation);
            bool lifted=p.Position.y>p.Initial.y+.01f && InHand.StableSupport(p.SupportMask,Mode==5);
            if(Mode==5)
            {
                float angle=InHand.RelativeAngle(initial,palm.rotation,p.Rotation);
                int top=InHand.TopFace(p.Rotation,Physics.gravity);
                done|=progress.ObserveDie(angle,90,top,lifted && turn<=25);
                status=$"Top {top}  relative {angle:F1}  palm {turn:F1}";
            }
            else
            {
                var now=Quaternion.Inverse(palm.rotation)*(p.Position-palm.position);
                float slide=Vector3.Dot(start-now,initial*Vector3.up);
                done|=progress.ObservePen(p.SupportMask,objects[0].projection[h],.06f,
                    lifted && slide>=.054f && p.Body.angularVelocity.magnitude<.25f);
                status=$"Slide {slide*1000:F0} mm  gait {progress.Alternated}";
            }
        }
        int Owner(int h)
        {
            foreach(var c in objects) if(c.item.Held &&
                ((int)c.item.Holder.Value==h || c.item.SecondHolder==(SeatedHandSide)h)) return c.item.Id;
            return -1;
        }
        string status;
        public void Step(int step,bool fresh)
        {
            if(fresh)
            {
                foreach(var c in objects) c.Resolve(c.item==Suite.Tray);
            }
            bool blocked=true;
            foreach(var c in objects)
            {
                c.Drive();
                c.ShowSupport();
                if(c.item==Suite.Knife) Suite.ObserveToolGap(c.clearance[0]);
                if(c.item==Suite.Pen && Suite.Cap.Held)
                    blocked=!BilateralTaskSuite.ShaftClear(c.clearance[(int)Suite.Cap.Holder.Value]);
            }
            if(Mode<5)
            {
                Suite.ReadContactPairs(Suite.Tray.Held && Suite.Tray.SecondHolder.HasValue,blocked);
                Suite.TickTask();
                status=Suite.StatusLine;
                done=Suite.PourSuccess || Suite.LidLiftedOff || Suite.CapSeated || Suite.TrayDelivered || Suite.SliceThicknessesM.Count>=3;
            }
            else InHandStep();
            foreach(var c in objects)
            {
                var p=c.item;
                log.WriteLine(JsonUtility.ToJson(new Entry{step=step,mode=Mode,id=p.Id,owner=p.Held?(int)p.Holder.Value:-1,
                    left=c.masks[0],right=c.masks[1],
                    leftGapMm=tracked[0]?c.clearance[0]*1000:9999,rightGapMm=tracked[1]?c.clearance[1]*1000:9999,position=p.Position,orientation=p.Rotation,status=status}));
            }
            int button=-1;
            for(int h=0;h<2;h++) if(tracked[h])
            {
                var v=label.transform.InverseTransformPoint(tips[h]);
                if(Mathf.Abs(v.z)<.035f && Mathf.Abs(v.y-.016f)<.013f && Mathf.Abs(v.x)<.111f)
                    button=v.x<-.035f?0:v.x>.035f?2:1;
            }
            if(button!=hover) {hover=button;dwell=0;}
            if(hover>=0 && (dwell+=Time.fixedDeltaTime)>=.8f)
            {
                Select((Mode+hover-1+names.Length)%names.Length);
                dwell=-100;
                status="";
            }
            var hint=Mode<5?new[]{"Left cup / right jug","Left blue grip / right tool","Left green grip / right lid","Align openings","Hold both ends"}[Mode]:status;
            string Feedback(int h)
            {
                if(!tracked[h]) return "--";
                int id=Owner(h);
                if(id>=0) return "HOLD "+id;
                if(claimed[h]>=0) return "CONTACT";
                float nearest=float.MaxValue;
                foreach(var o in objects) nearest=Mathf.Min(nearest,o.clearance[h]);
                return nearest< -HandDisplayContacts.MaxPadPush?"OPEN":nearest<=.0008f?"OPPOSE":$"{nearest*1000:F0}mm";
            }
            if(Mode==0 && !done && Suite.BothSupported) hint=$"{Suite.MilkInCupL*1000:F0} ml   spill {Suite.MilkSpilledL*1000:F0}";
            string hands=Mode==0?"":$"L {Feedback(0)}   R {Feedback(1)}";
            label.text=$"< PREV      RESET      NEXT >\n{Mode+1} / 7   {names[Mode]}   {(done?"OK":hint)}\n{hands}   {(dwell>0?dwell.ToString("F1"):"")}";
        }
    }
}
