using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Desktop drive poses baked from Game04 Elena Open/Close. No XR hand authority.
    public sealed class SeatedDriver
    {
        readonly Transform left, right, hand, handle;
        readonly Vector3 handRest, handleRest, gripRest;
        readonly Transform axle;
        readonly SkinnedMeshRenderer fingers;
        readonly Renderer[] handSurfaces;
        internal void SetHandMaterial(Material material)
        {
            foreach(var surface in handSurfaces)surface.sharedMaterial=material;
        }
        readonly float Travel;
        Vector2 origin;
        internal SkinnedMeshRenderer Fingers => fingers;
        // The baked mesh pivot is at the chair base. Use the calibrated grip frame.
        internal Pose Palm => new Pose(Grip,hand.rotation);
        internal Vector3 Grip => hand.position-axle.TransformVector(handRest-gripRest);
        public bool Holding { get; private set; }
        public bool Ready { get; private set; }
        public Vector3 Target => axle.TransformPoint(handleRest + Vector3.up*neutralCap);
        readonly float neutralCap;

        public void Release()
        {
            Holding = Ready = false;
            handle.position = axle.TransformPoint(handleRest);
            Rig.ArticulateStick();
            fingers.SetBlendShapeWeight(0,100);
            hand.position = axle.TransformPoint(handRest);
        }

        // Pointer coordinates in units of one full stick throw, relative to the cap.
        public Vector2 Manipulate(Vector2 pointer, bool pressed, bool held)
        {
            if (!held && Holding) Release();
            if (!Holding)
            {
                float distance = pointer.magnitude;
                Ready = distance <= .28f;
                float lift = Mathf.InverseLerp(.28f,.85f,distance);
                Vector2 reach = Vector2.ClampMagnitude(pointer,1)*(.045f*Mathf.InverseLerp(.85f,1,distance));
                hand.position = axle.TransformPoint(handRest + new Vector3(reach.x,lift*.09f,reach.y));
                fingers.SetBlendShapeWeight(0,100);
                if (!Ready || !pressed || !held) return Vector2.zero;
                origin = pointer;
                Holding = true;
                fingers.SetBlendShapeWeight(0,0);
            }
            var push = Vector2.ClampMagnitude(pointer-origin,1);
            hand.position = axle.TransformPoint(handRest + new Vector3(push.x,0,push.y)*Travel);
            var displacement = axle.InverseTransformPoint(hand.position)-handRest;
            handle.position = axle.TransformPoint(handleRest+displacement);
            Rig.ArticulateStick();
            var actual = axle.InverseTransformPoint(handle.position)-handleRest;
            return Vector2.ClampMagnitude(new Vector2(actual.x,actual.z)/Travel,1);
        }

        public OrbitRig Rig { get; }

        public SeatedDriver(Transform axle, WheelchairProfile profile=null)
        {
            this.axle = axle;
            profile ??= new WheelchairProfile();
            Travel=profile.IsE50 ? profile.stickTravel : .007f;
            if(!(Travel>0) || float.IsInfinity(Travel))
                throw new System.ArgumentOutOfRangeException(nameof(profile.stickTravel));
            if(profile.IsE50)
                Rig=E50Model.Build(axle,profile);
            else
            {
                var chair = Object.Instantiate(Resources.Load<GameObject>("Orbit"), axle, false);
                Rig=chair.GetComponent<OrbitRig>();
                Rig.Bind(axle,profile);
            }
            var hands = Object.Instantiate(Resources.Load<GameObject>("ElenaDriveHands"), axle, false);
            hands.transform.localRotation = Quaternion.Euler(0,180,0) * hands.transform.localRotation;
            Transform Part(GameObject model,string name)
            {
                foreach(var t in model.GetComponentsInChildren<Transform>())
                    if (t.name == name) return t;
                throw new System.InvalidOperationException("Missing seated rig node "+name);
            }
            left = Rig.drives[0];
            right = Rig.drives[1];
            handle = Rig.handle;
            neutralCap=profile.IsE50 ? profile.CapHeight : .103f;
            hand = Part(hands,"Elena_R");
            fingers = hand.GetComponent<SkinnedMeshRenderer>();
            if(profile.IsE50)
            {
                // The Elena meshes have their rest pose baked in the original axle
                // frame. Align each wrist before recording rest offsets for reach/return.
                Vector3 delta=profile.controllerOrigin-new Vector3(.270f,.716f,.261f);
                hand.position+=axle.TransformVector(delta+Vector3.up*(profile.stickHeight-.083f));
                Part(hands,"Elena_L").position+=axle.TransformVector(new Vector3(-delta.x,delta.y,delta.z));
            }
            handRest = axle.InverseTransformPoint(hand.position);
            handleRest = axle.InverseTransformPoint(handle.position);
            gripRest = axle.InverseTransformPoint(Rig.grip.position);
            handSurfaces=hands.GetComponentsInChildren<Renderer>();
            SetHandMaterial(Resources.Load<Material>("Motion/AtlasSkin"));
        }

        // Reuse the original hand-to-grip offset and Release blend shape.
        // Only this class writes the hand, including during parked table work.
        internal void ReachCup(Vector3 gripCenter, float closure)
        {
            hand.position = gripCenter + axle.TransformVector(handRest - gripRest);
            fingers.SetBlendShapeWeight(0,100*(1-Mathf.Clamp01(closure)));
        }

        public void Steer(Vector2 command)
        {
            // Short-travel parallel stick. The palm slides on the arm pad with the handle.
            fingers.SetBlendShapeWeight(0,0);
            var offset = new Vector3(command.x,0,command.y)*Travel;
            handle.position = axle.TransformPoint(handleRest+offset);
            Rig.ArticulateStick();
            hand.position = axle.TransformPoint(handRest+offset);
        }

        public void Roll(Vector2 radians)
        {
            Rig.RollCasters(radians);
            left.Rotate(axle.right,radians.x*Mathf.Rad2Deg,Space.World);
            right.Rotate(axle.right,radians.y*Mathf.Rad2Deg,Space.World);
        }
    }
}
