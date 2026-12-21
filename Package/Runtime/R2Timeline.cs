using System;
using System.Collections.Generic;
using System.Globalization;

namespace Neuralife.Sdk
{
    // Restricted R2_INTENT profile. Validate the entire file before taking the first step.
    internal sealed class R2Timeline
    {
        internal readonly List<int> Milliseconds = new List<int>();
        internal readonly List<string> Commands = new List<string>();
        internal int Task;
        internal string Source, Hand;
        internal int Cursor;
        internal double StartTime, LastPump;

        private static bool Number(string value, out int number) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);

        internal static string Parse(string csv, string hand, out R2Timeline timeline)
        {
            timeline = null;
            if (!Adapters.IsHand(hand)) return "bad_hand";
            if (string.IsNullOrEmpty(csv) || csv.Length > 128000) return "bad_size";
            string text = csv.Replace("\r\n", "\n");
            if (text.EndsWith("\n", StringComparison.Ordinal)) text = text.Substring(0, text.Length - 1);
            string[] rows = text.Split('\n');
            string[] h = rows[0].Split(',');
            if (rows.Length < 3 || h.Length != 3 || h[0] != "R2_INTENT"
                || !Number(h[1], out int task) || task > 4
                || Array.IndexOf(new[] { "SIM", "FAULT", "CUE", "PRED" }, h[2]) < 0) return "bad_header";
            var data = new R2Timeline { Task = task, Source = h[2], Hand = hand };
            bool held = false;
            int previous = -1;
            for (int i = 1; i < rows.Length; i++)
            {
                string[] parts = rows[i].Split(',');
                if (parts.Length != 3 || !Number(parts[0], out int seq) || seq != i - 1) return "bad_seq";
                if (!Number(parts[1], out int ms) || ms <= previous || ms > 600000 ||
                    (i == 1 ? ms != 0 : ms - previous > 200)) return "bad_time";
                string cmd = parts[2];
                if ((i == 1 && cmd != "REST") || ((i == rows.Length - 1) != (cmd == "STOP")) ||
                    !Allowed(cmd, held)) return "bad_command";
                held = cmd == "CLOSE" || cmd == "HOLD";
                data.Milliseconds.Add(ms);
                data.Commands.Add(cmd);
                previous = ms;
            }
            timeline = data;
            return "";
        }

        internal static bool Allowed(string cmd, bool held) =>
            cmd == "REST" || cmd == "CLOSE" || cmd == "OPEN" || cmd == "REJECT" ||
            cmd == "STOP" || (cmd == "HOLD" && held);
    }
}
