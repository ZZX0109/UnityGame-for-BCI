using System;
using UnityEngine;
using UnityEngine.XR.Hands;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;
using Neuralife.VirtualHand.TrackedTasks;

namespace Neuralife.VirtualHand
{
    // Standalone scene adapter. A single candidate owns a private rigid body.
    // No writes to the W02 task suite, logs, cameras, input frames or global physics.
    public sealed class W02SphereGrip : IDisposable
    {
        static readonly XRHandJointID[] Tips = { XRHandJointID.ThumbTip, XRHandJointID.IndexTip,
            XRHandJointID.MiddleTip, XRHandJointID.RingTip, XRHandJointID.LittleTip };
        readonly Vector3[] tips = new Vector3[5], chain = new Vector3[15];
        readonly float[] radii = new float[5];
        readonly BareHandTrackingSource source;
        readonly TrackedDesk desk;
        readonly BilateralProp prop;
        TrackedDesk.Contact contact;
        Pose palm;
        double sampledAt;
        int side;
        public bool Listening
        {
            get => source && source.enabled;
            set { if (source) source.enabled = value; }
        }
        public long Epoch => source ? source.Epoch : -1;
        public long Sequence => source ? source.DynamicSequence : -1;
        public double Timestamp => source.DynamicAt;
        public Vector3 Center => prop.Body.position;
        public bool Supported => prop.Held && prop.Holder == (TrackedTasks.SeatedHandSide)side &&
            !prop.SecondHolder.HasValue && prop.SupportMask != 0 && contact.PairBits(side) != 0 &&
            contact.Phase == TrackedDesk.Contact.GripPhase.Held;
        public bool Opened => !prop.Held && contact.Phase == TrackedDesk.Contact.GripPhase.Opened &&
            contact.ReleaseReason == "opened";
        public bool Disturbed => contact.crossMask[side] != 0 || contact.ReleaseReason == "spring_drift" ||
            contact.Phase == TrackedDesk.Contact.GripPhase.Recovering;
        public Vector3 Thumb => tips[0];
        public Vector3 Index => tips[1];
        public float ThumbRadius => radii[0];
        public float IndexRadius => radii[1];
        public Quaternion PalmRotation => palm.rotation;

        internal static void ReadPhalanges(BareHandJointFrame input,Transform space,Vector3[] chain)
        {
            for(int i=0;i<5;i++)
                for(int k=0;k<3;k++)
                {
                    input.TryGetJoint(XRHandJointIDUtility.FromIndex(Tips[i].ToIndex()-1-k),out var joint);
                    chain[i*3+k]=space.TransformPoint(joint.position);
                }
        }
        internal static bool Timely(BareHandJointFrame frame,double now)
        {
            double age=now-frame.UpdatedAt;
            return frame.IsTracked && age>=0 && age<BareHandTrackingSource.MaxFrameAgeS && frame.ValidJointCount==BareHandJointFrame.JointCount;
        }
        // A missing radius is not a missing pose. Use the same width-mapped pads for
        // display and contact. A missing calibration still fails the desk gate.
        internal static float TrainingRadius(int finger,float width,float observed)
        {
            if (width > .01f && width < .25f) return SphereGeometry.PadRadius(finger,width);
            return observed > 0f && observed < .05f ? observed : .008f;
        }
        internal static Vector3 PadCenter(BareHandJointFrame frame,int digit,Vector3 p,float r)
        {
            var distal=XRHandJointIDUtility.FromIndex(Tips[digit].ToIndex()-1);
            return frame.TryGetJoint(distal,out var joint)?Vector3.MoveTowards(p,joint.position,r*.85f):p;
        }

