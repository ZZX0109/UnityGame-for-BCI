using System;
using System.IO;
using System.Linq;
using System.Globalization;
using UnityEngine;
using UnityEngine.XR;

namespace Neuralife.LowerLimb
{
    public sealed partial class LowerLimbLab
    {
        bool recording,onHeadset;
        int frame=-1,sequence;
        string output;
        float maxDelta,maxError,minFloor,maxDrift,maxMismatch;
        int overlapFrames;
        readonly Quaternion[] previous=new Quaternion[2];
        readonly float[] timings=new float[360];
        static readonly string[] Trials={"stand","seated","lift","flex","extend","ankle","squat","walk","rise","ik","calibrated","limit","contact","cross","source","loss"};
        // Keep the original columns, including left geometric knee angle and left
        // limited flag. FK commands use the standing reference, not the bone angle.
        internal const string StudyHeader="body,trial,frames,minSole_mm,maxSupportGap_mm,maxIKError_mm,maxThighStep_deg,maxKneeMismatch_deg,overlapFrames,knee_deg,limited,"+
            "solver,kneeRequestedL_deg,kneeAppliedL_deg,kneeRequestedR_deg,kneeAppliedR_deg,limitMaskL,limitMaskR,limitedR,kneeGeometryR_deg";
        internal static string StudyLegFields(LegChain left,LegChain right)
        {
            string F(float value)=>value.ToString("R",CultureInfo.InvariantCulture);
            string Knee(LegChain leg)=>leg.hasFkSample?F(leg.requested[3])+","+F(leg.angles[3]):",";
            string Mask(LegChain leg)=>leg.hasFkSample?leg.limitMask.ToString(CultureInfo.InvariantCulture):"";
            var solver=left.hasFkSample==right.hasFkSample?(left.hasFkSample?"FK":"IK"):"mixed";
            return FormattableString.Invariant($"{left.KneeFlexion:F3},{left.limited},{solver},{Knee(left)},{Knee(right)},{Mask(left)},{Mask(right)},{right.limited},{right.KneeFlexion:F3}");
        }
        sealed class Probe : IBodySource
        {
            public bool valid;
            public bool TrySample(double time,out BodyCommand cmd){
                cmd=new BodyCommand{trunkDegrees=new Vector3(10,0,0),left=new LimbCommand{flex=44,knee=38,external=12,abduct=8,invert=3,forefoot=9}};
                return valid;
            }
        }
        void BeginStudy()
        {
            onHeadset=Application.platform==RuntimePlatform.Android;
            if(onHeadset){
                view.orthographic=false;
                view.transform.SetPositionAndRotation(new Vector3(0,1.12f,2.6f),Quaternion.Euler(0,180,0));
                view.nearClipPlane=.05f;
                output=Application.persistentDataPath;
#if UNITY_ANDROID && !UNITY_EDITOR
                using var player=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity=player.GetStatic<AndroidJavaObject>("currentActivity");
                using var intent=activity.Call<AndroidJavaObject>("getIntent");
                recording=intent.Call<bool>("getBooleanExtra","llBenchmark",false);
#endif
            }else{
                var cmd=Environment.GetCommandLineArgs();
                int arg=Array.IndexOf(cmd,"-llStudy");
                recording=arg>=0&&arg+1<cmd.Length;
                if(recording)output=cmd[arg+1];
            }
            if(!recording)return;
            Directory.CreateDirectory(output);
            CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
            File.WriteAllText(Path.Combine(output,"motion.csv"),StudyHeader+"\n");
            if(onHeadset)sequence=ShotCount+Trials.Length*2;
            QualitySettings.vSyncCount=0;
            if(!onHeadset)Application.targetFrameRate=-1;
        }
        static readonly string[] Shots={"legacy","front","profile","back","white","anatomy","sit","bend","squat","walk","female-front","female-side","female-back","female-bend","female-debug"};
        static int ShotCount=>Shots.Length;
        void Shot(int index)
        {
            if(index==0)SelectHuman(2);
            if(index==1)SelectHuman(0);
            if(index==10)SelectHuman(1);
            ResetPose();mode=0;
            SetAppearance(index==4?HumanView.Porcelain:index==5||index==14?HumanView.Anatomy:HumanView.Training);
            yaw=index==2||index==11||index==6?87:index==3||index==12?180:index>=5&&index<=9||index>12?55:0;
            pitch=4;zoom=.94f;
            if(index==6||index==8){motion=index==6?1:2;progress=1;}
            if(index==7||index==13||index==14||index==5){legs[0].angles[0]=75;legs[0].angles[3]=104;}
            if(index==9){mode=2;phase=.68f;blend=1;}
        }
        bool StudyTick()
        {
            if(onHeadset){
                var hmd=InputDevices.GetDeviceAtXRNode(XRNode.Head);
                if(!hmd.TryGetFeatureValue(CommonUsages.centerEyeRotation,out var q))q=Quaternion.identity;
                hmd.TryGetFeatureValue(CommonUsages.centerEyePosition,out var p);
                view.transform.SetPositionAndRotation(new Vector3(0,1.12f,2.6f)+Quaternion.Euler(0,180,0)*p,Quaternion.Euler(0,180,0)*q);
            }
            if(!recording)return false;
            ++frame;
            if(sequence<ShotCount){if(frame==0)Shot(sequence);return true;}
            int n=sequence-ShotCount;
            if(frame==0){
                InputSource=null;ResetPose();mode=0;
                if(n%Trials.Length==0)SelectHuman(n/Trials.Length==1?1:0);
                SetAppearance(HumanView.Training);
                yaw=25;pitch=5;
                maxDelta=maxError=maxDrift=maxMismatch=0;minFloor=100;overlapFrames=0;
            }
            if(n>=Trials.Length*2){
                mode=2;phase=Mathf.Repeat(phase+Time.unscaledDeltaTime,1);blend=1;
                return true;
            }
            float u=frame/60f,t=Mathf.SmoothStep(0,1,u);
            var a=legs[0].angles;
            switch(Trials[n%Trials.Length]){
                case "seated":motion=1;progress=1;break;
                case "lift":a[0]=75*t;a[3]=75*t;break;
                case "flex":a[0]=45;a[3]=125*t;break;
                case "extend":a[0]=45;a[3]=125*(1-t);break;
                case "ankle":a[0]=50;a[3]=50;a[4]=-45+70*t;a[5]=-18+48*t;a[6]=-20+75*t;break;
                case "squat":motion=2;progress=t;break;
                case "walk":mode=2;phase=u;blend=1;break;
                case "rise":motion=3;progress=1-u;break;
                case "ik":mode=1;legs[0].offset=new Vector3(.05f,.18f,.18f)*t;break;
                case "calibrated":if(frame==0)Calibrate(1.83f,1.045f);mode=1;squat=.18f*t;break;
                case "limit":a[3]=200*t;break;
                case "contact":a[4]=-35*t;break;
                case "cross":a[1]=legs[1].angles[1]=-20*t;break;
                case "source":case "loss":if(frame==0)InputSource=new Probe{valid=Trials[n%Trials.Length]=="source"};break;
            }
            return true;
        }
        void Advance(){frame=-1;sequence++;}
        void SampleStudy()
        {
            if(!recording||frame<0)return;
            if(sequence<ShotCount){
                if(frame==5)ScreenCapture.CaptureScreenshot(Path.Combine(output,Shots[sequence]+".png"));
                if(frame==8)Advance();
                return;
            }
            int n=sequence-ShotCount;
            if(n>=Trials.Length*2){
                if(frame<90)return;
                timings[frame-90]=Time.unscaledDeltaTime*1000;
                if(frame!=89+timings.Length)return;
                Array.Sort(timings);
                string line=$"[LL01-BENCH] {Application.unityVersion} {SystemInfo.deviceModel} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType} screen={Screen.width}x{Screen.height} xr={XRSettings.enabled} active={XRSettings.isDeviceActive} device={XRSettings.loadedDeviceName} eye={XRSettings.eyeTextureWidth}x{XRSettings.eyeTextureHeight} frames={timings.Length} mean_ms={timings.Average():F3} median_ms={timings[179]:F3} p95_ms={timings[341]:F3} worst_ms={timings.Last():F3} fps={1000/timings.Average():F2}";
                Debug.Log(line);File.WriteAllText(Path.Combine(output,"performance.txt"),line);
                recording=false;ResetPose();mode=0;
                if(!onHeadset)Application.Quit();
                return;
            }
            string task=Trials[n%Trials.Length];
            for(int i=0;i<2;i++){
                var l=legs[i];
                if(frame>0)maxDelta=Mathf.Max(maxDelta,Quaternion.Angle(previous[i],l.hip.rotation));
                previous[i]=l.hip.rotation;
                minFloor=Mathf.Min(minFloor,l.floor);
                bool support=task=="walk"?Mathf.Repeat(phase+i*.5f,1)<=.5f:i==1||motion!=0||task=="stand"||task=="calibrated";
                if(support)maxDrift=Mathf.Max(maxDrift,Mathf.Abs(l.floor));
                if(mode!=0)maxError=Mathf.Max(maxError,l.error);
                else maxMismatch=Mathf.Max(maxMismatch,Mathf.Abs(Quaternion.Angle(l.ThighFrame,l.CalfFrame)-l.angles[3]));
            }
            if(LegsOverlap)overlapFrames++;
            if(frame!=60)return;
            File.AppendAllText(Path.Combine(output,"motion.csv"),FormattableString.Invariant($"{variant},{task},61,{minFloor*1000:F3},{maxDrift*1000:F3},{maxError*1000:F3},{maxDelta:F3},{maxMismatch:F3},{overlapFrames},{StudyLegFields(legs[0],legs[1])}\n"));
            Advance();
        }
    }
}
