using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Management;

namespace GooseCove.Sorting
{
    // Built-in adapters only. No authority over the clinical hand rig or any physical device.
    internal sealed class GooseInputs
    {
        readonly GooseTable game;
        readonly bool[] triggerReady = new bool[2], pinchReady = new bool[2];
        readonly double[] lastPose = new double[2];
        XRHandSubsystem hands;
        long pinchTicket, pinchEpoch;
        Vector3 offset;
        int pinchId = -1;
        int menuTarget = -1;

        internal GooseInputs(GooseTable table) { game = table; }

        internal void ResetEdges()
        {
            pinchId = menuTarget = -1;
            for (int i = 0; i < 2; i++)
            {
                triggerReady[i] = pinchReady[i] = false;
                lastPose[i] = -1;
                game.View.Point(i, false, default);
            }
            game.View.Point(2, false, default);
        }

        internal void Unbind()
        {
            if (hands != null) hands.updatedHands -= ReadHands;
            hands = null;
            ResetEdges();
        }

        internal void Poll()
        {
            if (Input.GetKeyDown(KeyCode.R)) game.NewRound();
            if (Input.GetKeyDown(KeyCode.U)) game.Click(GooseView.Undo, GooseInput.Mouse);
            if (Input.GetKeyDown(KeyCode.H)) game.Click(GooseView.Hint, GooseInput.Mouse);
            if (Input.GetKeyDown(KeyCode.M)) game.Click(GooseView.Mode, GooseInput.Mouse);
            if (Input.GetKeyDown(KeyCode.C)) game.Recenter();
            if (Input.GetMouseButtonDown(0))
            {
                Ray ray = game.Eye.ScreenPointToRay(Input.mousePosition);
                game.Click(game.View.RayTarget(ray, out _), GooseInput.Mouse);
            }
            if (game.Mode == GooseInput.ControllerRay || XRSettings.isDeviceActive)
            {
                RayInput(0, XRNode.LeftHand);
                RayInput(1, XRNode.RightHand);
            }
            if ((XRSettings.isDeviceActive || game.Mode == GooseInput.PinchPractice) && game.Held < 0)
            {
                Transform eye = game.Eye.transform;
                menuTarget = game.View.RayTarget(new Ray(eye.position, eye.forward), out Vector3 point);
                game.View.Point(2, menuTarget >= GooseView.Undo, point);
            }
            else
            {
                menuTarget = -1;
                game.View.Point(2, false, default);
            }

            var loader = XRGeneralSettings.Instance?.Manager?.activeLoader;
            var next = loader?.GetLoadedSubsystem<XRHandSubsystem>();
            if (next != null && !next.running) next = null;
            if (hands != next)
            {
                if (game.Mode == GooseInput.PinchPractice) game.Cancel("tracking_changed");
                Unbind();
                hands = next;
                if (hands != null) hands.updatedHands += ReadHands;
            }
            for (int i = 0; i < 2; i++)
            {
                if (game.Mode == GooseInput.PinchPractice && GooseTable.Now - lastPose[i] > GooseSession.GapLimit)
                {
                    game.View.Point(i, false, default);
                    pinchReady[i] = false;
                }
            }
        }

        void RayInput(int hand, XRNode node)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            if (!device.isValid || (device.characteristics & InputDeviceCharacteristics.Controller) == 0 ||
                !device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked ||
                !device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 position) ||
                !device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rotation) ||
                !device.TryGetFeatureValue(CommonUsages.triggerButton, out bool down))
            {
                triggerReady[hand] = false;
                if (game.Mode != GooseInput.PinchPractice) game.View.Point(hand, false, default);
                return;
            }
            var ray = new Ray(game.World(position), game.World(rotation) * Vector3.forward);
            int target = game.View.RayTarget(ray, out Vector3 at);
            if (game.Mode != GooseInput.PinchPractice)
                game.View.Point(hand, true, at - ray.direction * .003f);
            bool select = triggerReady[hand] && down;
            triggerReady[hand] = !down;
            if (select) game.Click(target, GooseInput.ControllerRay, hand);
        }

        void ReadHands(XRHandSubsystem source, XRHandSubsystem.UpdateSuccessFlags flags,
                       XRHandSubsystem.UpdateType updateType)
        {
            if (source != hands || !game.Ready || updateType != XRHandSubsystem.UpdateType.Dynamic) return;
            ReadOne(source.leftHand, 0, (flags & XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints) != 0);
            ReadOne(source.rightHand, 1, (flags & XRHandSubsystem.UpdateSuccessFlags.RightHandJoints) != 0);
        }

        void ReadOne(XRHand hand, int side, bool fresh)
        {
            bool practice = game.Mode == GooseInput.PinchPractice;
            if (!fresh || !hand.isTracked ||
                !hand.GetJoint(XRHandJointID.ThumbTip).TryGetPose(out Pose thumb) ||
                !hand.GetJoint(XRHandJointID.IndexTip).TryGetPose(out Pose index))
            {
                if (practice && game.Session.Hand == side) game.Cancel("tracking_lost");
                if (practice) game.View.Point(side, false, default);
                pinchReady[side] = false;
                return;
            }
            double now = GooseTable.Now;
            if (now - lastPose[side] > GooseSession.GapLimit) pinchReady[side] = false;
            lastPose[side] = now;
            float gap = Vector3.Distance(thumb.position, index.position);
            Vector3 midpoint = game.World((thumb.position + index.position) * .5f);
            if (float.IsNaN(gap) || float.IsInfinity(gap) || !(midpoint.sqrMagnitude < float.MaxValue))
            {
                if (practice && game.Session.Hand == side) game.Cancel("invalid_pose");
                pinchReady[side] = false;
                return;
            }
            if (practice) game.View.Point(side, true, midpoint);
            if (gap >= .045f) pinchReady[side] = true;
            if (game.Held >= 0)
            {
                if (!practice || game.Session.Hand != side) return;
                Vector3 anchor = midpoint + offset;
                if (gap >= .045f)
                    game.EndTransfer(pinchEpoch, pinchTicket, pinchId, side, anchor, true, true);
                else
                    game.SampleTransfer(pinchEpoch, pinchTicket, pinchId, side, anchor, true, true);
                return;
            }
            if (gap > .022f || !pinchReady[side]) return;
            pinchReady[side] = false;
            int id = practice ? game.NearestBody(midpoint, .008f) : -1;
            if (id < 0)
            {
                if (menuTarget >= GooseView.Undo) game.Click(menuTarget, GooseInput.PinchPractice);
                return;
            }
            pinchEpoch = game.Epoch;
            pinchTicket = game.NextPinch();
            if (!game.BeginTransfer(pinchEpoch, pinchTicket, id, side, true, true)) return;
            pinchId = id;
            offset = game.Anchor(id) - midpoint;
        }
    }
}
