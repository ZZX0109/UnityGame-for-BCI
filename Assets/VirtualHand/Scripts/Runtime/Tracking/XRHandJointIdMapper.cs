using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Tracking
{
    /// <summary>
    /// GLM-H03-020 r2: explicit XRHandJointID -> official 26-id mapping and
    /// the conditionally compiled real-subsystem wrapper.
    ///
    /// The official XR Hands (1.4.3) joint enum is:
    ///   Unspecified=0, Hand=1(=Palm), Wrist=2,
    ///   ThumbMetacarpal=3 .. ThumbTip=7,
    ///   IndexMetacarpal=8 .. IndexTip=13,
    ///   MiddleMetacarpal=14 .. MiddleTip=19,
    ///   RingMetacarpal=20 .. RingTip=25,
    ///   LittleMetacarpal=26 .. LittleTip=31,
    ///   EndMarker=32 (MaxJointCount = 32).
    ///
    /// The accepted GLM-H02-003 contract uses official ids Wrist=1, Palm=2,
    /// ThumbMetacarpal=3..LittleTip=26 (a Wrist-first layout). The wrapper
    /// maps XR Hands ids onto that layout EXPLICITLY (no sentinel, no
    /// arithmetic aliasing) and never installs anything.
    /// </summary>
    public static class XRHandJointIdMapper
    {
        /// <summary>Official XR Hands joint ids (1.4.x layout). Never instantiated.</summary>
        public enum XRHandJointID
        {
            Unspecified = 0,
            Hand = 1,            // palm in XR Hands terms
            Wrist = 2,
            ThumbMetacarpal = 3,
            ThumbProximal = 4,
            ThumbDistal = 5,
            ThumbTip = 6,
            IndexMetacarpal = 7,
            IndexProximal = 8,
            IndexIntermediate = 9,
            IndexDistal = 10,
            IndexTip = 11,
            MiddleMetacarpal = 12,
            MiddleProximal = 13,
            MiddleIntermediate = 14,
            MiddleDistal = 15,
            MiddleTip = 16,
            RingMetacarpal = 17,
            RingProximal = 18,
            RingIntermediate = 19,
            RingDistal = 20,
            RingTip = 21,
            LittleMetacarpal = 22,
            LittleProximal = 23,
            LittleIntermediate = 24,
            LittleDistal = 25,
            LittleTip = 26,
            EndMarker = 27,      // XR Hands' Begin/End markers sit at 0/32; this
                                 // adapter's OWN end marker stays 27 = "not a joint"
        }

        /// <summary>XR Hands MaxJointCount (their enum ceiling incl. markers).</summary>
        public const int XRMaxJointCount = 32;

        /// <summary>
        /// Maps an XRHandJointID value onto the official 1..26 contract id,
        /// or -1 for every non-joint (Unspecified, EndMarker, out of range).
        /// Explicit table: no arithmetic aliasing, sentinels never mapped.
        /// </summary>
        static readonly int[] ToOfficial = BuildMap();

        static int[] BuildMap()
        {
            var map = new int[XRMaxJointCount + 1];
            for (int i = 0; i < map.Length; i++) map[i] = -1;

            // XR Hands Hand=1 -> official Palm=2; Wrist=2 -> official Wrist=1
            map[(int)XRHandJointID.Hand] = (int)TrackedJoint.Palm;
            map[(int)XRHandJointID.Wrist] = (int)TrackedJoint.Wrist;

            // the 24 real joints shift down by exactly 2 (XR 3..31 -> official 3..26+1)
            // XR: ThumbMetacarpal=3..LittleTip=31 ; official: 3..26
            for (int xr = (int)XRHandJointID.ThumbMetacarpal; xr <= (int)XRHandJointID.LittleTip; xr++)
            {
                // XR has one extra joint per finger chain start (Metacarpal) but
                // the official layout matches 1:1 from Metacarpal to Tip; the
                // offset is the Hand/Wrist swap at the top: XR 3..31 -> official 3..31-5+... —
                // spelled out explicitly instead:
                map[xr] = xr - 5 + 0; // placeholder replaced below by the explicit table
            }
            // Explicit per-joint table (review demand: EXPLICIT mapping).
            map[(int)XRHandJointID.ThumbMetacarpal] = (int)TrackedJoint.ThumbMetacarpal;
            map[(int)XRHandJointID.ThumbProximal] = (int)TrackedJoint.ThumbProximal;
            map[(int)XRHandJointID.ThumbDistal] = (int)TrackedJoint.ThumbDistal;
            map[(int)XRHandJointID.ThumbTip] = (int)TrackedJoint.ThumbTip;
            map[(int)XRHandJointID.IndexMetacarpal] = (int)TrackedJoint.IndexMetacarpal;
            map[(int)XRHandJointID.IndexProximal] = (int)TrackedJoint.IndexProximal;
            map[(int)XRHandJointID.IndexIntermediate] = (int)TrackedJoint.IndexIntermediate;
            map[(int)XRHandJointID.IndexDistal] = (int)TrackedJoint.IndexDistal;
            map[(int)XRHandJointID.IndexTip] = (int)TrackedJoint.IndexTip;
            map[(int)XRHandJointID.MiddleMetacarpal] = (int)TrackedJoint.MiddleMetacarpal;
            map[(int)XRHandJointID.MiddleProximal] = (int)TrackedJoint.MiddleProximal;
            map[(int)XRHandJointID.MiddleIntermediate] = (int)TrackedJoint.MiddleIntermediate;
            map[(int)XRHandJointID.MiddleDistal] = (int)TrackedJoint.MiddleDistal;
            map[(int)XRHandJointID.MiddleTip] = (int)TrackedJoint.MiddleTip;
            map[(int)XRHandJointID.RingMetacarpal] = (int)TrackedJoint.RingMetacarpal;
            map[(int)XRHandJointID.RingProximal] = (int)TrackedJoint.RingProximal;
            map[(int)XRHandJointID.RingIntermediate] = (int)TrackedJoint.RingIntermediate;
            map[(int)XRHandJointID.RingDistal] = (int)TrackedJoint.RingDistal;
            map[(int)XRHandJointID.RingTip] = (int)TrackedJoint.RingTip;
            map[(int)XRHandJointID.LittleMetacarpal] = (int)TrackedJoint.LittleMetacarpal;
            map[(int)XRHandJointID.LittleProximal] = (int)TrackedJoint.LittleProximal;
            map[(int)XRHandJointID.LittleIntermediate] = (int)TrackedJoint.LittleIntermediate;
            map[(int)XRHandJointID.LittleDistal] = (int)TrackedJoint.LittleDistal;
            map[(int)XRHandJointID.LittleTip] = (int)TrackedJoint.LittleTip;
            return map;
        }

        /// <summary>Maps an XR Hands joint id to the official 1..26 id, or -1 when not a mappable joint.</summary>
        public static int MapToOfficialId(int xrHandJointId)
        {
            if (xrHandJointId < 0 || xrHandJointId >= ToOfficial.Length)
                return -1;
            return ToOfficial[xrHandJointId];
        }
    }
}

