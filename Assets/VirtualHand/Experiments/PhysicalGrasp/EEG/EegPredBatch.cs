#if UNITY_EDITOR
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    public static class EegPredBatch
    {
        // Batch mode has no gaze device, dwell or synthetic confirmation.
        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Use -batchmode.");
            string[] args = Environment.GetCommandLineArgs();
            string Arg(string key, string fallback = null)
            {
                int i = Array.IndexOf(args, "-eeg" + key);
                if (i < 0) return fallback ?? throw new ArgumentException("Missing -eeg" + key);
                return args[i + 1];
            }
            int count = int.Parse(Arg("Count")), port = int.Parse(Arg("Port", "51205"));
            int timeout = int.Parse(Arg("Timeout", "650"));
            if (count <= 0 || timeout <= 0) throw new ArgumentOutOfRangeException();
            string path = Path.GetFullPath(Arg("Out"));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using var receiver = new EegPredReceiver(port, IPAddress.Parse(Arg("Bind", "127.0.0.1")),
                IPAddress.Parse(Arg("Peer", "127.0.0.1")));
            using var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write,
                FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
            using (var ready = new FileStream(path + ".ready", FileMode.CreateNew)) { }

            int received = 0, accepted = 0;
            var clock = Stopwatch.StartNew();
            while (accepted < count && clock.Elapsed.TotalSeconds < timeout)
            {
                if (receiver.Poll(out string json, out bool valid))
                {
                    writer.WriteLine(json);
                    received++;
                    if (valid) accepted++;
                }
                else Thread.Sleep(1);
            }
            UnityEngine.Debug.Log($"EEG PRED received={received} accepted={accepted} expected={count}");
            if (accepted != count) throw new TimeoutException("Incomplete EEG PRED replay.");
        }
    }
}
#endif
