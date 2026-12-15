using System;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    [Serializable]
    internal struct ChoiceSample
    {
        public string trial_id, @event, wrist_source, reason;
        public int attempt, frame, requested, selected, head, eye, wrist;
        public double unity_time_s, eye_time_s, eye_age_s;
    }

    // Selection only. The cue appears on a separate prompt. Neither the observation
    // rays nor the confirmer can read it. Only the start row contains the answer.
    internal sealed class TableChoice
    {
        readonly Transform[] targets = new Transform[3];
        readonly Transform parent;
        readonly System.Random random = new System.Random();
        readonly int[] order = {1,2,3};
        int attempt, requested;
        float started;
        TrialRecorder log;
        public bool Active { get; private set; }
        public string Prompt { get; private set; }
        public TableChoice(Transform parent) { this.parent = parent; }

        static string Label(int slot) => slot == 1 ? "LEFT (blue)" :
            slot == 2 ? "CENTER (gold)" : "RIGHT (pink)";

        public void Begin(TrialRecorder recorder, float tableHeight)
        {
            if (Active || recorder == null) return;
            log = recorder;
            for (int i=0; i<3; i++)
            {
                if (!targets[i])
                {
                    var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    marker.name = "Choice " + (i+1);
                    marker.GetComponent<Collider>().enabled = false;
                    marker.transform.SetParent(parent,false);
                    marker.transform.position = new Vector3(2.29f,tableHeight+.14f,4.5f+(1-i)*.23f);
                    marker.transform.localScale = Vector3.one*.119f;
                    marker.GetComponent<Renderer>().material.color = i==0 ? new Color(.08f,.49f,1) :
                        i==1 ? new Color(1,.78f,.1f) : new Color(.96f,.2f,.51f);
                    targets[i] = marker.transform;
                }
                targets[i].gameObject.SetActive(true);
            }
            if (attempt%3 == 0)
                for (int i=2; i>0; --i)
                {
                    int j = random.Next(i+1);
                    int temp = order[i]; order[i] = order[j]; order[j] = temp;
                }
            requested = order[attempt%3];
            ++attempt;
            Active = true;
            started = Time.unscaledTime;
            Prompt = "Select " + Label(requested);
            log.Choice(new ChoiceSample { @event="start", attempt=attempt, requested=requested });
        }

        int Hit(Ray ray)
        {
            if (ray.direction.sqrMagnitude < .99f) return -1;
            float near = Physics.Raycast(ray, out var wall, 4, 1, QueryTriggerInteraction.Ignore) ? wall.distance : 4;
            int slot = 0;
            for (int i=0; i<3; ++i)
            {
                Vector3 d = targets[i].position - ray.origin;
                float along = Vector3.Dot(d,ray.direction);
                float h = .0595f*.0595f - (d.sqrMagnitude - along*along);
                if (h < 0 || along <= 0) continue;
                float entry = along - Mathf.Sqrt(h);
                if (entry >= near) continue;
                near = entry;
                slot = i+1;
            }
            return slot;
        }

        public void Sample(Ray head, Ray eye, double stamp, double age, Ray pointer, bool controller)
        {
            if (!Active) return;
            log.Choice(new ChoiceSample {
                @event="sample", attempt=attempt, head=Hit(head), eye=Hit(eye),
                eye_time_s=stamp, eye_age_s=age, wrist=Hit(pointer),
                wrist_source=controller ? "RightController" : "MouseProxy"
            });
        }

        public void Update(Ray pointer, bool confirm)
        {
            if (!Active) return;
            if (Time.unscaledTime-started >= 12) { End("timeout"); return; }
            if (!confirm) return;
            int chosen = Hit(pointer);
            End(chosen <= 0 ? "miss" : "confirmed",Mathf.Max(0,chosen));
        }

        public void End(string reason, int selected=0)
        {
            if (!Active) return;
            Active = false;
            foreach (var target in targets) target.gameObject.SetActive(false);
            log.Choice(new ChoiceSample { @event="end", attempt=attempt, selected=selected, reason=reason });
            Prompt = selected == 0 ? "No selection" : selected == requested ? "Correct" : "Other target";
        }
    }
}
