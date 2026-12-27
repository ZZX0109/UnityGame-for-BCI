using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Neuralife.VirtualHand
{
    // One explicit W02 observation, not a treatment, device driver or substitute for a supervisor.
    #pragma warning disable CS0649 // Populated by JsonUtility.
    [Serializable]
    internal sealed class TrainingSpec
    {
        public string schema, side, scene, plan, build, source;
        public int session, limitMs, restMs, maxAgeMs;
        public long validFrom, expires;
        public float[] lowMm, highMm;

        // Detect a partial copy or an edited file. This checksum is not a signature.
        internal static string ReadChecked(string path)
        {
            var bytes=File.ReadAllBytes(path);
            string expected=File.ReadAllText(path+".sha256").Trim();
            using var sha=System.Security.Cryptography.SHA256.Create();
            var actual=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
            if (!string.Equals(actual,expected,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Observation file changed");
            return new System.Text.UTF8Encoding(false,true).GetString(bytes);
        }

        internal bool Accepts(string currentBuild, long utc)
        {
            if (schema!="w02-observation/1" || source!="local" || scene!="w02-pour" ||
                (side!="Left" && side!="Right") || session<=0 || string.IsNullOrEmpty(build) ||
                build!=currentBuild || !Regex.IsMatch(plan ?? "", @"\A[a-f0-9]{64}\z") ||
                validFrom<=0 || utc<validFrom || utc>=expires || limitMs<1 || limitMs>3600000 ||
                restMs<0 || restMs>3600000 || maxAgeMs<1 || maxAgeMs>150 || maxAgeMs>limitMs ||
                lowMm==null || highMm==null || lowMm.Length!=3 || highMm.Length!=3) return false;
            for (int i=0;i<3;i++)
                if (!(lowMm[i]>=-2000 && lowMm[i]<highMm[i] && highMm[i]<=2000)) return false;
            return true;
        }
    }

    #pragma warning restore CS0649

    internal sealed class TrainingRun
    {
        readonly TrainingSpec spec;
        readonly long epoch;
        readonly double started;
        double last, sample=-1;
        long lastUtc;
        internal string Reason { get; private set; }
        internal bool Active => Reason==null;
        internal long RestMs => spec.restMs;
        internal bool Left => spec.side=="Left";

        internal TrainingRun(TrainingSpec profile,string build,long utc,double now,long generation)
        {
            if (profile==null || !profile.Accepts(build,utc) || !Clock(now) || generation<0)
                throw new ArgumentException("Check W02 build, calibration time, plan and workspace.");
            spec=profile;
            lastUtc=utc;
            epoch=generation;
            started=last=now;
        }
        static bool Clock(double t)=>t>=0 && !double.IsInfinity(t);
        internal bool End(string reason)
        {
            if (Active) Reason=string.IsNullOrEmpty(reason)?"aborted":reason;
            return false;
        }
        internal bool Tick(double now,long utc,long generation)
        {
            if (!Active) return false;
            if (!Clock(now) || now<last || utc<lastUtc) return End("clock");
            if (utc>=spec.expires) return End("expired");
            if (generation!=epoch) return End("reconnect");
            if ((now-started)*1000>=spec.limitMs) return End("limit");
            if ((now-last)*1000>spec.maxAgeMs) return End("interrupted");
            last=now;
            lastUtc=utc;
            return true;
        }
        // Reusing a physics sample never refreshes its age. Coordinates are in the desk frame.
        internal bool Observe(double now,long utc,long generation,double received,bool tracked,
                              float x,float y,float z)
        {
            if (!Tick(now,utc,generation)) return false;
            if (!tracked) return End("lost");
            if (!Clock(received) || received<sample || received>now) return End("clock");
            if ((now-received)*1000>=spec.maxAgeMs) return End("stale");
            sample=received;
            var lo=spec.lowMm;
            var hi=spec.highMm;
            if (!(x>=lo[0] && x<=hi[0] && y>=lo[1] && y<=hi[1] && z>=lo[2] && z<=hi[2]))
                return End("workspace");
            return true;
        }
    }

    // A crash leaves an open record, never a completion. A supervisor must resolve an
    // orphaned rest marker before another run. No automatic recovery of prior holds.
    internal sealed class RunJournal
    {
        readonly string rest, log;
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        internal RunJournal(string folder,TrainingSpec spec,long utc)
        {
            Directory.CreateDirectory(folder);
            rest=Path.Combine(folder,"rest-until.txt");
            log=Path.Combine(folder,"session-"+spec.session.ToString(Inv)+".ndjson");
            // Claim the rest marker exclusively before issuing the journal. A duplicate
            // id must not consume an otherwise available slot.
            bool existing=File.Exists(rest);
            using (var marker=new FileStream(rest,existing?FileMode.Open:FileMode.CreateNew,
                                             FileAccess.ReadWrite,FileShare.None))
            {
                if (existing)
                {
                    using var reader=new StreamReader(marker,System.Text.Encoding.UTF8,true,128,true);
                    if (marker.Length>32 || !long.TryParse(reader.ReadToEnd(),NumberStyles.None,Inv,out long until)
                        || until<0 || utc<until) throw new IOException("Rest or unfinished observation");
                }
                if (File.Exists(log)) throw new IOException("Session already used");
                marker.SetLength(0);
                marker.Position=0;
                byte[] claim=System.Text.Encoding.ASCII.GetBytes("open");
                marker.Write(claim,0,claim.Length);
                marker.Flush(true);
            }
            using (var writer=new StreamWriter(new FileStream(log,FileMode.CreateNew,FileAccess.Write,FileShare.Read)))
                writer.WriteLine("{\"schema\":\"w02-journal/1\",\"session\":"+spec.session.ToString(Inv)+
                    ",\"plan\":\""+spec.plan+"\",\"event\":\"started\",\"complete\":false}");
        }
        internal void Close(string reason,long utc,long restMs)
        {
            if (!Regex.IsMatch(reason,@"\A[a-z_]+\z")) throw new ArgumentException("Invalid reason");
            File.AppendAllText(log,"{\"event\":\"ended\",\"reason\":\""+reason+
                "\",\"complete\":"+(reason=="task_success"?"true":"false")+"}\n");
            File.WriteAllText(rest,checked(utc+restMs).ToString(Inv));
        }
    }
}
