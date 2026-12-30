using System;
using System.Collections.Generic;
using UnityEngine;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Tracking;

namespace Neuralife.R6
{
    // One accumulator for the whole lab. Rendering never advances the simulation.
    public sealed partial class R6Lab : MonoBehaviour
    {
        [Range(0,5)] public int Page;
        public bool Stopped { get; private set; }
        static readonly string[] Names={"A  EMG","B  Tools","C  XPBD","D  Grip","E  Body","F  Exo"};
        static readonly Color Aqua=new Color(.2f,.88f,.78f), Gold=new Color(1,.66f,.26f),
            Slate=new Color(.25f,.42f,.52f), White=new Color(.83f,.95f,1);
        readonly List<Transform> shapes=new List<Transform>();
        readonly List<Material> materials=new List<Material>();
        Light labKey;
        R6HandView handView;
        R6SeatedView seatedView;
        int used,tick,material=1;
        float input,flexion;
        LabClock clock=new LabClock();
        public string Session=>clock.Session.ToString("N");
        public int Ticks=>tick;
        public bool Paused { get=>pause;set=>pause=value; }
        int link;
        Eyelet ring;
        ButtonCloth apertureCloth;
        bool meshHole,respond=true,tactile;
        public int ButtonSteps=>apertureCloth?.Steps??0;
        int level;
        int source;bool left;
        public XRHandsPoseProvider optical;
        double stamp=-1;
        int missed;
        Vector3 measuredWristPosition;
        bool requireFresh, chestAvailable=true;
        string trackingOrigin;
        bool measuredReady;
        float aperture;
        Vector3 origin;
        bool ValidFrame(){
            if(!optical||!optical.IsActive||optical.SourceCategory!="device")return false;
            var side=left?SeatedHandSide.Left:SeatedHandSide.Right;
            var f=optical.GetFrame(side);
            if(f.side!=side||f.inputSource!="device"||f.isMirrored||string.IsNullOrEmpty(f.trackingOriginId)||
               !f.wristPositionValid||!f.wristRotationValid||!JointLayoutBridge.ValidatePayload(f.declaredTypedPayload).Ok||
               !(f.timestamp>=stamp&&f.timestamp>=0&&f.timestamp<double.MaxValue))return false;
            if(requireFresh){stamp=f.timestamp;trackingOrigin=f.trackingOriginId;requireFresh=false;return true;}
            if(trackingOrigin!=f.trackingOriginId)return false;
            if(f.timestamp==stamp)return ++missed<=3;
            if(stamp>=0 && f.timestamp-stamp>.08)return false;
            var payload=f.declaredTypedPayload;
            foreach(var joint in payload)if(!joint.Valid||!(joint.Value.position.sqrMagnitude<100))return false;
            var wrist=payload[0].Value.position;
            if(!measuredReady){
                origin=wrist;
                if(FullGrip)jointOrigin=(payload[4].Value.position+payload[9].Value.position)*.5f;
            }
            else if(Vector3.Distance(measuredWristPosition,wrist)>.12f)return false;
            measuredReady=true;measuredWristPosition=wrist;stamp=f.timestamp;missed=0;
            if(FullGrip){
                for(int i=0;i<26;i++){
                    Vector3 p=payload[i].Value.position-jointOrigin;
                    fingers[i]=new DPoint(p.x,p.y+spatial.Rest,p.z);
                }
            }
            aperture=Vector3.Distance(payload[5].Value.position,payload[10].Value.position);
            if(!(aperture>.001f&&aperture<.26f))return false;
            grip=FullGrip?aperture<2*spatial.Radius+(grip?.038:.022):aperture<(grip?.055f:.035f);
            input=Mathf.Clamp01((wrist.y-origin.y)/.13f);
            return true;
        }
        string saved="";
        [Serializable] class Summary
        {
            public string session,source,stage,solver,contactPhase,contactReason,sequenceReason;
            public bool shaftPassed,buttonPassed,foldPassed,tactileEnabled;
            public string pilotPolicy,pilotTool,pilotReason;
            public bool pilotPassed,mirror,reverse,drag,profile,contact;
            public string fingerPolicy,fingerHint;
            public bool fingerPassed,indexLoss,extraFinger;
            public double fingerPeakDeg,fingerAidDeg,wristRollDeg;
            public int pilotSteps,pilotRetries;
            public double initialOffsetMm,feedMm,turnDegrees,correctionMm,correctionDeg,intrusionMm;
            public int stableRelease;
            public bool pagePassed,doubleTurn,pageRetry;
            public int pageSteps,upperCaught,lowerCaught,pagePins,extraProbes;
            public int foldSteps,foldSize,buttonSteps;public double strain,travelMm,depthMm,tipOffsetMm,tiltDegrees;public string socket,buttonReason;public double coverageXZ,coverage3D,stretch,peakDepthMm;
            public int recoveries; public double freeMm,reliefMm; public int nodes,bodySteps;public double forceResidual,marginN,rollDeg;
            public int step,page,link;
            public bool stopped,held;
            public double slipMm,joule,wristMm,axisMm,peakNm;
            public string reachMode,reachReason;
            public int aidMs;
        }
        public void Export(){
            if(railPanel){ExportRail();return;}
            var reach=Page==5&&twoLink?coupled:Page==3&&chain>0?sequence.Reach:null;
            var current=Page==3&&full?spatial:null;
            var record=new Summary{session=Session,step=tick,page=Page,link=link,stopped=Stopped,held=leaves!=null?leaves.Pins>0:fold!=null?!fold.Released:current!=null?current.Owner!="":pair.Held,
                pagePassed=PagePassed,doubleTurn=leaves?.DoubleTurn??false,pageRetry=leaves!=null&&edgeRetry,
                pageSteps=PageTicks,upperCaught=leaves?.UpperCaught??0,lowerCaught=leaves?.LowerCaught??0,
                pagePins=leaves?.Pins??0,extraProbes=leaves?.Retries??0,
                shaftPassed=sequence.Gauge.Passed,buttonPassed=apertureCloth?.Passed??false,
                foldPassed=fold!=null&&!fold.Stopped&&fold.Steps==160&&fold.Released&&fold.Overlap>.5&&fold.Stretch<=.10&&fold.Peak<=.003,
                sequenceReason=Page==3&&chain>0?sequence.Reason:"",stableRelease=sequence.StableRelease,
                tactileEnabled=current!=null&&chain>0&&sequence.Tactile,
                solver=leaves!=null?"PagePair":apertureCloth!=null?"ButtonCloth":fold!=null?"FoldDynamics":current!=null?"ContactBody":Page==3?"Pinch3":"",
                buttonSteps=ButtonSteps,strain=apertureCloth?.Strain??0,travelMm=(apertureCloth?.Travel??0)*1000,
                buttonReason=apertureCloth?.Reason??"",socket=full&&chain==2?sequence.Gauge.Sensor:"",
                depthMm=sequence.Gauge.Depth*1000,tipOffsetMm=sequence.Gauge.Radial*1000,tiltDegrees=sequence.Gauge.Tilt,
                foldSteps=FoldTicks,foldSize=fold?.Size??0,coverageXZ=fold?.Overlap??0,coverage3D=fold?.SpatialOverlap??0,
                stretch=fold?.Stretch??0,peakDepthMm=(leaves?.Peak??fold?.Peak??apertureCloth?.Peak??0)*1000,
                contactPhase=current?.Phase??"",contactReason=current?.Reason??"",nodes=current?.Count??0,
                bodySteps=current?.Steps??0,forceResidual=current?.Residual??0,marginN=current?.Margin??0,rollDeg=current?.Angle??0,
                stage=leaves!=null?PageStage:fold!=null?(fold.Stopped?"abort":fold.Steps==160?"settled":fold.Released?"released":"fold"):Page==3&&chain>0?sequence.Stage:current!=null?current.Phase:Page==5?"reach":fixture.Stage,
                slipMm=(FullGrip?spatial.Slip:pair.Slip)*1000,
                freeMm=1000*sequence.FreeTravel,reliefMm=1000*sequence.PeakRelief,recoveries=sequence.Recoveries,joule=reach!=null?reach.Positive:Page==3&&chain>0?sequence.Work:exo.Positive,
                reachMode=reach==null?"":reach.Mode.ToString(),reachReason=reach?.Reason??"",
                wristMm=reach?.ErrorMm??0,axisMm=reach?.AxisMm??0,peakNm=reach?.Peak??0,aidMs=reach?.ActiveMs??0,
                source=Page==0&&local?"local replay":Page==3&&chain>0?(source==1?"optical grip / scripted pads":"desktop grip / scripted pads"):
                    leaves!=null?"scripted pages 106010":fold!=null?"scripted fold":source==1?"optical 26":"desktop"};
            if(fingerRun!=null){
                record.source="desktop / simulated right hand";record.solver="FingerPilot";
                record.fingerPolicy=fingerRun.Policy.ToString();record.fingerHint=fingerRun.Hint;
                record.fingerPassed=fingerRun.Passed;record.indexLoss=dropIndex;
                record.extraFinger=fingerRun.Support;record.fingerPeakDeg=fingerRun.Peak;
                record.fingerAidDeg=fingerRun.Cost;record.wristRollDeg=fingerRun.Wrist;
            }
            if(pilot!=null){
                var g=pilot.Gauge;
                record.source="desktop / simulated tip servo";record.solver="ToolPilot";
                record.stage=pilot.Stage;record.socket=g.Sensor;record.pilotPassed=pilot.Passed;
                record.pilotPolicy=pilot.Policy.ToString();record.pilotTool=pilot.Driver?"driver":"key";
                record.pilotReason=pilot.Reason;record.pilotSteps=pilot.Steps;record.pilotRetries=pilot.Retries;
                record.initialOffsetMm=startMm;record.mirror=mirror;record.reverse=reverse;record.drag=drag;
                record.contact=contact;record.profile=correctProfile;record.held=grip&&!Stopped;
                record.correctionMm=1000*pilot.Cost;record.correctionDeg=pilot.Angular;
                record.feedMm=g.Feed*1000;record.turnDegrees=g.Angle;record.rollDeg=pilot.Roll;
                record.intrusionMm=g.Intrusion*1000;record.tipOffsetMm=g.Radial*1000;
                record.tiltDegrees=g.Tilt;record.depthMm=g.Depth*1000;
                record.shaftPassed=!pilot.Driver&&pilot.Passed;
            }
            try{
                saved="R61-"+Session+"-"+tick+".json";
                System.IO.File.WriteAllText(System.IO.Path.Combine(Application.persistentDataPath,saved),JsonUtility.ToJson(record,true));
                Debug.Log(saved);
            }catch(Exception e){saved=e.GetType().Name;}
        }
        public void Single(){
            if(railPanel){if(railPaused)rail?.Step();return;}
            if(!pause||Stopped)return;
            pause=false;Advance();pause=true;
        }
        void Link(int l){
            link=l;chain=l==5?1:l==2||l==6?2:0;
            tool=l==3?4:0;source=0;local=false;
            ResetLab(l==1?0:l==3?1:l==4?5:3);
        }
        bool pause,grip,contact=true,move,turn,thumb=true;
        string status="";
        EmgWindow signal;
        Hinge door;
        Compression foam;
        Sheet cloth;
        int softTask,softRemainder;
        bool react,releaseL,releaseR,lowTraction;
        FoldDynamics fold;
        PagePair leaves;
        bool dualPage,edgeRetry=true;
        public int PageTicks=>leaves?.Steps??0;
        public bool PagePassed=>leaves!=null&&leaves.Passed;
        string PageStage=>leaves.Stopped?"abort":leaves.DoubleTurn?"lower page":leaves.Steps==85?
            (leaves.Passed?"turned":"missed"):leaves.Pins>0?"turn":"settle";
        public void SetPageLab(bool retry){
            dualPage=true;edgeRetry=retry;softTask=2;source=link=chain=0;ResetLab(2);
        }
        Vector3[] netPoints;
        int gridSize=FoldDynamics.N;
        public int FoldTicks=>fold?.Steps??0;
        public void SetFoldLab(){
            react=true;quality=1;material=2;softTask=1;source=link=0;ResetLab(2);
        }
        float path;
        readonly Vector3[] corners=new Vector3[Sheet.N*Sheet.N];
        readonly Vector3[] cord=new Vector3[17];
        Roll roll;
        bool twoLink;
        int height=1, reachPolicy=(int)CoupledReach.Policy.Trim;
        CoupledReach coupled;
        public void SetReach(int target,CoupledReach.Policy policy)
        {
            twoLink=true;height=target;reachPolicy=(int)policy;chain=0;
            if(link!=4)link=0;
            source=0; ResetLab(5);
        }
        public int ReachSteps => coupled?.Samples??0;
        VirtualElbow exo;VirtualElbow[] comparison;
        VirtualElbow.Mode mode=VirtualElbow.Mode.Need;
        Mesh mesh;
        GameObject surface;
        Camera view;
        Shader shader;
        readonly double[] sample=new double[8];
        readonly Vector3[] top=new Vector3[25];

