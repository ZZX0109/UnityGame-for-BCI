using UnityEngine;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.R4Interaction
{
    public sealed partial class InteractionLab
    {
        Vector2 scroll;
        bool fine, captureMotion;
        static readonly Color Mint=new Color(.41f,.94f,.83f);
        static string Describe(string code) => code switch
        {
            "grab"=>"已握住", "touch"=>"触碰", "push"=>"推动", "lift"=>"已抬升",
            "release"=>"主动释放", "placed"=>"已放稳", "lost"=>"失去持有", "slip"=>"滑脱",
            "handoff"=>"已交接", "physical_slip"=>"滑移超限脱落", "invalid_physics"=>"物理约束失效",
            "executor_gap"=>"约束记录不连续",
            "unverified_binding"=>"持有失效，仍有绑定", "unexpected_release"=>"意外脱落",
            "prior_contact_invalid"=>"原持有手接触失效", "sample_gap"=>"采样中断",
            "tracking"=>"追踪中断", "stale_step"=>"采样过期", "dwell"=>"确认接触中",
            "retry_pinch"=>"此物曾被占用，请重新合夹",
            "retry_grip"=>"夹具占用过此物，请松手后再握",
            "no_support"=>"等待对向支撑", "supported"=>"支撑有效", "lost_support"=>"支撑丢失",
            "invalid_candidate"=>"候选编号或手指数据无效", "duplicate_candidate"=>"同一步重复上报物体",
            "ambiguous"=>"多个候选等分", "handle_lost"=>"未持柄", "handle_opening"=>"正在松手",
            "grip_changed"=>"持柄已变更", "joint_lost"=>"夹持约束断开", "owned"=>"目标已被占用",
            "no_batch"=>"无本步夹头数据", "no_pair"=>"等待双侧接触", "different_targets"=>"夹头目标不同",
            "wrong_face"=>"工作面方向不符", "spacing"=>"间距不符", "penetration"=>"穿入过深",
            "open"=>"松夹", "rearm"=>"请重新松夹", "stable"=>"夹持稳定", "reset"=>"已重置",
            _=>"—"
        };

        void Caption(string value)
        {
            var former=GUI.contentColor;
            GUI.contentColor=Mint;
            GUILayout.Label(value,GUI.skin.box,GUILayout.ExpandWidth(true));
            GUI.contentColor=former;
        }
        void OnGUI()
        {
            DrawContactPoints();
            float width=Mathf.Min(Screen.width,322);
            var area=new Rect(10,10,width-12,Screen.height-20);
            var original=GUI.color;
            GUI.color=new Color(.035f,.084f,.137f,.97f);
            GUI.DrawTexture(area,Texture2D.whiteTexture);
            GUI.color=original;
            GUILayout.BeginArea(area);
            scroll=GUILayout.BeginScrollView(scroll);
            Caption("NEURALIFE    /    桌面交互    ·    模拟");
            GUI.enabled=!Running;
            layout=GUILayout.Toolbar(layout,layouts);
            captureMotion=GUILayout.Toggle(captureMotion,"记录持物轨迹  ·  本地分析");
            seed=GUILayout.Toolbar(seed==17?0:1,new[]{"种子 17","种子 81"})==0?17:81;
            GUI.enabled=true;
            GUILayout.BeginHorizontal();
            if(GUILayout.Button(Running?"重置并开始":"开始试次")) Begin();
            if(GUILayout.Button("结束") && Running) StopTrial();
            GUI.enabled=trace!=null;
            if(GUILayout.Button("导出快照")) ExportSnapshot();
            GUI.enabled=true;
            GUILayout.EndHorizontal();
            GUILayout.Label(status);
            if(PendingExports>0)
            {
                GUILayout.Label($"仅存于内存  ·  试次 {exports.TrialCount}  ·  快照 {exports.SnapshotCount}\n请在退出前重试");
                if(GUILayout.Button("重试导出")) Export();
            }
            if(Running && host.ManualContactReady)
            {
                hand=GUILayout.Toolbar(hand,new[]{"左手","右手"});
                GUILayout.BeginHorizontal();
                if(GUILayout.Button("‹")) focus=(focus+props.Count-1)%props.Count;
                var p=props[focus];
                var item=p.Spec;
                GUILayout.Label($"姿势参考   {item.Name} #{item.Id}");
                if(GUILayout.Button("›")) focus=(focus+1)%props.Count;
                GUILayout.EndHorizontal();
                var pose=item.Wrap?ManualGripPose.Wrap:ManualGripPose.Pinch;
                if(host.TryGetManualPropAim(Side,item.Id,pose,out var aim))
                {
                    GUILayout.Label("腕偏移 mm  "+(aim*1000).ToString("F1"));
                    if(GUILayout.RepeatButton("按住靠近参考位  ·  只移动手腕") && Event.current.type==EventType.Repaint)
                        Nudge(Vector3.ClampMagnitude(aim,Time.unscaledDeltaTime*.095f));
                }
                fine=GUILayout.Toggle(fine,"精调  ·  低速");
                GUILayout.BeginHorizontal();
                Move("左",Vector3.left); Move("右",Vector3.right);
                Move("上",Vector3.up); Move("下",Vector3.down);
                Move("远",Vector3.forward); Move("近",Vector3.back);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if(GUILayout.Button("转 −2°")) host.TryYawManualWrist(Side,-2);
                if(GUILayout.Button("转 +2°")) host.TryYawManualWrist(Side,2);
                if(GUILayout.Button("预形")) Pose(item.Id,pose,true);
                if(GUILayout.Button("握住")) Pose(item.Id,pose,false);
                if(GUILayout.Button("松手")) Pose(item.Id,null,false);
                GUILayout.EndHorizontal();
                ToolPanel();
                int n=0;
                foreach(var obj in props) if(obj.State.Scored) n++;
                Caption($"累计放稳 {n}    误抓 {errors}    额外抬升 {extra}    换物 {switches}");
                evidence=GUILayout.Toggle(evidence,"显示证据");
                if(evidence)
                {
                    bool closing=host.contactDriver.ManualIntent[hand];
                    string command=closing?"握住":"松开";
                    GUILayout.Label($"步 {step}   输入 {command}   判据  {Describe(attempts[hand].Reason)}");
                    var gate=gates[hand];
                    if(closing && freshStep[hand]==step && gate.Ranked)
                    {
                        string tied=gate.Leaders.Count>1?"  ·  并列 #"+string.Join("、#",gate.Leaders):"";
                        GUILayout.Label($"符合条件 {gate.QualifiedCount}  ·  满三步 {gate.ReadyCount}{tied}");
                    }
                    foreach(var obj in props)
                    {
                        var s=obj.State;
                        string state=s.OpeningSince.HasValue?"等待松手确认":s.Owner!=0?(s.Carried?"搬运":s.Lifted?"抬升":"持有"):
                            s.Dropped?"脱落":s.Settled?"已放稳":s.AwaitingRest?$"等待落稳 {s.Stable}/{obj.Spec.SettleSteps}":"自由";
                        if(s.Scored && !s.Settled) state+=" · 已计分";
                        if(obj.LastBoxInside.HasValue && (obj==p || s.Owner!=0))
                            state+=obj.LastBoxInside.Value?" · 已入圈":" · 未完全入圈";
                        string depth=s.Peak.HasValue?$"{s.Peak.Value*1000:F2} mm / {s.LongestPenetration} 步":"—";
                        GUILayout.Label($"#{obj.Spec.Id} {state}  穿入峰值 {depth}");
                    }
                }
            }
            FeedbackPanel();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void Move(string title,Vector3 direction)
        {
            if(GUILayout.RepeatButton(title) && Event.current.type==EventType.Repaint)
                Nudge(direction*(fine?.009f:.055f)*Time.unscaledDeltaTime);
        }
        void Nudge(Vector3 delta)
        {
            if(!host.TryNudgeManualWrist(Side,Vector3.ClampMagnitude(delta,.003f)))
                status="手腕受限，请微调";
        }
        void Pose(int id,ManualGripPose? pose,bool prepare)
        {
            bool close=pose.HasValue && !prepare;
            if(!close) Withdraw(hand);
            if(close && (step<=0 || freshStep[hand]!=step))
            {
                Withdraw(hand);
                status="追踪恢复后请重新握住";
                return;
            }
            if(!host.TrySetManualGripPose(Side,id,pose,prepare)) { status="手形请求被拒绝"; return; }
            if(!close) return;
            host.contactDriver.ManualIntent[hand]=true;
            requested[hand]=id;
        }
    }
}
