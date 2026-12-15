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
            // Rear edge plus the lateral projection of the full half-width.
            float trailing = p.z - .35f - Mathf.Abs(axle.right.z)*.34f;
            if (!PassedDoor && trailing > 3.06f && axle.forward.z > 0)
            {
                PassedDoor = true;
                log.Event("door_cleared");
            }
            if (PassedDoor && p.z < 2.94f) PassedDoor = false;
            Distance = Vector2.Distance(new Vector2(p.x,p.z),Target);
            HeadingError = Mathf.DeltaAngle(90,yaw);
            if (!InputValid || authorized) Parked = false;
            else if (sample.Park && !Parked)
            {
                Parked = true;
                log.Event("park", !PassedDoor ? "before_door" : Distance > .1f ? "position" :
                    Mathf.Abs(HeadingError)>10 ? "heading" : "in_zone");
            }
            bool ok = Parked && PassedDoor && Distance <= .1f && Mathf.Abs(HeadingError) <= 10 &&
                      Mathf.Abs(v) < .02f && Mathf.Abs(omega) < 2*Mathf.Deg2Rad;
            stable = ok ? stable + dt : 0;
            bool ready = stable >= .5f - 1e-6f;
            if (ready != Docked) log.Event(ready ? "docked" : "dock_cancelled");
            Docked = ready;
        }
    }
}
