using System;
using System.Linq;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.RehabGlove;
using UnityEngine;

namespace Neuralife.G2
{
    public enum SyncClip { Open, Fist, Pinch, Cylinder, Fault, Replay, Free, Motor }

    // A single tick drives all models. No clock interpolation and no device transport.
    public sealed class HandSyncTrial
    {
        public const double Dt=.025;
        public const int Frames=300;
        public readonly Mechanism Model;
        public readonly SyncClip Clip;
        public readonly Setup Config;
        public readonly Bench Robot;
        public readonly FK Kinematics;
        readonly Retarget retarget;
        readonly R2GloveBench glove=new R2GloveBench();
        readonly R2Replay replay;
        readonly float[] open,fist,pinch,wrap;
        public readonly SdkHistory History;
        public readonly MotorSession Motor;
        float motorLevel, motorPhase=31;
        public int WrapMode;
        public int Index {get;private set;}=-1;
        public double TimeS=>Index*Dt;
        public bool Stopped {get;private set;}
        public string Command {get;private set;}
        public string Issue {get;private set;}
        public string Source=>Motor?.Gate.Origin??History?.Profile??replay?.Source??(Clip==SyncClip.Free?"MANUAL":Clip==SyncClip.Fault?"FAULT":"SIM");
        public float[] Elena {get;private set;}
        public float[] Worn {get;private set;}
        public Target Target {get;private set;}
        bool robotStarted;
        public Feedback Actual {get;private set;}
        public R2Response Bend {get;private set;}
        public GloveFrame Glove {get;private set;}
        public float[] Followers=>Model.nodes.Where(n=>n.follower).Select(n=>n.Read(Actual.q)).ToArray();

        public HandSyncTrial(Mechanism model,HandRigDriver hand,SyncClip clip,R2Replay archive=null,SdkHistory history=null,MotorSession motor=null)
        {
            if(hand.IsMirrored || clip==SyncClip.Replay && history==null && (archive==null || !archive.Enabled))
                throw new ArgumentException("Right simulated rig / selected R2 archive required");
            if((clip==SyncClip.Motor)!=(motor!=null) || motor!=null && (history!=null || archive!=null))
                throw new ArgumentException("Select one input mode");
            Motor=motor;
            History=history; Model=model; Clip=clip; replay=archive;
            Robot=new Bench(model); Kinematics=new FK(model); retarget=new Retarget(model);
            open=PoseLibrary.OpenPose(hand); fist=PoseLibrary.FistPose(hand); pinch=PoseLibrary.PinchPose(hand);
            Config=clip==SyncClip.Cylinder || History!=null || Motor?.Wrap==true ? new Setup{movable=true,wrap=true,fixture=Fixture.Cylinder,
                diameter=.038f,thickness=.100f,mass=.060f,friction=.85f} : new Setup();
            if(Config.wrap && History==null) wrap=GraspPose.Wrap(model,Config);
        }

        // Named control space. Legacy thumb roll and two finger spreads are centred at .5.
        public static readonly string[] Channels=GloveFingers.Names.SelectMany(f=>
            (f=="Thumb"?new[]{"CMC","MCP","IP","Opposition"}:new[]{"MCP","PIP","DIP","Spread"}).Select(j=>f+"."+j)).ToArray();
        // Build the finite vocabulary once. The model order is still read on
        // every call so that imports and reordered models cannot use stale indices.
        static readonly string[] JointSuffixes = { "_yaw_joint", "_mcp_joint", "_pip_joint", "_dip_joint" };
        static readonly System.Collections.Generic.Dictionary<string, int> JointCodes = BuildJointCodes();

        static System.Collections.Generic.Dictionary<string, int> BuildJointCodes()
        {
            var codes = new System.Collections.Generic.Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int digit = 0; digit < GloveFingers.Names.Length; digit++)
            for (int k = 0; k < JointSuffixes.Length; k++)
            {
                var name = GloveFingers.Names[digit];
                codes["right_" + name + JointSuffixes[k]] = digit * 4 + k;
                if (string.Equals(name, "little", StringComparison.OrdinalIgnoreCase))
                    codes["right_pinky" + JointSuffixes[k]] = digit * 4 + k;
            }
            return codes;
        }