        System.IO.StreamReader replay;
        Causal live;
        bool local,faultA;
        string sourceError="";
        double[] packet;
        double firstMs;
        void StartReplay(){
            replay?.Dispose();replay=null;packet=null;live=null;sourceError="";
            if(!local||Page!=0)return;
            try{
                replay=System.IO.File.OpenText(System.IO.Path.Combine(Application.persistentDataPath,"r61-local.csv"));
                live=Causal.Read(replay);
                packet=Causal.Parse(replay.ReadLine(),9);firstMs=packet[0];
            }catch(Exception e){sourceError=e.GetType().Name+" / r61-local.csv";Halt();}
        }
        void ReplayTick(){
            try{
                if(faultA){sourceError="signal loss";Halt();return;}
                if(packet==null){sourceError="end of local record";Halt();return;}
                int count=0;
                while(packet!=null && packet[0]-firstMs<=tick*10+9){
                    if(++count>256||faultA){sourceError="signal loss";Halt();return;}
                    live.Feed(packet);
                    if(live.Stopped){sourceError="gap / flat / clock";Halt();return;}
                    string line=replay.ReadLine();
                    packet=line==null?null:Causal.Parse(line,9);
                }
                if(!live.Current(firstMs+tick*10+9)){sourceError="silent replay gap";Halt();}
            }catch(Exception e){sourceError=e.GetType().Name;Halt();}
        }
        void Start()
        {
            shader=Shader.Find("Universal Render Pipeline/Lit");
            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline==null || !shader)
                shader=Shader.Find("Standard");
            view=new GameObject("R6 view").AddComponent<Camera>();
            view.transform.SetParent(transform,false);
            view.orthographic=true;view.orthographicSize=1.08f;
            view.transform.position=new Vector3(1.5f,1.35f,-3);
            view.transform.LookAt(new Vector3(-.21f,.75f,0));
            view.clearFlags=CameraClearFlags.SolidColor;view.backgroundColor=new Color(.045f,.13f,.16f);
            var lightSource=new GameObject("Lab light").AddComponent<Light>();
            lightSource.transform.SetParent(transform,false);
            lightSource.type=LightType.Directional;labKey=lightSource;
            lightSource.transform.rotation=Quaternion.Euler(44,-30,0);
            surface=new GameObject("XPBD top");
            surface.transform.SetParent(transform,false);
            mesh=new Mesh { name="R6 compression" };
            surface.AddComponent<MeshFilter>().sharedMesh=mesh;
            surface.AddComponent<MeshRenderer>().sharedMaterial=CreateMaterial(Aqua);
            handView=GetComponent<R6HandView>() ?? gameObject.AddComponent<R6HandView>();
            PrepareProps();
            ResetLab(Page);
        }
        Material CreateMaterial(Color color)
        {
            var m=new Material(shader) { color=color };materials.Add(m);return m;
        }
        public void ResetLab(int page)
        {
            CloseRail();
            Page=Mathf.Clamp(page,0,5);
            pilot?.Stop();
            pilot=Page==1&&link==0&&usePilot&&(tool==2||tool==3)?
                new ToolPilot(tool==3,(ToolPilot.Aid)pilotMode,mirror?-1:1,1,startMm*.001,.07,-26,2,3,.0002):null;
            if(pilot!=null){correctProfile=true;drag=reverse=false;}
            fixture=new Fixture((Fixture.Tool)tool,.018);signal=new EmgWindow();door=new Hinge();foam=new Compression();
            cloth=softTask==0?null:new Sheet((Sheet.Kind)(softTask-1));
            if(cloth!=null)cloth.Substeps=2<<quality;
            fold=Page==2&&softTask==1&&react?new FoldDynamics(2<<quality,gridSize):null;
            if(fold!=null&&(netPoints==null||netPoints.Length!=fold.Points.Length))
                netPoints=new Vector3[fold.Points.Length];
            leaves=Page==2&&softTask==2&&dualPage?PagePair.EdgeCase(edgeRetry):null;
            releaseL=releaseR=lowTraction=false;
            softRemainder=0;path=0;
            coupled=twoLink && Page==5?new CoupledReach((CoupledReach.Policy)reachPolicy,height):null;
            var approach=twoLink && Page==3 && chain>0?new CoupledReach(aid?CoupledReach.Policy.Trim:CoupledReach.Policy.None):null;
            padY=0;sequence=new KeySequence(approach,full&&chain>0){Tactile=tactile};
            spatial=sequence.Contact??new ContactBody(cup?"cup":"key",cup?.21:.074,cup?.033:.024,
                friction==1?.18:friction==2?.04:.52,left&&source==1,reserve:true);
            fingerRun?.Stop();
            fingerRun=FullGrip&&source==0&&link==0&&!cup&&rollStudy?
                new FingerPilot((FingerPilot.Aid)fingerPolicy,-40):null;
            if(fingerRun!=null)spatial=fingerRun.Body;
            Array.Clear(fingers,0,26);padAngle=padX=padZ=0;pair=chain>0?sequence.Body:new Pinch3(cup);roll=new Roll(-60);exo=new VirtualElbow();
            comparison=new[]{new VirtualElbow(),new VirtualElbow(),new VirtualElbow()};
            Stopped=pause=grip=turn=move=false;thumb=contact=true;
            clock=new LabClock();ring=new Eyelet();apertureCloth=link==3&&Page==1&&meshHole?new ButtonCloth():null;input=flexion=0;measuredReady=false;missed=0;stamp=-1;requireFresh=true;trackingOrigin=null;saved="";tick=0;status="";faultA=false;StartReplay();
        }
        public void Halt()
        {
            rail?.Stop();
            clock.Stop();live?.Stop();replay?.Dispose();replay=null;Stopped=true;move=turn=grip=false;
            pilot?.Stop();fingerRun?.Stop();leaves?.Stop();
            coupled?.Stop();spatial?.Stop();sequence?.Stop("cancel");fixture?.Stop();pair?.Stop();cloth?.Stop();fold?.Stop();apertureCloth?.Stop();signal?.Stop();door?.Move(false,false,false,0,0);foam?.Step(0,0,false);
            exo?.Step(0,0,mode,false);roll?.Step(0,0,false,.01f);
        }
        void OnApplicationFocus(bool focus) { if (!focus) Halt(); }
        void OnApplicationPause(bool suspended){if(suspended&&railPanel)Halt();}
        void OnDisable() { Halt();CloseRail(); }
        void OnDestroy()
        {
            CloseRail();
            if(baked)Destroy(baked);
            if(mesh) Destroy(mesh);
            foreach(var item in labMeshes)if(item)Destroy(item);
            seatedView?.Dispose();
            foreach(var mat in materials) if(mat) Destroy(mat);
        }
        public void Advance()
        {
            if(Stopped || pause) return;
            if(source==1&&(Page==3||Page==4)&&!ValidFrame()){sourceError="Optical 26 invalid / stale";Halt();return;}
            if(source==1&&(Page==3||Page==4)&&!measuredReady)return;
            if(link==4&&!chestAvailable){sourceError="degraded: no chest measurement";Halt();return;}
            switch(Page)
            {
                case 0:
                    if(local){ReplayTick();break;}
                    if(faultA){Halt();return;}
                    for(int j=0;j<10;j++)
                    {
                        int ms=tick*10+j;
                        for(int c=0;c<8;c++) sample[c]=Math.Sin((.22+.015*c)*ms)*(grip ? .00011 : .000014);
                        if(!signal.Feed(ms,sample)) { Halt();return; }
                    }
                    break;
                case 1:
                    if(pilot!=null){
                        if(pilot.End){pause=true;break;}
                        if(pilot.Steps>0&&!grip){sourceError="grip lost";pilot.Stop("grip");Halt();return;}
                        if(move&&grip&&(tick&1)==1){
                            pilot.Step(true,correctProfile,contact,reverse,drag);
                            if(pilot.End)pause=true;
                        }
                        break;
                    }
                    if(tool!=0)fixture.Step(contact,grip,move,turn,center,correctProfile,thumb);
                    else door.Move(true,contact,grip,turn ? .8f : 0,move ? .003f : 0);
                    if(apertureCloth!=null){
                        for(int i=0;i<2;i++)apertureCloth.Step(fixture.Cuts==1,thumb,move,.012*input,respond);
                        if(apertureCloth.Done)pause=true;
                    }else if(link==3)ring.Tick(fixture.Cuts==1,thumb,move,.012*input);
                    break;
                case 2:
                    if(softTask==0)foam.Step(input*.025,new[]{.00002,.0002,.002}[material],true);
                    else if((softRemainder+=60)>=100)
                    {
                        softRemainder-=100;
                        if(leaves!=null){
                            leaves.Step();
                            if(leaves.Stopped)Halt();
                            else if(leaves.Steps==85)pause=true;
                            break;
                        }
                        if(fold!=null){
                            if(fold.Steps>=160){pause=true;break;}
                            bool hold=fold.Steps<100;
                            fold.Step(Math.Min(1,fold.Steps/90.0),hold&&!releaseL,hold&&!releaseR,material,lowTraction?.04:.55);
                            if(fold.Stopped)Halt();
                            else if(fold.Steps==160)pause=true;
                            break;
                        }
                        path=Mathf.MoveTowards(path,input,1f/48);
                        if(!cloth.Step(path,grip,material))Halt();
                    }
                    break;
                case 3:
                    if(chain>0){
                        sequence.Tick(grip,thumb,boost,center,aid,chain==1);
                        padY=sequence.Y;
                        if(sequence.End)pause=true;
                        break;
                    }
                    if(FullGrip){
                        if(fingerRun!=null){
                            if(fingerRun.End){pause=true;break;}
                            if(!grip&&spatial.Steps>0){sourceError="grip lost";fingerRun.Stop("grip");Halt();return;}
                            if(grip&&move&&(tick&1)==1){
                                int k=spatial.Steps;
                                fingerRun.Step(k>=15&&k<45?.9:0,0,dropIndex&&k>=46&&k<53);
                                Array.Copy(fingerRun.Pads,fingers,26);
                                if(spatial.Stopped){sourceError=spatial.Reason;Halt();return;}
                                if(fingerRun.End)pause=true;
                            }
                            break;
                        }
                        if((tick&1)==0)break;
                        if(source==0){
                            padY=Mathf.MoveTowards((float)padY,input*.13f,.0024f);
                            padX=Mathf.MoveTowards((float)padX,move?.07f:0,.002f);
                            padZ=Mathf.MoveTowards((float)padZ,move?.025f:0,.001f);
                            if(turn)padAngle+=.024;
                            spatial.Pads(fingers,new DPoint(padX,padY+spatial.Rest,padZ),padAngle,thumb,grip,gripMode+2);
                        }
                        bool isLeft=left&&source==1;
                        spatial.Tick(isLeft?null:fingers,isLeft?fingers:null,intent:grip,adapt:boost);
                        if(spatial.Stopped){sourceError=spatial.Reason;Halt();}
                        break;
                    }
                    double next=Mathf.MoveTowards((float)padY,input*.13f,.0012f);
                    pair.Mu=slick?.04:.52;
                    pair.Tick(.01,grip,thumb,0,padY,0,0,(next-padY)*100,0,turn?1.2:0,boost);
                    padY=next;
                    break;
                case 4: flexion=Mathf.MoveTowards(flexion,input,.018f);break;
                case 5:
                    if(coupled!=null){
                        if(coupled.Samples>=301){pause=true;return;}
                        coupled.Step();
                        if(coupled.Stopped){sourceError=coupled.Reason;Halt();return;}
                        if(coupled.Samples==301)pause=true;
                        break;
                    }
                    double goal=Math.PI/9+input*1.45;
                    exo.Step(goal,.88*3*(goal-Math.PI/9),mode,true);
                    for(int i=0;i<3;i++)comparison[i].Step(goal,.88*3*(goal-Math.PI/9),(VirtualElbow.Mode)i,true);
                    if(exo.Stopped) Halt();
                    break;
            }
            if(pair.Stopped&&Page==3&&chain==0){sourceError="invalid contact";Halt();}
            if(Stopped)return;
            if(link==1)door.Move(true,contact,local?live!=null&&live.ConfirmedFist:signal.Closure>=.5,turn?.8f:0,move?.003f:0);
            tick++;
        }
        void Update()
        {
            PlaceView();
            labKey.intensity=Page==0 ? .76f : (Page>=4 ? 1.05f : 1.45f);
            if(Page!=0 || railPanel)handView.Hide();
            if(Page<4 || railPanel)seatedView?.Hide();
            if(railPanel){UpdateRail();return;}
            if(Input.GetKeyDown(KeyCode.Escape))Halt();
            else if(Input.GetKeyDown(KeyCode.R))ResetLab(Page);
            else if(!Stopped){
                if(Input.GetKeyDown(KeyCode.Space)&&source==0)grip=!grip;
                if(Input.GetKeyDown(KeyCode.P))pause=!pause;
                if(Input.GetKeyDown(KeyCode.Period))Single();
                if(Input.GetKeyDown(KeyCode.E))Export();
                if(!pause)clock.Pump(Time.unscaledDeltaTime,Advance);
                if(clock.Stopped&&!Stopped){sourceError="simulation backlog";Halt();}
            }
            used=0;
            surface.SetActive(Page==2 && softTask!=3 && leaves==null);
            if(Page==0){
                Hand();
                if(link==1){
                    string activation=local?"local decision "+(live==null?0:live.Decision)+" / confirmed "+(live!=null&&live.ConfirmedFist):"synth "+signal.Closure.ToString("F2");
                    Door();status+=" / "+activation;
                }
            }
            else if(Page==1) Door();
            else if(Page==2) Sponge();
            else if(Page==3) Key();
            else Body();
            for(int i=used;i<shapes.Count;i++)shapes[i].gameObject.SetActive(false);
        }
        void Box(Vector3 p,Vector3 size,Color color,Quaternion rotation)
            =>Shape(p,size,color,rotation,null);

