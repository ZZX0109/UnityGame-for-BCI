using UnityEngine;

namespace Neuralife.VirtualHand
{
    // A passive connector carries the assembly joints. R19 must remain the sole
    // owner of the grasp joints on the two independently graspable rigidbodies.
    internal static class AssemblyLink
    {
        public static ConfigurableJoint Join(Rigidbody cap, Rigidbody body, Vector3 axis, Vector3 secondary)
        {
            var helper = new GameObject("Assembly coupling");
            helper.transform.SetParent(cap.transform.parent, false);
            helper.transform.SetPositionAndRotation(cap.position, cap.rotation);
            var rb = helper.AddComponent<Rigidbody>();
            rb.mass = .02f;
            rb.inertiaTensor = Vector3.one * .000008f;
            rb.solverIterations = 20;
            rb.velocity = cap.velocity;
            rb.angularVelocity = cap.angularVelocity;
            helper.AddComponent<FixedJoint>().connectedBody = cap;
            var joint = helper.AddComponent<ConfigurableJoint>();
            joint.axis = axis;
            joint.secondaryAxis = secondary;
            joint.connectedBody = body;
            joint.autoConfigureConnectedAnchor = false;
            joint.anchor = Vector3.zero;
            joint.connectedAnchor = Quaternion.Inverse(body.rotation) * (cap.position - body.position);
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Locked;
            joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Locked;
            return joint;
        }

        public static void Remove(ConfigurableJoint link)
        {
            link.gameObject.SetActive(false);
            if (Application.isPlaying) Object.Destroy(link.gameObject);
            else Object.DestroyImmediate(link.gameObject);
        }
    }

    internal sealed class PenCapTask : IDailyTask
    {
        internal const float TipX = .085f, MouthX = -.024f;
        const float Clearance = .004f; // 10 mm bore radius minus 6 mm marker nose
        Rigidbody pen, cap;
        ConfigurableJoint link;
        Insertion state;
        readonly int variant;

        internal PenCapTask(int variant = 0) => this.variant = (variant % 3 + 3) % 3;

        public void Build(DailyWorld w)
        {
            state = new Insertion();
            link = null;
            var gold = new Color(.99f, .56f, .09f);
            var ink = new Color(.05f, .18f, .31f);
            pen = w.Body(1, "Marker", new Vector3(-.106f, .015f, 0), .055f);
            float shift = variant == 0 ? 0 : variant == 1 ? 1 : -1;
            cap = w.Body(2, "Marker cap", new Vector3(.080f + .018f * shift, .015f, .042f * shift), .03f);
            cap.rotation = w.Root.rotation * Quaternion.Euler(0, shift * 24, 0);
            var barrel = Cylinder(w, pen, "Barrel", 0, .12f, .028f, ink);
            w.Grip(1, barrel.GetComponent<Collider>());
            Cylinder(w, pen, "Insert", .070f, .020f, .012f, Color.white);
            Cylinder(w, pen, "Nib", .0825f, .005f, .006f, ink);
            Cylinder(w, pen, "Marker band", .049f, .006f, .0285f, gold, false);
            var end = Cylinder(w, cap, "Pinch here", .012f, .024f, .028f, gold);
            w.Grip(2, end.GetComponent<Collider>(), true);
            Cylinder(w, cap, "Pinch band", .012f, .004f, .0285f, ink, false);
            // The mouth is open. A solid cylinder here would block the nib.
            const int facets = 12;
            for (int i = 0; i < facets; i++)
            {
                var q = Quaternion.AngleAxis(360f * i / facets, Vector3.right);
                var wall = w.Part(cap.transform, PrimitiveType.Cube, "Socket wall",
                    q * new Vector3(-.012f, .012f, 0), new Vector3(.024f, .004f, .00751f), gold);
                wall.transform.localRotation = q;
            }
            DailyFinish.For(pen.transform).Marker(false); DailyFinish.For(cap.transform).Marker(true);
            foreach (var body in new[] { pen, cap })
            {
                body.solverIterations = 20;
                body.solverVelocityIterations = 6;
                foreach (var c in body.GetComponentsInChildren<Collider>()) c.contactOffset = .0006f;
            }
        }