        static float[] Drive(Mechanism model,float[] c,float[] wrap)
        {
            // Re-index the existing 20-channel retarget coordinates, then resolve by the
            // G2 joint names so the recorded vector is in the loaded model's order.
            if (model?.names?.Length != 13) throw new ArgumentException("Expected 13 joints");
            int seen = 0;
            var target=new float[13];
            for(int i=0;i<target.Length;i++)
            {
                string joint=model.names[i];
                if (joint == null || !JointCodes.TryGetValue(joint, out int code) ||
                    !joint.StartsWith("right_", StringComparison.Ordinal) ||
                    !joint.EndsWith(JointSuffixes[code & 3], StringComparison.Ordinal) ||
                    (seen & (1 << code)) != 0)
                    throw new ArgumentException(joint);
                seen |= 1 << code;
                int offset = code & ~3;
                float t=(code & 3) switch {
                    0=>offset==0 ? Mathf.Clamp01(.82f*c[0]+2*(c[3]-.5f)) : 1-2*c[offset+3],
                    1=>offset==0 ? .5f*(c[0]+c[1]) : c[offset],
                    2=>c[offset+1], 3=>c[offset+2],
                    _=>throw new ArgumentException(joint)
                };
                target[i]=wrap==null ? model.zero[i]+model.sign[i]*t*model.hi[i] : wrap[i]*c[offset];
            }
            model.Limit(target);
            return target;
        }

        public static float[] Map(Mechanism m,SeatedHandSide side,string[] names,float[] controls)
        {
            if(side!=SeatedHandSide.Right || names?.Length!=20 || !HandRigDriver.IsValidControlArray(controls))
                throw new ArgumentException("Side or control range");
            var ordered=new float[20];
            for(int j=0;j<20;j++)
            {
                int i=Array.IndexOf(names,Channels[j]);
                if(i<0) throw new ArgumentException(Channels[j]);
                ordered[j]=controls[i];
            }
            return Drive(m,ordered,null);
        }

        static float[] Pose(float[] a,float[] b,float[] fraction)
        {
            var x=new float[20];
            for(int i=0;i<x.Length;i++)x[i]=Mathf.Lerp(a[i],b[i],fraction[i/4]);
            return x;
        }

        void Oppose(float tick)
        {
            // The long cylinder approach can finish the full root excursion
            // before flexion. The short history window retains its old range.
            bool history=History!=null;
            float fold=tick+(history?8:0);
            Elena[3]=.5f-.4f*Mathf.Clamp01((tick-31)/12);
            Elena[0]=history ? .78f*Mathf.Clamp01((tick-42)/22) : Mathf.Clamp01((tick-40)/26);
            Elena[1]=.81f*Mathf.Clamp01((fold-58)/23);
            Elena[2]=Mathf.Clamp01((fold-77)/26);
        }

        internal bool Halt(string reason)
        {
            Stopped=true;
            Command="STOP";
            Issue=reason;
            if(Motor!=null)
            {
                Motor.Gate.Stop(reason);
                Issue=Motor.Gate.Termination;
                Motor.Dispose();
                Elena=Worn=null;
                Config.handGoal=Vector3.zero;
                Config.request="Release";
            }
            glove.Disconnect();Glove=null;Actual=null;Target=null;Bend=null;
            return false;
        }

