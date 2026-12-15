using System;
using System.IO;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    public sealed class TrialRecorder : IDisposable
    {
        [Serializable]
        internal class Session
        {
            public string replay_of, trial_id, input_source, unity, build_sha, scene_version = "indoor-2";
            public WheelchairProfile chair_profile;
            public float door_width_m, fixed_dt_s;
            public Vector2 dock_xz_m;
        }

        internal const string Header = "trial_id,t_us,input_source,stick_x,stick_y,cmd_v,cmd_yaw_rate,actual_v,actual_yaw_rate,x_m,z_m,yaw_deg,wheel_left_rad,wheel_right_rad,valid,confirm,slow,park,authorized,age_s,dock_error_m,heading_error_deg";
        internal const string EventHeader = "trial_id,t_us,event_id,event_type,object_id,chair_part,reason,assist_mode";
        readonly string id = Guid.NewGuid().ToString("N");
        readonly StreamWriter drive, events, sources;
        readonly string source;
        int eventId;
        long tick, us;
        public readonly string Folder;

        public TrialRecorder(string root, string source, WheelchairProfile profile, float width, float dt, Vector2 dock, string replayOf = null, bool legacyGeometry = false)
        {
            this.source = source;
            Folder = Path.Combine(root, id);
            Directory.CreateDirectory(Folder);
            var session = new Session {
                scene_version = legacyGeometry ? "indoor-2" : "indoor-3", replay_of = replayOf, trial_id = id, input_source = source, unity = Application.unityVersion,
                build_sha = Environment.GetEnvironmentVariable("NEURALIFE_BUILD_SHA") ?? "unknown",
                chair_profile = profile, door_width_m = width, fixed_dt_s = dt, dock_xz_m = dock
            };
            File.WriteAllText(Path.Combine(Folder,"session.json"),JsonUtility.ToJson(session,true));
            drive = new StreamWriter(Path.Combine(Folder,"drive.csv"));
            events = new StreamWriter(Path.Combine(Folder,"events.csv"));
            sources=new StreamWriter(Path.Combine(Folder,"input_sources.csv"));
            sources.WriteLine("trial_id,t_us,input_source,evidence,valid");
            drive.WriteLine(Header);
            events.WriteLine(EventHeader);
        }

        public void Event(string kind, string reason="", string hit=null)
        {
            var parts = hit?.Split('/');
            events.WriteLine($"{id},{us},{++eventId},{kind},{parts?[1]},{parts?[0]},{reason},manual");
        }

        public void Record(DriveSample input, float speed, float omega, float fraction, Transform axle,
                           Vector2 angles, bool authorized, DockingTask task, float dt)
        {
            var p = axle.position;
            drive.WriteLine(FormattableString.Invariant($"{id},{us},{source},{input.Axis.x:R},{input.Axis.y:R},{speed:R},{omega:R},{speed*fraction:R},{omega*fraction:R},{p.x:R},{p.z:R},{axle.eulerAngles.y:R},{angles.x:R},{angles.y:R},{input.Valid},{input.Confirm},{input.Slow},{input.Park},{authorized},{input.Age:R},{task.Distance:R},{task.HeadingError:R}"));
            us = (long)Math.Round(++tick * (double)dt * 1000000);
            if (tick % 50 == 0) Flush();
        }

        public void RecordSource(string device,string evidence,bool valid)
        {
            sources.WriteLine($"{id},{us},{device},{evidence},{valid}");
        }
        public void Flush() { drive.Flush(); events.Flush(); sources.Flush(); }
        public void Dispose() { drive.Dispose(); events.Dispose(); sources.Dispose(); }
    }
}
