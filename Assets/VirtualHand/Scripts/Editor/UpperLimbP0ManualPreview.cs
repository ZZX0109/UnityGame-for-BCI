using System;
using System.Reflection;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.UpperLimb;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class UpperLimbP0ManualPreview
{
    const string Scene = "Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity";
    const string Startup = "UpperLimbP0ManualPreview.Open";
    const string Menu = "VirtualHand/P0 Tests/";
    const BindingFlags PanelFields = BindingFlags.Instance | BindingFlags.NonPublic;
    static BilateralUpperLimbController controller;
    static UpperLimbLabPanel panel;
    static UpperLimbJointAngles target;
    static float? requestedIk;
    static double deadline;
    static int stage;

    static UpperLimbP0ManualPreview()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Startup, false))
            {
                SessionState.SetBool(Startup, false);
                Queue(null);
            }
            if (state == PlayModeStateChange.ExitingPlayMode) EditorApplication.update -= Tick;
        };
    }

    [MenuItem(Menu + "Open Lab", false, -20)]
    static void OpenFromMenu()
    {
        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) Open();
    }

    [MenuItem(Menu + "Open Lab", true)]
    static bool CanOpenFromMenu() => !EditorApplication.isPlayingOrWillChangePlaymode;

    public static void Open()
    {
        EditorSceneManager.OpenScene(Scene);
        SessionState.SetBool(Startup, true);
        EditorApplication.delayCall += () =>
        {
            var gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            var game = EditorWindow.GetWindow(gameViewType);
            game.Focus();
            game.maximized = true;
            EditorApplication.EnterPlaymode();
        };
    }

    [MenuItem(Menu + "Shoulder +30 Degrees", false, 0)]
    static void Shoulder30() => Queue(null);
    [MenuItem(Menu + "Wrist IK 90 Degrees", false, 21)]
    static void Wrist90() => Queue(90);
    [MenuItem(Menu + "Wrist IK 179 Degrees", false, 22)]
    static void Wrist179() => Queue(179);
    [MenuItem(Menu + "Wrist IK 181 Degrees", false, 23)]
    static void Wrist181() => Queue(181);

    [MenuItem(Menu + "Shoulder +30 Degrees", true)]
    [MenuItem(Menu + "Wrist IK 90 Degrees", true)]
    [MenuItem(Menu + "Wrist IK 179 Degrees", true)]
    [MenuItem(Menu + "Wrist IK 181 Degrees", true)]
    static bool IsPlaying() => EditorApplication.isPlaying;

    static void Queue(float? ik)
    {
        requestedIk = ik;
        stage = 0;
        deadline = EditorApplication.timeSinceStartup + 28;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline)
                throw new InvalidOperationException("复查姿态未收敛。请查看关节面板的当前角度和碰撞代理提示。");
            if (stage == 0)
            {
                controller = Object.FindObjectOfType<BilateralUpperLimbController>();
                if (!controller || !controller.IsReady) return;
                panel = Object.FindObjectOfType<UpperLimbLabPanel>();
                if (panel)
                {
                    panel.mode = UpperLimbLabControlMode.JointControl;
                    typeof(UpperLimbLabPanel).GetField("_panelCollapsed", PanelFields)?.SetValue(panel, false);
                }
                controller.ResumeMotion();
                FrameArms();
                target = new UpperLimbJointAngles
                {
                    shoulderFlexionDeg = requestedIk.HasValue ? 15f : 40f,
                    shoulderAbductionDeg = requestedIk.HasValue ? 12f : 25f,
                    elbowFlexionDeg = requestedIk.HasValue ? 55f : 75f
                };
                Submit();
                stage = 1;
                return;
            }
            if (!controller.LeftCurrent.ApproximatelyEquals(target, 0.15f) ||
                !controller.RightCurrent.ApproximatelyEquals(target, 0.15f)) return;
            if (requestedIk.HasValue)
            {
                var body = controller.bodyController;
                const SeatedHandSide side = SeatedHandSide.Left;
                if (!body.TryGetUpperLimbGeometry(side, out var geometry) ||
                    !UpperLimbKinematics.TryForward(geometry, controller.LeftCurrent, controller.romProfile,
                        out var current, out _))
                    throw new InvalidOperationException("无法读取左腕参考姿态。");
                Vector3 axis = (current.wristPositionBodyM - current.elbowPositionBodyM).normalized;
                Quaternion rotation = Quaternion.AngleAxis(requestedIk.Value, axis) * current.wristRotationBody;
                bool accepted = controller.TrySetWristTarget(side, current.wristPositionBodyM, rotation,
                    out var result);
                Finish($"P0 腕目标 {requestedIk.Value:0}° {(accepted ? "已接纳" : "已拒绝")}  ·  " +
                    $"候选误差 {result.positionResidualM * 1000f:F2} mm / {result.orientationResidualDeg:F2}°");
            }
            else if (stage == 1)
            {
                target.shoulderRotationDeg = 30f;
                Submit();
                stage = 2;
            }
            else
            {
                var body = controller.bodyController;
                var frame = controller.bodySpace;
                Vector3 left = UpperLimbCoordinateFrames.WorldToBodyPosition(frame, body.leftWrist.position);
                left.x = -left.x;
                Vector3 right = UpperLimbCoordinateFrames.WorldToBodyPosition(frame, body.rightWrist.position);
                Finish($"P0 双侧肩旋 {controller.LeftCurrent.shoulderRotationDeg:F1}° / " +
                    $"{controller.RightCurrent.shoulderRotationDeg:F1}°  ·  腕点镜像误差 {Vector3.Distance(left, right) * 1000f:F2} mm");
            }
        }
        catch (Exception error)
        {
            Finish(error.Message);
            Debug.LogException(error);
        }
    }

    static void Submit()
    {
        if (!controller.TrySetBilateralJointAngles(target, target, out _, out _))
            throw new InvalidOperationException(controller.LastAdmissionError);
    }

    static void Finish(string notice)
    {
        EditorApplication.update -= Tick;
        if (panel) typeof(UpperLimbLabPanel).GetField("_notice", PanelFields)?.SetValue(panel, notice);
        Debug.Log("[P0ManualPreview] " + notice);
    }

    static void FrameArms()
    {
        var view = Object.FindObjectOfType<UpperLimbLabCamera>();
        if (!view || !view.controlledCamera) return;
        foreach (string name in new[] { "LabFloor", "LeftWristTarget", "RightWristTarget",
            "LeftSpatialTouchGoal", "RightSpatialTouchGoal" })
        {
            GameObject marker = GameObject.Find(name);
            if (marker && marker.TryGetComponent<Renderer>(out var renderer)) renderer.enabled = false;
        }
        var body = controller.bodyController;
        Transform frame = controller.bodySpace;
        Vector3 shoulderMidpoint = (body.leftUpperArm.position + body.rightUpperArm.position) * .5f;
        Vector3 offset = frame.rotation * new Vector3(0f, .23f, 1.55f);
        Quaternion direction = Quaternion.LookRotation(-offset);
        Vector3 aim = shoulderMidpoint + frame.rotation * new Vector3(0f, -.20f, .12f)
            - direction * Vector3.right * .24f;
        if (!view.orbitTarget || view.orbitTarget.name != "P0 manual review orbit")
            view.orbitTarget = new GameObject("P0 manual review orbit").transform;
        view.orbitTarget.position = aim - Vector3.up * .85f;
        view.distanceMeters = offset.magnitude;
        view.yawDegrees = Mathf.DeltaAngle(0f, direction.eulerAngles.y);
        view.pitchDegrees = Mathf.DeltaAngle(0f, direction.eulerAngles.x);
        view.controlledCamera.fieldOfView = 34f;
        view.controlledCamera.orthographic = false;
        view.controlledCamera.clearFlags = CameraClearFlags.SolidColor;
        view.controlledCamera.backgroundColor = new Color(.075f, .10f, .15f);
        view.SetView(false);
    }
}
