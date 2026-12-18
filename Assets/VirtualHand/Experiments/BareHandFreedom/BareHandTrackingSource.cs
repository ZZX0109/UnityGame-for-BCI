using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;

namespace Neuralife.VirtualHand
{
    public sealed class BareHandTrackingSource : MonoBehaviour
    {
        const string HandTrackingExtension = "XR_EXT_hand_tracking";
        internal const double MaxFrameAgeS = 0.15;
        XRHandSubsystem _subsystem;
        bool _paused;
        internal long DynamicSequence, RenderSequence, Epoch;
        internal bool LeftFresh,RightFresh;
        // Unity callback receipt time, never the device capture time.
        internal double DynamicAt { get; private set; } = -1;
        bool _reportedLeft;
        bool _reportedRight;

        internal BareHandJointFrame Left { get; } = new BareHandJointFrame();
        internal BareHandJointFrame Right { get; } = new BareHandJointFrame();
        internal bool LoaderActive { get; private set; }
        internal bool HandSubsystemRunning => _subsystem != null && _subsystem.running;
        internal bool ExtensionEnabled => LoaderActive && OpenXRRuntime.IsExtensionEnabled(HandTrackingExtension);

        void Update()
        {
            var loader = XRGeneralSettings.Instance?.Manager?.activeLoader;
            LoaderActive = loader != null;
            var subsystem = _paused ? null : loader?.GetLoadedSubsystem<XRHandSubsystem>();
            Bind(subsystem != null && subsystem.running ? subsystem : null);
            double now = Time.realtimeSinceStartupAsDouble;
            Left.Expire(now, MaxFrameAgeS);
            Right.Expire(now, MaxFrameAgeS);
        }

        void OnApplicationPause(bool paused)
        {
            _paused = paused;
            if (paused) Bind(null);
        }

        void OnDisable()
        {
            Bind(null);
            LoaderActive = false;
        }

        void Bind(XRHandSubsystem subsystem)
        {
            if (_subsystem == subsystem) return;
            if (_subsystem != null)
                _subsystem.updatedHands -= ReadHands;
            Epoch++;
            LeftFresh=RightFresh=false;
            DynamicAt=-1;
            Left.Clear();
            Right.Clear();
            _reportedLeft = _reportedRight = false;
            _subsystem = subsystem;
            if (_subsystem != null)
            {
                _subsystem.updatedHands += ReadHands;
                Debug.Log("[Bare Hand Freedom] Headset hand-tracking subsystem is running.");
            }
        }

        void ReadHands(XRHandSubsystem subsystem, XRHandSubsystem.UpdateSuccessFlags flags,
                       XRHandSubsystem.UpdateType updateType)
        {
            if(subsystem!=_subsystem) return;
            if(updateType==XRHandSubsystem.UpdateType.BeforeRender){ RenderSequence++; return; }
            if(updateType!=XRHandSubsystem.UpdateType.Dynamic) return;
            DynamicSequence++;
            LeftFresh=subsystem.leftHand.isTracked && (flags & XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints)!=0;
            RightFresh=subsystem.rightHand.isTracked && (flags & XRHandSubsystem.UpdateSuccessFlags.RightHandJoints)!=0;

            double now = DynamicAt = Time.realtimeSinceStartupAsDouble;
            ReadHand(subsystem.leftHand, Left, flags, XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints, now);
            ReadHand(subsystem.rightHand, Right, flags, XRHandSubsystem.UpdateSuccessFlags.RightHandJoints, now);
            if (!_reportedLeft && Left.IsTracked)
            {
                _reportedLeft = true;
                Debug.Log($"[Bare Hand Freedom] Receiving left hand joints ({Left.ValidJointCount}/{BareHandJointFrame.JointCount}).");
            }
            if (!_reportedRight && Right.IsTracked)
            {
                _reportedRight = true;
                Debug.Log($"[Bare Hand Freedom] Receiving right hand joints ({Right.ValidJointCount}/{BareHandJointFrame.JointCount}).");
            }
        }

        internal static void ReadHand(XRHand hand, BareHandJointFrame frame,
                                      XRHandSubsystem.UpdateSuccessFlags flags,
                                      XRHandSubsystem.UpdateSuccessFlags jointsFlag, double timestamp)
        {
            if (!hand.isTracked)
            {
                frame.Clear();
                return;
            }

            if ((flags & jointsFlag) == 0) return;
            frame.BeginFrame(timestamp);
            for (int i = 0; i < BareHandJointFrame.JointCount; i++)
            {
                var id = XRHandJointIDUtility.FromIndex(i);
                XRHandJoint joint = hand.GetJoint(id);
                frame.TrackingState[i] = (int)joint.trackingState;
                if (joint.TryGetRadius(out float radius) && radius > 0 && radius < 0.1f)
                    frame.Radius[i] = radius;
                if (joint.TryGetPose(out Pose pose))
                    frame.SetJoint(id, pose);
            }
        }
    }
}
