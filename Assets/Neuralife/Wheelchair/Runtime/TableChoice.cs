using System;
using UnityEngine;

[assembly:System.Runtime.CompilerServices.InternalsVisibleTo("Neuralife.Wheelchair.PlayTests")]

namespace Neuralife.Wheelchair
{
    [Serializable]
    internal struct ChoiceSample
    {
        public string trial_id, @event, stage, wrist_source, reason, candidate_source, assist;
        public int attempt, frame, requested, selected, head, eye, wrist, candidate;
        public long physics_tick, t_us;
        public double unity_time_s, eye_time_s, eye_age_s;
    }

    // The cue is shown separately. Candidate computation never sees the answer.
    // Only explicit user input can accept a candidate or choose another object.
    internal sealed class TableChoice
    {
        const double FreshSeconds = .15;
        readonly Transform[] targets = new Transform[3];
        readonly Transform parent;
        readonly System.Random random = new System.Random();
        readonly int[] order = {1,2,3};
        readonly Renderer[] bodies = new Renderer[3];
        Transform highlight;
        bool linked, controller;
        LookSource source;
        int previous, prompted;
        double started, expires, lastStamp;
        string cue;
        TableCup batch;
        TrialRecorder log;
        public bool Active { get; private set; }
        internal bool ChoosingPad { get; private set; }
        string Stage => ChoosingPad ? "pad" : "cup";
        public string Prompt { get; private set; }
        internal int Requested { get; private set; }
        internal int Attempt { get; private set; }
        internal int Candidate { get; private set; }
        internal int Selected { get; private set; }
        internal string Assist { get; private set; }
        internal string Reason { get; private set; }
        public TableChoice(Transform parent) { this.parent = parent; }

        string Label(int slot) => ChoosingPad
            ? (slot == 1 ? "A (left)" : slot == 2 ? "B (center)" : "C (right)")
            : (slot == 1 ? "LEFT (blue)" : slot == 2 ? "CENTER (gold)" : "RIGHT (pink)");

        internal static Color PadTint(int slot) => slot == 1 ? new Color(.03f,.72f,.76f) :
            slot == 2 ? new Color(.64f,.32f,.96f) : new Color(.23f,.77f,.31f);

        internal static Color Tint(int slot) => slot == 1 ? new Color(.08f,.49f,1) :
            slot == 2 ? new Color(1,.78f,.1f) : new Color(.96f,.2f,.51f);

        Transform Marker(string name, Color color, float diameter)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = name;
            marker.GetComponent<Collider>().enabled = false;
            marker.transform.SetParent(parent,false);
            marker.transform.localScale = Vector3.one*diameter;
            marker.GetComponent<Renderer>().material.color = color;
            return marker.transform;
        }

        public void Begin(TrialRecorder recorder, float tableHeight, Transform[] cups=null, bool free=false, TableCup continuous=null)
        {
            if (Active || recorder == null) return;
            ChoosingPad = false;
            batch = continuous;
            linked = cups != null;
            if (linked && cups.Length != 3) throw new ArgumentException("Expected three cup bodies");
            log = recorder;
            for (int i=0; i<3; i++)
            {
                if (linked)
                {
                    bodies[i] = cups[i].GetComponent<Renderer>();
                    continue;
                }
                if (!targets[i])
                {
                    targets[i] = Marker("Choice " + (i+1),Tint(i+1),.119f);
                    targets[i].position = new Vector3(2.29f,tableHeight+.14f,4.5f+(1-i)*.23f);
                }
                targets[i].gameObject.SetActive(true);
            }
            if (!free && prompted%3 == 0)
                for (int i=2; i>0; --i)
                {
                    int j = random.Next(i+1);
                    int temp = order[i]; order[i] = order[j]; order[j] = temp;
                }
            // Free choices never consume the balanced sequence of experiment cues.
            Requested = free ? 0 : order[prompted++%3];
            ++Attempt;
            StartStage(free ? "Choose a cup" : "Select " + Label(Requested));
        }

        internal void BeginPads(Transform[] pads)
        {
            if (Active || ChoosingPad || !linked || Requested != 0 || Selected == 0 || Reason != "confirmed")
                throw new InvalidOperationException("A confirmed free cup selection is required");
            if (pads == null || pads.Length != bodies.Length)
                throw new ArgumentException("Expected three placement pads");
            for (int i=0; i<bodies.Length; ++i) bodies[i] = pads[i].GetComponent<Renderer>();
            ChoosingPad = true;
            StartStage("Choose pad A / B / C");
        }

        void StartStage(string prompt)
        {
            Active = true;
            started = expires = Time.realtimeSinceStartupAsDouble;
            source = LookSource.Off;
            controller = false;
            previous = Candidate = Selected = 0;
            lastStamp = -1;
            Assist = "None";
            Reason = "";
            Prompt = cue = prompt;
            log.Choice(new ChoiceSample { @event="start", attempt=Attempt, stage=Stage, requested=Requested });
        }

        // Pad selection and passive observation share the exact physical hit.
        // The pads and cup hulls are on Ignore Raycast, the room is on Default.
        internal static Transform PadSurface(Ray ray, out float distance)
        {
            distance = 0;
            if (!Physics.Raycast(ray,out var hit,4,1 | (1<<2),QueryTriggerInteraction.Ignore) ||
                hit.normal.y < .85f) return null;
            distance = hit.distance;
            return hit.collider.transform;
        }

