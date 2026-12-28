using UnityEngine;
using UnityEngine.XR;
using Neuralife.VirtualHand;

namespace Neuralife.R4Interaction
{
    public sealed partial class InteractionLab
    {
        readonly PatchDisplay[,] display=new PatchDisplay[2,8];
        readonly string[] zones={"拇指","食指","中指","无名指","小指","掌面","夹头 A","夹头 B"};
        readonly string[] modes={"静默","视觉","模拟","无设备","XR"};
        FeedbackMode mode;
        HintObserver observer;
        JawFeedback jawFeedback;
        bool consent,suspended;
        FeedbackMode EffectiveMode => mode==FeedbackMode.Controller && !consent?FeedbackMode.Visual:mode;

        partial void StartFeedback()
        {
            suspended=false;
            jawFeedback=default;
            var chosen=EffectiveMode;
            observer=new HintObserver(trace,chosen,Time.fixedDeltaTime,
                chosen==FeedbackMode.Controller?new ControllerPulse():null);
            if(chosen==FeedbackMode.Controller) InputDevices.deviceDisconnected+=Disconnect;
        }

        partial void StopFeedback() => EndObservation(FeedbackStop.TrialEnd);
        void EndObservation(FeedbackStop reason)
        {
            InputDevices.deviceDisconnected-=Disconnect;
            observer?.Stop(reason);
            trace?.CloseFeedback(step,reason);
            observer=null;
            consent=false;
            suspended=true;
            System.Array.Clear(display,0,display.Length);
        }
        void Disconnect(InputDevice device) => EndObservation(FeedbackStop.Disconnected);
        partial void ReadFeedback()
        {
            if(mode==FeedbackMode.Off || observer==null) return;
            if(!observer.BeginStep(step,freshStep[0]==step,freshStep[1]==step))
            {
                StopFeedback();
                return;
            }
            System.Array.Clear(display,0,display.Length);
            if(handle) jawFeedback.Begin(step,handle.Grip,toolFresh && !pair.HandleOpening);
            for(int h=0;h<2;h++)
            {
                int side=h+1;
                var sampler=host.ManualSampler((SeatedHandSide)side);
                foreach(var p in props)
                {
                    bool ok=p.TryPatch(h,step,out var close);
                    for(int zone=0;zone<6;zone++)
                    {
                        var s=new PatchSample{Side=side,Id=p.Spec.Id,Tool=toolId,Zone=zone,
                            Held=p.Hand==side && p.Fresh,Dropped=p.State.DroppedBy(side,false),
                            Slip=p.Hand==side && p.Fresh?p.Slip:null};
                        if(ok && zone<5)
                        {
                            var sample=close.Sample(zone);
                            if(sample.Valid) Locate(ref s,sample.HandSurfaceWorldM,sample.Surface.SignedDistanceM);
                        }
                        if(ok && zone==5 && sampler && sampler.TryReadPalmPatch(
                            p.Geometry,out var point,out float gapM)) Locate(ref s,point,gapM);
                        ReadPatch(s);
                    }
                    // Update both histories. On a handoff the former owner gets
                    // the loss without a proxy, the new owner starts from rest.
                    if(p.Spec.ToolTarget && handle)
                    {
                        for(int j=0;j<2;j++)
                        {
                            var tip=j==0?leftTip:rightTip;
                            var s=jawFeedback.Sample(side,p.Spec.Id,toolId,6+j,p.State,tip.WorkingFace?tip.Id:0,tip.Depth,
                                pair.SlipFor(p.Spec.Id));
                            if(s.Valid) Locate(ref s,tip.World,s.Gap.Value);
                            ReadPatch(s);
                        }
                    }
                }
            }
        }