        public bool Step(float[] manual=null)
        {
            if(Stopped)return false;
            ++Index;
            double t=TimeS;
            float level=Clip==SyncClip.Open ? 0 : Mathf.Clamp01((Index-31)/32f)*Mathf.Clamp01((272-Index)/32f);
            Command=Index<32?"OPEN":Index<64?"CLOSE":Index<240?"HOLD":"OPEN";
            if(Clip==SyncClip.Cylinder && Index>=240)level=0;
            if(Clip==SyncClip.Open)Command="OPEN";
            if(Clip==SyncClip.Fault && Index>=80)Command=Index<96?"REJECT":"STOP";
            if(replay!=null)
            {
                level=replay.Advance(t)?1:0;
                Command=replay.Command;
                if(Command=="STOP")Issue=replay.Error;
            }
            if(History!=null)
            {
                History.Pump(t);
                Command=History.Command;
                Issue=History.Termination;
                // A discrete decision requests the same closing sequence as the wrap test.
                // The approach is fixed. No EEG-to-wrist or continuous angle inference.
                int age=History.StartMs<0?-1:Index-History.StartMs/25;
                level=Mathf.Clamp01((age+1)/32f);
                Config.request=age>=0?"Wrap":"Release";
                // The fixed lift starts only after the solver has reported
                // support on the preceding tick. The trial never grants grip.
                Config.handGoal=age>=0?Vector3.forward*.08f:Vector3.zero;
                Elena=Pose(open,fist,Enumerable.Repeat(level,5).ToArray());
                // Overlap MCP/IP closure by 200 ms with the end of CMC
                // opposition. Keep both the per-joint slew and 2 s deadline.
                if(age>=0)Oppose(32+age);
                if(Command!="STOP")return true;
            }
            if(Motor!=null)
            {
                int ms=Index*25;
                Motor.Step(ms);
                Command=Motor.Gate.Command;
                Issue=Motor.Gate.Termination;
                bool close=Motor.Gate.ClosingSince>=0;
                motorLevel=Mathf.MoveTowards(motorLevel,close?1:0,1f/32);
                motorPhase=Mathf.MoveTowards(motorPhase,close?103:31,1);
                level=motorLevel;
                if(Config.wrap)
                {
                    int age=ms-Motor.Gate.ClosingSince;
                    Config.request=close?"Wrap":"Release";
                    // Assistance is a fixed excursion. Actual rise still requires solver support.
                    Config.handGoal=Motor.Assisted && close && age>=2000 && age<4100
                        ? .08f*Vector3.forward : Vector3.zero;
                }
            }
            if(Clip==SyncClip.Free)Command="POSE";
            if(Command=="STOP")
            {
                return Halt(Issue);
            }
            if(Motor==null && (Command=="REJECT"||Command=="REST"))level=0;
            float[] values=Enumerable.Repeat(level,5).ToArray();
            if(Clip==SyncClip.Free && !HandRigDriver.IsValidControlArray(manual))
                throw new ArgumentException("20 finite controls in [0,1]");
            Elena=Clip==SyncClip.Free?(float[])manual.Clone():Pose(open,Clip==SyncClip.Pinch?pinch:fist,values);
            if(Config.wrap && Motor==null)
            {
                // Abduct the native thumb around the end cap before closing.
                Elena[3]=.5f-.40f*Mathf.Clamp01((Mathf.Min(Index,326-Index)-31)/24f);
                Config.request=Index<32?"":Index<240?"Wrap":"Release";
                // Set down before opening, so a released load cannot fall through the palm.
                Config.handGoal=(Index>=112 && Index<196?.08f*Vector3.forward:Vector3.zero)+
                    (Index>=152?.10f*Vector3.up:Vector3.zero);
            }
            if(Motor!=null && Config.wrap)Elena[3]=.5f-.4f*Mathf.Clamp01((motorPhase-31)/24);
            var q=Clip==SyncClip.Pinch ? Inputs.Pinch(1).Select(v=>v*level).ToArray() :
                Drive(Model,Elena,wrap);
            Target=retarget.Map(new Sample{side="Right",frame=Index,time=t,source="MANUAL",manual=q,
                intentSource=Source,intentCommand=Command},t,false);
            if(!Target.valid)throw new InvalidOperationException(Target.reason);
            var step=Config;
            if(Config.wrap && !robotStarted && Config.handGoal!=Vector3.zero)
            {
                step=Config.Copy();
                step.handGoal=Vector3.zero;
            }
            Actual=Robot.Tick(Target,t,step);
            if(Motor==null)robotStarted|=Robot.Motion?.grip==true;
            else robotStarted=Robot.Motion?.grip==true;
            if(!Actual.valid || !Model.Legal(Actual.q))throw new InvalidOperationException("Invalid simulator state");
            Kinematics.Set(Actual.q);
            // The glove has no opposition channel. Reject pinch instead of closing all digits.
            if(Clip==SyncClip.Pinch) {Issue="pinch_unavailable"; return true;}
            for(int i=0;i<5;i++)
                values[i]=.72f*(Elena[4*i]+Elena[4*i+1]+Elena[4*i+2])/3;
            // Continuous release uses the same descending pose as the other lanes.
            string bendMode=Clip==SyncClip.Free || Command=="OPEN" && level>0?"HOLD":Command;
            Bend=glove.Tick(t,bendMode,Clip==SyncClip.Fault && Index==72?27:31,true,values);
            glove.TryReadFrame(SeatedHandSide.Right,t,out var frame);
            Glove=frame; Issue=Bend.fault;
            if(Motor!=null && (frame==null || Issue!=null))return Halt(Issue??"missing_glove");
            if(Config.wrap && WrapMode<2)
            {
                // Native CMC leads MCP and IP to clear the rim. Reverse that
                // sequence during release. These are pose goals, never object motion.
                float phase=Mathf.Min(Index,326-Index);
                Elena[0]=Mathf.Clamp01((phase-38)/26)-.27f*Mathf.Clamp01((phase-75)/10);
                Elena[1]=.62f*Mathf.Clamp01((phase-55)/19);
                Elena[2]=.65f*Mathf.Clamp01((phase-64)/17);
            }
            Worn=frame==null?null:Pose(open,fist,frame.Bend);
            if(Config.wrap && WrapMode>=2)
            {
                // Clear the end cap with opposition first. Fold MCP before IP.
                float tick=Motor!=null?motorPhase:Mathf.Min(Index,350-Index);
                Oppose(tick);
                if(Worn!=null&&WrapMode>=3) {
                    // Assistance is an explicitly separate virtual pre-shape.
                    float u=frame.Bend[0];
                    // Pre-opposition creates clearance for the thicker cover.
                    // Fold the distal link only once the bend signal has risen.
                    Worn[3]=.05f; Worn[0]=1f;
                    Worn[1]=.44f+.56f*u;
                    Worn[2]=Mathf.Clamp01((u-.44f)/.25f);
                    for(int d=1;d<5;d++)for(int j=0;j<3;j++)
                        Worn[4*d+j]=.54f+.46f*Worn[4*d+j];
                }
            }
            return true;
        }
    }
}
