using System.Globalization;
using System.Text.Json;
using Neuralife.Rehab;
using Neuralife.Mobility;

// Read-only, offline comparison. Do not infer someone's memory from a steering trajectory.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
try
{
    if (args is ["test", var input])
    {
        Audit.Test(input);
        return 0;
    }
    var practice = args is ["practice"];
    if (!practice && args is not ["score", _] && args is not ["example", _])
        throw new ArgumentException("practice | score <trial> | example <trial> | test <trial>");
    var origin = practice ? "practice" : args[0] == "example" ? "fixture" : "unobserved";
    var recall = origin == "fixture" ? Audit.Recall("north east east pick") : null;
    string folder;
    if (practice)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
            throw new InvalidOperationException("Practice needs an interactive console.");
        Console.WriteLine("M06  E50  虚拟路线练习\n");
        Console.WriteLine("     门后  ───→  转弯后  ───→  桌边取杯\n       ↑\n       门\n       ↑\n      起点");
        Console.WriteLine("\n记住去程方向和物品。按任意键隐藏路线图。");
        Console.ReadKey(true);
        Console.Clear();
        Console.WriteLine("写出去程，每个动作以空格分隔。方向用 north / south / east / west，物品用 pick（杯）或 wrong（书）。");
        recall = Audit.Recall(Console.ReadLine() ?? "");
        Console.Clear();
        Console.WriteLine("进入虚拟轮椅 E50，完成驾驶、取物、离桌和倒车，结束记录后粘贴该试次文件夹。");
        folder = (Console.ReadLine() ?? "").Trim().Trim('"');
    }
    else folder = args[1];
    var report = new { schema = "e50-route/1", origin, recall, drive = Audit.Read(folder) };
    Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static class Audit
{
    public record Memory(int Seed, int RouteEdits, int WrongTurns, int WrongObjects,
        int GraphRefusals, int GeometryContacts, int PolicyRefusals, bool PickedCup);
    public record Dock(long Us, double PositionM, double HeadingDeg);
    public record Run(string Trial, string Build, string Unity, string Scene, string Source, string[] Devices,
        string Provenance, string Revision, string Geometry, string Visual, string Motion, string Mount, string ConfiguredXrStick,
        string Clock, int Frames, int InvalidFrames, long? DoorClearedUs, long? TurnEastUs, Dock FirstDock,
        bool OrderedOutbound, int WrongCupChoices, int WrongPads, int Placements, int SweepBlocks,
        bool ReverseAfterTable, string InitialDoorPolicy, double SideGapM);

    public static Memory Recall(string answer)
    {
        var commands = answer.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (commands.Length is 0 or > 100 || commands.Any(k =>
            k is not ("north" or "south" or "east" or "west" or "pick" or "wrong")))
            throw new InvalidDataException("Use one to 100 valid M06 actions.");
        var graph = new Navigation(0);
        graph.Step("e50", 1);
        graph.Step("recall", 2);
        // Compare recalled directions against the guide's outbound leg only.
        var guide = graph.Demo.Split(' ').Skip(1).TakeWhile(x => x != "pick").ToArray();
        int[] previous = Enumerable.Range(0, guide.Length + 1).ToArray();
        int contacts = 0, margin = 0, blocked = 0;
        foreach (var command in commands)
        {
            if (graph.Carry) throw new InvalidDataException("Answer ends at the first successful pick.");
            graph.Step(command, graph.Time + 1);
            if (graph.Reason == "geometry_contact") contacts++;
            if (graph.Reason == "clearance_policy") margin++;
            if (graph.Event == "rejected" && graph.Reason != "wrong_item") blocked++;
            if (command is "pick" or "wrong") continue;
            var row = new int[previous.Length];
            row[0] = previous[0] + 1;
            for (int i = 1; i < row.Length; i++)
                row[i] = Math.Min(Math.Min(previous[i], row[i-1]) + 1,
                    previous[i-1] + (command == guide[i-1] ? 0 : 1));
            previous = row;
        }
        return new(0, previous[^1], graph.WrongTurns, graph.WrongItems, blocked, contacts, margin, graph.Carry);
    }

    static double Number(string value)
    {
        var n = double.Parse(value, NumberStyles.Float);
        if (!double.IsFinite(n)) throw new InvalidDataException("Non-finite metric");
        return n;
    }

    public static Run Read(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        string FileAt(string name) => Path.Combine(folder, name);
        using var doc = JsonDocument.Parse(File.ReadAllText(FileAt("session.json")));
        var s = doc.RootElement;
        var p = s.GetProperty("chair_profile");
        string Field(string name) => s.GetProperty(name).GetString();
        string Optional(string name) => s.TryGetProperty(name, out var field) ? field.GetString() : null;
        string trial = Field("trial_id"), source = Field("input_source");
        double period = s.GetProperty("fixed_dt_s").GetDouble() * 1e6;
        var target = s.GetProperty("dock_xz_m");
        if (!Guid.TryParseExact(trial, "N", out _) || p.GetProperty("modelId").GetString() != "E50" ||
            Math.Abs(p.GetProperty("width").GetDouble() - ChairFootprint.E50Width) > 1e-6 ||
            Field("scene_version") != "indoor-3" || Field("motion_reference") != "axle_xz" ||
            Field("motion_clock") != "physics_us" || period <= 0 ||
            Math.Abs(target.GetProperty("x").GetDouble() - 1.47) > 1e-5 ||
            Math.Abs(target.GetProperty("y").GetDouble() - 4.5) > 1e-5)
            throw new InvalidDataException("Only the E50 indoor-3 preview route is supported.");

        // Join by the recorder's physics clock, never by wall time or screen frames.
        var events = new Dictionary<long,List<string[]>>();
        long lastUs = -1;
        int eventId = 0;
        using var eventsFile = File.OpenText(FileAt("events.csv"));
        if (eventsFile.ReadLine() != "trial_id,t_us,event_id,event_type,object_id,chair_part,reason,assist_mode")
            throw new InvalidDataException("Unexpected event schema");
        while (eventsFile.ReadLine() is string line)
        {
            var e = line.Split(',');
            if (e.Length < 8 || e[0] != trial || int.Parse(e[2]) != ++eventId ||
                !long.TryParse(e[1], out long time) || time < 0 || time < lastUs)
                throw new InvalidDataException("Unmatched or unordered event");
            lastUs = time;
            if (!events.TryGetValue(time, out var list)) events[time] = list = new();
            list.Add(e);
        }

        int frames=0, invalid=0, wrongCup=0, wrongPad=0, placed=0, hits=0;
        bool departed=false, reverse=false;
        long? door=null, east=null;
        Dock dock=null;
        var devices = new SortedSet<string>(StringComparer.Ordinal);
        using var inputs = File.OpenText(FileAt("input_sources.csv"));
        if (inputs.ReadLine() != "trial_id,t_us,input_source,evidence,valid")
            throw new InvalidDataException("Unexpected input schema");
        using var drive = File.OpenText(FileAt("drive.csv"));
        if (drive.ReadLine() != "trial_id,t_us,input_source,stick_x,stick_y,cmd_v,cmd_yaw_rate,actual_v,actual_yaw_rate,x_m,z_m,yaw_deg,wheel_left_rad,wheel_right_rad,valid,confirm,slow,park,authorized,age_s,dock_error_m,heading_error_deg")
            throw new InvalidDataException("Unexpected drive schema");
        while (drive.ReadLine() is string line)
        {
            var f = line.Split(',');
            if (f.Length != 22 || f[0] != trial || f[2] != source || !long.TryParse(f[1], out long us) ||
                Math.Abs(us - frames * period) > 1.01)
                throw new InvalidDataException("Unmatched or missing drive frame");
            frames++;
            bool valid = bool.Parse(f[14]);
            var sample = inputs.ReadLine()?.Split(',');
            if (sample == null || sample.Length != 5 || sample[0] != trial || sample[1] != f[1] ||
                string.IsNullOrEmpty(sample[2]) || bool.Parse(sample[4]) != valid)
                throw new InvalidDataException("Input record does not match drive frame");
            devices.Add(sample[2]);
            if (!valid) invalid++;
            double yaw = Number(f[11]), v = Number(f[7]);
            if (valid && east == null && v > .02 && Math.Abs(Math.IEEERemainder(yaw-90,360)) <= 15)
                east = us;
            if (events.Remove(us, out var batch))
            {
                foreach (var e in batch) switch (e[3])
                {
                    case "door_cleared": door ??= us; break;
                    case "docked" when valid: dock ??= new(us, Number(f[20]), Number(f[21])); break;
                    case "choice_end" when e[6].Split(';')[0] == "wrong_target": wrongCup++; break;
                    case "cup_failed" when e[6].Split(';')[0] == "wrong_pad": wrongPad++; break;
                    case "cup_placed": placed++; break;
                    case "blocked_start": hits++; break;
                    case "table_enter": departed=false; break;
                    case "table_exit": departed=true; break;
                }
            }
            if (departed && valid && bool.Parse(f[18]) && v < 0) reverse = true;
        }
        if (frames == 0 || events.Count != 0 || inputs.ReadLine() != null)
            throw new InvalidDataException("Incomplete run or unmatched event time");
        var graph = new Navigation(0);
        graph.Step("e50", 1);
        var width = s.GetProperty("door_width_m").GetSingle();
        return new(trial, Field("build_sha"), Field("unity"), Field("scene_version"), source, devices.ToArray(),
            Field("provenance"), p.GetProperty("revision").GetString(), Optional("geometry_revision"),
            Optional("visual_revision"), Optional("motion_revision"),
            p.GetProperty("controllerMount").GetString(), p.GetProperty("xrStick").GetString(),
            Field("motion_clock"), frames, invalid, door, east, dock,
            door < east && east < dock?.Us, wrongCup, wrongPad, placed, hits, reverse,
            graph.CheckOpening(width).ToString(), ChairFootprint.SideGap(width, graph.Width));
    }

    public static void Test(string folder)
    {
        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidDataException(name);
            Console.WriteLine("PASS " + name);
        }
        Check(Recall("north east east pick") is { RouteEdits:0, WrongObjects:0, PickedCup:true }, "M06 recall");
        Check(Recall("north west east east east pick") is { RouteEdits:2, WrongTurns:1, PickedCup:true }, "wrong branch");
        Check(Recall("north east east wrong pick") is { RouteEdits:0, WrongObjects:1, PickedCup:true }, "selection");
        Check(Recall("north east south") is { GeometryContacts:1, PolicyRefusals:0 }, "graph contact");
        var r = Read(folder);
        Check(r.Provenance == "Synthetic" && r.OrderedOutbound && r.ReverseAfterTable, "synthetic continuous route");
        Check(r.WrongPads == 1 && r.Placements == 3 && r.SweepBlocks == 0, "wrong pad separated from collisions");
        Check(r.InitialDoorPolicy == "Open" && r.FirstDock.PositionM <= .1, "clearance policy and dock");
    }
}
