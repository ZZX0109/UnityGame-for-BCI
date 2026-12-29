using Neuralife.Mobility;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Axle midpoint projected onto floor. +X right, +Y up, +Z forward.
    // These numbers describe a synthetic fit, not specifications of a production E50.
    public partial class WheelchairProfile
    {
        public string modelId = "Orbit", revision = "orbit-v1", source = "simulated";
        public string variant = "unknown", controllerVersion = "unknown", units = "m,s,deg";
        public int gear = 1;
        public float frontTrack, frontRadius, wheelbase, stickTravel=.007f, rearExtent=ChairFootprint.OrbitRear;
        // Pivot to grip centre. Calibration must move both the cap and the hand target.
        public float stickHeight=.083f;
        public float CapHeight => .103f+(stickHeight-.083f);
        // E50 eyeHeight is the eye datum at the preview seat setting.
        public float EffectiveEyeHeight => IsE50 ? eyeHeight+(seatHeight-.49f) : eyeHeight;
        public const string GeometryRevision="axle-preview-1", ResponseRevision="five-gear-preview-1", VisualRevision="e50-v2.1";
        public Vector3 controllerOrigin, soleRight;
        public string controllerMount = "right", xrStick = "left";
        public bool IsE50 => modelId == "E50";

        public static WheelchairProfile E50Preview()
        {
            var p = new WheelchairProfile {
                modelId="E50", revision="e50-preview-1", source="placeholder",
                width=ChairFootprint.E50Width, length=ChairFootprint.E50Length, rearExtent=ChairFootprint.E50Rear,
                track=.55f, radius=.16f, frontTrack=.50f, frontRadius=.15f, wheelbase=.40f,
                seatHeight=.49f, eyeHeight=1.168f, stickTravel=.010f,
                controllerOrigin=new Vector3(.270f,.716f,.261f), soleRight=new Vector3(.110f,.122f,.545f)
            };
            p.SetPreviewDynamics();
            return p;
        }
    }
}
