using System;
using System.IO;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Store the pointer ray as well as pixels, so a different replay resolution does
    // not move the cursor. No recorded hand or cup pose is applied to the scene.
    [Serializable]
    internal struct TableCommand
    {
        public string trial_id, action, assist, reason;
        public int attempt, requested, selected, candidate;
        public bool multi, batch;
        public bool IsPad => action == "pad_start" || action == "pad_end";
        public bool IsChoice => action == "choice_start" || action == "choice_end" || IsPad;
        public bool ValidChoice
        {
            get
            {
                if (!IsChoice || attempt < 1 || ((IsPad || batch) && !multi) ||
                    (multi ? requested != 0 : requested < 1 || requested > 3) ||
                    selected < 0 || selected > 3 || candidate < 0 || candidate > 3) return false;
                if (action == "choice_start" || action == "pad_start") return selected == 0 && candidate == 0;
                if (selected == 0) return assist == "None" && (reason == "cancelled" ||
                    reason == "interrupted" || reason == "dock_lost" || reason == "timeout" ||
                    reason == "miss" || reason == "shutdown");
                if (reason != (multi || requested == selected ? "confirmed" : "wrong_target")) return false;
                return assist == "MouseProxy" || assist == "RightController" ||
                    ((assist == "SimulatedMouse" || assist == "OpenXREye") && candidate == selected);
            }
        }
        public long physics_tick;
        public int sequence, reset;
        public Vector2 pointer;
        public Vector3 origin, direction;
        public float reach;
        public bool pressed, held, up, down, controller;
        public Ray Ray => new Ray(origin,direction);
    }

    public sealed class TrialRecorder : IDisposable
    {
        [Serializable]
        internal class Session
        {
            public string replay_of, trial_id, input_source, unity, build_sha, scene_version = "indoor-2";
            public string provenance, table_mode;
            public string geometry_revision, motion_revision, visual_revision;
            public int profile_schema;
            public string motion_source, motion_reference, motion_clock;
            public WheelchairProfile chair_profile;
            public float door_width_m, fixed_dt_s;
            public Vector2 dock_xz_m;
        }

        internal const string Header = "trial_id,t_us,input_source,stick_x,stick_y,cmd_v,cmd_yaw_rate,actual_v,actual_yaw_rate,x_m,z_m,yaw_deg,wheel_left_rad,wheel_right_rad,valid,confirm,slow,park,authorized,age_s,dock_error_m,heading_error_deg";
        internal const string EventHeader = "trial_id,t_us,event_id,event_type,object_id,chair_part,reason,assist_mode";
        readonly string id = Guid.NewGuid().ToString("N");
        readonly StreamWriter drive, events, timeline, sources, motion;
        readonly WheelchairProfile profile;
        readonly string motionSource;
        readonly long periodUs;
        int lastGear;
        internal int Placements {get;private set;}
        internal int FailedAttempts {get;private set;}
        internal string InputMode {get;set;}="Idle";
        readonly string source;
        StreamWriter table, choice, cupSteps, station;
        internal string SessionId => id;
        long stationSeq;
        internal void Index(StationEvent row)
        {
            station ??= new StreamWriter(Path.Combine(Folder,"station-index.ndjson"));
            row.runId=row.session=id;
            row.sequence=++stationSeq;
            row.physicsStep=tick;
            row.sourceTime=us;
            row.receiveTime=Time.realtimeSinceStartupAsDouble;
            row.build=Revision;
            row.platform=Application.platform.ToString();
            row.version=profile.revision;
            row.input=source;
            station.WriteLine(JsonUtility.ToJson(row));
        }
        int eventId, tableSequence;
        long tick, us;
        public readonly string Folder;
        public static string Revision => Application.version.StartsWith("1.0+") && Application.version.Length == 44
            ? Application.version.Substring(4) : Environment.GetEnvironmentVariable("NEURALIFE_BUILD_SHA") ?? "unknown";

        public TrialRecorder(string root, string source, WheelchairProfile profile, float width, float dt, Vector2 dock, string replayOf = null, bool legacyGeometry = false, bool physicalTable = false)
        {
            this.source = source;
            this.profile = profile;
            motionSource = source == "Replay" && !string.IsNullOrWhiteSpace(replayOf) ? "replay" : "simulated";
            periodUs = (long)Math.Round(dt * 1000000.0);
            Folder = Path.Combine(root, id);
            Directory.CreateDirectory(Folder);
            var session = new Session {
                scene_version = legacyGeometry ? "indoor-2" : "indoor-3", replay_of = replayOf, trial_id = id, input_source = source, unity = Application.unityVersion,
                build_sha = Revision, table_mode = physicalTable ? "physical" : "kinematic",
                motion_source = motionSource, profile_schema = profile.IsE50 ? 3 : 2, motion_reference = "axle_xz", motion_clock = "physics_us",
                geometry_revision=profile.IsE50?WheelchairProfile.GeometryRevision:"orbit-v1",
                motion_revision=profile.IsE50?WheelchairProfile.ResponseRevision:"orbit-v1",
                visual_revision=profile.IsE50?WheelchairProfile.VisualRevision:"orbit-v1",
                provenance = source == "Replay" ? "Replay" : Application.isBatchMode ? "Synthetic" : source,
                chair_profile = profile, door_width_m = width, fixed_dt_s = dt, dock_xz_m = dock
            };
            File.WriteAllText(Path.Combine(Folder,"session.json"),JsonUtility.ToJson(session,true));
            drive = new StreamWriter(Path.Combine(Folder,"drive.csv"));
            events = new StreamWriter(Path.Combine(Folder,"events.csv"));
            timeline = new StreamWriter(Path.Combine(Folder,"timeline.csv"));
            timeline.WriteLine("trial_id,physics_tick,t_us,unity_time_s,source_time_s,drive_source,event,source,valid,target_id,reason,input_age_s");
            sources = new StreamWriter(Path.Combine(Folder,"input_sources.csv"));
            sources.WriteLine("trial_id,t_us,input_source,evidence,valid");
            drive.WriteLine(Header);
            events.WriteLine(EventHeader);
            if (profile.IsE50)
            {
                motion = new StreamWriter(Path.Combine(Folder,"motion.csv"));
                motion.WriteLine(E50Series.Header);
            }
        }

        // Gaze rows are asynchronous. Pair by monotonic time, not by the upcoming physics tick.
        public void Trace(string kind, string channel, bool? valid = null, string target = null,
                          string reason = null, double? sourceTime = null, double? inputAge = null)
        {
            string clock = sourceTime?.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            string age = inputAge?.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            timeline.WriteLine(FormattableString.Invariant($"{id},{tick},{us},{Time.realtimeSinceStartupAsDouble:R},{clock},{source},{kind},{channel},{valid},{target},{reason},{age}"));
        }

        internal void Table(TableCommand command)
        {
            table ??= new StreamWriter(Path.Combine(Folder,"table.ndjson"));
            command.trial_id = id;
            command.physics_tick = tick;
            command.sequence = ++tableSequence;
            table.WriteLine(JsonUtility.ToJson(command));
        }

        internal void PhysicsSample(CupStep sample)
        {
            cupSteps ??= new StreamWriter(Path.Combine(Folder,"cup-physics.ndjson"));
            sample.trial_id = id;
            sample.t_us = us;
            cupSteps.WriteLine(JsonUtility.ToJson(sample));
        }

        internal void Choice(ChoiceSample sample)
        {
            choice ??= new StreamWriter(Path.Combine(Folder,"choice.ndjson"));
            sample.trial_id = id;
            sample.frame = Time.frameCount;
            sample.physics_tick = tick;
            sample.t_us = us;
            sample.unity_time_s = Time.realtimeSinceStartupAsDouble;
            choice.WriteLine(JsonUtility.ToJson(sample));
            if (sample.@event == "end") choice.Flush();
        }

        public void Event(string kind, string reason="", string hit=null)
        {
            if(kind=="cup_placed") Placements++;
            if(kind=="cup_failed") FailedAttempts++;
            var parts = hit?.Split('/');
            Trace(kind, parts?[0] ?? source, null, parts?[1], reason);
            string mode=profile.IsE50 ? (source=="Replay"?"Replay":InputMode) : "manual";
            events.WriteLine($"{id},{us},{++eventId},{kind},{parts?[1]},{parts?[0]},{reason},{mode}");
        }

        public void Record(DriveSample input, float speed, float omega, float fraction, Transform axle,
                           Vector2 angles, bool authorized, DockingTask task, float dt, double? inputTime = null,
                           string device = "Unknown", string evidence = "Unknown")
        {
            Trace("physics", source, input.Valid, sourceTime:inputTime, inputAge:inputTime.HasValue ? (double?)input.Age : null);
            // Keep legacy drive rows byte-compatible and key provenance by the same physics timestamp.
            sources.WriteLine($"{id},{us},{device},{evidence},{input.Valid}");
            var p = axle.position;
            if (motion != null)
            {
                if (lastGear != profile.gear)
                {
                    lastGear = profile.gear;
                    Event("sim_gear",lastGear.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                // Keep device input separate from the simulated collision-clipped movement.
                // Both heading and yaw rate are right-positive in this export.
                string axes = input.Valid ? FormattableString.Invariant($"{input.Axis.x:R},{input.Axis.y:R}") : ",";
                motion.WriteLine(FormattableString.Invariant($"{id},{motionSource},physics_us,{us},{periodUs},{input.Valid},{profile.gear},{axes},{speed:R},{-omega*Mathf.Rad2Deg:R},{speed*fraction:R},{-omega*fraction*Mathf.Rad2Deg:R},{p.x:R},{p.z:R},{axle.eulerAngles.y:R},axle_xz,virtual_flat"));
            }
            drive.WriteLine(FormattableString.Invariant($"{id},{us},{source},{input.Axis.x:R},{input.Axis.y:R},{speed:R},{omega:R},{speed*fraction:R},{omega*fraction:R},{p.x:R},{p.z:R},{axle.eulerAngles.y:R},{angles.x:R},{angles.y:R},{input.Valid},{input.Confirm},{input.Slow},{input.Park},{authorized},{input.Age:R},{task.Distance:R},{task.HeadingError:R}"));
            us = (long)Math.Round(++tick * (double)dt * 1000000);
            if (tick % 50 == 0) Flush();
        }

        public void Flush() { drive.Flush(); events.Flush(); timeline.Flush(); sources.Flush(); motion?.Flush(); table?.Flush(); choice?.Flush(); cupSteps?.Flush(); station?.Flush(); }
        public void Dispose() { drive.Dispose(); events.Dispose(); timeline.Dispose(); sources.Dispose(); motion?.Dispose(); table?.Dispose(); choice?.Dispose(); cupSteps?.Dispose(); station?.Dispose(); }
    }
}
