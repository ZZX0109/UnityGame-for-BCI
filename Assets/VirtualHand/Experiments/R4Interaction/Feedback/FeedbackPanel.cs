using UnityEngine;
using UnityEngine.XR;
using Neuralife.VirtualHand;

namespace Neuralife.R4Interaction
{
    public sealed partial class InteractionLab
    {
        readonly PatchSample[,] display=new PatchSample[2,8];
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

        partial void StopFeedback()
        {
            InputDevices.deviceDisconnected-=Disconnect;
            observer?.Stop();
            observer=null;
            consent=false;
            suspended=true;
            System.Array.Clear(display,0,display.Length);
        }
        void Disconnect(InputDevice device) => StopFeedback();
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
                            var s=jawFeedback.Sample(side,p.Spec.Id,toolId,6+j,p.State,tip.Id,tip.Depth,
                                pair.Right==pair.Left?pair.Slip:(float?)null);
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
            observer.Observe(step,s);
            var current=display[s.Side-1,s.Zone];
            if(s.Valid && (!current.Valid || s.Gap<current.Gap)) display[s.Side-1,s.Zone]=s;
        }
        string lastHint, translatedHint;
        static string FeedbackStatus(string code)
        {
            switch(code)
            {
                case "no_data": return "数据无效，未发提示";
                case "silent": return "静默";
                case "visual": return "仅视觉";
                case "cooldown": return "冷却中";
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
            if(mode==FeedbackMode.Controller && consent && GUILayout.Button("立即停止反馈")) { StopFeedback(); return; }
            for(int z=0;z<(toolId==0?6:8);z++)
            {
                var s=display[hand,z];
                bool near=s.Valid && s.Gap<=.001f;
                bool deep=s.Valid && s.Gap<-.002f;
                string text=!s.Valid?"无数据":deep?"穿入":s.Dropped?"脱落":!near?"分离":
                    s.Slip>=.0018f?"滑移":s.Held?"持有":"接触";
                var color=GUI.contentColor;
                GUI.contentColor=deep || s.Slip>=.0018f || s.Dropped?new Color(1,.55f,.32f):near?Mint:Color.gray;
                GUILayout.Label($"{zones[z]}    {text}    "+(s.Valid && !deep?$"{s.Proxy.Value:F2}   #{s.Id}":"—"));
                GUI.contentColor=color;
            }
        }

        void DrawContactPoints()
        {
            if(!Running || mode==FeedbackMode.Off || observer==null || !host.experimentCamera) return;
            var color=GUI.contentColor;
            for(int z=0;z<8;z++)
            {
                var s=display[hand,z];
                if(!s.Valid || s.Gap>.001f || !s.X.HasValue) continue;
                var pt=host.experimentCamera.WorldToScreenPoint(new Vector3(s.X.Value,s.Y.Value,s.Z.Value));
                GUI.contentColor=s.Gap<-.002f?Color.red:Mint;
                if(pt.z>0) GUI.Label(new Rect(pt.x-16,Screen.height-pt.y-9,110,26),"● "+zones[z]);
            }
            GUI.contentColor=color;
        }
    }
}
