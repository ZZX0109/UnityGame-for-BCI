using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Hands;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.InputSystem;
using Neuralife.GazeInput;
using XRDevice = UnityEngine.XR.InputDevice;
using Usages = UnityEngine.XR.CommonUsages;

namespace Neuralife.EyeTracking
{
    public sealed class GazeSensor : MonoBehaviour
    {
        public const string EyePermission = OpenXRGaze.Permission;
        public const string HandPermission = "com.picovr.permission.HAND_TRACKING";
        public Camera view;
        public Transform trackingOrigin;
        public GazeSource source = GazeSource.OpenXREye;
        public bool driveHead;
        public bool HasHead { get; private set; }
        public bool EyeExtension { get; private set; }
        public bool HasEyeDevice { get; private set; }
        public bool HandsTracked { get; private set; }
        public string Message { get; private set; } = "";
        public static double Now => Time.realtimeSinceStartupAsDouble;
        readonly List<XRHandSubsystem> hands = new List<XRHandSubsystem>();
        readonly PinchEdge left = new PinchEdge(), right = new PinchEdge();
        double refresh;
        bool suspended;
        Pose trackedHead;
        public bool CanReadEye { get; private set; }
        bool requiresHandPermission = true;
        public bool CanReadHand { get; private set; }

        void OnEnable()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            // Some PUI versions expose hands via OpenXR only. Never infer eye access this way.
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var pm = activity.Call<AndroidJavaObject>("getPackageManager");
                using var permission = pm.Call<AndroidJavaObject>("getPermissionInfo", HandPermission, 0);
            }
            catch (AndroidJavaException e) when (e.Message.Contains("NameNotFoundException"))
            { requiresHandPermission = false; }
            catch (AndroidJavaException) { Message = "Check hand tracking permissions"; }
#endif
            Application.onBeforeRender += BeforeRender;
            refresh = 0;
        }
        void OnDisable() => Application.onBeforeRender -= BeforeRender;
        void OnApplicationPause(bool paused) { suspended = paused; refresh = 0; }
        void OnApplicationFocus(bool focus) { if (focus) refresh = 0; }

        public static bool Authorized(string permission)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return UnityEngine.Android.Permission.HasUserAuthorizedPermission(permission);
#else
            return true;
#endif
        }

        public void RequestAccess()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            var pending = new List<string>();
            if (!Authorized(EyePermission)) pending.Add(EyePermission);
            if (requiresHandPermission && !Authorized(HandPermission)) pending.Add(HandPermission);
            if (pending.Count > 0) UnityEngine.Android.Permission.RequestUserPermissions(pending.ToArray());
            else Message = "Permissions already granted";
#else
            Message = "Permissions are managed on the headset";
#endif
            refresh = 0;
        }

        public void OpenCalibration()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var intent = new AndroidJavaObject("android.content.Intent", "pui.settings.action.EYETRACKING_SETTINGS");
                activity.Call("startActivity", intent);
                Message = "Recheck nine points after calibration";
            }
            catch (AndroidJavaException) { Message = "Open Settings > Eye tracking on PICO"; }
#else
            Message = "On PICO: Settings > Eye tracking > Calibrate";
