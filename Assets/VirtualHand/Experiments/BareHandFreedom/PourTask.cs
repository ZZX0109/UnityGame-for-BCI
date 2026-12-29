using System;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // Fixed-step volume balance in mL. The visible jet and receiver use the same
    // gravity ray. No rigidbody is teleported or parented to a hand.
    internal sealed class PourTask : IDailyTask
    {
        internal const float Initial = 300f, Capacity = 200f, Goal = 120f;
        const float Rim = .188f, Radius = .042f, Spout = .188f;
        internal float Remaining { get; private set; } = Initial;
        internal float Filled { get; private set; }
        internal float Spilled { get; private set; }
        internal float Controlled { get; private set; }
        Rigidbody cup, bottle;
        Transform milk, jet, source;
        float restTime;
        bool done, returned;

        public void Build(DailyWorld w)
        {
            var mint = new Color(.07f,.59f,.56f);
            var cream = new Color(.99f,.96f,.83f);

            w.Vessels = true;
            cup = w.Body(1, "Cup", new Vector3(-.103f,.001f,0), .085f);
            bottle = w.Body(2, "MilkBottle", new Vector3(.103f,.001f,0), .34f);
            foreach(var b in new[]{cup,bottle}){
                w.Part(b.transform,PrimitiveType.Cylinder,"Base",Vector3.up*.002f,new Vector3(.089f,.004f,.089f),mint);
                for(int i=0;i<16;i++){
                    var yaw=Quaternion.Euler(0,22.5f*i,0);
                    var wall=w.Part(b.transform,PrimitiveType.Cube,"Wall",yaw*new Vector3(0,.096f,.0435f),new Vector3(.0174f,.184f,.003f),mint);
                    wall.transform.localRotation=yaw;
                    w.Grip(b==cup?1:2,wall.GetComponent<Collider>());
                }
                DailyFinish.For(b.transform).Pour(b==bottle);
            }
            milk=w.Part(cup.transform,PrimitiveType.Cylinder,"Liquid",Vector3.zero,new Vector3(.083f,.001f,.083f),cream,false).transform;
            source=w.Part(bottle.transform,PrimitiveType.Cylinder,"Milk",Vector3.zero,new Vector3(.083f,.001f,.083f),cream,false).transform;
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
            return distance > 0 && miss <= Radius-.010f;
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

        public TaskResult Tick(DailyWorld w, float dt) => Advance(w,dt,true);
        internal void UnscoredStep(DailyWorld w,float dt) => Advance(w,dt,false);

        TaskResult Advance(DailyWorld w, float dt, bool score)
        {
            var mouth = bottle.position+bottle.transform.up*Spout+Vector3.ProjectOnPlane(Vector3.down,bottle.transform.up).normalized*.042f;
            var center = cup.position+cup.transform.up*Rim;
            float angle = Vector3.Angle(Vector3.up,bottle.transform.up);
            float tilt = Vector3.Angle(Vector3.up,cup.transform.up);
            bool hit = Receiver(mouth,center,cup.transform.up,out float distance,out float miss);
            float flow = done ? 0 : Transfer(angle,dt,hit,score && w.BothHeld,tilt);
            jet.gameObject.SetActive(flow>0);
            if (flow>0)
            {
                float length = hit ? distance : Mathf.Max(.001f,mouth.y-w.Root.position.y);
                jet.position = mouth-Vector3.up*(length*.5f);
                jet.localScale = new Vector3(.008f,length*.5f,.008f);
            }
            milk.gameObject.SetActive(Filled>0);
            source.gameObject.SetActive(Remaining>0);
            float level=Remaining*.00018f;
            source.localPosition=Vector3.up*(.004f+level*.5f);
            source.localScale=new Vector3(.083f,Mathf.Max(.00001f,level*.5f),.083f);
            float h=Filled*.00018f;
            milk.localPosition = Vector3.up*(.004f+h*.5f);
            milk.localScale = new Vector3(.083f,Mathf.Max(.00001f,h*.5f),.083f);
            if (Controlled<Goal || angle>70) returned = false;
            else if (score && w.BothHeld && angle<15 && tilt<15) returned = true;
            if (!score) return default;
            bool resting = returned && !w.Held(1) && !w.Held(2) && angle<15 && tilt<15 &&
                           w.Released(1) && w.Released(2) && OnTable(w,bottle) && OnTable(w,cup);
            restTime = resting ? restTime+dt : 0;
            done |= restTime>=.35f;
            string metrics = FormattableString.Invariant($"filled_ml={Filled:F1},controlled_ml={Controlled:F1},remaining_ml={Remaining:F1},spill_ml={Spilled:F1},miss_mm={miss*1000:F1},bottle_deg={angle:F1},cup_deg={tilt:F1}");
            if (done) return new TaskResult("complete","倒奶完成",metrics,true);
            if (Controlled + Mathf.Min(Remaining,Capacity-Filled)<Goal)
                return new TaskResult("retry","可用牛奶不足，请重置任务",metrics);
            if (returned) return new TaskResult("place","直立放回杯和壶，松开双手",metrics);
            if (!w.BothHeld) return new TaskResult("hold","双手分别握住杯子与奶壶",metrics);
            if (Controlled>=Goal) return new TaskResult("return","达到目标，回正奶壶与杯子",metrics);
            if (!hit) return new TaskResult("align","保持杯子直立，壶口移至杯口正上方",metrics);
            return new TaskResult("pour",$"缓慢倾倒   {Controlled:F0} / {Goal:F0} mL",metrics);
        }
    }
}
