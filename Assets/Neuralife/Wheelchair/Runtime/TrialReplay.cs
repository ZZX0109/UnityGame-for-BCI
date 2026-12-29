using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Parse the entire command stream before giving replay control of the chair.
    // Recorded poses, speeds and outcomes never drive the simulation.
    public sealed class TrialReplay
    {
        readonly List<DriveSample> inputs = new List<DriveSample>();
        readonly Dictionary<long,List<string[]>> changes = new Dictionary<long,List<string[]>>();
        readonly Queue<TableCommand> table = new Queue<TableCommand>();
        readonly float dt;
        readonly WheelchairProfile profile;
        readonly List<int> gears = new List<int>();
        public readonly float Width;
        internal readonly bool LegacyGeometry, PhysicalTable;
        public int Step { get; private set; }
        public int Count => inputs.Count;
        public string TrialId { get; }
        long TimeUs(int step) => (long)Math.Round(step * (double)dt * 1000000);

        static float Number(string field)
        {
            float f = float.Parse(field,NumberStyles.Float,CultureInfo.InvariantCulture);
            if (float.IsNaN(f) || float.IsInfinity(f)) throw new InvalidDataException("Non-finite replay value");
            return f;
        }

        static TrialRecorder.Session ReadSession(string folder)
        {
            string json = File.ReadAllText(Path.Combine(folder,"session.json"));
            var s = JsonUtility.FromJson<TrialRecorder.Session>(json);
            if (s?.chair_profile == null) throw new InvalidDataException("Missing wheelchair profile");
            var p = s.chair_profile;
            if (s.profile_schema == 0)
            {
                if (json.Contains("\"modelId\"") || json.Contains("\"profile_schema\"") || p.IsE50)
                    throw new InvalidDataException("Unversioned custom wheelchair profile");
                // Migrate every original field onto a fresh Orbit. Newly added fields take
                // the Orbit defaults, not values from the caller. Equality is checked below.
                s.chair_profile = new WheelchairProfile {
                    track=p.track, radius=p.radius, width=p.width, length=p.length,
                    forward=p.forward, reverse=p.reverse, creep=p.creep, yawDeg=p.yawDeg,
                    acceleration=p.acceleration, braking=p.braking, wheelLimit=p.wheelLimit,
                    deadzone=p.deadzone, timeout=p.timeout, sweepResolution=p.sweepResolution,
                    seatHeight=p.seatHeight, eyeHeight=p.eyeHeight, tableHeight=p.tableHeight
                };
            }
            else
            {
                if (s.profile_schema==2)
                {
                    if(!json.Contains("\"stickHeight\"")) p.stickHeight=.083f;
                }
                else if (s.profile_schema!=3 || !p.IsE50 || !json.Contains("\"stickHeight\"") ||
                         s.geometry_revision!=WheelchairProfile.GeometryRevision ||
                         s.motion_revision!=WheelchairProfile.ResponseRevision ||
                         s.visual_revision!=WheelchairProfile.VisualRevision)
                    throw new InvalidDataException("Unknown or invalid wheelchair profile");
                if(p.IsE50 && (!p.ValidDynamics || s.scene_version!="indoor-3" || !(p.stickHeight>.03f && p.stickHeight<.30f)))
                    throw new InvalidDataException("Invalid wheelchair response or stick height");
            }
            return s;
        }

        public static WheelchairProfile ReadProfile(string folder) => ReadSession(folder).chair_profile;
        public static bool IsE50(string folder) => ReadProfile(folder).IsE50;
        public static int InitialGear(string folder) => ReadProfile(folder).gear;

        public TrialReplay(string folder, WheelchairProfile profile, Vector2 dock, float timestep)
        {
            dt = timestep;
            this.profile = profile;
            var session = ReadSession(folder);
            TrialId = session.trial_id;
            if (!string.IsNullOrEmpty(session.table_mode) && session.table_mode!="kinematic" && session.table_mode!="physical")
                throw new InvalidDataException("Unknown table interaction mode");
            PhysicalTable = session.table_mode == "physical";
            Width = session.door_width_m;
            LegacyGeometry = session.scene_version == "indoor-2";
            if (string.IsNullOrEmpty(TrialId) || (!LegacyGeometry && session.scene_version != "indoor-3") ||
                session.fixed_dt_s != dt || session.dock_xz_m != dock || !(Width > 0 && Width < 2) ||
                JsonUtility.ToJson(session.chair_profile) != JsonUtility.ToJson(profile))
                throw new InvalidDataException("Incompatible wheelchair session");

            using var rows = File.OpenText(Path.Combine(folder,"drive.csv"));
            if (rows.ReadLine() != TrialRecorder.Header) throw new InvalidDataException("Unknown drive schema");
            string line;
            while ((line = rows.ReadLine()) != null)
            {
                var r = line.Split(',');
                if (r.Length != 22 || r[0] != TrialId || r[2] != session.input_source ||
                    long.Parse(r[1],CultureInfo.InvariantCulture) != TimeUs(inputs.Count))
                    throw new InvalidDataException($"Invalid replay sequence at step {inputs.Count}");
                inputs.Add(new DriveSample {
                    Axis = new Vector2(Number(r[3]),Number(r[4])), Valid = bool.Parse(r[14]),
                    Confirm = bool.Parse(r[15]), Slow = bool.Parse(r[16]), Park = bool.Parse(r[17]),
                    Age = double.Parse(r[19],NumberStyles.Float,CultureInfo.InvariantCulture)
                });
            }
            if (Count == 0) throw new InvalidDataException("Empty replay");
            if (profile.IsE50)
            {
                // Reproduce changes of gear only. Poses and observed motion never drive playback.
                using var file = File.OpenText(Path.Combine(folder,"motion.csv"));
                var data = E50Series.Read(file);
                bool replayOf = session.input_source == "Replay" && !string.IsNullOrWhiteSpace(session.replay_of);
                if (data.Trial != TrialId || data.Source != session.motion_source ||
                    data.Source != (replayOf ? "replay" : "simulated") ||
                    data.Clock != "physics_us" || data.Reference != "axle_xz" ||
                    data.Clock != session.motion_clock || data.Reference != session.motion_reference ||
                    data.Samples.Count != Count || data.PeriodUs != TimeUs(1))
                    throw new InvalidDataException("Incompatible wheelchair motion stream");
                for (int i=0;i<Count;i++)
                {
                    var sample = data.Samples[i];
                    if (!sample.Gear.HasValue || sample.TimeUs != TimeUs(i) || sample.Valid != inputs[i].Valid ||
                        (sample.Valid && (sample.XAxis != inputs[i].Axis.x || sample.YAxis != inputs[i].Axis.y)))
                        throw new InvalidDataException($"Invalid motion sample at tick {i}");
                    gears.Add(sample.Gear.Value);
                }
            }

            // Boundaries validate the input archive. They never inject a cup pose or an outcome.
            var boundaries = new Queue<(long time, string action, bool startsBatch)>();
            int gearIndex=0;
            using var events = File.OpenText(Path.Combine(folder,"events.csv"));
            if (events.ReadLine() != TrialRecorder.EventHeader) throw new InvalidDataException("Unknown event schema");
            while ((line = events.ReadLine()) != null)
            {
                var r = line.Split(',');
                if (r.Length != 8 || r[0] != TrialId) throw new InvalidDataException("Invalid replay event");
                if (profile.IsE50 && r[3]=="sim_gear")
                {
                    if (gearIndex>=Count || long.Parse(r[1],CultureInfo.InvariantCulture)!=TimeUs(gearIndex) ||
                        r[6]!=gears[gearIndex].ToString(CultureInfo.InvariantCulture))
                        throw new InvalidDataException("Inconsistent gear event");
                    int applied=gears[gearIndex];
                    while (gearIndex<Count && gears[gearIndex]==applied) gearIndex++;
                }
                if (PhysicalTable && (r[3] == "choice_start" || r[3] == "choice_end" ||
                    r[3] == "pad_start" || r[3] == "pad_end"))
                    boundaries.Enqueue((long.Parse(r[1],CultureInfo.InvariantCulture),r[3],
                        r[3]=="choice_start" && r[6].Contains(";batch=1")));
                if (PhysicalTable && (r[3] == "table_enter" || (r[3] == "table_exit" && r[6] != "dock_lost")))
                {
                    string action = r[3] == "table_enter" ? "enter" : r[6] == "interrupted" ? "interrupt" : "exit";
                    boundaries.Enqueue((long.Parse(r[1],CultureInfo.InvariantCulture),action,false));
                }
                if (r[3] != "door_width" && !(r[3] == "drive_disabled" && r[6] == "interrupted")) continue;
                long us = long.Parse(r[1],CultureInfo.InvariantCulture);
                if (r[3] == "door_width" && !(Number(r[6]) > 0 && Number(r[6]) < 2))
                    throw new InvalidDataException("Invalid replay door width");
                if (!changes.TryGetValue(us,out var list)) changes[us] = list = new List<string[]>();
                list.Add(r);
            }
            if (profile.IsE50 && gearIndex!=Count) throw new InvalidDataException("Missing gear event");
            string commands = Path.Combine(folder,"table.ndjson");
            if (!File.Exists(commands))
            {
                if (boundaries.Count != 0) throw new InvalidDataException("Missing physical table inputs");
                return; // Older archives only contain driving inputs.
            }
            long previous = 0;
            foreach (var record in File.ReadLines(commands))
            {
                if (string.IsNullOrWhiteSpace(record)) throw new InvalidDataException("Empty table command");
                var c = JsonUtility.FromJson<TableCommand>(record);
                if (c.trial_id != TrialId || c.sequence != table.Count + 1 ||
                    c.physics_tick < previous || c.physics_tick > Count)
                    throw new InvalidDataException("Invalid table trial, sequence or tick");
                if (c.action == "pointer")
                {
                    if (!(c.reach > 0 && c.reach <= 2 && c.direction.sqrMagnitude > .99f &&
                        c.direction.sqrMagnitude < 1.01f && c.origin.sqrMagnitude < float.PositiveInfinity &&
                        c.pointer.sqrMagnitude < float.PositiveInfinity) || c.reset < 0 || c.reset > 3 ||
                        (c.pressed && !c.held)) throw new InvalidDataException("Invalid pointer command");
                }
                else if (c.IsChoice)
                {
                    if (!PhysicalTable || !c.ValidChoice) throw new InvalidDataException("Invalid cup selection");
                }
                else if (c.action != "enter" && c.action != "exit" && c.action != "interrupt")
                    throw new InvalidDataException("Unknown table command");
                if (PhysicalTable && c.action != "pointer" &&
                    (boundaries.Count == 0 || boundaries.Dequeue() !=
                        (TimeUs((int)c.physics_tick),c.action,c.action=="choice_start" && c.batch)))
                    throw new InvalidDataException("Inconsistent physical table boundary");
                table.Enqueue(c);
                previous = c.physics_tick;
            }
            if (boundaries.Count != 0) throw new InvalidDataException("Missing physical table boundary");
        }

        internal bool TryTable(out TableCommand command)
        {
            command = default;
            if (table.Count == 0 || table.Peek().physics_tick != Step) return false;
            command = table.Dequeue();
            return true;
        }

        public DriveSample Next(Action<float> setDoor, Action interrupt)
        {
            if (gears.Count != 0) profile.gear = gears[Step];
            if (changes.TryGetValue(TimeUs(Step),out var list))
                foreach (var change in list)
                    if (change[3] == "door_width") setDoor(Number(change[6]));
                    else interrupt();
            return inputs[Step++];
        }
    }
}