#endif
        }

        public static bool PoseValid(Vector3 p, Quaternion q)
        {
            return OpenXRGaze.PoseValid(p, q);
        }

        void BeforeRender()
        {
            if (driveHead && view && XRSettings.isDeviceActive) UpdateHead();
        }

        void UpdateHead()
        {
            HasHead = false;
            XRDevice hmd = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!hmd.isValid || !hmd.TryGetFeatureValue(Usages.isTracked, out bool ok) || !ok ||
                !hmd.TryGetFeatureValue(Usages.devicePosition, out Vector3 p) ||
                !hmd.TryGetFeatureValue(Usages.deviceRotation, out Quaternion q) || !PoseValid(p, q)) return;
            trackedHead = trackingOrigin ? new Pose(trackingOrigin.TransformPoint(p), trackingOrigin.rotation * q) :
                new Pose(p, q);
            HasHead = true;
            if (driveHead) view.transform.SetPositionAndRotation(trackedHead.position, trackedHead.rotation);
        }

        internal string TrialMetadata()
        {
            // Do not collect device IDs, treat calibration as unknown even after opening Settings.
            string Value(string s) => string.IsNullOrEmpty(s)?"unknown":s.Replace(';',' ').Replace('\r',' ').Replace('\n',' ');
            var eye=InputSystem.GetDevice<EyeGazeInteraction.EyeGazeDevice>();
            bool available=eye!=null && eye.added && eye.enabled;
            string clock=source==GazeSource.OpenXREye?"InputSystem.lastUpdateTime":"unavailable";
#if UNITY_ANDROID && !UNITY_EDITOR
            string permission=CanReadEye?"granted":"denied";
#else
            string permission="not_applicable";
#endif
            return $";device_model={Value(SystemInfo.deviceModel)};os={Value(SystemInfo.operatingSystem)};app_version={Value(Application.version)}"+
                $";eye_extension={EyeExtension};eye_device={available};eye_permission={permission};calibration=unknown;input_clock={clock}";
        }

        public GazeFrame Sample()
        {
            double t = Now;
            if (t >= refresh)
            {
                refresh = t + .5;
                CanReadEye = OpenXRGaze.Authorized;
                CanReadHand = !requiresHandPermission || Authorized(HandPermission);
                EyeExtension = OpenXRGaze.Extension;
                SubsystemManager.GetSubsystems(hands);
            }
            UpdateHead();
            var cam = view.transform;
            var head = HasHead ? trackedHead : new Pose(cam.position, cam.rotation);
            GazeFrame Invalid(string status) => new GazeFrame(t, source, default, head, false, HasHead, status);
            if (suspended || !Application.isFocused && !Application.isEditor) return Invalid("Paused");
            switch (source)
            {
                case GazeSource.SimulatedMouse:
                    if (!Input.mousePresent || !view.pixelRect.Contains(Input.mousePosition)) return Invalid("Move mouse into view");
                    return new GazeFrame(t, source, view.ScreenPointToRay(Input.mousePosition), head, true, HasHead, "Mouse simulation");
                case GazeSource.HeadDirection:
                    if (XRSettings.isDeviceActive && !HasHead) return Invalid("Head tracking lost");
                    return new GazeFrame(t, source, new Ray(head.position, head.rotation * Vector3.forward),
                        head, true, HasHead, HasHead ? "Head direction" : "Camera direction");
            }
            string failure = OpenXRGaze.Read(CanReadEye, EyeExtension, HasHead, trackingOrigin,
                out var available, out var ray, out var updated);
            HasEyeDevice = available;
            return failure != null ? Invalid(failure) :
                new GazeFrame(t, source, ray, head, true, true, "OpenXR eye", updated);
        }

        public Vector3? LeftPoint { get; private set; }
        public Vector3? RightPoint { get; private set; }
        public bool LeftPinched { get; private set; }
        public bool RightPinched { get; private set; }
        public bool ReadPinch()
        {
            LeftPoint=RightPoint=null;
            bool leftValid = false, rightValid = false;
            float dl = 0, dr = 0;
            if (!suspended && CanReadHand)
                foreach (var system in hands)
                {
                    if (system == null || !system.running) continue;
                    leftValid = TipDistance(system.leftHand, out dl,out var l);
                    rightValid = TipDistance(system.rightHand, out dr,out var r);
                    if(leftValid) LeftPoint=l;
                    if(rightValid) RightPoint=r;
                    break;
                }
            HandsTracked = leftValid || rightValid;
            LeftPinched=left.Read(leftValid,dl);
            RightPinched=right.Read(rightValid,dr);
            return LeftPinched || RightPinched;
        }

        bool TipDistance(XRHand hand, out float distance,out Vector3 point)
        {
            point=default;
            distance = 0;
            if (!hand.isTracked || !hand.GetJoint(XRHandJointID.ThumbTip).TryGetPose(out var a) ||
                !hand.GetJoint(XRHandJointID.IndexTip).TryGetPose(out var b)) return false;
            distance = Vector3.Distance(a.position, b.position);
            point=(a.position+b.position)*.5f;
            if(trackingOrigin) point=trackingOrigin.TransformPoint(point);
            return GazeFrame.Finite(a.position) && GazeFrame.Finite(b.position);
        }
    }
}
