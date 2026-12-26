using UnityEngine;
using Neuralife.EyeTracking;

namespace Neuralife.Rehab
{
    // Optional read-only wiring to the existing Eye 01 sensor. No permission request or fallback.
    public sealed class EyeBridge : MonoBehaviour
    {
        public GazeSensor sensor;
        public RehabView view;
        public Camera projection;
        public Transform body;
        GazeClock clock=new GazeClock();
        Lab previous;
        void Update()
        {
            if(!view || view.Current==null || view.Current.Done || view.Current.Locked || view.Current.Playback)return;
            var lab=view.Current;
            if(lab!=previous) {previous=lab;clock=new GazeClock();}
            if(!sensor || !sensor.view || !sensor.isActiveAndEnabled || !projection || !body)
            {view.Send("loss");return;}
            GazeFrame f=sensor.Sample();
            string source=f.Source.ToString();
            int ms=view.ElapsedMs;
            var result=clock.Sample(source,ms,f.InputTime*1000,f.Valid,f.HeadTracked);
            if(result==GazeClock.Result.Duplicate)return;
            Vector3 ray=body.InverseTransformDirection(f.Ray.direction);
            Vector3 head=body.InverseTransformDirection(f.Head.rotation*Vector3.forward);
            Vector3 point=projection.WorldToScreenPoint(f.Ray.GetPoint(1));
            bool valid=result==GazeClock.Result.Fresh && point.z>0;
            float scale=Mathf.Min(Screen.width/1200f,Screen.height/720f);
            double x=(point.x-Screen.width*.5f)/scale+576,y=(Screen.height*.5f-point.y)/scale+256;
            if(lab is SpeechBoard b)
                b.Gaze(b.Hit(x,y),ms,valid,source);
            else if(lab is Search search)
            {
                search.Source=source;
                float yaw=Mathf.Atan2(head.x,head.z)*Mathf.Rad2Deg;
                search.Sample(yaw,Mathf.DeltaAngle(yaw,Mathf.Atan2(ray.x,ray.z)*Mathf.Rad2Deg),valid && f.HeadTracked,ms);
            }
            else if(lab is Home h)
            {
                int cell=x>=30 && x<786 && y>=65 && y<=345?(int)((x-30)/252):-1;
                h.Look(cell,ms,valid,source);
            }
            else return;
            lab.Metrics["inputMs"]=valid && double.IsFinite(f.InputTime)?f.InputTime*1000:(double?)null;
            view.RecordSample();
        }
    }
}
