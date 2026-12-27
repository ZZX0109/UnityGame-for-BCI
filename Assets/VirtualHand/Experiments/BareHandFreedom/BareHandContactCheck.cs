using System;
using System.IO;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace Neuralife.VirtualHand
{
    // Observation remains the default. Only the Cup player creates a movable copy.
    [DefaultExecutionOrder(200)]
    public sealed partial class BareHandContactCheck : MonoBehaviour
    {
        public BareHandFreedomLab lab;
        public Transform space,cup;
        public bool captureOnApproach=true;
        [Tooltip("Cyan XR joints, orange Elena joints. Display only.")]
        public bool showSkeletons;
        [Tooltip("Opt in before placement. W02 pouring only. Pauses scoring during any recovery.")]
        public bool guardedPour;
        [Tooltip("Record local palm poses and vessel diagnostics for an approved W02 review. Off by default.")]
        public bool recordGripEvidence;
        [Tooltip("Developer-only W02 readout with a local 120-frame text history. F9 toggles.")]
        public bool showGripReadout;
        [Tooltip("Allow explicit F12 screenshots while the local readout is visible.")]
        public bool allowLocalReviewScreenshots;
        GripReadout readout;
        bool overlayDrawn;
        TrackedTasks.TrackedDesk training;
        BoxCollider trainingTable;
        Transform measurements;
        bool pendingPlacement;

        int resumeMode,priorAttempt;
        Pose candidate;
        double stableSince=-1;
        void OnApplicationPause(bool paused)
        {
            if (paused && monitored) StopObservation("pause");
            else if (paused && trainingTable) ResetPlacement();
        }

        void ResetPlacement()
        {
            stableSince=-1;
            if (training==null) return;
            EndMonitoredSession("recenter");
            resumeMode=training.Mode;
            priorAttempt=training.Attempt;
            try { writer.Flush(); }
            catch(IOException) { Debug.LogError("[W02] Contact log incomplete."); }
            stats.Reset();
            lab.dualArms.Desk=null;
            training.Dispose();
            training=null;
            trainingTable.gameObject.SetActive(false);
            measurements.gameObject.SetActive(false);
            pendingPlacement=true;
        }

        // The device also reports poses when set down upside down. Use the same camera space
        // as the rendered hands, after the tracked pose driver has updated, not a stale device pose.
        internal void ObserveHead(Pose head,bool tracked,double now)
        {
            if (!tracked || head.up.y<.45f)
            {
                stableSince=-1;
                if (monitored && observation!=null) StopObservation("head_tracking");
                else if (tracked && head.up.y<0) ResetPlacement();
                return;
            }
            if (!pendingPlacement || (monitored && !placementRequested)) return;
            if (stableSince<0 || (candidate.position-head.position).sqrMagnitude>.035f*.035f ||
                Quaternion.Angle(candidate.rotation,head.rotation)>7f)
            {
                candidate=head;
                stableSince=now;
            }
            if (now-stableSince>=.7) PlaceTraining(head);
        }

        void Update()
        {
            WatchObservation();
            if(training!=null)
            {
                for(int i=0;i<7;i++) if(Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1+i))) training.Select(i);
                if(Input.GetKeyDown(KeyCode.F8)) training.Diagnostics=!training.Diagnostics;
                if(Input.GetKeyDown(KeyCode.R)) training.Select(training.Mode);
            }
            if(Input.GetKeyDown(KeyCode.F7)) showSkeletons=!showSkeletons;
            if(Input.GetKeyDown(KeyCode.F9)) showGripReadout=!showGripReadout;
            if(showGripReadout) readout?.Keys(allowLocalReviewScreenshots);
        }
        readonly bool[] near={false,false};
        readonly bool[] request={false,false};
        readonly long[] evidenceSequence={0,0};
        int captureCount;
        Mesh baked;
        readonly System.Collections.Generic.List<Vector3> skinPoints=new System.Collections.Generic.List<Vector3>();
        double nextKnifeCheck;
        [Serializable] sealed class KnifeSkin
        {
            public string schema="knife-skin/1";
            public int attempt,frame,lastPhysicsStep,id,hand,vertices;
            public long sequence,dynamicSequence,epoch;
            public float bladeMm,handleMm;
        }
        // Use Elena's calibrated BakeMesh convention. The display can
        // already have a different XR sample from the preceding FixedUpdate.
        internal static float SkinBoxGapMm(System.Collections.Generic.List<Vector3> points,
            Transform skin,BoxCollider box)
        {
            var t=box.transform;
            Vector3 size=Vector3.Scale(box.size,t.lossyScale);
            var half=new Vector3(Mathf.Abs(size.x),Mathf.Abs(size.y),Mathf.Abs(size.z))*.5f;
            var relative=Matrix4x4.TRS(t.TransformPoint(box.center),t.rotation,Vector3.one).inverse*
                         skin.localToWorldMatrix;
            float min=float.PositiveInfinity;
            for(int i=0;i<points.Count;i++)
                min=Mathf.Min(min,HandDisplayContacts.BoxGap(relative.MultiplyPoint3x4(points[i]),half,out _));
            return min*1000;
        }

        void ObserveKnifeSkin()
        {
            if(training==null || training.Mode!=1 || !training.Diagnostics || !captureOnApproach) return;
            double now=Time.realtimeSinceStartupAsDouble;
            if(now<nextKnifeCheck) return;
            nextKnifeCheck=now+.25;
            var tool=training.Suite.Knife;
            for(int h=0;h<2;h++)
            {
                var input=h==0?Source.Left:Source.Right;
                var skin=lab.dualArms.VisiblePalm(h==0);
                if(!skin || !Timely(input,now)) continue;
                if(!baked) baked=new Mesh();
                skin.BakeMesh(baked,true);
                baked.GetVertices(skinPoints);
                if(skinPoints.Count==0) continue;
                var parts=tool.Profile.colliders;
                writer.WriteLine(JsonUtility.ToJson(new KnifeSkin{
                    attempt=training.Attempt,frame=Time.frameCount,lastPhysicsStep=step,id=tool.Id,
                    hand=h,vertices=skinPoints.Count,sequence=input.Sequence,epoch=originId+Source.Epoch,
                    dynamicSequence=Source.DynamicSequence,
                    bladeMm=SkinBoxGapMm(skinPoints,skin.transform,(BoxCollider)parts[0]),
                    handleMm=SkinBoxGapMm(skinPoints,skin.transform,(BoxCollider)parts[1])}));
            }
        }
        [Serializable] class Skin
        {
            public string schema="bare-skin/2",units="tracking metres",side;
            public int frame,step;
            public long sequence;
            public Vector3[] vertices;
            public int[] triangles;
        }
        void CaptureSkin(int hand,BareHandJointFrame input)
        {
            if(!captureOnApproach || !request[hand] || captureCount>=16) return;
            request[hand]=false;
            if(!input.IsTracked || input.Sequence!=evidenceSequence[hand]) return;
            var palm=lab.dualArms.VisiblePalm(hand==0);
            if(!palm) return;
            if(!baked) baked=new Mesh();
            palm.BakeMesh(baked,true);
            var vertices=baked.vertices;
            for(int i=0;i<vertices.Length;i++)
                vertices[i]=space.InverseTransformPoint(palm.transform.TransformPoint(vertices[i]));
            writer.WriteLine(JsonUtility.ToJson(new Skin{side=hand==0?"Left":"Right",frame=Time.frameCount,
                step=step,sequence=input.Sequence,vertices=vertices,triangles=baked.triangles}));
            captureCount++;
        }
        static readonly XRHandJointID[] Tips={XRHandJointID.ThumbTip,XRHandJointID.IndexTip,XRHandJointID.MiddleTip,
            XRHandJointID.RingTip,XRHandJointID.LittleTip};
        [Serializable] class Row
        {
            public string schema="bare-check/2",source="XRHands",basis="tip_sphere",phase,side,status;
            public int step,frame,objectId=601,count,missingRadiusMask;
            public long epoch,dynamicSequence,renderSequence,jointSequence;
            public double sampleTime;
            public double t;
            public Matrix4x4 origin;
            public Pose target;
            public bool pinch,valid;
            public float sameGap,crossGap,width;
            public float[] gaps=new float[5],radii=new float[5];
        }
        internal sealed class Gate
        {
            long epoch=-1,last=-1;
            public bool Pinch { get; private set; }
            public bool Accept(long origin,long sample,bool valid,float width,float separation)
            {
                if(origin<epoch || origin<0 || sample<=0) return false;
                if(origin!=epoch){last=-1;epoch=origin;Pinch=false;}
                if(!valid || !(width>.01f && width<.25f) || !(separation>=0 && separation<.5f))
                { Pinch=false; last=Math.Max(last,sample); return false; }
                if(sample<=last) return false;
                last=sample;
                Pinch=separation<width*(Pinch?.38f:.28f);
                return true;
            }
        }
        internal static float CupGap(Vector3 p,float radius)
        {
            float rho=new Vector2(p.x,p.z).magnitude;
            float Box(float a,float b)=>new Vector2(Mathf.Max(0,a),Mathf.Max(0,b)).magnitude+Mathf.Min(0,Mathf.Max(a,b));
            float wall=Box(Mathf.Abs(rho-.036f)-.0015f,Mathf.Abs(p.y)-.05f);
            float bottom=Box(rho-.0375f,Mathf.Abs(p.y+.0485f)-.0015f);
            return Mathf.Min(wall,bottom)-radius;
        }
        readonly Gate[] gate={new Gate(),new Gate()};
        StreamWriter writer;
        int step;
        long last=-1,display=-1;
        bool leftValid,rightValid;
        Vector3 origin;
        Quaternion rotation;
        long originId,previousEpoch=-1;
        BareHandTrackingSource Source=>lab.source;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void SelectScene()
        {
            if(Application.isEditor || Application.platform!=RuntimePlatform.WindowsPlayer) return;
            var args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-nlScene");
            if(i<0 || ++i>=args.Length) return;
            string name=args[i];
            if(name=="BareHandDualArmsLab" || name=="BareHandContactCheck")
                UnityEngine.SceneManagement.SceneManager.LoadScene(name);
        }

        internal sealed class CupGrip
        {
            readonly FingerContactStateMachine contacts=new FingerContactStateMachine(.0008f,.0025f,2,1);
            readonly BimanualGraspCoordinator coordinator=new BimanualGraspCoordinator();
            readonly bool[] blocked=new bool[2];
            readonly Vector3[] anchors=new Vector3[2];
            public readonly int[] Masks=new int[2];
            public int Owner {get;private set;}=-1;
            public Vector3 Target {get;private set;}
            Vector3 offset;
            public void Sample(int h,bool valid,Vector3[] points,float[] gaps,Transform cup,double time)
            {
                var hand=(FingerContactHand)h;
                int mask=0;
                if(valid)
                {
                    Vector3 thumb=cup.InverseTransformPoint(points[0]);
                    for(int i=0;i<5;i++)
                    {
                        var q=cup.InverseTransformPoint(points[i]);
                        if(!(Mathf.Abs(q.y)<.05f && gaps[i]>=-.003f && gaps[i]<=.0025f &&
                            q.x*q.x+q.z*q.z>.0375f*.0375f)) continue;
                        if(i==0 || q.x*thumb.x+q.z*thumb.z<0) mask|=1<<i;
                    }
                }
                if(!valid) blocked[h]=true;
                else if(blocked[h]) {
                    bool clear=true;
                    for(int j=0;j<5;j++) clear &= gaps[j]>.006f;
                    if(clear) blocked[h]=false;
                }
                // The pinch pair defines a stable anchor, never jump to a new centroid.
                Masks[h]=blocked[h] || (mask&3)!=3 ? 0 : mask;
                if(!valid || blocked[h]) { contacts.CancelHand(hand,time); return; }
                // A voluntary opening must emit Up. Cancel is reserved for tracking loss.
                if(Masks[h]==0) mask=0;
                anchors[h]=(points[0]+points[1])*.5f;
                for(int i=0;i<5;i++)
                {
                    Vector3 normal=Vector3.ProjectOnPlane(points[i]-cup.position,cup.up).normalized;
                    contacts.Step(new FingerContactSample{Valid=true,Time=time,
                        Hand=hand,Finger=(FingerContactFinger)i,ObjectId=601,SignedDistance=(mask&(1<<i))!=0?gaps[i]:.01f,
                        Normal=normal,Point=cup.position+normal*.0375f+Vector3.Project(points[i]-cup.position,cup.up),
                        TruthSource=FingerContactTruthSource.InferredContact});
                }
            }
            public void Resolve(Vector3 position)
            {
                coordinator.ConsumeAuthorizedFrame(contacts.DrainEvents());
                int next=coordinator.TryGetOwner(601,out var who)?(int)who:-1;
                if(next>=0 && Masks[next]==0) next=-1;
                if(next>=0 && next!=Owner) offset=position-anchors[next];
                Owner=next;
                Target=Owner<0?position:anchors[Owner]+offset;
                if(Owner>=0 && (Target-position).sqrMagnitude>.025f*.025f)
                {
                    coordinator.ResetHand((FingerContactHand)Owner);
                    blocked[Owner]=true;
                    Owner=-1;
                }
            }
        }
        CupGrip grip;
        Transform original;
        Rigidbody body;
        readonly Vector3[] points=new Vector3[5];
        readonly Vector3[] phalanges=new Vector3[15];
        internal static void ReadPhalanges(BareHandJointFrame input,Transform space,Vector3[] chain)
        {
            for(int i=0;i<5;i++)
                for(int k=0;k<3;k++)
                {
                    input.TryGetJoint(XRHandJointIDUtility.FromIndex(Tips[i].ToIndex()-1-k),out var joint);
                    chain[i*3+k]=space.TransformPoint(joint.position);
                }
        }
        Vector3 rest;
        [Serializable] sealed class Motion {
            public string schema="cup-motion/1",source="XRHands/inferred",state;
            public int step,owner,left,right;
            public float lift,travel;
            public Vector3 position,velocity;
        }
        internal static void ApplyGrip(CupGrip grip,Rigidbody body)
        {
            grip.Resolve(body.position);
            if(grip.Owner>=0)
                body.AddForce(Vector3.ClampMagnitude(2400f*(grip.Target-body.position)-75f*body.velocity,35f),ForceMode.Acceleration);
        }
        void Drive()
        {
            if(grip==null) return;
            ApplyGrip(grip,body);
            var d=body.position-rest;
            float lift=body.position.y-.05f*Mathf.Abs(body.transform.up.y)-
                .0375f*Vector3.ProjectOnPlane(body.transform.up,Vector3.up).magnitude-(rest.y-.05f);
            float travel=Vector3.ProjectOnPlane(d,Vector3.up).magnitude;
            writer.WriteLine(JsonUtility.ToJson(new Motion{step=step,owner=grip.Owner,left=grip.Masks[0],
                right=grip.Masks[1],position=body.position,velocity=body.velocity,lift=lift,travel=travel,
                state=grip.Owner<0?"free":lift<.01f?"held":travel<.05f?"lifted":"transported"}));
        }

        internal void StartTraining()
        {
            if (training!=null || pendingPlacement) return;
            ConfigureObservation();
            lab.dualArms.ShowShortWrists();
            cup.gameObject.SetActive(false);
            trainingTable=space.Find("Contact check table").GetComponent<BoxCollider>();
            measurements=lab.trackingStatus.GetComponentInParent<Canvas>(true).transform;
            measurements.SetParent(space,false);
            measurements.gameObject.SetActive(false);
            trainingTable.gameObject.SetActive(false);
            pendingPlacement=true;
        }

        // Device origin has no guaranteed floor height. Capture yaw once, never follow head motion.
        internal void PlaceTraining(Pose head)
        {
            if (!pendingPlacement) return;
            var forward=Vector3.ProjectOnPlane(head.forward,Vector3.up);
            if (head.up.y<.45f || forward.sqrMagnitude<.04f) return;
            if (!OpenObservation()) return;
            var yaw=Quaternion.LookRotation(forward);
            float height=trainingTable.size.y*trainingTable.transform.localScale.y;
            trainingTable.transform.SetLocalPositionAndRotation(
                head.position+yaw*new Vector3(0,-.42f-height*.5f,.4f),yaw);
            measurements.SetLocalPositionAndRotation(head.position+yaw*new Vector3(0,.065f,.98f),yaw);
            measurements.localScale=Vector3.one*.00067f;
            measurements.gameObject.SetActive(true);
            trainingTable.gameObject.SetActive(true);
            pendingPlacement=false;
            Physics.SyncTransforms();
            training=new TrackedTasks.TrackedDesk(trainingTable,writer,resumeMode,lab.trackingStatus.font,priorAttempt,
                GuardedPourRequested());
            training.RecordGripEvidence=recordGripEvidence || Array.IndexOf(Environment.GetCommandLineArgs(),"-nlGripEvidence")>=0;
            lab.dualArms.Desk=training;
            try { AnchorObservation(); }
            catch(IOException) { StopObservation("log_failed"); return; }
            Debug.Log($"[Training] anchored head={head.position:F3} desk={trainingTable.transform.localPosition:F3} yaw={yaw.eulerAngles.y:F1}");
        }
        bool GuardedPourRequested()
        {
            return guardedPour || Array.IndexOf(Environment.GetCommandLineArgs(),"-nlGuardedPour")>=0 ||
                AndroidRequested("guardedPour");
        }
        static bool AndroidRequested(string key)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity=player.GetStatic<AndroidJavaObject>("currentActivity");
                using var intent=activity.Call<AndroidJavaObject>("getIntent");
                return intent!=null && intent.Call<bool>("getBooleanExtra",key,false);
            }
            catch(AndroidJavaException) { Debug.LogWarning("[Training] "+key+" unavailable, using baseline"); }