        static GameObject Cylinder(DailyWorld w, Rigidbody body, string name, float x, float length,
            float diameter, Color color, bool solid = true)
        {
            var part = w.Part(body.transform, PrimitiveType.Cylinder, name,
                new Vector3(x, 0, 0), new Vector3(diameter, length, diameter), color, solid);
            part.transform.localRotation = Quaternion.Euler(0, 0, -90);
            return part;
        }

        internal sealed class Insertion
        {
            internal bool Latched, Retained, Extracted;
            internal float Depth, Angle, Offset;
            bool approach, pulling;
            float previous, seatedAt, releasedFor;

            internal string Step(Vector3 tip, Vector3 penAxis, Vector3 opening, Vector3 capAxis,
                bool controlled, bool released, float dt)
            {
                Vector3 delta = tip - opening;
                Depth = Vector3.Dot(delta, capAxis);
                Angle = Vector3.Angle(penAxis, capAxis);
                // Test both ends of the inserted shaft against the bore.
                var radial = Vector3.ProjectOnPlane(delta, capAxis);
                var shaftAtMouth = delta - penAxis * (Mathf.Max(0, Depth) /
                    Mathf.Max(.1f, Vector3.Dot(penAxis, capAxis)));
                Offset = Mathf.Max(radial.magnitude, Vector3.ProjectOnPlane(shaftAtMouth, capAxis).magnitude);
                bool fits = Angle <= 10f && Offset <= Clearance && Depth <= .025f;
                float travel = Depth - previous;
                previous = Depth;
                if (Extracted) return "extracted";
                if (Latched)
                {
                    if (controlled && seatedAt - Depth > .004f)
                    {
                        Latched = false;
                        pulling = Retained;
                        Retained = false;
                        releasedFor = 0;
                        return "withdraw";
                    }
                    releasedFor = released && fits && Mathf.Abs(Depth - seatedAt) < .003f
                        ? releasedFor + dt : 0;
                    if (releasedFor >= .35f) Retained = true;
                    return Retained ? "retained" : "release";
                }
                if (pulling)
                {
                    if (!controlled || !fits) pulling = false;
                    else if (Depth < -.003f && travel < 0 && travel >= -.016f)
                    {
                        Extracted = true;
                        return "extracted";
                    }
                    else return "withdraw";
                }
                if (!controlled || !fits || Mathf.Abs(travel) > .016f) approach = false;
                if (controlled && fits && Depth <= 0) approach = true;
                if (!controlled) return "pinch";
                if (!approach) return "align";
                if (Depth >= .020f && travel > 0)
                {
                    Latched = true;
                    seatedAt = Depth;
                    approach = false;
                    return "release";
                }
                return "insert";
            }
        }

        public TaskResult Tick(DailyWorld w, float dt)
        {
            Vector3 a = pen.rotation * Vector3.right, b = cap.rotation * Vector3.right;
            bool held = w.BothHeld && w.Pinched(2);
            string phase = state.Step(pen.position + a * TipX, a, cap.position + b * MouthX, b,
                held, w.Released(2) && !w.Held(2), dt);
            if (state.Latched && !link)
            {
                link = AssemblyLink.Join(cap, pen, Vector3.right, Vector3.up);
                link.xDrive = new JointDrive { positionSpring = 350, positionDamper = 6, maximumForce = 2 };
            }
            if (state.Latched)
            {
                var motion = held ? ConfigurableJointMotion.Free : ConfigurableJointMotion.Locked;
                if (link.xMotion != motion) link.xMotion = motion;
            }
            else if (link)
            {
                AssemblyLink.Remove(link);
                link = null;
            }
            string hint = phase == "pinch" ? "一手握笔，另一手用拇指和食指捏笔帽深色环" :
                phase == "align" ? "退出笔尖，对准笔帽开口" :
                phase == "insert" ? "沿笔轴推进笔帽至卡合" :
                phase == "release" ? "松开笔帽，检查是否保持卡合" :
                phase == "retained" ? "卡合稳定。重新捏住笔帽，可沿轴拔出" :
                phase == "withdraw" ? "继续沿轴拔出" : "笔帽已拔出";
            return new TaskResult(phase, hint,
                System.FormattableString.Invariant($"angle_deg={state.Angle:F2} lateral_mm={state.Offset*1000:F2} depth_mm={state.Depth*1000:F2} latched={state.Latched} retained={state.Retained} extracted={state.Extracted}"),
                state.Retained || state.Extracted);
        }
    }
}
