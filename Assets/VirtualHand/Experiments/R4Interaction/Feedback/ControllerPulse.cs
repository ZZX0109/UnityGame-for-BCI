using UnityEngine;
using UnityEngine.XR;

namespace Neuralife.R4Interaction
{
    // One channel on an explicitly opted-in controller. Receipts are API results only.
    sealed class ControllerPulse : IPulse
    {
        readonly InputDevice[] active=new InputDevice[2];
        readonly double[] next=new double[2];
        bool disabled;

        public string Send(int side,float amplitude)
        {
            if(disabled || !Application.isFocused || Time.timeScale==0 || side<1 || side>2)
                return "refused";
            int index=side-1;
            double now=Time.realtimeSinceStartupAsDouble;
            if(now<next[index]) return "cooldown";
            var device=InputDevices.GetDeviceAtXRNode(index==0?XRNode.LeftHand:XRNode.RightHand);
            if(!device.isValid || (device.characteristics&InputDeviceCharacteristics.Controller)==0 ||
                !device.TryGetHapticCapabilities(out var capabilities) ||
                !capabilities.supportsImpulse || capabilities.numChannels==0) return "unsupported";
            if(!device.SendHapticImpulse(0,Mathf.Clamp(amplitude,0,.45f),.035f)) return "driver_refused";
            next[index]=now+.12;
            active[index]=device;
            return "driver_ack";
        }
        public void Stop()
        {
            disabled=true;
            foreach(var device in active) if(device.isValid) device.StopHaptics();
        }
    }
}
