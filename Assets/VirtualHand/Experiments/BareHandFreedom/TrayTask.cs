using System;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // Each grip has one R19 owner. Both grip reactions act on the same dynamic deck.
    internal sealed class TrayTask : IDailyTask
    {
        internal const float StartZ = -.098f, GoalZ = .098f;
        const float HalfHeight = .007f;
        static readonly Vector3 CupRest = new Vector3(-.057f, HalfHeight + .036f, 0);
        static readonly Vector3 ParcelRest = new Vector3(.057f, HalfHeight + .023f, 0);
        Rigidbody deck, cup, parcel, grip1, grip2;
        Trial trial;

        public void Build(DailyWorld w)
        {
            trial = new Trial();
            var center = new Vector3(0, HalfHeight + .001f, StartZ);
            var enamel = new Color(.12f, .32f, .40f);
            var edge = new Color(.25f, .59f, .64f);
            var cream = new Color(.94f, .88f, .74f);
            var target = new Color(.18f, .82f, .56f);
            deck = w.Body(3, "Tray", center, .25f);
            w.Part(deck.transform, PrimitiveType.Cube, "Deck", Vector3.zero,
                new Vector3(.278f, 2 * HalfHeight, .158f), enamel);
            for (int i = -1; i <= 1; i += 2)
            {
                w.Part(deck.transform, PrimitiveType.Cube, "Lip", new Vector3(0, .014f, i * .076f),
                    new Vector3(.278f, .014f, .006f), edge);
                w.Part(deck.transform, PrimitiveType.Cube, "Lip", new Vector3(i * .136f, .014f, 0),
                    new Vector3(.006f, .014f, .146f), edge);
                w.Part(w.Root, PrimitiveType.Cube, "Destination", new Vector3(0, .0006f, GoalZ + .086f*i),
                    new Vector3(.302f, .001f, .007f), target, false);
                w.Part(w.Root, PrimitiveType.Cube, "Destination", new Vector3(i * .148f, .0006f, GoalZ),
                    new Vector3(.007f, .001f, .172f), target, false);
            }
            grip1 = Handle(w, 1, -1, center, edge);
            grip2 = Handle(w, 2,  1, center, edge);

            // Two independent loads. No parenting to the deck, no magnets or pose writes.
            cup = w.Body(4, "Tumbler", center + CupRest + Vector3.up * .001f, .095f);
            w.Part(cup.transform, PrimitiveType.Cylinder, "Cup", Vector3.zero,
                new Vector3(.056f, .072f, .056f), cream);
            w.Part(cup.transform, PrimitiveType.Cylinder, "Coffee", Vector3.up * .0363f,
                new Vector3(.048f, .001f, .048f), new Color(.24f, .10f, .06f), false);
            parcel = w.Body(5, "Small carton", center + ParcelRest + Vector3.up * .001f, .07f);
            w.Part(parcel.transform, PrimitiveType.Cube, "Carton", Vector3.zero,
                new Vector3(.053f, .046f, .049f), new Color(.93f, .51f, .17f));
            w.Part(parcel.transform, PrimitiveType.Cube, "Band", Vector3.zero,
                new Vector3(.013f, .0468f, .0498f), cream, false);
        }

        Rigidbody Handle(DailyWorld w, int id, int side, Vector3 center, Color edge)
        {
            float x = .19f * side;
            foreach (int end in new[] {-1,1})
            {
                w.Part(deck.transform, PrimitiveType.Cube, "Post", new Vector3(.132f * side, .028f, end * .058f),
                    new Vector3(.014f, .056f, .012f), edge);
                w.Part(deck.transform, PrimitiveType.Cube, "Bridge", new Vector3(.161f * side, .056f, end * .058f),
                    new Vector3(.072f, .012f, .012f), edge);
            }
            var offset = new Vector3(x, .056f, 0);
            var handle = w.Body(id, side < 0 ? "Left grip" : "Right grip", center + offset, .085f);
            var rail = w.Part(handle.transform, PrimitiveType.Cube, "Grip", Vector3.zero,
                new Vector3(.031f, .03f, .106f), new Color(.97f, .66f, .22f));
            w.Grip(id, rail.GetComponent<Collider>());
            // R19 reserves the grip-side joint slot for its own authorized hand constraint.
            var weld = deck.gameObject.AddComponent<FixedJoint>();
            weld.autoConfigureConnectedAnchor = false;
            weld.anchor = offset;
            weld.connectedBody = handle;
            weld.connectedAnchor = Vector3.zero;
            weld.enableCollision = false;
            return handle;
        }

        public TaskResult Tick(DailyWorld w, float dt)
        {
            var local = w.Root.InverseTransformPoint(deck.position);
            var inv = Quaternion.Inverse(deck.rotation);
            var a = inv * (cup.position - deck.position) - CupRest;
            var b = inv * (parcel.position - deck.position) - ParcelRest;
            Vector3 up = deck.rotation * Vector3.up;
            float tilt = Vector3.Angle(up, Vector3.up);
            float height = local.y - HalfHeight;
            float shift = Mathf.Max(a.magnitude, b.magnitude);
            float goalError = new Vector2(local.x, local.z - GoalZ).magnitude;
            float heading = Vector3.Angle(deck.rotation * Vector3.forward, w.Root.forward);
            bool resting = Mathf.Abs(height) < .004f && tilt < 3f &&
                deck.velocity.magnitude < .045f && deck.angularVelocity.magnitude < .32f &&
                cup.velocity.magnitude < .05f && parcel.velocity.magnitude < .05f &&
                Mathf.Abs(a.y) < .004f && Mathf.Abs(b.y) < .004f;
            var sample = new Sample
            {
                tracked = w.Tracked(true) && w.Tracked(false),
                paired = w.BothHeld, left = w.Held(1), right = w.Held(2),
                releasedLeft = w.Released(1), releasedRight = w.Released(2),
                atStart = new Vector2(local.x, local.z - StartZ).magnitude <= .045f,
                atGoal = goalError <= .029f && heading < 10f,
                height = height, tilt = tilt, resting = resting, shift = shift,
                loadTilt = Mathf.Max(Vector3.Angle(cup.rotation * Vector3.up, up),
                    Vector3.Angle(parcel.rotation * Vector3.up, up))
            };
            trial.Step(sample, dt);
            float total = deck.mass + grip1.mass + grip2.mass + cup.mass + parcel.mass;
            var center = (deck.worldCenterOfMass * deck.mass + grip1.worldCenterOfMass * grip1.mass +
                grip2.worldCenterOfMass * grip2.mass + cup.worldCenterOfMass * cup.mass +
                parcel.worldCenterOfMass * parcel.mass) / total;
            Vector3 com = inv * (center - deck.position);
            string metrics = FormattableString.Invariant(
                $"grip1={sample.left} grip2={sample.right} paired={sample.paired} tracked={sample.tracked} tilt_deg={tilt:F2} load_shift_mm={shift*1000:F1} com_x_mm={com.x*1000:F1} com_z_mm={com.z*1000:F1} mass_kg={total:F3} height_mm={height*1000:F1} goal_mm={goalError*1000:F1} losses={trial.Losses} recoveries={trial.Recoveries}");
            return new TaskResult(trial.Phase.ToString(), trial.Hint, metrics, trial.Phase == Stage.Complete);
        }

        internal struct Sample
        {
            internal bool tracked, paired, left, right, releasedLeft, releasedRight, atStart, atGoal, resting;
            internal float height, tilt, shift, loadTilt;
        }

        internal enum Stage { Acquire, Lift, Carry, Lower, Release, Recover, Unstable, LoadLost, Complete }

        internal sealed class Trial
        {
            internal Stage Phase { get; private set; }
            internal int Losses { get; private set; }
            internal int Recoveries { get; private set; }
            float supported, settled;
            internal string Hint
            {
                get
                {
                    switch (Phase)
                    {
                        case Stage.Lift: return "双手同时抬高托盘约 5 厘米";
                        case Stage.Carry: return "保持水平，移到绿色框上方";
                        case Stage.Lower: return "在框内放稳托盘，先别松手";
                        case Stage.Release: return "托盘放稳了，依次松开双手";
                        case Stage.Recover: return "重新握住两侧，回到起点再抬起";
                        case Stage.Unstable: return "托盘倾斜或物品滑动，请回到起点";
                        case Stage.LoadLost: return "物品滑落或翻倒，请重置";
                        case Stage.Complete: return "托盘已放稳，搬运完成";
                        default: return "在起点双手分别握住两个金色把手";
                    }
                }
            }

            internal void Step(Sample s, float dt)
            {
                if (Phase == Stage.Complete || Phase == Stage.LoadLost || !(dt > 0)) return;
                if (s.shift > .075f || s.loadTilt > 45f)
                {
                    Phase = Stage.LoadLost;
                    return;
                }
                if (s.tilt > 14f || s.shift > .038f || s.loadTilt > 15f)
                {
                    Phase = Stage.Unstable;
                    supported = settled = 0;
                    return;
                }
                bool both = s.paired && s.left && s.right && s.tracked;
                if (Phase == Stage.Acquire || Phase == Stage.Recover || Phase == Stage.Unstable)
                {
                    if (both && s.atStart && s.height < .025f)
                    {
                        if (Phase == Stage.Recover) Recoveries++;
                        Phase = Stage.Lift;
                    }
                    return;
                }
                // Let a small release impulse dissipate on the table. A lift or
                // tracking cancellation still invalidates the placement.
                if (Phase == Stage.Release && s.atGoal && Mathf.Abs(s.height) < .008f && s.tracked &&
                    (s.left || s.releasedLeft) && (s.right || s.releasedRight))
                {
                    settled = s.resting && !s.left && !s.right ? settled + dt : 0;
                    if (settled >= .25f) Phase = Stage.Complete;
                    return;
                }
                if (!both)
                {
                    Losses++;
                    Phase = Stage.Recover;
                    supported = settled = 0;
                    return;
                }
                if (Phase == Stage.Lift)
                {
                    if (s.height >= .04f && s.atStart) Phase = Stage.Carry;
                    return;
                }
                if (Phase == Stage.Carry)
                {
                    if (s.height < .024f)
                    {
                        supported = 0;
                        Phase = Stage.Acquire;
                        return;
                    }
                    supported += dt;
                    if (s.atGoal && supported >= .25f) Phase = Stage.Lower;
                    return;
                }
                if (!s.atGoal)
                {
                    settled = 0;
                    Phase = Stage.Carry;
                    return;
                }
                Phase = Stage.Lower;
                settled = s.resting ? settled + dt : 0;
                if (settled >= .12f)
                {
                    Phase = Stage.Release;
                    settled = 0;
                }
            }
        }
    }
}