        public W02SphereGrip(BoxCollider table)
        {
            desk = new TrackedDesk(table);
            var go = new GameObject("W02 sphere proxy");
            source = go.AddComponent<BareHandTrackingSource>();
            source.enabled = false;
            var body = go.AddComponent<Rigidbody>();
            body.mass = .035f;
            body.freezeRotation = true;
            body.isKinematic = true;
            body.detectCollisions = false;
            var ball = go.AddComponent<SphereCollider>();
            ball.isTrigger = true;
            var profile = go.AddComponent<PhysicalGraspBody>();
            profile.body = body;
            profile.colliders = new Collider[] { ball };
            // W02 Contact caches a renderer property block for its optional support tint.
            go.AddComponent<MeshRenderer>().enabled = false;
            prop = new BilateralProp { Root = go, Collider = ball, Body = body, Profile = profile };
        }

        public bool Read(int hand, Transform origin, double now)
        {
            var f = hand == 0 ? source.Left : source.Right;
            return (hand == 0 || hand == 1) && (hand == 0 ? source.LeftFresh : source.RightFresh) &&
                f.UpdatedAt == Timestamp && ReadFrame(f, origin, now);
        }

        internal bool ReadFrame(BareHandJointFrame f, Transform origin, double now)
        {
            if (!Timely(f, now) || !TrackedDesk.Recent(f.UpdatedAt, now) ||
                !f.TryGetJoint(XRHandJointID.Palm, out var p) ||
                !f.TryGetJoint(XRHandJointID.IndexProximal, out var a) ||
                !f.TryGetJoint(XRHandJointID.LittleProximal, out var b)) return false;
            float width = Vector3.Distance(a.position, b.position);
            if (!(width > .01f && width < .25f)) return false;
            palm = new Pose(origin.TransformPoint(p.position), origin.rotation * p.rotation);
            for (int i = 0; i < 5; i++)
            {
                if (!f.TryGetJoint(Tips[i], out var finger)) return false;
                radii[i] = TrainingRadius(i, width, f.Radius[Tips[i].ToIndex()]);
                tips[i] = origin.TransformPoint(PadCenter(f, i, finger.position, radii[i]));
            }
            ReadPhalanges(f, origin, chain);
            sampledAt = f.UpdatedAt;
            return true;
        }

        // Broad phase only. The midpoint does not move the object or award a hold.
        public float CandidateDistance(Vector3 center, float radius, bool requireExterior = false)
        {
            var a = Thumb - center;
            float gap = a.magnitude - radius - radii[0];
            if (Mathf.Abs(gap) > .019f || (requireExterior && gap < 0)) return float.PositiveInfinity;
            float best = float.PositiveInfinity;
            for (int i = 1; i < tips.Length; i++)
            {
                var b = tips[i] - center;
                float other = b.magnitude - radius - radii[i];
                if (Vector3.Dot(a, b) < 0 && Mathf.Abs(other) <= .019f && (!requireExterior || other >= 0))
                    best = Mathf.Min(best, (a + b).sqrMagnitude);
            }
            return best;
        }

        public void Select(int id, int hand, Vector3 center, float radius)
        {
            Clear();
            side = hand;
            prop.Profile.objectId = id + 1;
            prop.Size = Vector3.one * (2 * radius);
            ((SphereCollider)prop.Collider).radius = radius;
            prop.Initial = center;
            prop.Root.transform.position = center;
            prop.Body.position = center;
            contact = new TrackedDesk.Contact(prop, true);
        }

        public void Resolve()
        {
            contact.Sample(side, true, tips, radii, palm.rotation, sampledAt, true, false, desk, chain, palm.position);
            contact.Resolve(false);
            if (!Supported) return;
            prop.Body.isKinematic = false;
            contact.Drive();
        }

        public bool Coast()
        {
            if (!Supported) return false;
            contact.Drive();
            return Supported;
        }

        public void Clear()
        {
            if (prop.Body && !prop.Body.isKinematic)
            {
                prop.Body.velocity = prop.Body.angularVelocity = Vector3.zero;
                prop.Body.isKinematic = true;
            }
            contact = null;
            prop.ClearOwnership();
        }

        public void Dispose()
        {
            if (!prop.Root) return;
            prop.Root.SetActive(false);
            if (Application.isPlaying) UnityEngine.Object.Destroy(prop.Root);
            else UnityEngine.Object.DestroyImmediate(prop.Root);
        }
    }
}
