using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Neuralife.R6
{
    // All coordinates come from Body(). Only transforms on these private render copies are written.
    internal sealed class R6SeatedView : IDisposable
    {
        internal readonly struct Limb
        {
            internal readonly Vector3 Root, Mid, End;
            internal Limb(Vector3 root, Vector3 mid, Vector3 end)
            {
                Root = root; Mid = mid; End = end;
            }
            internal bool Valid => (Mid-Root).sqrMagnitude > 1e-8f &&
                (End-Mid).sqrMagnitude > 1e-8f && Root.sqrMagnitude < 100 &&
                Mid.sqrMagnitude < 100 && End.sqrMagnitude < 100;
        }

        sealed class Chain
        {
            readonly Transform a, b, c, hand;
            readonly float thumbDirection;
            readonly Quaternion qa, qb, qc, handRest;
            readonly Vector3 upper, lower, handOffset;

            internal Chain(Transform root, Transform mid, Transform end, Transform skin = null, bool left = false)
            {
                a = root; b = mid; c = end; hand = skin;
                upper = b.position-a.position; lower = c.position-b.position;
                qa = a.rotation; qb = b.rotation; qc = c.rotation;
                if (!hand) return;
                thumbDirection = left ? 1f : -1f;
                // Elena's mesh pivot is the chair axle. Use the same socket as Orbit and SeatedRider,
                // turned to face the R6 camera (-Z). Both hands are static open poses.
                var socket = new Vector3(left ? .27f : -.27f, left ? .745f : .758f, -.17f);
                handOffset = hand.position-socket;
                handRest = hand.rotation;
            }

            internal void Pose(Limb p)
            {
                var u = Quaternion.FromToRotation(upper, p.Mid-p.Root);
                var v = Quaternion.FromToRotation(u*lower, p.End-p.Mid)*u;
                a.SetPositionAndRotation(p.Root, u*qa);
                b.SetPositionAndRotation(p.Mid, v*qb);
                c.SetPositionAndRotation(p.End, hand ? v*qc : qc);
                if (!hand) return;
                // The driving mesh is palm down on a horizontal armrest. A
                // descending forearm needs the thumb towards the front, with
                // the palm beside the thigh. Do not displace the wrist socket.
                var direction=(p.End-p.Mid).normalized;
                var turn=90f*thumbDirection*Mathf.SmoothStep(0,1,Mathf.Clamp01(-direction.y));
                var aim = Quaternion.FromToRotation(Vector3.back,direction)*
                    Quaternion.AngleAxis(turn,Vector3.back);
                hand.SetPositionAndRotation(p.End+aim*handOffset, aim*handRest);
            }
        }

        readonly GameObject root;
        readonly Transform trunk;
        readonly Chain positiveArm, negativeArm, positiveLeg, negativeLeg;
        readonly Vector3 pivot, spine;
        readonly bool ready;

        internal R6SeatedView(Transform parent)
        {
            root = new GameObject("R6 seated display");
            root.transform.SetParent(parent, true);
            root.SetActive(false);
            try
            {
                var atlas = Resources.Load<GameObject>("Motion/AtlasRider");
                var elena = Resources.Load<GameObject>("ElenaDriveHands");
                if (!atlas || !elena) throw new InvalidOperationException("Missing AtlasRider or ElenaDriveHands");
                trunk = Object.Instantiate(atlas, root.transform, false).transform;
                var hands = Object.Instantiate(elena, root.transform, false);
                foreach (var animator in root.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
                foreach (var skin in trunk.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    skin.enabled = skin.name == "Performance" || skin.name == "Portrait" || skin.name == "Gaze";
                    if (!skin.enabled) continue;
                    skin.updateWhenOffscreen = true;
                    var slots = skin.sharedMaterials;
                    for (int i=0; i<slots.Length; ++i)
                    {
                        if (!slots[i]) continue;
                        string name = slots[i].name;
                        if (name=="Skin" || name=="Jersey" || name=="Lips") name="Atlas"+name;
                        if (name=="Iris") name="Pupil";
                        var paint=Resources.Load<Material>("Motion/"+name);
                        if (paint) slots[i]=paint;
                    }
                    skin.sharedMaterials=slots;
                }
                var finish=Resources.Load<Material>("Motion/AtlasSkin");
                foreach (var r in hands.GetComponentsInChildren<Renderer>(true))
                {
                    if (finish) r.sharedMaterial=finish;
                    if (r is SkinnedMeshRenderer s && s.sharedMesh)
                    {
                        s.updateWhenOffscreen=true;
                        if (s.sharedMesh.blendShapeCount>0) s.SetBlendShapeWeight(0,100f);
                    }
                }

                var nodes=root.GetComponentsInChildren<Transform>(true);
                Transform Find(string key)
                {
                    foreach(var t in nodes) if(t.name==key) return t;
                    throw new InvalidOperationException("Missing seated mesh node "+key);
                }
                // The native seated rig looks along +Z. R6's knee, toe and reach targets face -Z.
                trunk.rotation=Quaternion.Euler(0,180,0)*trunk.rotation;
                pivot=(Find("thigh_l").position+Find("thigh_r").position)*.5f;
                spine=(Find("upperarm_l").position+Find("upperarm_r").position)*.5f-pivot;
                Chain Arm(string side, bool left) => new Chain(Find("upperarm"+side),Find("lowerarm"+side),
                    Find("hand"+side),Find(left?"Elena_L":"Elena_R"),left);
                Chain Leg(string side) => new Chain(Find("thigh"+side),Find("calf"+side),Find("foot"+side));
                positiveArm=Arm("_l",true); negativeArm=Arm("_r",false);
                positiveLeg=Leg("_l"); negativeLeg=Leg("_r");
                ready=true;
            }
            catch (InvalidOperationException e)
            {
                Debug.LogWarning("[R6] Seated display unavailable. "+e.Message);
            }
        }

        internal bool Show(Vector3 hip, Vector3 neck, Limb activeArm, Limb otherArm, Limb negativeLeg, Limb positiveLeg)
        {
            if (!ready || !root || !activeArm.Valid || !otherArm.Valid || !negativeLeg.Valid ||
                !positiveLeg.Valid || !(hip.sqrMagnitude<100 && neck.sqrMagnitude<100 && (neck-hip).sqrMagnitude>1e-6f))
            {
                Hide();
                return false;
            }
            var lean=Quaternion.FromToRotation(spine,neck-hip);
            root.transform.SetPositionAndRotation(hip-lean*pivot,lean);
            this.negativeLeg.Pose(negativeLeg); this.positiveLeg.Pose(positiveLeg);
            bool positive=activeArm.Root.x>otherArm.Root.x;
            positiveArm.Pose(positive ? activeArm : otherArm);
            negativeArm.Pose(positive ? otherArm : activeArm);
            if (!root.activeSelf) root.SetActive(true);
            return true;
        }

        internal void Hide() { if (root && root.activeSelf) root.SetActive(false); }
        public void Dispose() { Hide(); if (root) Object.Destroy(root); }
    }
}