        static void Locate(ref PatchSample s,Vector3 at,float distance)
        {
            s.Gap=distance; s.X=at.x; s.Y=at.y; s.Z=at.z;
        }
        void ReadPatch(PatchSample s)
        {
            display[s.Side-1,s.Zone].Include(s,observer.Observe(step,s));
        }
        static string ContactLabel(PatchStatus status) => status switch
        {
            PatchStatus.Pending=>"确认中", PatchStatus.Touch=>"接触", PatchStatus.Held=>"持有",
            PatchStatus.Stable=>"稳定", PatchStatus.Sliding=>"滑移", PatchStatus.Drop=>"脱落",
            PatchStatus.Penetrating=>"穿入", PatchStatus.Separated=>"分离", PatchStatus.Released=>"释放",
            _=>"无数据"
        };

        string lastHint, translatedHint;
        static string FeedbackStatus(string code)
        {
            switch(code)
            {
                case "no_data": return "数据无效，未发提示";
                case "silent": return "静默";
                case "visual": return "仅视觉";
                case "cooldown": return "冷却中";
                case "continuing": return "同物持续，未重复提示";
                case "unsupported": return "不支持";
                case "simulated": return "模拟接收";
                case "refused": return "已拒绝";
                case "driver_ack": return "驱动接受";
                case "driver_refused": return "驱动拒绝";
                default: return "—";
            }
        }
        partial void FeedbackPanel()
        {
            Caption("接触反馈    /    无量纲代理  0 – 1");
            GUI.enabled=!Running;
            mode=(FeedbackMode)GUILayout.Toolbar((int)mode,modes);
            if(mode==FeedbackMode.Controller)
                consent=GUILayout.Toggle(consent,"允许本次控制器振动 · 非力反馈");
            else consent=false;

            GUI.enabled=true;
            if(!Running || mode==FeedbackMode.Off) return;
            if(suspended || observer==null) { GUILayout.Label("已停输出  ·  请重新开试次"); return; }
            if(lastHint!=observer.LastHint[hand])
            {
                lastHint=observer.LastHint[hand];
                translatedHint=lastHint.Replace("first","首次接触").Replace("stable","稳定")
                    .Replace("slip","滑移").Replace("drop","脱落").Replace("invalid","失效").Replace("release","释放");
            }
            GUILayout.Label("最近提示   "+translatedHint+"   /   "+FeedbackStatus(observer.Receipts[hand]));
            if(mode==FeedbackMode.Controller && consent && GUILayout.Button("立即停止反馈")) { EndObservation(FeedbackStop.User); return; }
            for(int z=0;z<(toolId==0?6:8);z++)
            {
                var patch=display[hand,z];
                var s=patch.Sample;
                string text=ContactLabel(patch.Status)+(patch.Multiple?" · 多物":"");
                string value=s.Proxy.HasValue?$"{s.Proxy.Value:F2}":"—";
                if(s.Id>0) value+=$"   #{s.Id}";
                var color=GUI.contentColor;
                GUI.contentColor=patch.Status>=PatchStatus.Sliding?new Color(1,.55f,.32f):
                    patch.Status>=PatchStatus.Pending?Mint:Color.gray;
                GUILayout.Label($"{zones[z]}    {text}    {value}");
                GUI.contentColor=color;
            }
        }

        void DrawContactPoints()
        {
            if(!Running || mode==FeedbackMode.Off || observer==null || !host.experimentCamera) return;
            var color=GUI.contentColor;
            for(int z=0;z<8;z++)
            {
                var patch=display[hand,z];
                var s=patch.Sample;
                if(!s.Valid || patch.Status<=PatchStatus.Separated || patch.Status==PatchStatus.Released ||
                    !s.X.HasValue || !s.Y.HasValue || !s.Z.HasValue) continue;
                var pt=host.experimentCamera.WorldToScreenPoint(new Vector3(s.X.Value,s.Y.Value,s.Z.Value));
                GUI.contentColor=patch.Status>=PatchStatus.Sliding?Color.red:Mint;
                if(pt.z>0) GUI.Label(new Rect(pt.x-16,Screen.height-pt.y-9,110,26),"● "+zones[z]);
            }
            GUI.contentColor=color;
        }
    }
}
