using Neuralife.GazeInput;
using Neuralife.XR;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Neuralife.Wheelchair
{
    public enum LookSource { Off, HeadDirection, SimulatedMouse, OpenXREye }

    // Observation only. Owns no input actions, rigidbodies, steering commands or tracked poses.
    public sealed class IndoorView
    {
        readonly Camera view;
        readonly PicoRig rig;
        readonly Renderer cup, pad;
        readonly Vector3 dock;
        readonly Transform highlight;
        readonly Text prompt;
        float refresh, permissionRefresh;
        bool permission, extension;
        LookSource previous;
        public Ray EyeRay { get; private set; }
        public double EyeStamp { get; private set; } = -1;
        public double EyeAge { get; private set; } = -1;
        public string Target { get; private set; }
        public string Status { get; private set; } = "Off";

        public IndoorView(Camera view, PicoRig rig, Transform cup, Transform pad, Vector2 dock)
        {
            this.view = view;
            this.rig = rig;
            this.cup = cup.GetComponent<Renderer>();
            this.pad = pad.GetComponent<Renderer>();
            this.dock = new Vector3(dock.x,.01f,dock.y);
            var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dot.name = "Read-only target";
            dot.GetComponent<Collider>().enabled = false;
            dot.GetComponent<Renderer>().material.color = new Color(.15f,1,.74f);
            highlight = dot.transform;
            highlight.SetParent(view.transform,false);
            dot.SetActive(false);
            if (!rig) return;
            var panel = new GameObject("Driving prompt",typeof(RectTransform),typeof(Canvas),typeof(Image));
            panel.transform.SetParent(view.transform,false);
            panel.transform.localPosition = new Vector3(0,.20f,.72f);
            panel.transform.localScale = Vector3.one*.00055f;
            var canvas = panel.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = view;
            panel.GetComponent<RectTransform>().sizeDelta = new Vector2(945,205);
            panel.GetComponent<Image>().color = new Color(.02f,.06f,.1f,.85f);
            prompt = new GameObject("Instructions",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
            prompt.transform.SetParent(panel.transform,false);
            prompt.rectTransform.sizeDelta = new Vector2(930,200);
            prompt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            prompt.fontSize = 24;
            prompt.alignment = TextAnchor.MiddleCenter;
            prompt.raycastTarget = false;
        }

        public void Display(string state, bool slow, DockingTask task, float width, string taskHint,string vehicle="")
        {
            if (!prompt || Time.unscaledTime < refresh) return;
            refresh = Time.unscaledTime+.1f;
            if (taskHint != null)
            {
                prompt.text = vehicle+"\nDRIVE LOCKED   " + Status + "\n" + taskHint;
                return;
            }
            string next = !task.InputValid || state=="Stopped" ? "Center stick, release and press A" :
                task.Docked ? "Docked   Y+A table" : !task.PassedDoor ? "Clear door" : "Turn right to dock";
            prompt.text = vehicle+"\n"+$"{state}  {(slow ? "SLOW" : "")}  {next}  |  Door {width:F2} m\n" +
                $"Dock  {task.Distance:F2} m   Heading {task.HeadingError:+0.0;-0.0;0} deg   {Status}\n" +
                (!task.PassedDoor && (state=="Stopped" || task.Parked) ?
                    "Y+B door width    R click center    R trigger gaze" : "Y slow   X/B park   R click center   R trigger gaze (stopped)");
        }

        public void Sample(LookSource mode, Vector3 handle, float width, TrialRecorder log, bool active,
                           Transform[] cups=null, Transform[] pads=null)
        {
            EyeRay = default;
            EyeStamp = EyeAge = -1;
            if (mode == LookSource.Off && previous == mode) return;
            previous = mode;
            Ray ray = default;
            string reason = null;
            double? clock = null;
            if (mode == LookSource.Off) reason = "Off";
            else if (!active) reason = "Interrupted";
            else if (mode == LookSource.HeadDirection)
            {
                if (rig && !PicoXR.HeadTracked) reason = "Head tracking lost";
                else ray = new Ray(view.transform.position,view.transform.forward);
            }
            else if (mode == LookSource.SimulatedMouse)
            {
                var mouse = Mouse.current;
                if (rig || mouse == null || !view.pixelRect.Contains(mouse.position.ReadValue())) reason = "No pointer";
                else ray = view.ScreenPointToRay(mouse.position.ReadValue());
            }
            else
            {
                if (Time.unscaledTime >= permissionRefresh)
                {
                    permissionRefresh = Time.unscaledTime+.5f;
                    permission = OpenXRGaze.Authorized;
                    extension = OpenXRGaze.Extension;
                }
                reason = OpenXRGaze.Read(permission,extension,rig && PicoXR.HeadTracked,
                    rig ? rig.TrackingSpace : null,out _,out ray,out double stamp);
                if (reason == null)
                {
                    clock = stamp;
                    double age = UnityEngine.InputSystem.LowLevel.InputState.currentTime - stamp;
                    if (age >= 0 && age <= .15)
                    {
                        EyeRay = ray;
                        EyeStamp = stamp;
                        EyeAge = age;
                    }
                }
            }
            Target = null;
            if (reason == null)
            {
                float nearest = Physics.Raycast(ray,out var hit,6,1,QueryTriggerInteraction.Ignore) ? hit.distance+.005f : 6;
                void Aim(string id, Vector3 center, Vector3 size)
                {
                    if (!new Bounds(center,size).IntersectRay(ray,out float entry) || entry >= nearest) return;
                    Target = id;
                    nearest = entry;
                }
                Aim("Door",new Vector3(0,1.05f,3),new Vector3(width,2.1f,.12f));
                Aim("Dock",dock,new Vector3(.5f,.02f,.58f));
                Aim("Stick",handle,Vector3.one*.06f);
                if (cups == null) Aim("Cup",cup.bounds.center,cup.bounds.size);
                else for (int i=0; i<cups.Length; ++i)
                {
                    var bounds = cups[i].GetComponent<Renderer>().bounds;
                    Aim(i==0 ? "CupLeft" : i==1 ? "CupCenter" : "CupRight",bounds.center,bounds.size);
                }
                if (pads == null) Aim("Pad",pad.bounds.center,pad.bounds.size);
                else
                {
                    var surface = TableChoice.PadSurface(ray,out var distance);
                    if (surface && distance < nearest)
                        for (int i=0; i<pads.Length; ++i)
                            if (surface == pads[i])
                            {
                                Target = i==0 ? "PadA" : i==1 ? "PadB" : "PadC";
                                nearest = distance;
                                break;
                            }
                }
                if (Target!=null)
                {
                    highlight.position = ray.GetPoint(nearest);
                    highlight.localScale = Vector3.one*Mathf.Clamp(.015f*nearest,.008f,.04f);
                }
            }
            highlight.gameObject.SetActive(!rig && Target!=null);
            Status = reason ?? mode+" "+(Target ?? "-");
            log?.Trace("look",mode.ToString(),reason==null,Target,reason,clock,EyeAge >= 0 ? (double?)EyeAge : null);
        }
    }
}
