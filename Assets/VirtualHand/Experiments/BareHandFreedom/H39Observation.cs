namespace Neuralife.VirtualHand
{
    // Narrow read access. No callbacks, writable frame handles or second provider.
    public static class H39Observation
    {
        public static long Epoch(BareHandTrackingSource s)=>s.Epoch;
        public static long Sequence(BareHandTrackingSource s)=>s.DynamicSequence;
        public static bool Current(BareHandTrackingSource s,bool left)
        {
            var frame=left?s.Left:s.Right;
            return (left?s.LeftFresh:s.RightFresh)&&frame.IsTracked&&frame.ValidJointCount>=20;
        }
        public static int Samples(BareHandDualArmRig rig,bool left)=>rig.Calibration(left);
    }
}
