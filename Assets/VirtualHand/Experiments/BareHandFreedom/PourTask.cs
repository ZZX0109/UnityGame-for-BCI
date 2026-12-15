using System;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // Fixed-step volume balance in mL. The visible jet and receiver use the same
    // gravity ray. No rigidbody is teleported or parented to a hand.
    internal sealed class PourTask : IDailyTask
    {
        internal const float Initial = 300f, Capacity = 200f, Goal = 120f;
        const float Rim = .078f, Radius = .031f, Spout = .161f;
        internal float Remaining { get; private set; } = Initial;
        internal float Filled { get; private set; }
        internal float Spilled { get; private set; }
        internal float Controlled { get; private set; }
        Rigidbody cup, bottle;
        Transform milk, jet;
        float restTime;
        bool done, returned;

        public void Build(DailyWorld w)
        {
            var mint = new Color(.07f,.59f,.56f);
            var cream = new Color(.99f,.96f,.83f);
            var cobalt = new Color(.09f,.33f,.74f);
            cup = w.Body(1, "Cup", new Vector3(-.103f,.001f,0), .085f);
            bottle = w.Body(2, "MilkBottle", new Vector3(.103f,.001f,0), .34f);
            w.Part(cup.transform, PrimitiveType.Cylinder, "Base", Vector3.up * .003f,
                new Vector3(.074f,.006f,.074f), mint);
            // A hollow compound cup leaves the same aperture used by the ray.
            for (int i=0; i<12; ++i)
            {
                var yaw = Quaternion.Euler(0,30*i,0);
                var wall = w.Part(cup.transform, PrimitiveType.Cube, "Wall",
                    yaw * new Vector3(0,.042f,.034f), new Vector3(.020f,.072f,.006f), mint);
                wall.transform.localRotation = yaw;
                var collider = wall.GetComponent<Collider>();
                collider.contactOffset = .001f;
                w.Grip(1,collider);
            }
            milk = w.Part(cup.transform, PrimitiveType.Cylinder, "Liquid", Vector3.zero,
                new Vector3(.062f,.001f,.062f), cream,false).transform;
            milk.gameObject.SetActive(false);
            var body = w.Part(bottle.transform, PrimitiveType.Cylinder, "Bottle",
                Vector3.up*.058f, new Vector3(.07f,.116f,.07f), cream);
            w.Grip(2,body.GetComponent<Collider>());
            w.Part(bottle.transform, PrimitiveType.Cylinder,"Label",Vector3.up*.058f,
                new Vector3(.0708f,.053f,.0708f),cobalt,false);
            w.Part(bottle.transform, PrimitiveType.Cylinder,"Shoulder",Vector3.up*.12f,
                new Vector3(.056f,.017f,.056f),cream);
            w.Part(bottle.transform, PrimitiveType.Cylinder,"Neck",Vector3.up*.144f,
                new Vector3(.029f,.034f,.029f),cream);
            w.Part(bottle.transform, PrimitiveType.Cylinder,"Opening",Vector3.up*Spout,
                new Vector3(.022f,.001f,.022f),cobalt,false);
            jet = w.Part(w.Root, PrimitiveType.Cylinder,"Jet",Vector3.zero,
                new Vector3(.008f,.001f,.008f),cream,false).transform;
            jet.gameObject.SetActive(false);
        }

        // The aperture is in the tilted rim plane, not a radius around the cup origin.
        internal static bool Receiver(Vector3 spout, Vector3 center, Vector3 up,
                                      out float distance, out float miss)
        {
            distance = -1;
            miss = -1;
            float cosine = Vector3.Dot(up,Vector3.up);
            if (cosine < .94f) return false;
            distance = Vector3.Dot(spout-center,up)/cosine;
            miss = (spout-Vector3.up*distance-center).magnitude;
            return distance > 0 && miss <= Radius-.004f;
        }

        internal float Transfer(float angle, float dt, bool aligned, bool bothHeld, float cupTilt)
        {
            float amount = Mathf.Min(Remaining, 95f*Mathf.InverseLerp(70,120,angle)*Mathf.Max(0,dt));
            Remaining -= amount;
            float received = aligned ? Mathf.Min(Capacity-Filled,amount) : 0;
            Filled += received;
            if (bothHeld) Controlled += received;
            Spilled += amount-received;
            // A tipped cup loses previously delivered liquid as well.
            float lost = Mathf.Min(Filled,150f*Mathf.InverseLerp(28,90,cupTilt)*Mathf.Max(0,dt));
            Filled -= lost;
            Controlled = Mathf.Max(0, Controlled-lost);
            Spilled += lost;
            return amount;
        }

        static bool OnTable(DailyWorld w, Rigidbody body)
        {
            var p = w.Root.InverseTransformPoint(body.position);
            return Mathf.Abs(p.x)<.38f && Mathf.Abs(p.z)<.22f && Mathf.Abs(p.y)<.009f &&
                   body.velocity.sqrMagnitude<.001f && body.angularVelocity.sqrMagnitude<.04f;
        }

        public TaskResult Tick(DailyWorld w, float dt)
        {
            var mouth = bottle.position+bottle.transform.up*Spout;
            var center = cup.position+cup.transform.up*Rim;
            float angle = Vector3.Angle(Vector3.up,bottle.transform.up);
            float tilt = Vector3.Angle(Vector3.up,cup.transform.up);
            bool hit = Receiver(mouth,center,cup.transform.up,out float distance,out float miss);
            float flow = done ? 0 : Transfer(angle,dt,hit,w.BothHeld,tilt);
            jet.gameObject.SetActive(flow>0);
            if (flow>0)
            {
                float length = hit ? distance : Mathf.Max(.001f,mouth.y-w.Root.position.y);
                jet.position = mouth-Vector3.up*(length*.5f);
                jet.localScale = new Vector3(.008f,length*.5f,.008f);
            }
            milk.gameObject.SetActive(Filled>0);
            float h = .070f*Filled/Capacity;
            milk.localPosition = Vector3.up*(.006f+h*.5f);
            milk.localScale = new Vector3(.062f,Mathf.Max(.00001f,h*.5f),.062f);
            if (Controlled<Goal || angle>70) returned = false;
            else if (w.BothHeld && angle<15 && tilt<15) returned = true;
            bool resting = returned && !w.Held(1) && !w.Held(2) && angle<15 && tilt<15 &&
                           w.Released(1) && w.Released(2) && OnTable(w,bottle) && OnTable(w,cup);
            restTime = resting ? restTime+dt : 0;
            done |= restTime>=.35f;
            string metrics = FormattableString.Invariant($"filled_ml={Filled:F1},controlled_ml={Controlled:F1},remaining_ml={Remaining:F1},spill_ml={Spilled:F1},miss_mm={miss*1000:F1},bottle_deg={angle:F1},cup_deg={tilt:F1}");
            if (done) return new TaskResult("complete","倒奶完成",metrics,true);
            if (Controlled + Mathf.Min(Remaining,Capacity-Filled)<Goal)
                return new TaskResult("retry","可用牛奶不足，请重置任务",metrics);
            if (returned) return new TaskResult("place","直立放回杯和瓶，松开双手",metrics);
            if (!w.BothHeld) return new TaskResult("hold","双手分别握住杯子与奶瓶",metrics);
            if (Controlled>=Goal) return new TaskResult("return","达到目标，回正奶瓶与杯子",metrics);
            if (!hit) return new TaskResult("align","保持杯子直立，瓶口移至杯口正上方",metrics);
            return new TaskResult("pour",$"缓慢倾倒   {Controlled:F0} / {Goal:F0} mL",metrics);
        }
    }
}
