using System;
using System.IO;
using UnityEngine;
using UnityEngine.XR;
using static Neuralife.EyeTracking.EyeLabBoard;

namespace Neuralife.EyeTracking
{
    public sealed partial class NeuralifeEyeTrackingLab
    {
        EyeAblation study;
        GazeLog journal;
        string session,participant,order,arm,protocol,kind,zone;
        double since,nextPoll;
        int trial,seq,seed;
        bool blind;
        Vector2[] locations;
        int[] schedule;
        string CommandPath=>Path.Combine(Application.persistentDataPath,"eye01.cmd");
        internal static Vector2[] Holdout(int seed){
            var random=new System.Random(seed);
            var points=new Vector2[12];
            for(int i=0;i<12;i++){
                float x=(float)random.NextDouble(),y=(float)random.NextDouble();
                points[i]=i%2==0?new Vector2(20+70*x,15+55*y):new Vector2(315+31*x,90+92*y);
                points[i]=Vector2.Scale(points[i],new Vector2(i%4<2?1:-1,i%8<4?1:-1));
            }
            return points;
        }
        internal static int[] Schedule(int seed){
            var rng=new System.Random(seed);
            int[] ids={0,1,2,3,4,5,6,7,8};
            for(int i=8;i>0;i--){int j=rng.Next(i+1);(ids[i],ids[j])=(ids[j],ids[i]);}
            return ids;
        }
        bool StudyUpdate(){
            if(frame.Time>=nextPoll){
                nextPoll=frame.Time+.25;
                if(File.Exists(CommandPath)){
                    try{
                        var age=DateTime.UtcNow-File.GetLastWriteTimeUtc(CommandPath);
                        var command=File.ReadAllText(CommandPath).Trim();
                        File.Delete(CommandPath);
                        if(Math.Abs(age.TotalSeconds)<=20)Operator(command);
                        else Debug.LogWarning("[Eye01] expired operator request");
                    }catch(Exception e){Debug.LogWarning("[Eye01] "+e.Message);}
                }
            }
            if(study==null)return false;
            if(frame.Source!=GazeSource.OpenXREye||journal.Error!=null){StopStudy("input_or_log");return true;}
            double elapsed=frame.Time-since;
            // Sample the displayed stimulus before moving it for the next render.
            Physics.SyncTransforms();
            Vector3 goal=ui.Targets[index].Transform.position;
            bool fresh=study.Push(frame,ActiveMapping,goal,ray=>ui.Hit(ray)?.Id);
            var c=study.Channels[EyeAblation.Names.IndexOf(arm,StringComparison.Ordinal)];
            journal.Write(frame,"Eye01","sample",fresh?c.Hit:null,expected:Expected,stimulus:goal,
                angle:fresh?study.Channels[0].Error:double.NaN,
                result:$"trial={trial};seq={++seq};quality={study.Quality}"+(fresh?study.Fields():""));
            if(fresh&&c.Event!=null&&(kind=="select"||kind=="observe")){
                journal.Write(frame,"Eye01","confirm",c.Event,expected:Expected,sourceTime:frame.InputTime,
                    result:$"trial={trial};seq={seq}");
                ui.Notice.text=T("已确认 ","Confirmed ")+c.Event;
            }
            if(fresh&&!blind){
                ui.Cursor(ui.Intersection(c.Ray),null,null);
                ui.RawEye(ui.Intersection(frame.Ray));
            }else if(!frame.Valid){ui.Cursor(null,null,null);ui.RawEye(null);}
            if(kind=="dynamic")MoveBall((float)elapsed);
            double duration=kind=="static"?2:kind=="dynamic"?15:4;
            if(elapsed>=duration){
                journal.Write(frame,"Eye01","trial_end",result:"trial="+trial);
                if(++trial==(protocol=="AD"?53:35))StopStudy("complete");
                else ShowStudyTrial();
            }
            return true;
        }
        // Explicit operator acknowledgement via a single-use file. No dwell, eye or pinch can write a fit.
        internal void Operator(string command){
            string[] v=command.Split(' ');
            if(v.Length<2||v[0]!="CONFIRM")return;
            string op=v[1];
            if(op=="stop"){StopStudy("operator");return;}
            if(Running||study!=null||!stereoLayout||sensor.source!=GazeSource.OpenXREye)return;
            switch(op){
                case "calibrate":StartAlignment();return;
                case "retry":if(check?.CanRepeat==true){check=check.Repeat();readyAt=double.NaN;Switch(task);}return;
                case "diagnose":OpenDiagnostics();return;
                case "next":if(diagnostic)MoveReference();return;
                case "left":Nudge(Vector2.left);return;
                case "right":Nudge(Vector2.right);return;
                case "up":Nudge(Vector2.up);return;
                case "down":Nudge(Vector2.down);return;
                case "zero":Nudge(Vector2.zero);return;
                case "done":if(diagnostic)Options();return;
                case "system":sensor.OpenCalibration();return;
                case "raw":if(check?.Failed==true){check.TryRaw();Switch(task);}return;
                case "start":break;
                default:return;
            }
            if(v.Length!=8||Checking||diagnostic||!frame.Valid||!frame.HeadTracked||
               !System.Text.RegularExpressions.Regex.IsMatch(v[2],"^P[0-9]{3,6}$")||
               !(v[3]=="AD"||v[3].Length==1&&"ABCDX".Contains(v[3]))||
               !(v[4]=="AD"||v[4]=="DA")||!int.TryParse(v[5],out seed)||
               !int.TryParse(v[7],out int mask)||mask<0||mask>31)
            {Debug.LogWarning("[Eye01] blocked: check arguments, calibration and eye signal");return;}
            participant=v[2];protocol=v[3];order=v[4];blind=v[6]!="show";
            session=Guid.NewGuid().ToString("N");
            journal=new GazeLog("Eye01");
            study=new EyeAblation((Layers)mask);
            locations=Holdout(seed);schedule=Schedule(seed);
            trial=seq=0;distanceIndex=1;useFast=false;pathSeed=17;
            task=EyeTask.NinePoints;LayoutPanel();
            ui.Layout(Phase.Playing,profileButton,false,false);
            ui.Start.Show(false);ui.Finger(null);ui.Cursor(null,null,null);ui.RawEye(null);
            bool Controller(XRNode n)=>InputDevices.GetDeviceAtXRNode(n).TryGetFeatureValue(CommonUsages.triggerButton,out _)
                ||InputDevices.GetDeviceAtXRNode(n).TryGetFeatureValue(CommonUsages.trigger,out _);
            sensor.ReadPinch();
            journal.Write(frame,"Eye01","begin",result:
                $"session={session};participant={participant};build={Application.buildGUID};origin=Live;value=measured_ray_derived_angles;clock=realtime;units=m_deg_s;hand=none;protocol={protocol};order={order};seed={seed};blind={blind};custom={mask};dwell_s=0.8;board_m=1.8;zoom={GazeLog.Number(panelZoom)};hands_permission={sensor.CanReadHand};hands_tracked={sensor.HandsTracked};controller_l={Controller(XRNode.LeftHand)};controller_r={Controller(XRNode.RightHand)}"+
                sensor.TrialMetadata()+(ActiveMapping?.Metadata??";app_calibration=none"));
            Debug.Log("[Eye01] study started, session="+session);
            ShowStudyTrial();
        }
        void ShowStudyTrial(){
            study.Break();since=frame.Time;
            bool interact=trial>=17;
            int slot=Math.Max(0,trial-17)%18;
            bool observe=slot%2==1;
            arm=protocol=="AD"?order[trial<35?0:1].ToString():protocol;
            kind=trial<12?"static":trial<17?"dynamic":observe?"observe":"select";
            index=interact?schedule[(slot/2+(observe?4:0))%9]:0;
            zone=trial<12?(trial%2==0?"center":"edge"):trial<17?"path":index==4?"center":"edge";
            if(kind=="dynamic")path=(PursuitPath)(trial-12);
            for(int i=0;i<9;i++){
                var b=ui.Targets[i];b.Show(interact||i==0);
                b.Move((i%3-1)*298,-12+(1-i/3)*180);
                ui.Shape(b,0,interact?76:51);
                b.Label.text=interact?(i+1).ToString():"+";
                b.Tint(i==index?Gold:Hex(0x27495c));b.Label.color=i==index?Ink:White;
            }
            if(trial<12)ui.Targets[0].Move(locations[trial].x,locations[trial].y);
            if(kind=="dynamic")MoveBall(0);
            ui.Title.text="Eye 01   "+(trial+1)+" / "+(protocol=="AD"?53:35)+(blind?"":"    "+arm);
            ui.Hint.text=!interact?T("请看金色目标","Follow the gold target"):
                observe?T("只观察，禁止选择","Observe only. Do not select."):T("注视金色目标 0.8 秒","Select gold by dwelling 0.8 s");
            ui.State.text=ui.Notice.text="";
            journal.Write(frame,"Eye01","trial",expected:Expected,stimulus:ui.Targets[index].Transform.position,
                result:$"trial={trial};arm={arm};kind={kind};zone={zone};position="+(trial<12?"p"+trial:trial<17?path.ToString():Expected)+
                    ";block="+(trial<17?0:trial<35?1:2)+";mask="+(int)study.Channels[EyeAblation.Names.IndexOf(arm,StringComparison.Ordinal)].Request);
        }
        void StopStudy(string why){
            if(study==null)return;
            journal.Write(frame,"Eye01","end",result:"reason="+why);
            journal.Dispose();study=null;
            LastFile=journal.FilePath;LastResult=journal.Error??("Eye 01 "+why);
            ui.RawEye(null);RefreshStage();displayNext=0;
        }
    }
}
