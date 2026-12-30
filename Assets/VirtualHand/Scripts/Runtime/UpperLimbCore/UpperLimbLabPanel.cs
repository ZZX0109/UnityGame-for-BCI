using Neuralife.VirtualHand;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Neuralife.VirtualHand.UpperLimb
{
    public enum UpperLimbLabControlMode
    {
        JointControl = 0,
        EndEffectorIk = 1,
        BimanualCoordination = 2,
        Replay = 3
    }

    /// <summary>Runtime desktop control panel for the four UpperLimbLab modes.</summary>
    [AddComponentMenu("Neuralife/Virtual Hand/Upper Limb/Lab Panel")]
    [DisallowMultipleComponent]
    public sealed class UpperLimbLabPanel : MonoBehaviour
    {
        const string DemoHubScenePath = "Assets/VirtualHand/Scenes/NeuralifeDemoHub.unity";
        const string PoseSnapshotFileName = "upper-limb-pose-v2.json";
        const string LegacyPoseSnapshotFileName = "upper-limb-pose-v1.json";
        static readonly string[] HandControlLabels =
        {
            "拇指 MCP", "拇指 PIP", "拇指 DIP", "拇指对掌",
            "食指 MCP", "食指 PIP", "食指 DIP", "食指张合",
            "中指 MCP", "中指 PIP", "中指 DIP", "中指张合",
            "无名指 MCP", "无名指 PIP", "无名指 DIP", "无名指张合",
            "小指 MCP", "小指 PIP", "小指 DIP", "小指张合"
        };

        public BilateralUpperLimbController controller;
        public UpperLimbReplayPlayer replayPlayer;
        public UpperLimbTraceRecorder traceRecorder;
        public UpperLimbLabDiagnostics diagnostics;
        public UpperLimbLabCamera cameraController;
        public UpperLimbPhysicalGraspPort physicalGraspPort;
        public UpperLimbLabControlMode mode = UpperLimbLabControlMode.JointControl;
        [SerializeField] string returnScenePath = DemoHubScenePath;

        bool IsAcceptanceView => returnScenePath != DemoHubScenePath;
        string ReturnLabel => IsAcceptanceView ? "返回验收入口" : "返回演示中心";

        Vector2 _scroll;
        Vector3 _leftTarget;
        Vector3 _rightTarget;
        Quaternion _leftRotation = Quaternion.identity;
        Quaternion _rightRotation = Quaternion.identity;
        float _sharedHeight = 0.48f;
        float _sharedForward = 0.48f;
        float _handSeparation = 0.36f;
        bool _bimanualIndependentTargets;
        bool _targetsInitialized;
        bool _panelCollapsed = true;
        internal float OccupiedWidth => _panelCollapsed || !isActiveAndEnabled || !controller
            ? 0f : Mathf.Min(720f, Screen.width - 24f) + 12f;
        string _notice = "";

        void Start()
        {
            if (!controller) controller = GetComponent<BilateralUpperLimbController>();
            if (!replayPlayer) replayPlayer = GetComponent<UpperLimbReplayPlayer>();
            if (!traceRecorder) traceRecorder = GetComponent<UpperLimbTraceRecorder>();
            if (!traceRecorder && controller)
                traceRecorder = controller.GetComponent<UpperLimbTraceRecorder>();
            if (!diagnostics) diagnostics = GetComponent<UpperLimbLabDiagnostics>();
            if (!cameraController) cameraController = GetComponent<UpperLimbLabCamera>();
            if (!physicalGraspPort) physicalGraspPort = GetComponent<UpperLimbPhysicalGraspPort>();
            if (IsAcceptanceView)
            {
                mode = UpperLimbLabControlMode.JointControl;
                _panelCollapsed = false;
            }
        }

        void OnGUI()
        {
            if (!controller)
                return;
            EnsureTargetState();
            if (_panelCollapsed)
            {
                GUILayout.BeginArea(new Rect(12f, 12f, 270f, 42f), GUI.skin.box);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("显示控制面板", GUILayout.ExpandHeight(true)))
                    _panelCollapsed = false;
                if (GUILayout.Button(ReturnLabel, GUILayout.ExpandHeight(true)))
                    ReturnToDemoHub();
                GUILayout.EndHorizontal();
                GUILayout.EndArea();
                return;
            }

            float width = Mathf.Min(720f, Screen.width - 24f);
            float height = Mathf.Min(900f, Screen.height - 24f);
            GUILayout.BeginArea(new Rect(12f, 12f, width, height), GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label("NEURALIFE  /  UPPER LIMB LAB", GUI.skin.box, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(ReturnLabel, GUILayout.Width(120f)))
                ReturnToDemoHub();
            if (GUILayout.Button("收起面板", GUILayout.Width(96f)))
                _panelCollapsed = true;
            GUILayout.EndHorizontal();
            GUILayout.Label(IsAcceptanceView ? "双侧关节与手指控制" :
                "双侧 10 通道（手臂 7 + 锁骨 3）· FK / 7-DOF IK · 20 通道手指 · motion frame v4");
            DrawToolbar();
            GUILayout.Label("ROM: 工程仿真范围，不代表临床正常值或个体处方。骨骼长度来自当前绑定姿态。", GUI.skin.box);
            _scroll = GUILayout.BeginScrollView(_scroll, false, true);

            switch (mode)
            {
                case UpperLimbLabControlMode.JointControl:
                    DrawJointControls();
                    break;
                case UpperLimbLabControlMode.EndEffectorIk:
                    DrawEndEffectorControls();
                    break;
                case UpperLimbLabControlMode.BimanualCoordination:
                    DrawBimanualControls();
                    break;
                case UpperLimbLabControlMode.Replay:
                    DrawReplayControls();
                    break;
            }
            if (!IsAcceptanceView)
                DrawSpatialTargetControls();

            GUILayout.EndScrollView();
            DrawStatus();
            GUILayout.EndArea();
        }

        /// <summary>Returns to the demo hub, unloading this lab's isolated runtime chain.</summary>
        public bool ReturnToDemoHub()
        {
            if (SceneUtility.GetBuildIndexByScenePath(returnScenePath) < 0)
            {
                _notice = "返回场景未加入 Build Settings。";
                return false;
            }

            AsyncOperation load = SceneManager.LoadSceneAsync(returnScenePath, LoadSceneMode.Single);
            if (load == null)
            {
                _notice = "无法返回入口场景。";
                return false;
            }
            return true;
        }

        void DrawToolbar()
        {
            if (!IsAcceptanceView)
            {
                GUILayout.BeginHorizontal();
                DrawModeButton("关节", UpperLimbLabControlMode.JointControl);
                DrawModeButton("末端 IK", UpperLimbLabControlMode.EndEffectorIk);
                DrawModeButton("双侧协调", UpperLimbLabControlMode.BimanualCoordination);
                DrawModeButton("回放", UpperLimbLabControlMode.Replay);
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(cameraController && cameraController.IsFirstPerson ? "切到第三人称" : "切到第一人称"))
            {
                cameraController?.ToggleView();
                if (cameraController && cameraController.IsFirstPerson) _panelCollapsed = true;
            }
            if (GUILayout.Button(diagnostics && diagnostics.ShowDiagnostics ? "隐藏骨骼诊断" : "显示骨骼诊断"))
            {
                if (diagnostics) diagnostics.ShowDiagnostics = !diagnostics.ShowDiagnostics;
            }
            if (GUILayout.Button("复位中立"))
            {
                _notice = controller.ResetToNeutral()
                    ? "双侧上肢与手指已请求平滑回到中立开放位。"
                    : "控制器尚未就绪，无法复位。";
            }
            if (GUILayout.Button(controller.MotionPaused ? "继续运动" : "暂停运动"))
            {
                if (controller.MotionPaused) controller.ResumeMotion();
                else controller.PauseMotion();
                _notice = controller.MotionPaused ? "运动已暂停，当前姿态保持。" : "运动已恢复。";
            }
            if (GUILayout.Button("取消当前轨迹"))
            {
                controller.CancelMotion();
                _notice = "当前轨迹已取消，双侧保持在当前姿态。";
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存完整姿态")) SavePoseSnapshot();
            if (GUILayout.Button("恢复完整姿态")) RestorePoseSnapshot();
            if (GUILayout.Button("安全回中立"))
                _notice = controller.RecoverToNeutral()
                    ? "已请求受速度与加速度限制的中立恢复轨迹。"
                    : "控制器尚未就绪，无法启动恢复轨迹。";
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("躯干记录模式：", GUILayout.Width(105f));
            DrawTrunkModeButton("固定参考", UpperLimbTrunkMode.FixedReference);
            DrawTrunkModeButton("自由参考", UpperLimbTrunkMode.FreeReference);
            DrawTrunkModeButton("代偿记录", UpperLimbTrunkMode.CompensationRecord);
            GUILayout.EndHorizontal();
        }

        void DrawTrunkModeButton(string label, UpperLimbTrunkMode value)
        {
            Color previous = GUI.backgroundColor;
            if (controller.TrunkMode == value) GUI.backgroundColor = new Color(0.35f, 0.68f, 0.92f);
            if (GUILayout.Button(label, GUILayout.Height(28f))) controller.SetTrunkMode(value);
            GUI.backgroundColor = previous;
        }

        void DrawModeButton(string label, UpperLimbLabControlMode selected)
        {
            Color previous = GUI.backgroundColor;
            if (mode == selected) GUI.backgroundColor = new Color(0.35f, 0.68f, 0.92f);
            if (GUILayout.Button(label, GUILayout.Height(32f)))
                mode = selected;
            GUI.backgroundColor = previous;
        }

        void DrawJointControls()
        {
            GUILayout.BeginHorizontal();
            DrawJointSide(SeatedHandSide.Left);
            DrawJointSide(SeatedHandSide.Right);
            GUILayout.EndHorizontal();
            GUILayout.Label("双侧各 7 个上肢关节与 3 个锁骨通道；模型无独立肩胛骨。锁骨范围为工程仿真值，不代表临床 ROM。", GUI.skin.box);
            GUILayout.Label("双手 20 通道独立控制 · 0–1 归一化；拇指对掌与各指张合的 0.5 为中位。", GUI.skin.box);
            GUILayout.BeginHorizontal();
            DrawHandControlSide(SeatedHandSide.Left);
            DrawHandControlSide(SeatedHandSide.Right);
            GUILayout.EndHorizontal();
        }

        void DrawHandControlSide(SeatedHandSide side)
        {
            bool left = side == SeatedHandSide.Left;
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.MinWidth(300f));
            GUILayout.Label(left ? "左手 · 20 个独立控制通道" : "右手 · 20 个独立控制通道", GUI.skin.box);
            for (int channel = 0; channel < HandControlLabels.Length; channel++)
            {
                float current = controller.GetHandControlValue(side, channel);
                float next = Slider(HandControlLabels[channel], current,
                    new UpperLimbAngleRange(0f, 1f));
                if (Mathf.Abs(next - current) > 0.001f &&
                    controller.TrySetHandControl(side, channel, next))
                    _notice = (left ? "左" : "右") + "手 " + HandControlLabels[channel] + " 已独立更新；上肢目标未改变。";
            }
            GUILayout.EndVertical();
        }

        void DrawJointSide(SeatedHandSide side)
        {
            bool left = side == SeatedHandSide.Left;
            UpperLimbJointAngles target = left ? controller.leftTarget : controller.rightTarget;
            UpperLimbRomProfile profile = controller.romProfile;
            bool supportsClavicle = controller.bodyController &&
                controller.bodyController.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry) &&
                geometry.supportsClavicleArticulation;
            bool changed = false;
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.MinWidth(300f));
            GUILayout.Label(left ? "左上肢 · 独立关节控制" : "右上肢 · 独立关节控制", GUI.skin.box);
            for (int dof = 0; dof < 10; dof++)
            {
                if (dof >= 7 && !supportsClavicle)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(GetDofLabel(dof));
                    GUILayout.Label("当前模型未绑定独立锁骨", GUILayout.Width(190f));
                    GUILayout.EndHorizontal();
                    continue;
                }
                UpperLimbAngleRange range = GetRange(profile, dof);
                float value = Slider(GetDofLabel(dof), target.Get(dof), range);
                if (Mathf.Abs(value - target.Get(dof)) > 0.001f)
                {
                    target = target.With(dof, value);
                    changed = true;
                }
            }
            if (changed)
            {
                if (controller.TrySetJointAngles(side, target, out _, out bool clamped) && clamped)
                    _notice = (left ? "左" : "右") + "侧已按 ROM 范围裁剪。";
            }
            GUILayout.EndVertical();
        }

        void DrawEndEffectorControls()
        {
            GUILayout.Label("目标位置与朝向均在骨盆参考系中输入；每次拖动只提交新目标，求解器保留上帧连续性。", GUI.skin.box);
            GUILayout.BeginHorizontal();
            DrawEndEffectorSide(SeatedHandSide.Left);
            DrawEndEffectorSide(SeatedHandSide.Right);
            GUILayout.EndHorizontal();
        }

        void DrawEndEffectorSide(SeatedHandSide side)
        {
            bool left = side == SeatedHandSide.Left;
            ref Vector3 target = ref (left ? ref _leftTarget : ref _rightTarget);
            ref Quaternion rotation = ref (left ? ref _leftRotation : ref _rightRotation);
            Vector3 previousTarget = target;
            Quaternion previousRotation = rotation;
            bool changed = DrawEndEffectorTargetEditor(side);
            if (!changed) return;
            if (controller.TrySetWristTarget(side, target, rotation, out UpperLimbIkResult result))
            {
                _notice = (left ? "左" : "右") + "IK: " + result.status +
                          " · 位置残差 " + result.positionResidualM.ToString("F3") + " m · 朝向残差 " +
                          result.orientationResidualDeg.ToString("F1") + "° · 肘部方向残差 " +
                          result.elbowPoleResidualM.ToString("F3") + " m";
                return;
            }
            target = previousTarget;
            rotation = previousRotation;
            _notice = (left ? "左" : "右") + "腕目标未通过 IK，已恢复到上次接受值。";
        }

        bool DrawEndEffectorTargetEditor(SeatedHandSide side)
        {
            bool left = side == SeatedHandSide.Left;
            ref Vector3 target = ref (left ? ref _leftTarget : ref _rightTarget);
            ref Quaternion rotation = ref (left ? ref _leftRotation : ref _rightRotation);
            bool changed = false;
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.MinWidth(300f));
            GUILayout.Label(left ? "左腕末端目标 (m)" : "右腕末端目标 (m)", GUI.skin.box);
            changed |= EditPosition("X", ref target.x, -0.85f, 0.85f);
            changed |= EditPosition("Y", ref target.y, -0.25f, 1.45f);
            changed |= EditPosition("Z", ref target.z, -0.75f, 0.95f);
            Vector3 euler = rotation.eulerAngles;
            float pitch = Slider("俯仰", SignedAngle(euler.x), new UpperLimbAngleRange(-90f, 90f));
            float yaw = Slider("偏航", SignedAngle(euler.y), new UpperLimbAngleRange(-180f, 180f));
            float roll = Slider("滚转", SignedAngle(euler.z), new UpperLimbAngleRange(-90f, 90f));
            if (Mathf.Abs(pitch - SignedAngle(euler.x)) > 0.001f ||
                Mathf.Abs(yaw - SignedAngle(euler.y)) > 0.001f ||
                Mathf.Abs(roll - SignedAngle(euler.z)) > 0.001f)
            {
                rotation = Quaternion.Euler(pitch, yaw, roll);
                changed = true;
            }
            GUILayout.EndVertical();
            return changed;
        }

        void DrawBimanualControls()
        {
            GUILayout.Label("双侧协调支持共同搬运和左右独立目标；独立目标会在两侧都通过 IK 后一起提交。", GUI.skin.box);
            GUILayout.BeginHorizontal();
            DrawBimanualTargetModeButton("共同搬运", !_bimanualIndependentTargets, false);
            DrawBimanualTargetModeButton("左右独立目标", _bimanualIndependentTargets, true);
            GUILayout.EndHorizontal();

            if (_bimanualIndependentTargets)
            {
                Vector3 previousLeftTarget = _leftTarget;
                Vector3 previousRightTarget = _rightTarget;
                Quaternion previousLeftRotation = _leftRotation;
                Quaternion previousRightRotation = _rightRotation;
                GUILayout.BeginHorizontal();
                bool leftChanged = DrawEndEffectorTargetEditor(SeatedHandSide.Left);
                bool rightChanged = DrawEndEffectorTargetEditor(SeatedHandSide.Right);
                GUILayout.EndHorizontal();
                if (leftChanged || rightChanged)
                {
                    bool accepted = controller.TrySetBilateralWristTargets(
                        _leftTarget, _leftRotation, _rightTarget, _rightRotation,
                        out UpperLimbIkResult leftResult, out UpperLimbIkResult rightResult);
                    if (accepted)
                    {
                        _notice = "左右独立目标已一起提交：" + leftResult.status + " / " + rightResult.status +
                                  "；位置残差 " + leftResult.positionResidualM.ToString("F3") + "/" +
                                  rightResult.positionResidualM.ToString("F3") + " m，朝向残差 " +
                                  leftResult.orientationResidualDeg.ToString("F1") + "/" +
                                  rightResult.orientationResidualDeg.ToString("F1") + "°。";
                    }
                    else
                    {
                        _leftTarget = previousLeftTarget;
                        _rightTarget = previousRightTarget;
                        _leftRotation = previousLeftRotation;
                        _rightRotation = previousRightRotation;
                        _notice = "至少一侧目标未通过 IK，双侧目标均恢复到上次接受值。";
                    }
                }
            }
            else
            {
                float previousHeight = _sharedHeight;
                float previousForward = _sharedForward;
                float previousHandSeparation = _handSeparation;
                bool changed = false;
                GUILayout.BeginVertical(GUI.skin.box);
                changed |= EditScalar("共同高度 (m)", ref _sharedHeight, 0.15f, 1.15f);
                changed |= EditScalar("共同前伸 (m)", ref _sharedForward, -0.10f, 0.80f);
                changed |= EditScalar("双手间距 (m)", ref _handSeparation, 0.08f, 0.95f);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("共同前伸"))
                {
                    _sharedHeight = 0.50f;
                    _sharedForward = 0.50f;
                    changed = true;
                }
                if (GUILayout.Button("镜像到肩宽"))
                {
                    _handSeparation = 0.36f;
                    changed = true;
                }
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();

                if (changed)
                {
                    float half = _handSeparation * 0.5f;
                    Vector3 nextLeftTarget = new Vector3(-half, _sharedHeight, _sharedForward);
                    Vector3 nextRightTarget = new Vector3(half, _sharedHeight, _sharedForward);
                    bool accepted = controller.TrySetBilateralWristTargets(
                        nextLeftTarget, _leftRotation, nextRightTarget, _rightRotation,
                        out _, out _);
                    if (accepted)
                    {
                        _leftTarget = nextLeftTarget;
                        _rightTarget = nextRightTarget;
                        _notice = "双侧目标已同步提交；左右关节状态仍分别保留。";
                    }
                    else
                    {
                        _sharedHeight = previousHeight;
                        _sharedForward = previousForward;
                        _handSeparation = previousHandSeparation;
                        _notice = "至少一侧目标未通过求解，双侧目标与联动参数均保持不变。";
                    }
                }
            }
            GUILayout.BeginHorizontal();
            DrawCurrentPoseSummary(SeatedHandSide.Left);
            DrawCurrentPoseSummary(SeatedHandSide.Right);
            GUILayout.EndHorizontal();
        }

        void DrawBimanualTargetModeButton(string label, bool selected, bool independentTargets)
        {
            Color previous = GUI.backgroundColor;
            if (selected) GUI.backgroundColor = new Color(0.35f, 0.68f, 0.92f);
            if (GUILayout.Button(label, GUILayout.Height(28f)))
                _bimanualIndependentTargets = independentTargets;
            GUI.backgroundColor = previous;
        }

        void DrawReplayControls()
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(replayPlayer ? replayPlayer.Status : "Replay Player is not bound.");
            if (traceRecorder)
            {
                GUILayout.BeginHorizontal();
                if (traceRecorder.IsRecording)
                {
                    GUILayout.Label("记录中: " + System.IO.Path.GetFileName(traceRecorder.FilePath));
                    if (GUILayout.Button("停止并保存记录"))
                        traceRecorder.StopRecording();
                }
                else if (GUILayout.Button("开始记录"))
                {
                    if (!traceRecorder.StartRecording(out string error)) _notice = error;
                }
                if (replayPlayer && GUILayout.Button("加载最近记录"))
                {
                    if (traceRecorder.IsRecording) traceRecorder.StopRecording();
                    if (!replayPlayer.TryLoadLatestRecordedTrace(out string error)) _notice = error;
                }
                GUILayout.EndHorizontal();
                if (!string.IsNullOrEmpty(traceRecorder.LastError))
                    GUILayout.Label("记录错误: " + traceRecorder.LastError, GUI.skin.box);
            }
            if (replayPlayer)
            {
                GUILayout.Label("帧数: " + replayPlayer.FrameCount + " · 手部通道帧: " +
                    replayPlayer.HandControlFrameCount + " · 下一帧: " + replayPlayer.NextFrameIndex);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("加载并播放"))
                {
                    if (!replayPlayer.TryLoad(out string error)) _notice = error;
                    else if (!replayPlayer.Play()) _notice = replayPlayer.Status;
                }
                if (GUILayout.Button(replayPlayer.IsPlaying ? "暂停" : "继续"))
                {
                    if (replayPlayer.IsPlaying) replayPlayer.Pause();
                    else if (!replayPlayer.Play()) _notice = replayPlayer.Status;
                }
                if (GUILayout.Button("单步"))
                {
                    if (!replayPlayer.Step()) _notice = replayPlayer.Status;
                }
                if (GUILayout.Button("停止")) replayPlayer.Stop();
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("支持 v1/v2 关节命令与 v2/v3 录制轨迹；v3 含锁骨通道，腕手回放仍经过 Host/Router。", GUI.skin.box);
            GUILayout.EndVertical();
        }

        void DrawSpatialTargetControls()
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("空间目标指向 / 触碰 · 只解位置并保持当前腕向；记录手部末端与目标的距离，不创建抓握或物体所有权。", GUI.skin.box);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("左手到达目标")) ReachSpatialTarget(SeatedHandSide.Left);
            if (GUILayout.Button("右手到达目标")) ReachSpatialTarget(SeatedHandSide.Right);
            if (GUILayout.Button("双手同时到达"))
            {
                ReachSpatialTarget(SeatedHandSide.Left);
                ReachSpatialTarget(SeatedHandSide.Right);
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label(SpatialTargetStatus(SeatedHandSide.Left), GUI.skin.box);
            GUILayout.Label(SpatialTargetStatus(SeatedHandSide.Right), GUI.skin.box);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        void ReachSpatialTarget(SeatedHandSide side)
        {
            if (!controller.TryReachSpatialTarget(side, out UpperLimbIkResult result))
            {
                _notice = (side == SeatedHandSide.Left ? "左" : "右") + "侧目标不可达：" + controller.LastAdmissionError;
                return;
            }
            _notice = (side == SeatedHandSide.Left ? "左" : "右") + "侧目标已提交 · " + result.status +
                " · 距目标解算误差 " + result.positionResidualM.ToString("F3") + " m";
        }

        string SpatialTargetStatus(SeatedHandSide side)
        {
            if (!controller.TryGetMotionFrame(side, out UpperLimbMotionFrame frame) || !frame.hasSpatialTarget)
                return (side == SeatedHandSide.Left ? "左" : "右") + "目标：未配置";
            return (side == SeatedHandSide.Left ? "左" : "右") + "目标：" +
                (frame.spatialTargetReached ? "已触碰" : "移动中") + " · 距离 " +
                frame.spatialTargetDistanceM.ToString("F3") + " m";
        }

        void DrawStatus()
        {
            string left = controller.LeftHandInputAccepted ? "左手路由: 已接收" : "左手路由: 等待/拒绝";
            string right = controller.RightHandInputAccepted ? "右手路由: 已接收" : "右手路由: 等待/拒绝";
            GUILayout.Label(left + "    " + right, GUI.skin.box);
            if (!string.IsNullOrEmpty(controller.LastAdmissionError))
                GUILayout.Label(controller.LastAdmissionError, GUI.skin.box);
            if (controller.CollisionGuardUnavailable)
                GUILayout.Label("碰撞代理或采样配置无效，上肢运动已暂停。", GUI.skin.box);
            else if (controller.CollisionMotionLimited)
                GUILayout.Label("胶囊碰撞代理已限制运动；代理是几何估算，不代表物理碰撞。", GUI.skin.box);
            if (!string.IsNullOrEmpty(_notice))
                GUILayout.Label(_notice, GUI.skin.box);
            GUILayout.Label("抓握接线只读取现有物理执行器绑定：" +
                (physicalGraspPort ? physicalGraspPort.ConnectionStatus : "未配置读接口"), GUI.skin.box);
            GUILayout.Label("物体交接与单侧固定操作等待共享 FreeHandSandbox 依赖验收；本场景不模拟抓握动画。", GUI.skin.box);
            GUILayout.Label("速度上限 " + controller.maximumJointSpeedDegPerSecond.ToString("F0") +
                "°/s · 加速度上限 " + controller.maximumJointAccelerationDegPerSecondSquared.ToString("F0") +
                "°/s² · 躯干模式 " + controller.TrunkMode + "（选择IK目标参考并记录躯干位姿，不驱动躯干骨骼）", GUI.skin.box);
            GUILayout.Label("来源: " + controller.inputProvenance + " · 不代表设备测量或临床评价。", GUI.skin.box);
        }

        void SavePoseSnapshot()
        {
            try
            {
                string path = PoseSnapshotPath();
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                System.IO.File.WriteAllText(path, JsonUtility.ToJson(controller.CapturePoseSnapshot(), true));
                _notice = "已保存双侧上肢与手指姿态：" + path;
            }
            catch (System.Exception exception)
            {
                _notice = "姿态保存失败：" + exception.Message;
            }
        }

        void RestorePoseSnapshot()
        {
            try
            {
                string path = PoseSnapshotPath();
                if (!System.IO.File.Exists(path))
                {
                    string legacyPath = System.IO.Path.Combine(Application.persistentDataPath,
                        "NeuralifeUpperLimb", LegacyPoseSnapshotFileName);
                    if (!System.IO.File.Exists(legacyPath))
                    {
                        _notice = "未找到已保存的完整姿态：" + path;
                        return;
                    }
                    path = legacyPath;
                }
                UpperLimbPoseSnapshot snapshot = JsonUtility.FromJson<UpperLimbPoseSnapshot>(
                    System.IO.File.ReadAllText(path));
                if (!controller.TryRestorePoseSnapshot(snapshot, out string error))
                {
                    _notice = "姿态恢复失败：" + error;
                    return;
                }
                _notice = "已加载完整姿态；上肢将受运动限幅平滑恢复，手指通道经现有路由更新。";
            }
            catch (System.Exception exception)
            {
                _notice = "姿态恢复失败：" + exception.Message;
            }
        }

        static string PoseSnapshotPath()
        {
            return System.IO.Path.Combine(Application.persistentDataPath,
                "NeuralifeUpperLimb", PoseSnapshotFileName);
        }

        void DrawCurrentPoseSummary(SeatedHandSide side)
        {
            UpperLimbJointAngles angles = side == SeatedHandSide.Left
                ? controller.LeftCurrent : controller.RightCurrent;
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label((side == SeatedHandSide.Left ? "左侧" : "右侧") + "当前关节角 (°)");
            GUILayout.Label("肩屈/展/旋 " + angles.shoulderFlexionDeg.ToString("F0") + " / " +
                angles.shoulderAbductionDeg.ToString("F0") + " / " + angles.shoulderRotationDeg.ToString("F0"));
            GUILayout.Label("肘/前臂旋/腕屈/偏 " + angles.elbowFlexionDeg.ToString("F0") + " / " +
                angles.forearmPronationDeg.ToString("F0") + " / " + angles.wristFlexionDeg.ToString("F0") + " / " +
                angles.wristDeviationDeg.ToString("F0"));
            GUILayout.Label("锁骨前伸/上提/轴向旋转 " + angles.clavicleProtractionDeg.ToString("F0") + " / " +
                angles.clavicleElevationDeg.ToString("F0") + " / " + angles.clavicleAxialRotationDeg.ToString("F0"));
            GUILayout.EndVertical();
        }

        void EnsureTargetState()
        {
            if (_targetsInitialized || !controller || !controller.bodyController || !controller.romProfile.IsValid)
                return;
            if (TryGetPose(SeatedHandSide.Left, out UpperLimbKinematicPose left))
            {
                _leftTarget = left.wristPositionBodyM;
                _leftRotation = left.wristRotationBody;
            }
            if (TryGetPose(SeatedHandSide.Right, out UpperLimbKinematicPose right))
            {
                _rightTarget = right.wristPositionBodyM;
                _rightRotation = right.wristRotationBody;
            }
            _targetsInitialized = true;
        }

        bool TryGetPose(SeatedHandSide side, out UpperLimbKinematicPose pose)
        {
            pose = default;
            return controller.bodyController.TryGetUpperLimbGeometry(side, out UpperLimbArmGeometry geometry) &&
                UpperLimbKinematics.TryForward(geometry,
                    side == SeatedHandSide.Left ? controller.LeftCurrent : controller.RightCurrent,
                    controller.romProfile, out pose, out _);
        }

        static bool EditPosition(string label, ref float value, float min, float max)
        {
            float next = Slider(label, value, new UpperLimbAngleRange(min, max));
            bool changed = Mathf.Abs(next - value) > 0.0001f;
            value = next;
            return changed;
        }

        static bool EditScalar(string label, ref float value, float min, float max)
        {
            return EditPosition(label, ref value, min, max);
        }

        static float Slider(string label, float value, UpperLimbAngleRange range)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(100f));
            float result = GUILayout.HorizontalSlider(value, range.minDeg, range.maxDeg);
            GUILayout.Label(result.ToString("F1"), GUILayout.Width(50f));
            GUILayout.EndHorizontal();
            return result;
        }

        static UpperLimbAngleRange GetRange(UpperLimbRomProfile profile, int index)
        {
            switch (index)
            {
                case 0: return profile.shoulderFlexion;
                case 1: return profile.shoulderAbduction;
                case 2: return profile.shoulderRotation;
                case 3: return profile.elbowFlexion;
                case 4: return profile.forearmPronation;
                case 5: return profile.wristFlexion;
                case 6: return profile.wristDeviation;
                case 7: return profile.clavicleProtraction;
                case 8: return profile.clavicleElevation;
                default: return profile.clavicleAxialRotation;
            }
        }

        static string GetDofLabel(int index)
        {
            switch (index)
            {
                case 0: return "肩屈伸";
                case 1: return "肩外展";
                case 2: return "肩旋转";
                case 3: return "肘屈伸";
                case 4: return "前臂旋前";
                case 5: return "腕屈伸";
                case 6: return "腕桡尺偏";
                case 7: return "锁骨前伸/后缩";
                case 8: return "锁骨上提/下压";
                default: return "锁骨轴向旋转";
            }
        }

        static float SignedAngle(float angle)
        {
            return Mathf.DeltaAngle(0f, angle);
        }
    }
}