        void Shape(Vector3 p,Vector3 size,Color color,Quaternion rotation,Mesh geometry)
        {
            if (used==shapes.Count)
            {
                var g=GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.transform.SetParent(transform,false);
                if(!cubeMesh)cubeMesh=g.GetComponent<MeshFilter>().sharedMesh;
                var proxy=g.GetComponent<Collider>();
                proxy.enabled=false;
                Destroy(proxy);
                g.GetComponent<Renderer>().sharedMaterial=CreateMaterial(color);
                shapes.Add(g.transform);
            }
            Transform t=shapes[used++];
            var filter=t.GetComponent<MeshFilter>();
            Mesh selected=geometry?geometry:cubeMesh;
            if(filter.sharedMesh!=selected)filter.sharedMesh=selected;
            t.gameObject.SetActive(true);t.SetPositionAndRotation(p,rotation);t.localScale=size;
            t.GetComponent<Renderer>().sharedMaterial.color=color;
        }
        void Bar(Vector3 a,Vector3 b,float width,Color c)
        {
            Box((a+b)*.5f,new Vector3(width,width,(b-a).magnitude),c,Quaternion.FromToRotation(Vector3.forward,b-a));
        }
        void Hand()
        {
            float curl=local?(live!=null&&live.Decision==2?1:0):(float)signal.Closure;
            handView.Show(curl,link==1 ? .30f : 0f);
            for(int i=0;i<8;i++)
            {
                float value=local?(live==null?0:Mathf.Min(.5f,(float)live.Features[i]*10)):(float)signal.Rms[i]*4800;
                Box(new Vector3((link==1 ? .78f : .48f)+i*.068f,.46f+.5f*value,0),new Vector3(.04f,.01f+value,.04f),Gold,Quaternion.identity);
            }
            if(local){status=live==null?sourceError:"Local replay  class "+live.Prediction+" accepted "+live.Decision+" p "+live.Confidence.ToString("F2")+"  ms "+live.Last;return;}
            status="Synthetic 8ch RMS  |  closure "+curl.ToString("F2");
        }
        Fixture fixture;
        int tool, quality;
        bool center,correctProfile=true;
        ToolPilot pilot;
        bool usePilot,mirror,reverse,drag;
        int pilotMode=2,startMm=18;
        public int PilotSteps=>pilot?.Steps??0;
        public bool PilotPassed=>pilot!=null&&pilot.Passed;
        public void SetToolLab(bool driver,bool mirrored,ToolPilot.Aid policy){
            usePilot=true;tool=driver?3:2;mirror=mirrored;pilotMode=(int)policy;
            link=source=chain=0;startMm=18;ResetLab(1);
        }
        public void DriveTool(bool enable,bool held){
            if(pilot==null||Stopped||pilot.End)return;
            move=enable;grip=held;
            if(!grip&&pilot.Steps>0){sourceError="grip lost";pilot.Stop("grip");Halt();}
        }
        void DrawTool(){
            var g=pilot.Gauge;
            var port=new Vector3(.38f,.74f,.13f);
            var tip=port+8*V3(pilot.Tip-pilot.Origin);
            var hand=port+8*V3(pilot.Center-pilot.Origin);
            var socket=Quaternion.LookRotation(V3(pilot.Axis),V3(pilot.Up));
            float hole=pilot.Driver?.032f:.04f;
            for(int i=0;i<4;i++){
                var turn=socket*Quaternion.Euler(0,0,90*i);
                Box(port+turn*new Vector3(0,hole+.04f,.07f),new Vector3(2*hole+.08f,.08f,.14f),Slate,turn);
            }
            Bar(hand,tip,.027f,g.Engaged?Aqua:White);
            Bar(hand-V3(pilot.X)*.11f,hand+V3(pilot.X)*.11f,.046f,Gold);
            Box(tip,Vector3.one*.032f,g.Sensor=="blocked"?Gold:Aqua,Quaternion.identity);
            if(pilot.Hint.Length>1e-7)Bar(tip,tip+8*V3(pilot.WorldHint),.014f,Gold);
            status=pilot.Stage+" / "+g.Sensor+"  "+g.Angle.ToString("F1")+" deg  "+
                (pilot.Passed?"PASS":pilot.Reason);
        }
        void ToolControls(){
            int policy=GUILayout.Toolbar(pilotMode,new[]{"Axial only","Hint","Bounded"});
            bool mirrored=GUILayout.Toggle(mirror,"Left / mirrored");
            int offset=Mathf.RoundToInt(GUILayout.HorizontalSlider(startMm,-24,24));
            if(offset!=startMm||mirrored!=mirror||policy!=pilotMode){
                startMm=offset;mirror=mirrored;pilotMode=policy;ResetLab(Page);
            }
            GUILayout.Label("Start "+startMm+" mm  |  depth "+(pilot.Gauge.Depth*1000).ToString("F2")
                +" mm  |  feed "+(pilot.Gauge.Feed*1000).ToString("F2")+" mm  |  retries "+pilot.Retries);
            GUILayout.BeginHorizontal();
            bool held=GUILayout.Toggle(grip,"Grip");
            bool enable=GUILayout.Toggle(move,"Advance");
            contact=GUILayout.Toggle(contact,"Contact");
            correctProfile=GUILayout.Toggle(correctProfile,"Profile");
            reverse=GUILayout.Toggle(reverse,"Reverse");drag=GUILayout.Toggle(drag,"Drag");
            GUILayout.EndHorizontal();
            DriveTool(enable,held);
            GUILayout.Label("Simulated pivot  |  "+pilot.Steps+" / 180  |  aid "+
                (pilot.Cost*1000).ToString("F2")+" mm  "+pilot.Angular.ToString("F1")+" deg");
        }
        void Door()
        {
            if(pilot!=null){DrawTool();return;}
            if(tool!=0){
                Vector3 tip=new Vector3((float)fixture.Offset*8,.7f+(float)fixture.Progress, (float)fixture.Depth*8);
                var r=Quaternion.Euler(0,0,(float)fixture.Angle);
                Box(new Vector3(0,.7f,.25f),new Vector3(.45f,.32f,.035f),Slate,Quaternion.identity);
                Box(tip,new Vector3(.31f,.08f,.08f),Gold,r);
                Bar(tip,tip+Vector3.back*.4f,.04f,Aqua);
                if(link==3){
                    var ctr=new Vector3(0,1.18f,0);
                    if(apertureCloth!=null){
                        var c=apertureCloth;
                        for(int i=0;i<120;i++){
                            var a=ctr+9*V3(c.Points[i]);
                            Bar(a,ctr+9*V3(c.Points[i/24*24+(i+1)%24]),.006f,i<24?Gold:White);
                            if(i>=24&&i%3==0)Bar(a,ctr+9*V3(c.Points[i-24]),.005f,Slate);
                        }
                        Box(ctr+9*V3(c.Center),Vector3.one*.18f,Aqua,Quaternion.identity);
                        status="Cut "+fixture.Cuts+"  cloth "+c.Steps+"/49 "+(c.Passed?"through":c.Reason)+
                            "  strain "+c.Strain.ToString("P1")+"  peak mm "+(1000*c.Peak).ToString("F2");
                        return;
                    }
                    for(int i=0;i<24;i++)Box(ctr+Quaternion.Euler(0,0,15*i)*Vector3.right*(float)ring.Radius*9,Vector3.one*.025f,White,Quaternion.identity);
                    Box(ctr+new Vector3(.108f*input,0,(float)ring.Z*9),Vector3.one*.11f,Aqua,Quaternion.identity);
                    status="Eyelet proxy  cut "+fixture.Cuts+" / "+(ring.Crossed?"through":ring.Blocked?"blocked":ring.AtPlane?"clear far lip":"ready");return;
                }
                status=fixture.Stage+"   retries "+fixture.Retries+"  offset mm "+(fixture.Offset*1000).ToString("F1")+"  angle "+fixture.Angle+"   "+(fixture.Done?"done":"");
                return;
            }
            Vector3 axis=new Vector3(link==1 ? -1.19f : -.42f,.8f,0);
            Quaternion rot=Quaternion.Euler(0,door.Angle,0);
            DoorView(axis,rot,axis+rot*new Vector3(.77f,0,-.12f));
            status=(door.Unlocked?"Unlocked":"Locked")+"  lever "+door.Lever.ToString("F1")+"  door "+door.Angle.ToString("F1");
        }
        void Fabric()
        {
            if(leaves!=null){
                var hinge=new Vector3(0,.58f,-.22f);
                for(int layer=0;layer<2;layer++){
                    var nodes=layer==0?leaves.Upper:leaves.Lower;
                    var tint=layer==0?Aqua:Gold;
                    for(int j=0;j<nodes.Length;j++){
                        var node=hinge+4.5f*V3(nodes[j]);
                        if(j%PagePair.N>0)Bar(node,hinge+4.5f*V3(nodes[j-1]),.009f,tint);
                        if(j>=PagePair.N)Bar(node,hinge+4.5f*V3(nodes[j-PagePair.N]),.009f,tint);
                        Box(node,Vector3.one*.014f,tint,Quaternion.identity);
                    }
                }
                status="Pages "+PageTicks+"/85   "+PageStage+"   upper / lower "+leaves.UpperCaught+
                    " / "+leaves.LowerCaught+"   probes +"+leaves.Retries+"   peak mm "+(1000*leaves.Peak).ToString("F2");
                return;
            }
            if(fold!=null){
                var offset=new Vector3(-.45f,.58f,-.22f);
                for(int i=0;i<netPoints.Length;i++)netPoints[i]=offset+4.5f*V3(fold.Points[i]);
                Surface.UpdateMesh(mesh,netPoints,fold.Size);
                foreach(var pad in fold.Pads){
                    var q=offset+4.5f*V3(pad.Center);
                    Box(q,Vector3.one*.045f,pad.Closed?Gold:Slate,Quaternion.identity);
                    if(pad.Force.Length>1e-4)Bar(q,q+V3(pad.Force),.012f,Aqua);
                }
                status="Jaw fold "+fold.Steps+"/160   XZ "+fold.Overlap.ToString("P0")+
                    "   3D "+fold.SpatialOverlap.ToString("P0")+"  stretch "+fold.Stretch.ToString("P1")+
                    "  peak mm "+(1000*fold.Peak).ToString("F2");
                return;
            }
            var pts=softTask==3?cord:corners;
            float scale=softTask==3?3.8f:4.5f;
            var origin=new Vector3(softTask==1?-.45f:0,.58f,-.22f);
            for(int i=0;i<pts.Length;i++)
            {
                var q=cloth.Points[i];
                pts[i]=origin+scale*new Vector3(q.X,q.Y,q.Z);
                if(i>0 && (softTask==3 || i%Sheet.N!=0))Bar(pts[i-1],pts[i],softTask==3?.024f:.011f,Aqua);
                if(i>=Sheet.N && softTask!=3)Bar(pts[i-Sheet.N],pts[i],.012f,White);
                Box(pts[i],Vector3.one*.032f,Gold,Quaternion.identity);
            }
            if(softTask==3)
                Bar(origin,origin+Vector3.up*.49f,.072f*scale,Slate);
            else Surface.UpdateMesh(mesh,corners,Sheet.N);
            status="One-way XPBD  |  "+cloth.Task+"   "+(cloth.Held?"Pinched":"Free")+
                (softTask==3?"   length error "+cloth.LengthError().ToString("P1"):"");
        }
        void Sponge()
        {
            if(softTask!=0){Fabric();return;}
            for(int i=0;i<25;i++)
            {
                float y=(float)foam.Y[i]*9;
                var p=new Vector3((i/5-2)*.24f,.37f+y,(i%5-2)*.24f);
                top[i]=p;
                Box(p-Vector3.up*(y*.5f+.006f),new Vector3(.227f,y,.227f),Slate,Quaternion.identity);
            }
            Surface.UpdateMesh(mesh,top,5);
            CompressionView(top[12]);
            status="One-way XPBD columns  |  depth mm "+((.06-foam.Y[12])*1000).ToString("F2");
        }
        KeySequence sequence; int chain; bool aid=true;
        Pinch3 pair;
        ContactBody spatial;
        readonly DPoint[] fingers=new DPoint[26];
        Vector3 jointOrigin;
        double padAngle,padX,padZ;
        int gripMode=1,friction;
        FingerPilot fingerRun;
        int fingerPolicy=2;
        bool dropIndex,rollStudy;
        public bool FingerPassed=>fingerRun!=null&&fingerRun.Passed;
        public void SetRollLab(FingerPilot.Aid policy,bool loss){
            rollStudy=full=true;cup=false;source=link=chain=0;
            fingerPolicy=(int)policy;dropIndex=loss;ResetLab(3);
        }
        public void DriveRoll(bool enable,bool held){
            if(fingerRun==null||Stopped||fingerRun.End)return;
            move=enable;grip=held;
            if(!grip&&spatial.Steps>0){sourceError="grip lost";fingerRun.Stop("grip");Halt();}
        }
        void RollControls(){
            int policy=GUILayout.Toolbar(fingerPolicy,new[]{"Manual","Hint","Plan","Guard"});
            bool loss=GUILayout.Toggle(dropIndex,"Index absent for 7 steps");
            if(policy!=fingerPolicy||loss!=dropIndex)SetRollLab((FingerPilot.Aid)policy,loss);
            GUILayout.BeginHorizontal();
            bool held=GUILayout.Toggle(grip,"Close");
            bool enable=GUILayout.Toggle(move,"Run");
            GUILayout.EndHorizontal();
            DriveRoll(enable,held);
            GUILayout.Label("Simulated right  |  "+spatial.Steps+"/94  |  roll "+spatial.Angle.ToString("F2")+
                " deg  |  "+fingerRun.Hint+"  |  aid "+fingerRun.Cost.ToString("F1")+"/50 deg"+
                (fingerRun.End?(fingerRun.Passed?"  PASS":"  incomplete"):""));
        }
        bool full;
        bool FullGrip=>full&&Page==3&&chain==0;
        public int BodySteps=>spatial?.Steps??0;
        public void SetContactLab(bool useCup){
            rollStudy=false;full=true;cup=useCup;source=link=chain=0;ResetLab(3);
        }
        static Vector3 V3(DPoint p)=>new Vector3((float)p.X,(float)p.Y,(float)p.Z);
        void DrawContact(){
            var shift=new Vector3(0,.45f-(float)spatial.Rest*5,0);
            var p=shift+5*V3(spatial.Position);
            var rot=Quaternion.LookRotation(V3(spatial.Z),V3(spatial.Y));
            if(cup&&chain==0)CupView(p,rot);
            else KeyView(p,rot,true);
            if(chain>0){
                if(chain==2)Box(new Vector3((float)(.07-sequence.Offset)*5,.85f,.45f),new Vector3(.16f,.12f,.05f),Slate,Quaternion.identity);
                if(spatial.Steps>0)for(int i=4;i<=14;i+=5)
                    if(i!=4||thumb)Box(shift+5*V3(sequence.Pad(i)),Vector3.one*.055f,White,Quaternion.identity);
            }else if(source==1&&measuredReady||source==0&&spatial.Steps>0){
                for(int i=0;i<26;i++){
                    int count=fingerRun!=null?(fingerRun.Support?4:3):gripMode+2;
                    if(source==0&&(i%5!=4||i/5>=count||(fingerRun==null&&!thumb&&i==4)))continue;
                    Box(shift+5*V3(fingers[i]),Vector3.one*.055f,Slate,Quaternion.identity);
                }
            }
            for(int i=0;i<spatial.Count;i++){
                var c=spatial.Graph[i];var at=p+5*V3(c.Arm);
                Box(at,Vector3.one*.032f,Aqua,Quaternion.identity);
                if(c.Force.Length>.001)Bar(at,at+.014f*V3(c.Force),.01f,Aqua);
            }
            status=(source==1&&!measuredReady?"Waiting for optical input":spatial.Phase+" "+spatial.Owner)+
                "  nodes "+spatial.Count+"  residual N "+spatial.Residual.ToString("F3")+
                "  margin N "+spatial.Margin.ToString("F3")+"  slip mm "+(1000*spatial.Slip).ToString("F2");
        }
        double padY;
        bool cup,slick,boost;
        void Key()
        {
            if(full){
                DrawContact();
                if(chain>0)status=sequence.Stage+" "+sequence.Reason+" "+spatial.Phase+" slip mm "+
                    (1000*pair.Slip).ToString("F2")+" retry "+sequence.Recoveries+" J "+sequence.Work.ToString("F2")+
                    (chain==1?"":"  "+sequence.Gauge.Sensor+" depth mm "+(1000*sequence.Gauge.Depth).ToString("F1")+" angle "+sequence.Gauge.Angle.ToString("F1"));
                return;
            }
            Vector3 pos=new Vector3((float)pair.X*5,.45f+5*(float)pair.Y,5*(float)pair.Z);
            Quaternion spin=Quaternion.Euler(0,0,(float)pair.Rad*Mathf.Rad2Deg);
            if(pair.Cup) CupView(pos,spin);
            else KeyView(pos,spin,false);
            for(int s=-1;s<=1;s+=2)
                Shape(new Vector3((float)(pair.Radius*5+(grip?.04:.18))*s,.45f+(float)padY*5,0),
                    new Vector3(.08f,.12f,.10f),s==1||thumb?Aqua:Slate,Quaternion.identity,buttonMesh);
            if(chain>0){
                Box(new Vector3(.29f,.85f,.23f),new Vector3(.16f,.12f,.05f),Slate,Quaternion.identity);
                status=sequence.Stage+"  "+sequence.Reason+"  retries "+sequence.Retries+"  J "+sequence.Work.ToString("F2")+(sequence.Reach==null?"":"  wrist mm "+sequence.Reach.ErrorMm.ToString("F1"));
                return;
            }
            status=(pair.Held?"Hold":pair.Y>0?"Slip / fall":"Table")+"   residual N "+pair.Residual.ToString("F2")+"  slip mm "+(1000*pair.Slip).ToString("F1");
        }
        void PlanarKey()
        {
            Vector3 p=new Vector3(0,.84f,0);
            Quaternion q=Quaternion.Euler(0,0,roll.PalmDegrees);
            Bar(p-q*Vector3.right*.36f,p+q*Vector3.right*.52f,.10f,Gold);
            Box(p-q*Vector3.right*.37f,new Vector3(.27f,.3f,.08f),Gold,q);
            Bar(p+q*Vector3.right*.46f,p+q*new Vector3(.46f,-.16f,0),.09f,Gold);
            for(int i=-1;i<=1;i+=2) Box(p+new Vector3(0,0,.12f*i),new Vector3(.2f,.22f,.1f),i==1||thumb?Aqua:Slate,Quaternion.identity);
            status="Palm angle "+roll.PalmDegrees.ToString("F1")+" deg   "+(Mathf.Abs(roll.PalmDegrees)<=5 && !roll.Dropped?"Aligned":"Adjust");
        }
        public SkinnedMeshRenderer wristMesh;
        public Transform measuredWrist;
        public Collider wristProxy;
        bool measured=true,bones=true,skinLayer=true,collision=true;
        void Wrist(Vector3 target, Vector3 w)
        {
            if(measured)Box(measuredWrist?measuredWrist.position:target,Vector3.one*.04f,Gold,Quaternion.identity);
            if(collision)
            {
                Bounds b=wristProxy?wristProxy.bounds:new Bounds(w,Vector3.one*.075f);
                for(int axis=0;axis<3;axis++){
                    Vector3 dir=Vector3.zero;dir[axis]=b.extents[axis];
                    Bar(b.center-dir,b.center+dir,.005f,Aqua);
                }
            }
            if(!wristMesh || !wristMesh.sharedMesh){status+=" | wrist surface probe unavailable";return;}
            var mesh=wristMesh.sharedMesh;
            if(!mesh.isReadable){status+=" | skin unreadable";return;}
            if(bones){
                foreach(var bind in mesh.bindposes)
                    Box(wristMesh.transform.TransformPoint(bind.inverse.MultiplyPoint3x4(Vector3.zero)),Vector3.one*.005f,Slate,Quaternion.identity);
            }
            Vector3 size=wristMesh.transform.lossyScale;
            status+=" | scale "+size.ToString("F3");
            if(!skinLayer)return;
            if(!baked)baked=new Mesh();
            wristMesh.BakeMesh(baked);
            var points=baked.vertices;
            for(int i=0;i<points.Length;i+=Math.Max(1,points.Length/80))
                Box(wristMesh.transform.TransformPoint(points[i]),Vector3.one*.003f,White,Quaternion.identity);
        }
        Mesh baked;
        void Body()
        {
            Vector3 head=new Vector3(0,1.19f,-.08f*flexion);
            Vector3 hip=new Vector3(0,.53f,0);
            if(Page==4&&level==0)hip=head-Vector3.up*.66f;
            Vector3 neck=Page==4?Vector3.Lerp(hip,head,.76f):hip+Vector3.up*.5f;
            if(Page==4&&level>0&&measured)Box(hip,Vector3.one*.045f,Gold,Quaternion.identity);
            R6SeatedView.Limb negativeLeg=default,positiveLeg=default;
            Box(hip-Vector3.up*.09f,new Vector3(.5f,.05f,.5f),Slate,Quaternion.identity);
            for(int i=-1;i<=1;i+=2)
            {
                var h=hip+Vector3.right*(i*.095f);
                Vector3 knee,ankle;
                Vector3 foot=h+new Vector3(0,-.43f,-.42f);
                if(Page==4&&level==2)foot+=new Vector3(.03f*i*flexion,0,-.09f*flexion);
                Arm.Solve(h,foot,Vector3.back,.42f,.43f,out knee,out ankle);
                if(Page==4&&level==2&&measured)Box(ankle,Vector3.one*.09f,Gold,Quaternion.identity);
                var leg=new R6SeatedView.Limb(h,knee,ankle);
                if(i<0)negativeLeg=leg;else positiveLeg=leg;
            }
            float sign=Page==4&&source==1&&left?-1:1;
            var shoulder=neck+Vector3.right*(sign*.19f);
            var other=neck-Vector3.right*(sign*.19f);
            var restTarget=hip-Vector3.right*(sign*.25f)-Vector3.forward*.16f;
            Vector3 otherElbow,otherWrist;
            Arm.Solve(other,restTarget,new Vector3(-sign,-1,0),.3f,.26f,out otherElbow,out otherWrist);
            if(Page==4&&measured)Box(restTarget,Vector3.one*.045f,Gold,Quaternion.identity);
            Vector3 e,w;
            if(Page==4)
            {
                Vector3 target=shoulder+new Vector3(sign*.05f,-.28f,-.25f-.4f*flexion);
                if(source==1&&measuredReady)target=shoulder+new Vector3(sign*.05f,-.28f,-.25f)+measuredWristPosition-origin;
                bool ok=Arm.Solve(shoulder,target,new Vector3(sign,-1,0),.3f,.26f,out e,out w);

                status=(ok?"Estimated":"Unreachable")+"  residual mm "+(1000*Vector3.Distance(w,target)).ToString("F1");
                Wrist(target,w);
                if(!skinLayer){seatedView?.Hide();return;}
            }
            else if(coupled!=null)
            {
                var upper=Quaternion.Euler((float)coupled.Shoulder*Mathf.Rad2Deg,0,0);
                var fore=Quaternion.Euler((float)(coupled.Shoulder+coupled.Elbow)*Mathf.Rad2Deg,0,0);
                e=shoulder+upper*Vector3.down*(float)coupled.Upper;
                w=e+fore*Vector3.down*(float)coupled.Fore;
                var off=Vector3.right*.075f;
                Bar(shoulder+off,e+off,.04f,Aqua);Bar(e+off,w+off,.04f,Aqua);
                Bar(e-off,e+off,.045f,Gold);
                status="2 joint "+coupled.Mode+"  wrist "+coupled.ErrorMm.ToString("F1")+" mm  W+ "+
                    coupled.Positive.ToString("F3")+" J  "+coupled.ActiveMs+" ms"+
                    (coupled.Samples<301?"":coupled.Reached?"  reached":"  missed");
            }
            else
            {
                e=shoulder-Vector3.up*.30f;
                w=e+Quaternion.Euler((float)exo.Angle*Mathf.Rad2Deg,0,0)*Vector3.down*.26f;
                var off=Vector3.right*.075f;
                Bar(shoulder+off,e+off,.055f,Aqua);Bar(e+off,w+off,.055f,Aqua);
                Bar(e-off,e+off,.05f,Gold);
                Box((shoulder+e)*.5f,new Vector3(.18f,.05f,.14f),Slate,Quaternion.identity);
                Box((e+w)*.5f,new Vector3(.18f,.05f,.14f),Slate,Quaternion.Euler((float)exo.Angle*Mathf.Rad2Deg,0,0));
                for(int i=0;i<3;i++)
                    {
                        var hinge=e+Vector3.right*(.025f*i);
                        var q=Quaternion.Euler((float)comparison[i].Angle*Mathf.Rad2Deg,0,0);
                        Bar(hinge,hinge+q*Vector3.down*.26f,.013f,i==0?White:i==1?Gold:Aqua);
                    }
                    status=mode+" virtual elbow  |  aid Nm "+exo.Aid.ToString("F2")+"  W+ J "+exo.Positive.ToString("F2");
            }
            if(seatedView==null)seatedView=new R6SeatedView(transform);
            if(!seatedView.Show(hip,neck,new R6SeatedView.Limb(shoulder,e,w),
                new R6SeatedView.Limb(other,otherElbow,otherWrist),negativeLeg,positiveLeg))
                status+=" | body model unavailable";
        }
        Vector2 panelScroll;
        NativeTransfer rail;
        bool railPanel,railPaused,compensate=true;
        float nextMass=.14f,nextWidth=.054f;
        int nextSurface,railPreset;
        // Paired validation inputs only. No commands, contacts or trajectories.
        static readonly float[,] RailFixtures={
            {.2375539365f,.0673369999f,-.0035001093f,.0028974261f},
            {.2516040426f,.0530467686f,-.0006708709f,-.0022014095f},
            {.2226067253f,.0675450952f,-.0014217174f,-.0037664916f}
        };
        string railMessage="",railRun="";
        readonly float[] railMu={.55f,.18f,.04f};
        void CloseRail(){
            rail?.Dispose();rail=null;railPanel=false;
        }
        void StartRail(){
            Halt();CloseRail();railPanel=true;railPaused=true;railMessage="";
            try{
                int i=railPreset-1;
                float dx=0,dz=0;
                if(i>=0){
                    nextMass=RailFixtures[i,0];nextWidth=RailFixtures[i,1];
                    dx=RailFixtures[i,2];dz=RailFixtures[i,3];
                }
                rail=new NativeTransfer(nextMass,railMu[nextSurface],nextWidth,dx,dz,compensate);
                railRun=string.Format("{0:F0} g   {1:F0} mm   mu {2:F2}   {3}",nextMass*1000,
                    nextWidth*1000,railMu[nextSurface],compensate?"load compensation":"position");
            }catch(Exception e){railMessage=e.Message;}
        }
        void ExportRail(){
            if(rail==null)return;
            try{
                var path=System.IO.Path.Combine(Application.persistentDataPath,
                    "rail-"+rail.Id+"-"+rail.Trial.Tick+".csv");
                System.IO.File.WriteAllText(path,rail.Csv());
                railMessage=path;
            }catch(Exception e){railMessage=e.Message;}
        }
        void UpdateRail(){
            used=0;surface.SetActive(false);
            if(Input.GetKeyDown(KeyCode.Escape))Halt();
            else if(Input.GetKeyDown(KeyCode.R))StartRail();
            else if(rail!=null){
                if(Input.GetKeyDown(KeyCode.P))railPaused=!railPaused;
                if(Input.GetKeyDown(KeyCode.Period))Single();
                if(!railPaused)rail.Pump(Time.unscaledDeltaTime);
            }
            if(rail!=null){
                // Collider-free display copies follow the local physics world.
                var origin=new Vector3(.46f,.17f,.12f);
                const float scale=8f;
                Box(origin+Vector3.down*.04f,new Vector3(1.9f,.08f,1.25f),Slate,Quaternion.identity);
                Box(origin+rail.Position*scale,new Vector3(rail.Width,.08f,.082f)*scale,Gold,rail.Rotation);
                var size=new Vector3(.012f,.032f,.014f)*scale;
                Box(origin+rail.Left*scale,size,Aqua,Quaternion.identity);
                Box(origin+rail.Right*scale,size,Aqua,Quaternion.identity);
            }
            for(int i=used;i<shapes.Count;i++)shapes[i].gameObject.SetActive(false);
        }
        void RailGUI(){
            GUILayout.Label("D  /  Native PhysX   |   240 Hz   |   isolated simulation");
            if(rail!=null){
                var t=rail.Trial;
                var state=t.Pilot.Reason!=""?t.Pilot.Reason:t.Done?(t.Passed?"PASS":"FAIL"):
                    railPaused?"paused":"running";
                GUILayout.Label(railRun+"   |   "+t.Tick+"/264   "+state);
                GUILayout.Label(string.Format("Left {0:F2} N    Right {1:F2} N    Table {2:F2} N",rail.Thumb,rail.Opposing,rail.Support));
                GUILayout.Label(string.Format("Travel {0:F2} mm    Slip {1:F2} mm    Depth {2:F2} mm",
                    t.Moved*1000,Math.Max(t.Slip,t.PadSlip)*1000,rail.PeakDepth*1000));
                GUILayout.Label("Stable "+t.Stable+"/32    Supported "+t.Supported+"/7    Release "+t.Pilot.Release+"    Open "+t.Open+"/10");
                GUILayout.BeginHorizontal();
                GUI.enabled=!t.Done;
                if(GUILayout.Button(railPaused?"Run":"Pause"))railPaused=!railPaused;
                if(GUILayout.Button("Stop"))Halt();
                GUI.enabled=railPaused&&!t.Done;
                if(GUILayout.Button("Step"))Single();
                GUI.enabled=true;
                if(GUILayout.Button("Export CSV"))ExportRail();
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("Next trial / mass and geometry");
            railPreset=GUILayout.Toolbar(railPreset,new[]{"Custom","131008","131013","131039"});
            if(railPreset==0){
                GUILayout.Label((nextMass*1000).ToString("F0")+" g   /   "+(nextWidth*1000).ToString("F0")+" mm");
                nextMass=GUILayout.HorizontalSlider(nextMass,.05f,.26f);
                nextWidth=GUILayout.HorizontalSlider(nextWidth,.039f,.078f);
            }
            nextSurface=GUILayout.Toolbar(nextSurface,new[]{"0.55","0.18","0.04"});
            compensate=GUILayout.Toggle(compensate,"Load compensation and smooth return");
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("Reset trial"))StartRail();
            if(GUILayout.Button("Back to D"))ResetLab(3);
            GUILayout.EndHorizontal();
            GUILayout.Label(railMessage);
        }
        void OnGUI()
        {
            var previous=GUI.matrix;
            GUI.matrix=Matrix4x4.Scale(new Vector3(PanelScale,PanelScale,1f))*previous;
            try{DrawPanel();}
            finally{GUI.matrix=previous;}
        }
        void DrawPanel()
        {
            GUILayout.BeginArea(new Rect(12,12,680,475),GUI.skin.box);
            panelScroll=GUILayout.BeginScrollView(panelScroll);
            if(railPanel){RailGUI();GUILayout.EndScrollView();GUILayout.EndArea();return;}
            int page=GUILayout.Toolbar(Page,Names);
            if(page!=Page){link=0;source=0;chain=0;ResetLab(page);}
            int l=GUILayout.Toolbar(link,new[]{"Lab","X01","X02","X03","X04","X05","Unlock"});
            if(l!=link)Link(l);
            GUILayout.Label("R6.1 | tick "+tick+" | "+(Page==0&&local?(live!=null&&live.UsesNetwork?"recorded EMG / ReLU":"recorded EMG / linear"):source==1?"26 joints / "+(left?"L":"R")+"  gap "+aperture.ToString("F3"):"desktop / simulated")+" | "+saved);
            GUILayout.Label("R6   |   OFFLINE   |   "+(Stopped?"STOP / reset required "+sourceError:status));
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("Reset")) ResetLab(Page);
            if(GUILayout.Button("Stop / signal loss")) Halt();
            if(GUILayout.Button(pause?"Resume":"Pause")) pause=!pause;
            if(GUILayout.Button("Step"))Single();
            if(GUILayout.Button("Export"))Export();
            GUILayout.EndHorizontal();
            if(Page==3||Page==4){
                int s=GUILayout.Toolbar(source,new[]{"Keyboard / mouse","Optical 26"});
                bool side=GUILayout.Toggle(left,"Left optical input");
                if(s!=source||side!=left){source=s;left=side;ResetLab(Page);}
            }
            GUI.enabled=!Stopped;
            if(Page==0){
                GUI.enabled=true;
                bool read=GUILayout.Toggle(local,"Local 8ch replay (r61-local.csv)");
                if(read!=local){local=read;ResetLab(Page);}
                GUI.enabled=!Stopped;
                if(!local)grip=GUILayout.Toggle(grip,"Synthetic fist");
                if(GUILayout.Button("Inject gap"))faultA=true;
                if(link==1){turn=GUILayout.Toggle(turn,"Turn lever");move=GUILayout.Toggle(move,"Pull door");}
            }
            if(Page==1)
            {
                int b=GUILayout.Toolbar(tool,new[]{"Door","Drawer","Key","Driver","Shears"});
                if(b!=tool){link=0;tool=b;ResetLab(Page);}
                if(link==0&&(tool==2||tool==3)){
                    bool axis=GUILayout.Toggle(usePilot,"6 DOF / 50 Hz");
                    if(axis!=usePilot){usePilot=axis;ResetLab(Page);}
                }
                if(link==3){
                    bool deform=GUILayout.Toggle(meshHole,"Deformable annulus / 200 Hz");
                    if(meshHole!=deform){meshHole=deform;ResetLab(Page);}
                    if(ButtonSteps==0){
                        if(meshHole)respond=GUILayout.Toggle(respond,"Limited rim response");
                        input=GUILayout.HorizontalSlider(input,0,1);
                    }
                    GUILayout.Label("Initial offset mm "+(12*input).ToString("F2"));
                }
                if(pilot!=null)ToolControls();
                else{
                    GUILayout.BeginHorizontal();
                    contact=GUILayout.Toggle(contact,"Contact");
                    grip=GUILayout.Toggle(grip,"Grip");
                    turn=GUILayout.Toggle(turn,"Twist");
                    move=GUILayout.Toggle(move,"Advance");
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    center=GUILayout.Toggle(center,"Center");
                    correctProfile=GUILayout.Toggle(correctProfile,"Profile / edge");
                    thumb=GUILayout.Toggle(thumb,"Support");
                    GUILayout.EndHorizontal();
                }
            }
            if(Page==2)
            {
                int next=GUILayout.Toolbar(softTask,new[]{"Sponge","Towel","Page","Rope"});
                if(next!=softTask){softTask=next;ResetLab(Page);}
                if(softTask==1){
                    bool active=GUILayout.Toggle(react,"Two-way 7 x 7 / scripted 160 ticks");
                    if(active!=react){
                        if(active)SetFoldLab();
                        else{react=false;ResetLab(Page);}
                    }
                }
                if(softTask==2){
                    bool both=GUILayout.Toggle(dualPage,"Two sheets / scripted 106010");
                    if(both!=dualPage){dualPage=both;ResetLab(Page);}
                }
                if(leaves!=null){
                    bool retry=GUILayout.Toggle(edgeRetry,"One outward retry per tip");
                    if(retry!=edgeRetry)SetPageLab(retry);
                    GUILayout.Label("Upper = teal, lower = gold. 60 Hz / 2 substeps / medium.");
                }else if(fold!=null){
                    int grid=5+2*GUILayout.Toolbar((gridSize-5)/2,new[]{"5 x 5","7 x 7","9 x 9"});
                    if(grid!=gridSize){gridSize=grid;ResetLab(Page);}
                    GUILayout.BeginHorizontal();
                    if(GUILayout.Button("Release L"))releaseL=true;
                    if(GUILayout.Button("Release R"))releaseR=true;
                    lowTraction=GUILayout.Toggle(lowTraction,"Slick");
                    GUILayout.EndHorizontal();
                }else if(softTask!=0)grip=GUILayout.Toggle(grip,"Pinch both ends at start / release");
                if(leaves==null){
                    int q=GUILayout.Toolbar(quality,new[]{"2 steps","4 steps","8 steps"});
                    if(q!=quality){quality=q;ResetLab(Page);}
                    int nextMaterial=GUILayout.Toolbar(material,new[]{"Firm","Medium","Soft"});
                    if(nextMaterial!=material){material=nextMaterial;if(fold!=null)ResetLab(Page);}
                }
            }
            if(Page==3)
            {
                if(link==0 && source==0 && GUILayout.Button("Native PhysX / box transfer"))StartRail();
                bool enabled3=GUILayout.Toggle(full,"3D contact solver / 50 Hz");
                if(enabled3!=full){full=enabled3;ResetLab(Page);}
                int cc=GUILayout.Toolbar(chain,new[]{"D","X05 pick","X02 / unlock"});
                if(cc!=chain){chain=cc;link=0;ResetLab(Page);}
                if(chain>0){
                    if(full){
                        GUILayout.Label("Scripted pads / simulated socket. Optical controls grip only.");
                        GUILayout.BeginHorizontal();
                        bool retry=GUILayout.Toggle(tactile,"Relief + one recovery");
                        if(retry!=tactile){tactile=retry;ResetLab(Page);}
                        if(source==0&&GUILayout.Button("Lose thumb for one step"))sequence.InjectOneLoss();
                        GUILayout.EndHorizontal();
                    }
                    GUILayout.BeginHorizontal();
                    grip=GUILayout.Toggle(grip,"Close");thumb=GUILayout.Toggle(thumb,"Thumb");boost=GUILayout.Toggle(boost,"Plan");center=GUILayout.Toggle(center,"Center");bool ex=GUILayout.Toggle(aid,"Exo");
                    bool two=GUILayout.Toggle(twoLink,"2 joints / Trim");
                    if(two!=twoLink || (two && ex!=aid)){twoLink=two;aid=ex;ResetLab(Page);}
                    aid=ex;
                    GUILayout.EndHorizontal();
                }else{
                    if(full&&source==0&&link==0){
                        bool plan=GUILayout.Toggle(rollStudy,"Key roll / delayed contact planner");
                        if(rollStudy!=plan){rollStudy=plan;cup=false;ResetLab(Page);}
                    }
                    if(fingerRun!=null)RollControls();
                    else{
                        bool c=GUILayout.Toggle(cup,"Cup instead of key");
                        if(c!=cup){cup=c; ResetLab(Page);}
                        if(full){
                            int f=GUILayout.Toolbar(friction,new[]{"Normal","Reduced","Slick"});
                            int m=source==1?gripMode:GUILayout.Toolbar(gripMode,new[]{"Pinch","Tripod","Wrap"});
                            if(f!=friction||m!=gripMode){friction=f;gripMode=m;ResetLab(Page);}
                            if(source==1)GUILayout.Label("First pad midpoint = fixed origin. Live joints, no snapping.");
                        }
                        GUILayout.BeginHorizontal();
                        if(!full||source==0)grip=GUILayout.Toggle(grip,"Close");
                        if(!full)slick=GUILayout.Toggle(slick,"Slick");
                        else if(source==0)move=GUILayout.Toggle(move,"Move");
                        boost=GUILayout.Toggle(boost,"Boost");
                        if(!full||source==0){
                            thumb=GUILayout.Toggle(thumb,"Thumb contact");
                            turn=GUILayout.Toggle(turn,"Roll");
                        }
                        GUILayout.EndHorizontal();
                        if(!full||source==0)input=GUILayout.HorizontalSlider(input,0,1);
                    }
                }
            }
            if(Page==4)
            {
                GUILayout.BeginHorizontal();
                level=GUILayout.Toolbar(level,new[]{"3","4","6"});
                measured=GUILayout.Toggle(measured,"Input");
                bones=GUILayout.Toggle(bones,"IK / bind");
                skinLayer=GUILayout.Toggle(skinLayer,"Skin");
                collision=GUILayout.Toggle(collision,"Proxy");
                GUILayout.EndHorizontal();
            }
            if(Page==5)
            {
                if(link==4)chestAvailable=GUILayout.Toggle(chestAvailable,"Chest reference available");
                bool two=GUILayout.Toggle(twoLink,"Coupled shoulder + elbow / scripted effort 88%");
                if(two!=twoLink){twoLink=two;ResetLab(Page);}
                if(twoLink){
                    int h=GUILayout.Toolbar(height,new[]{"Low","Mid","High"});
                    int policy=GUILayout.Toolbar(reachPolicy,new[]{"None","Fixed","Need","Bounded","Trim","Settle","Fast"});
                    if(h!=height||policy!=reachPolicy)SetReach(h,(CoupledReach.Policy)policy);
                }else{
                    int choice=GUILayout.Toolbar((int)mode,new[]{"None","Fixed","Need","Teach","Bounded"});
                    if(choice!=(int)mode){mode=(VirtualElbow.Mode)choice;ResetLab(Page);}
                }
            }
            if((Page==2&&fold==null&&leaves==null) || Page==4 || (Page==5 && !twoLink))
            {
                GUILayout.Label(Page==2?(softTask==0?"Press / release":"Pinch first, slide, then release"):"Target");
                input=GUILayout.HorizontalSlider(input,0,1);
            }
            GUI.enabled=true;GUILayout.EndScrollView();GUILayout.EndArea();
        }
    }
}