        int Hit(Ray ray)
        {
            if (!(ray.direction.sqrMagnitude >= .99f && ray.direction.sqrMagnitude <= 1.01f &&
                  ray.origin.sqrMagnitude < float.PositiveInfinity)) return -1;
            if (ChoosingPad)
            {
                var surface = PadSurface(ray,out _);
                if (surface)
                    for (int i=0; i<bodies.Length; ++i)
                        if (bodies[i].enabled && surface == bodies[i].transform)
                            return batch == null || batch.Available(i+1,true) ? i+1 : 0;
                return 0;
            }
            float near = Physics.Raycast(ray,out var wall,4,1,QueryTriggerInteraction.Ignore) ? wall.distance : 4;
            int slot = 0;
            for (int i=0; i<3; ++i)
            {
                float entry;
                if (linked)
                {
                    if (!bodies[i] || !bodies[i].enabled || !bodies[i].gameObject.activeInHierarchy ||
                        !bodies[i].bounds.IntersectRay(ray,out entry)) continue;
                }
                else
                {
                    Vector3 d = targets[i].position - ray.origin;
                    float along = Vector3.Dot(d,ray.direction);
                    float h = .0595f*.0595f - (d.sqrMagnitude - along*along);
                    if (h < 0 || along <= 0) continue;
                    entry = along - Mathf.Sqrt(h);
                }
                if (entry < 0 || entry >= near) continue;
                near = entry;
                slot = i+1;
            }
            // A completed cup still occludes its surroundings. Never look
            // through it to accept a different object behind it.
            return slot==0 || batch==null || batch.Available(slot,false) ? slot : 0;
        }

        void Suggest(int slot)
        {
            if (slot == Candidate) return;
            Candidate = slot;
            Prompt = cue;
            if (slot == 0)
            {
                if (highlight) highlight.gameObject.SetActive(false);
                return;
            }
            Prompt += "   Candidate " + Label(slot);
            if (!highlight) highlight = Marker("Choice candidate",new Color(.15f,1,.74f),.025f);
            var bounds = bodies[slot-1].bounds;
            highlight.position = bounds.center + Vector3.up*(bounds.extents.y+.024f);
            highlight.gameObject.SetActive(true);
        }

        void Invalidate()
        {
            previous = 0;
            Suggest(0);
        }

        // Source timestamps identify independent OpenXR updates. Real time bounds
        // their remaining lifetime even when no new sample arrives before Enter/A.
        void Observe(int hit, double stamp, double age)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now > expires) Invalidate();
            if (source == LookSource.OpenXREye)
            {
                if (stamp < lastStamp || stamp < 0 || age < 0 || age > FreshSeconds || now-age < started)
                { Invalidate(); return; }
                if (stamp == lastStamp)
                {
                    if (hit != previous) Invalidate();
                    expires = Math.Min(expires,now+FreshSeconds-age);
                    return;
                }
                lastStamp = stamp;
            }
            else if (source == LookSource.SimulatedMouse && !controller) age = 0;
            else { Invalidate(); return; }
            if (hit <= 0) { Invalidate(); return; }
            expires = now+FreshSeconds-age;
            Suggest(previous == hit ? hit : 0);
            previous = hit;
        }

        public void Sample(Ray head, Ray eye, double stamp, double age, Ray pointer, bool controller,
                           LookSource mode=LookSource.Off)
        {
            if (!Active) return;
            if (source != mode || this.controller != controller)
            {
                Invalidate();
                lastStamp = -1;
            }
            source = mode;
            this.controller = controller;
            int wrist = Hit(pointer);
            bool tracked = mode == LookSource.OpenXREye && stamp >= 0 && stamp < double.PositiveInfinity &&
                           age >= 0 && age <= FreshSeconds;
            int eyeHit = tracked ? Hit(eye) : -1;
            if (linked) Observe(mode == LookSource.SimulatedMouse ? wrist : eyeHit,tracked ? stamp : -1,tracked ? age : -1);
            log.Choice(new ChoiceSample {
                @event="sample", attempt=Attempt, stage=Stage, head=Hit(head), eye=eyeHit,
                eye_time_s=tracked ? stamp : -1, eye_age_s=tracked ? age : -1, wrist=wrist,
                wrist_source=controller ? "RightController" : "MouseProxy", candidate=Candidate,
                candidate_source=Candidate > 0 ? source.ToString() : "None"
            });
        }

        public void Update(Ray pointer, bool confirm, bool acceptGaze=false, LookSource? currentMode=null)
        {
            if (!Active) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now-started >= 12) { End("timeout"); return; }
            if (now > expires || (currentMode.HasValue && currentMode.Value != source)) Invalidate();
            if (!confirm && (!acceptGaze || Candidate == 0)) return;
            int chosen = confirm ? Hit(pointer) : Candidate;
            if (batch!=null && (chosen<=0 || !batch.Available(chosen,ChoosingPad)))
            {
                Invalidate();
                Prompt = ChoosingPad ? "Select an empty pad (A / B / C)" : "Select a remaining cup";
                return;
            }
            if (chosen <= 0) { End("miss"); return; }
            Assist = confirm ? (controller ? "RightController" : "MouseProxy") : source.ToString();
            End(linked && Requested != 0 && chosen != Requested ? "wrong_target" : "confirmed",chosen);
        }

        public void End(string reason, int selected=0)
        {
            if (!Active) return;
            if (Time.realtimeSinceStartupAsDouble > expires && selected == 0) Invalidate();
            Active = false;
            Selected = selected;
            Reason = reason;
            if (!linked) foreach (var target in targets) target.gameObject.SetActive(false);
            if (highlight) highlight.gameObject.SetActive(false);
            log.Choice(new ChoiceSample {
                @event="end", attempt=Attempt, stage=Stage, selected=Selected, reason=Reason, assist=Assist,
                candidate=Candidate, candidate_source=Candidate > 0 ? source.ToString() : "None"
            });
            Prompt = selected == 0 ? "No selection" : Requested == 0 ? "Selected " + Label(selected) :
                selected == Requested ? "Correct" : "Other target";
        }
    }
}