#endif
            return false;
        }
        void OnEnable()
        {
            monitored=ObservationRequested;
            showGripReadout|=Array.IndexOf(Environment.GetCommandLineArgs(),"-nlGripReadout")>=0 ||
                AndroidRequested("showGripReadout");
            writer=new StreamWriter(Path.Combine(Application.persistentDataPath,"contact-check-"+DateTime.UtcNow.Ticks+".ndjson"));
            if(monitored || Application.identifier=="com.neuralife.barehandfreedomlab.training.w02" ||
               Application.identifier=="com.neuralife.barehandfreedomlab.training" ||
                Array.IndexOf(Environment.GetCommandLineArgs(),"-nlTraining")>=0)
            {
                StartTraining();
            }
            else if(Application.identifier=="com.neuralife.barehandfreedomlab.cup" ||
                Array.IndexOf(Environment.GetCommandLineArgs(),"-nlCup")>=0)
            {
                original=cup;
                cup=Instantiate(original,original.parent,false);
                cup.name="Cup 601 • dynamic";
                original.gameObject.SetActive(false);
                cup.GetComponentInChildren<MeshCollider>().convex=true;
                body=cup.gameObject.AddComponent<Rigidbody>();
                body.mass=.16f;
                body.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;
                cup.SetParent(null,true);
                rest=body.position;
                grip=new CupGrip();
            }
            origin=space.position; rotation=space.rotation;
            Application.onBeforeRender+=Render;
        }
        void OnDisable()
        {
            EndMonitoredSession("disabled");
            readout?.Dispose();
            readout=null;
            Application.onBeforeRender-=Render;
            if(overlayDrawn && lab && lab.dualArms) lab.dualArms.HideOverlay();
            overlayDrawn=false;
            if(original) {
                Destroy(cup.gameObject); cup=original; original=null; cup.gameObject.SetActive(true);
                grip=null;
            }
            pendingPlacement=false;
            if(lab && lab.dualArms) lab.dualArms.Desk=null;
            if(training!=null) { training.Dispose(); training=null; if(cup) cup.gameObject.SetActive(true); }
            stats.Reset();
            writer?.Dispose();
            writer=null;
            if(baked) Destroy(baked);
        }
        Row Stamp(string phase)=>new Row{phase=phase,step=step,frame=Time.frameCount,t=Time.realtimeSinceStartupAsDouble,
            dynamicSequence=Source.DynamicSequence,renderSequence=Source.RenderSequence,epoch=originId+Source.Epoch,
            origin=space.localToWorldMatrix,target=new Pose(cup.position,cup.rotation)};
        void Render()
        {
            if(monitored || trainingTable) return;
            if(writer!=null && display!=Source.RenderSequence)
            { display=Source.RenderSequence; writer.WriteLine(JsonUtility.ToJson(Stamp("BeforeRender"))); }
        }
        // FrameTimingManager reports delayed samples. Keep these session-wide
        // and never use their timestamp as a hand arrival or interaction time.
        [Serializable] sealed class FrameStats
        {
            public string schema="training-perf/1";
            public int frame,step,contactTicks,gcCollections;
            public double wallMs,contactMs,cpuMs,gpuMs;
            readonly FrameTiming[] sample=new FrameTiming[1];
            ulong lastStamp;
            double previous;
            int gc;
            public void Reset()
            {
                previous=0;
                lastStamp=0;
                contactTicks=0;
                contactMs=0;
            }

            public void Record(TextWriter log,int currentStep)
            {
                double now=Time.realtimeSinceStartupAsDouble;
                int count=GC.CollectionCount(0);
                if(previous>0)
                {
                    frame=Time.frameCount;
                    step=currentStep;
                    wallMs=(now-previous)*1000;
                    gcCollections=count-gc;
                    cpuMs=gpuMs=-1;
                    if(FrameTimingManager.GetLatestTimings(1,sample)>0 && sample[0].frameStartTimestamp>lastStamp)
                    {
                        lastStamp=sample[0].frameStartTimestamp;
                        cpuMs=Positive(sample[0].cpuFrameTime);
                        gpuMs=Positive(sample[0].gpuFrameTime);
                    }
                    log.WriteLine(JsonUtility.ToJson(this));
                }
                FrameTimingManager.CaptureFrameTimings();
                previous=now;
                gc=count;
                contactTicks=0;
                contactMs=0;
            }
            static double Positive(double t)=>t>0 && !double.IsInfinity(t)?t:-1;
        }
        readonly FrameStats stats=new FrameStats();
        void LateUpdate()
        {
            if(!lab.dualArms) return;
            if(training!=null) stats.Record(writer,step);
            if (trainingTable && UnityEngine.XR.XRSettings.isDeviceActive)
            {
                var device=UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.Head);
                var head=lab.dualArms.TrackingHead;
                ObserveHead(head,device.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked,out bool tracked) && tracked,
                    Time.realtimeSinceStartupAsDouble);
            }
            bool display=showGripReadout && training!=null && training.Mode==0 && trainingTable;
            if(training!=null) training.ReadoutActive=display;
            if(display)
            {
                if(readout==null) readout=new GripReadout(lab.trackingStatus.font);
                readout.Draw(training,trainingTable.transform,lab);
            }
            else if(readout!=null) { readout.Dispose(); readout=null; }
            if(showSkeletons) lab.dualArms.DrawOverlay(Source.Left,Source.Right);
            else if(overlayDrawn) lab.dualArms.HideOverlay();
            overlayDrawn=showSkeletons;
            if(monitored && (pendingPlacement || training==null || observation==null)) return;
            if((!Source.LeftFresh && !Source.RightFresh) || lastDisplay==Source.DynamicSequence) return;
            lastDisplay=Source.DynamicSequence;
            writer.WriteLine(JsonUtility.ToJson(Stamp("Dynamic")));
            lab.dualArms.WriteContactFrame(writer,Source.Left,Source.Right,Time.realtimeSinceStartupAsDouble);
            if(trainingTable) { ObserveKnifeSkin(); return; }
            CaptureSkin(0,Source.Left);
            CaptureSkin(1,Source.Right);
        }
        long lastDisplay=-1;
        void FixedUpdate()
        {
            if(pendingPlacement) return;
            if(!CheckObservation()) return;
            if(training==null) { ContactStep(); return; }
            double begin=Time.realtimeSinceStartupAsDouble;
            ContactStep();
            if (monitored && training!=null)
            {
                if (training.Mode!=0 || training.Attempt!=observedAttempt) StopObservation("task_changed");
                else if (training.Suite.PourSuccess) StopObservation("task_success");
            }
            stats.contactTicks++;
            stats.contactMs+=(Time.realtimeSinceStartupAsDouble-begin)*1000;
        }
        void ContactStep()
        {
            training?.ObserveKnifeSolve();
            step++;
            bool moved=space.position!=origin || space.rotation!=rotation || (previousEpoch>=0 && previousEpoch!=Source.Epoch);
            previousEpoch=Source.Epoch;
            if(moved){origin=space.position;rotation=space.rotation;originId++;}
            double now=Time.realtimeSinceStartupAsDouble;
            bool l=Source.LeftFresh && Timely(Source.Left,now);
            bool r=Source.RightFresh && Timely(Source.Right,now);
            // A stalled physics loop can receive an old Dynamic sample for
            // the first time. Never renew its age at the point of consumption.
            bool expired=training!=null && !TrackedTasks.TrackedDesk.Recent(Source.DynamicAt,now);
            if(expired && !moved)
            {
                // Process losses immediately, never acquire from an old pose
                // or drop the opposite hand just because one side timed out.
                l &= leftValid;
                r &= rightValid;
                training.DynamicSequence=Source.DynamicSequence;
            }
            if(!moved && l==leftValid && r==rightValid && (last==Source.DynamicSequence || expired))
            {
                training?.Step(step,false,now,Source.DynamicAt);
                Drive();
                return;
            }
            last=Source.DynamicSequence; leftValid=l;rightValid=r;
            if(!expired || moved || !l) Probe(0,Source.Left,Source.Right,l&&!moved,r&&!moved,
                !expired && !moved && !Source.LeftFresh);
            if(!expired || moved || !r) Probe(1,Source.Right,Source.Left,r&&!moved,l&&!moved,
                !expired && !moved && !Source.RightFresh);
            if(training!=null){
                training.DynamicSequence=Source.DynamicSequence;
                training.LeftSequence=Source.Left.Sequence;
                training.RightSequence=Source.Right.Sequence;
                training.Epoch=originId+Source.Epoch;
                training.Step(step,true,now,Source.DynamicAt);
            }
            Drive();
            if(step%50==0) writer.Flush();
        }
        internal static bool Timely(BareHandJointFrame frame,double now)
        {
            double age=now-frame.UpdatedAt;
            return frame.IsTracked && age>=0 && age<BareHandTrackingSource.MaxFrameAgeS && frame.ValidJointCount==BareHandJointFrame.JointCount;
        }
        // A missing radius is not a missing pose. Use the same width-mapped pads for
        // display and contact. A missing calibration still fails the desk gate.
        internal static float TrainingRadius(int finger,float width,float observed)
        {
            if (width > .01f && width < .25f) return HandDisplayContacts.PadRadius(finger,width);
            return observed > 0f && observed < .05f ? observed : .008f;
        }
        internal static Vector3 Center(BareHandJointFrame frame,int digit,Vector3 p,float r)
        {
            var distal=XRHandJointIDUtility.FromIndex(Tips[digit].ToIndex()-1);
            return frame.TryGetJoint(distal,out var joint)?Vector3.MoveTowards(p,joint.position,r*.85f):p;
        }
        void Probe(int h,BareHandJointFrame input,BareHandJointFrame other,bool fresh,bool otherFresh,bool missedUpdate)
        {
            var row=Stamp("FixedUpdate");
            if(training!=null)
            {
                row.objectId=-1; // Per-object ownership is in tracked-training records.
                row.target=default;
            }
            row.side=h==0?"Left":"Right";
            row.count=input.ValidJointCount;
            row.sampleTime=input.IsTracked ? input.UpdatedAt : -1;
            row.jointSequence=input.Sequence;
            row.status=!input.IsTracked?"lost":!fresh?"missing_or_origin_changed":"invalid_joint";
            input.TryGetJoint(XRHandJointID.IndexProximal,out var a);
            input.TryGetJoint(XRHandJointID.LittleProximal,out var b);
            row.width=Vector3.Distance(a.position,b.position);
            bool valid=fresh && Timely(input,row.t);
            if(input.IsTracked && row.count!=BareHandJointFrame.JointCount) row.status="invalid_joint";
            else if(input.IsTracked && !Timely(input,row.t)) row.status="stale_or_future";
            row.valid=gate[h].Accept(row.epoch,input.Sequence,valid,row.width,input.PinchDistanceM);
            row.pinch=gate[h].Pinch;
            row.crossGap=row.sameGap=-1;
            if(row.valid)
            {
                float width=training==null?0:lab.dualArms.DisplayWidth(h==0);
                row.status="observed";
                bool approach=false;
                row.sameGap=row.crossGap=1;
                for(int i=0;i<5;i++)
                {
                    input.TryGetJoint(Tips[i],out var finger);
                    float radius=input.Radius[Tips[i].ToIndex()];
                    if(training!=null && width>.01f && width<.25f)
                    {
                        if(!(radius>0 && radius<.05f)) row.missingRadiusMask |= 1<<i;
                        radius=TrainingRadius(i,width,radius);
                        row.basis="mapped_pad";
                    }
                    else if(!(radius>0 && radius<.05f))
                    { radius=.008f; row.basis="tip_sphere_with_8mm_fallback"; }
                    row.radii[i]=radius;
                    // XR tip is a skin endpoint. Place the proxy centre towards its distal joint.
                    Vector3 center=Center(input,i,finger.position,radius);
                    points[i]=space.TransformPoint(center);
                    row.gaps[i]=training!=null?training.NearestGap(points[i],radius):
                        CupGap(cup.InverseTransformPoint(points[i]),radius);
                    if(row.gaps[i]<.005f) approach=true;
                    for(int j=0;j<5;j++)
                    {
                        float r=width>0?HandDisplayContacts.PadRadius(j,width):input.Radius[Tips[j].ToIndex()];
                        if(i!=j && input.TryGetJoint(Tips[j],out var s))
                            row.sameGap=Mathf.Min(row.sameGap,Vector3.Distance(Center(input,j,s.position,r>0?r:.008f),center)-radius-(r>0?r:.008f));
                        if(otherFresh && other.TryGetJoint(Tips[j],out var t))
                        {
                            float opposite=training==null?0:lab.dualArms.DisplayWidth(h!=0);
                            r=opposite>0?HandDisplayContacts.PadRadius(j,opposite):other.Radius[Tips[j].ToIndex()];
                            row.crossGap=Mathf.Min(row.crossGap,Vector3.Distance(Center(other,j,t.position,r>0?r:.008f),center)-radius-(r>0?r:.008f));
                        }
                    }
                }
                if(!otherFresh) row.crossGap=-1;
                if(approach!=near[h]) { request[h]=true; evidenceSequence[h]=input.Sequence; }
                near[h]=approach;
            }
            else { near[h]=false;request[h]=false; }
            if(training!=null)
            {
                bool found=input.TryGetJoint(XRHandJointID.Palm,out var palm);
                if(found && row.valid && training.Mode<=2) ReadPhalanges(input,space,phalanges);
                // A missing joint update flag can leave a complete previous frame.
                // Never feed it back as a measurement. A genuinely lost hand is cleared by ReadHand.
                long prior=h==0?training.LeftSequence:training.RightSequence;
                double gapAt=missedUpdate && found && input.Sequence==prior && Timely(input,row.t)
                    ?input.UpdatedAt:-1;
                training.Sample(h,found && row.valid && row.basis=="mapped_pad",points,row.radii,
                    new Pose(space.TransformPoint(palm.position),space.rotation*palm.rotation),row.t,
                    training.Mode<=2?phalanges:null,gapAt);
            }
            if(grip!=null && (row.valid || !valid))
                grip.Sample(h,row.valid && row.basis=="tip_sphere",points,row.gaps,cup,row.t);
            writer.WriteLine(JsonUtility.ToJson(row));
        }
    }
}