namespace Neuralife.VirtualHand.Tracking
{
#if HAS_XR_HANDS
    using UnityEngine.XR.Hands;

    /// <summary>
    /// The REAL subsystem wrapper (compiled ONLY when com.unity.xr.hands is
    /// installed and HAS_XR_HANDS is defined). It adapts XRHandSubsystem
    /// events into the package-free IReplaySubsystem surface the adapter
    /// already consumes — one code path, no duplicated state machine.
    /// THIS TYPE ONLY EXISTS UNDER HAS_XR_HANDS; the dormant build never
    /// references the package.
    /// </summary>
    public sealed class XRHandSubsystemWrapper : XRHandsJointSource.IReplaySubsystem, IDisposable
    {
        readonly XRHandSubsystem _subsystem;
        readonly object _lock = new object();
        Dictionary<SeatedHandSide, IReadOnlyList<TrackedJointSample>> _latest;
        string _originId = string.Empty;
        double _observationTime = double.NegativeInfinity;

        public XRHandSubsystemWrapper(XRHandSubsystem subsystem)
        {
            _subsystem = subsystem ?? throw new ArgumentNullException(nameof(subsystem));
            _latest = new Dictionary<SeatedHandSide, IReadOnlyList<TrackedJointSample>>();
            _subsystem.updatedHands += OnUpdatedHands;
            if (!_subsystem.running)
                _subsystem.TrySetRunning(true);
        }

        public bool IsRunning { get { return _subsystem != null && _subsystem.running; } }

        public string TrackingOriginId { get { return _originId; } }

        /// <summary>The subsystem event time of the newest stored snapshot.</summary>
        public double LatestObservationTimeSeconds { get { return _observationTime; } }

        void OnUpdatedHands(XRHandSubsystem subsystem, XRHandSubsystemUpdatedArgs args)
        {
            lock (_lock)
            {
                _originId = subsystem.trackingOriginDevice?.deviceId.ToString() ?? "XRHandsOrigin";
                _observationTime = args.startTime; // subsystem event clock
                Store(args.leftHand, SeatedHandSide.Left);
                Store(args.rightHand, SeatedHandSide.Right);
            }
        }

        void Store(XRHand hand, SeatedHandSide side)
        {
            if (!hand.isTracked)
            {
                _latest.Remove(side);
                return;
            }
            var list = new List<TrackedJointSample>(XRHandJointIdMapper.XRMaxJointCount);
            for (int xr = 0; xr < XRHandJointIdMapper.XRMaxJointCount; xr++)
            {
                int official = XRHandJointIdMapper.MapToOfficialId(xr);
                if (official < 0) continue; // markers/Unspecified never mapped
                var joint = hand.GetJoint((XRHandJointID)xr);
                bool valid = joint.tracked;
                list.Add(new TrackedJointSample
                {
                    JointId = official,
                    Pose = new Pose(joint.currentPose.position, joint.currentPose.rotation),
                    IsValid = valid,
                });
            }
            _latest[side] = list;
        }

        public IReadOnlyList<TrackedJointSample> ReadHand(SeatedHandSide side)
        {
            lock (_lock)
            {
                return _latest.TryGetValue(side, out var list) ? list : null;
            }
        }

        public void Dispose()
        {
            _subsystem.updatedHands -= OnUpdatedHands;
        }
    }
#else
    /// <summary>
    /// Dormant-build placeholder: NO package types are referenced. The
    /// wrapper type exists so `#if HAS_XR_HANDS` code can compile-check
    /// against the same surface, but it can never be constructed — the
    /// adapter stays dormant and claims nothing.
    /// </summary>
    public sealed class XRHandSubsystemWrapper : XRHandsJointSource.IReplaySubsystem
    {
        XRHandSubsystemWrapper() { }
        public bool IsRunning { get { return false; } }
        public string TrackingOriginId { get { return string.Empty; } }
        public double LatestObservationTimeSeconds { get { return double.NegativeInfinity; } }
        public IReadOnlyList<TrackedJointSample> ReadHand(SeatedHandSide side) { return null; }
    }
#endif
}
