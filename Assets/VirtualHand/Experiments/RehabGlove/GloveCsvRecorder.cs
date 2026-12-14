// Rehab glove module r2: experiment recording. Frames accumulate in
// memory as a long-format CSV (one row per finger), every row carrying
// the frame's provenance lane and source id — the lane discipline the
// work order demands for collected data. Numbers use the invariant
// culture so a locale comma (or decimal comma) can never break the
// CSV. WriteCsv is plain file IO; the scene layer decides paths and
// file names. No patient data and no clinical claim: what is recorded
// is exactly what the pipeline carried, lane tags included.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed class GloveCsvRecorder
    {
        public const string Header =
            "time_s,hand,finger,finger_name,bend,provenance,source_id";

        readonly List<string> _rows = new List<string>();

        public int RecordCount => _rows.Count;

        /// <summary>Appends one frame as five rows (one per finger).
        /// Record raw frames to keep the source lane (Preset/Measured),
        /// or smoothed/mirrored frames to keep Estimated — the lane is
        /// whatever the frame carries, never rewritten here.</summary>
        public void Record(GloveFrame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            var time = frame.TimeS.ToString("F3", CultureInfo.InvariantCulture);
            var hand = frame.Hand.ToString();
            var lane = frame.Provenance.ToString();
            for (var f = 0; f < GloveFingers.Count; f++)
            {
                _rows.Add(string.Concat(
                    time, ",", hand, ",", f, ",", GloveFingers.Names[f],
                    ",", frame.Bend[f].ToString("F4",
                        CultureInfo.InvariantCulture),
                    ",", lane, ",", Sanitize(frame.SourceId)));
            }
        }

        /// <summary>Source ids are free text; keep them single-field.</summary>
        static string Sanitize(string sourceId)
        {
            if (string.IsNullOrEmpty(sourceId)) return "unknown";
            return sourceId.Contains(",") ? sourceId.Replace(',', ';')
                : sourceId;
        }

        public string BuildCsv()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(Header);
            for (var i = 0; i < _rows.Count; i++) sb.AppendLine(_rows[i]);
            return sb.ToString();
        }

        public void WriteCsv(string path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("path required");
            var full = Path.GetFullPath(path);
            var dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(full, BuildCsv());
        }

        public void Clear() => _rows.Clear();
    }
}
