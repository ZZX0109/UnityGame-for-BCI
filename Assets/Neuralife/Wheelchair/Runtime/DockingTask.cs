using UnityEngine;

namespace Neuralife.Wheelchair
{
    public struct DriveSample
    {
        public Vector2 Axis;
        public bool Valid, Confirm, Slow, Park;
        public double Age;
    }

    public sealed class DockingTask
    {
        public readonly Vector2 Target = new Vector2(1.47f,4.5f);
        readonly Vector2 lower, upper;

        public DockingTask()
        {
            // Store float endpoints before comparison. Mono can keep the sum
            // at higher precision than the same value stored in a Transform.
            lower=Target-Vector2.one*.1f;
            upper=Target+Vector2.one*.1f;
        }
        public float Distance { get; private set; }
        public float HeadingError { get; private set; }
        public bool Docked { get; private set; }
        public bool PassedDoor { get; private set; }
        public bool Parked { get; private set; }
        float stable;
        string blocked;
        Vector2 blockedDirection;
        Vector3 blockedPosition;
        public bool InputValid { get; private set; }
        public float DoorWidth {get;set;}=.90f;
        public float DoorClearance {get;private set;}
        public float TrailingClearance {get;private set;}
        public float? TurnCenterX {get;private set;}
        public bool TableClear {get;private set;}=true;
        public string FirstHit {get;private set;}
        public WheelContact FirstContact {get;private set;}
        long observationTick;
        double stableSeconds;
        ChairCollisionGuard envelope;
        bool e50;
        Vector3 contactPosition;
        Quaternion contactRotation;

        public void BindGeometry(Transform axle,ChairCollisionGuard guard,WheelchairProfile p,float width)
        {
            envelope=guard;
            e50=p.IsE50;
            if(e50) E50Collision.Build(axle,guard,p);
            DoorWidth=width;
            MeasureDoor(axle);
        }

        void MeasureDoor(Transform axle)
        {
            envelope.ProjectDoor(axle,DoorWidth,out float trailing,out float side);
            TrailingClearance=trailing;
            // Keep the clearance at exit rather than projecting the chair
            // back onto the opening while it is turning at the table.
            if(!PassedDoor || trailing<=0) DoorClearance=side;
        }

        // Read-only geometry oracle shared by scoring and hypothetical poses.
        // A valid pose still needs a real park command and the full dwell time.
        internal void MeasureDockPose(Vector3 p,Quaternion rotation,float yaw,out float distance,out float headingError)
        {
            distance = Vector2.Distance(new Vector2(p.x,p.z),Target);
            headingError = Mathf.DeltaAngle(90,yaw);
            // Re-encoding a mathematically exact boundary as a float world pose
            // can put a coordinate one ULP outside. Only canonical axis-aligned
            // endpoints are snapped, never a band outside the scoring zone.
            if(e50)
            {
                if((p.z==Target.y && (p.x==upper.x || p.x==lower.x)) ||
                   (p.x==Target.x && (p.z==upper.y || p.z==lower.y))) distance=.1f;
                if(rotation.Equals(Quaternion.Euler(0,80,0)) ||
                   rotation.Equals(Quaternion.Euler(0,80,0).normalized)) headingError=-10;
                if(rotation.Equals(Quaternion.Euler(0,100,0)) ||
                   rotation.Equals(Quaternion.Euler(0,100,0).normalized)) headingError=10;
            }
        }

        public void Observe(Transform axle, DriveSample sample, bool authorized, float v, float omega,
                            string hit, float dt, TrialRecorder log)
        {
            // After a blocked step acceleration restarts at zero. Sub-millimetre
            // advances into the remaining gap are still the same push.
            if (blocked != null && hit == null && authorized &&
                Vector2.Dot(sample.Axis.normalized,blockedDirection) > .99f &&
                Vector3.Distance(blockedPosition,axle.position) < .005f)
                hit = blocked;
            if (blocked != hit)
            {
                if (blocked != null) log.Event("blocked_end","",blocked);
                if (hit != null) log.Event("blocked_start","",hit);
                blocked = hit;
                blockedDirection = sample.Axis.normalized;
                blockedPosition = axle.position;
            }
            if (sample.Valid != InputValid)
            {
                InputValid = sample.Valid;
                log.Event(InputValid ? "input_valid" : "input_lost");
            }

            var p = axle.position;
            float yaw = axle.eulerAngles.y;
            TurnCenterX=Mathf.Abs(omega)>1e-5f ? -v/omega : (float?)null;
            FirstHit ??= hit;
            if(e50 && FirstContact==null && envelope.LastContact!=null)
            {
                FirstContact=envelope.LastContact;
                FirstContact.tick=observationTick;
                double period=dt*1000000.0;
                FirstContact.tick_us=(long)System.Math.Round(observationTick*period);
                FirstContact.impact_lower_us=(long)System.Math.Floor((observationTick+(double)FirstContact.interval_start)*period);
                FirstContact.impact_upper_us=(long)System.Math.Ceiling((observationTick+(double)FirstContact.interval_end)*period);
                System.IO.File.WriteAllText(System.IO.Path.Combine(log.Folder,"first_contact.json"),
                    JsonUtility.ToJson(FirstContact,true));
            }
            observationTick++;
            if(envelope!=null) MeasureDoor(axle);
            bool legacy=envelope==null || envelope.LegacyGeometry;
            bool beyond=legacy ? p.z-.35f-Mathf.Abs(axle.right.z)*.34f>3.06f && axle.forward.z>0
                : TrailingClearance>0;
            if (!PassedDoor && beyond)
            {
                PassedDoor = true;
                log.Event("door_cleared");
            }
            if(PassedDoor && (legacy ? p.z<2.94f : !beyond)) PassedDoor=false;
            // A sweep can stop just short of a table. A stationary overlap
            // query alone would miss that contact on the next parking tick.
            if(e50)
            {
                if(hit!=null)
                {
                    TableClear=false;
                    contactPosition=p;
                    contactRotation=axle.rotation;
                }
                else if(!TableClear && (Vector3.Distance(contactPosition,p)>.005f ||
                    Quaternion.Angle(contactRotation,axle.rotation)>1f)) TableClear=true;
            }
            MeasureDockPose(p,axle.rotation,yaw,out float distance,out float headingError);
            Distance=distance;
            HeadingError=headingError;
            if (!InputValid || authorized) Parked = false;
            else if (sample.Park && !Parked)
            {
                Parked = true;
                log.Event("park", !PassedDoor ? "before_door" : !TableClear ? "obstructed" : Distance > .1f ? "position" :
                    Mathf.Abs(HeadingError)>10 ? "heading" : "in_zone");
            }
            bool ok = Parked && PassedDoor && TableClear && Distance <= .1f && Mathf.Abs(HeadingError) <= 10 &&
                      Mathf.Abs(v) < .02f && Mathf.Abs(omega) < 2*Mathf.Deg2Rad;
            stable = ok ? stable + dt : 0;
            stableSeconds=ok ? stableSeconds+dt : 0;
            bool ready = e50 ? (float)stableSeconds >= .5f : stable >= .5f - 1e-6f;
            if (ready != Docked) log.Event(ready ? "docked" : "dock_cancelled");
            Docked = ready;
        }
    }
}
