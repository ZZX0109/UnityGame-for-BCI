using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public static class SessionFiles
    {
        public const string Schema="G1.4";
        [Serializable] public class Entry { public string name,sha256;public long bytes;public int rows; }
        [Serializable] public class Manifest
        {
            public string schema=Schema,sessionId,subject,signature,algorithm="ema-fit-2",commit,capabilities;
            public bool finished;
            public Entry[] files;
        }
        public static readonly string[] Names={"config.json","samples.csv","poses.csv","events.csv","contacts.csv","trials.csv","result.json"};
        public static string HashText(string s)
        {
            using var buf=new MemoryStream(Encoding.UTF8.GetBytes(s));return Hash(buf);
        }
        static string Hash(Stream s)
        {
            using var sha=SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","").ToLowerInvariant();
        }
        static Entry Inspect(string dir,string file)
        {
            string path=Path.Combine(dir,file);
            if(!File.Exists(path))throw new InvalidDataException(file+" 缺失");
            using var stream=File.OpenRead(path);
            return new Entry{name=file,bytes=stream.Length,sha256=Hash(stream),rows=file.EndsWith(".csv")?File.ReadLines(path).Count()-1:1};
        }
        public static string Revision()
        {
            string file=Path.Combine(Application.dataPath,"..","version.txt");
            if(File.Exists(file))return File.ReadAllText(file).Trim();
#if UNITY_EDITOR
            var root=Path.GetFullPath(Path.Combine(Application.dataPath,".."));
            string path=Path.Combine(root,".git");
            if(File.Exists(path))path=Path.Combine(root,File.ReadAllText(path).Substring(7).Trim());
            if(File.Exists(Path.Combine(path,"HEAD")))
            {
                var head=File.ReadAllText(Path.Combine(path,"HEAD")).Trim();
                if(!head.StartsWith("ref: "))return head;
                var reference=Path.Combine(path,head.Substring(5));
                if(File.Exists(Path.Combine(path,"commondir")))reference=Path.Combine(path,File.ReadAllText(Path.Combine(path,"commondir")).Trim(),head.Substring(5));
                if(File.Exists(reference))return File.ReadAllText(reference).Trim();
            }
#endif
            return "unversioned";
        }
        public static void Seal(string dir,SessionInfo info,string revision=null)
        {
            var m=new Manifest{sessionId=info.id,subject=info.subject,signature=info.Signature,commit=revision??Revision(),
                capabilities=info.kind==InputKind.Sensor?"normalized-5/read-only":"desktop/simulated",finished=true,
                files=Names.Select(n=>Inspect(dir,n)).ToArray()};
            File.WriteAllText(Path.Combine(dir,"manifest.json"),JsonUtility.ToJson(m,true));
        }
        // A Windows reader may briefly lock a just-written file. Keep a single
        // atomic rename and never copy over a previous session or export.
        internal static void Publish(string staging, string destination)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { Directory.Move(staging, destination); return; }
                catch (IOException) when (Path.DirectorySeparatorChar == '\\' && attempt < 3
                    && Directory.Exists(staging) && !Directory.Exists(destination) && !File.Exists(destination))
                {
                    System.Threading.Thread.Sleep(10 << attempt);
                }
            }
        }

        // A stale or concurrently written .part must not block a new attempt.
        // Publish only this attempt's complete directory, never overwrite a prior one.
        public static string ExportSnapshot(string source,string destination)
        {
            if (Directory.Exists(destination))
                destination += "_" + Guid.NewGuid().ToString("N").Substring(0,8);
            string staging = destination+"."+Guid.NewGuid().ToString("N")+".part";
            string[] inputs = Directory.GetFiles(source);
            if (inputs.Length == 0 || source.EndsWith(".part",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("未完成的记录不能导出");
            Directory.CreateDirectory(staging);
            try
            {
                foreach (string file in inputs)
                {
                    if (file.EndsWith(".part",StringComparison.OrdinalIgnoreCase))
                        throw new IOException("记录仍在写入，请稍后重试");
                    File.Copy(file,Path.Combine(staging,Path.GetFileName(file)));
                }
                if (File.Exists(Path.Combine(staging,"manifest.json"))) Validate(staging);
                Publish(staging,destination);
                return destination;
            }
            catch
            {
                // Only files in this request's private staging directory belong to us.
                try
                {
                    foreach (var file in Directory.GetFiles(staging)) File.Delete(file);
                    Directory.Delete(staging);
                }
                catch (Exception cleanup) when (cleanup is IOException || cleanup is UnauthorizedAccessException)
                { Debug.LogWarning("未完成的临时导出已隔离 " + cleanup.Message); }
                throw;
            }
        }

        public static Manifest Check(string dir)
        {
            if(dir.EndsWith(".part",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("incomplete 未完整保存");
            return Validate(dir);
        }

        static Manifest Validate(string dir)
        {
            string path=Path.Combine(dir,"manifest.json");
            if(!File.Exists(path))throw new InvalidDataException("incomplete 未完整保存");
            var m=JsonUtility.FromJson<Manifest>(File.ReadAllText(path));
            if(m==null||!m.finished||m.schema!=Schema||m.files?.Length!=Names.Length)throw new InvalidDataException("manifest.json 版本或完结状态不符");
            for(int i=0;i<Names.Length;i++)
            {
                var f=m.files[i];var actual=Inspect(dir,Names[i]);
                if(f==null||f.name!=actual.name||f.sha256!=actual.sha256||f.bytes!=actual.bytes||f.rows!=actual.rows)
                    throw new InvalidDataException(Names[i]+" 文件摘要或行数不一致");
            }
            return m;
        }
        public static int Recover(string root)
        {
            if(!Directory.Exists(root))return 0;
            int count=0;
            foreach(string dir in Directory.GetDirectories(root,"*.part"))
            {
                var file=Path.Combine(dir,"samples.csv");
                int rows=File.Exists(file)?Math.Max(0,File.ReadLines(file).Count()-1):0;
                if(!File.Exists(Path.Combine(dir,"incomplete.txt")))
                    File.WriteAllText(Path.Combine(dir,"incomplete.txt"),"incomplete · 已落盘 "+rows+" 行，末行待核对，仅供查阅，不能用作基线。");
                count++;
            }
            return count;
        }
    }

    public static class BaselinePolicy
    {
        public static string Reject(SessionInfo c,Summary s,bool verified)
        {
            if(s==null||c==null)return "没有可比较的记录";
            if(s.count!=c.goal)return $"只完成 {s.count}/{c.goal} 次，不能设为基线";
            if(c.version!=SessionFiles.Schema||!verified)return "缺少原始重算证据";
            if(s.end!="complete"||s.samples<2||s.rawSpan?.Length!=5)return "会话未正常结束";
            if(s.interruptions>0&&!c.allowRecovery)return "有中断，仅供探索性查看";
            if(c.kind==InputKind.Mirror)return "镜像仅作演示";
            if(c.kind==InputKind.Sensor&&(c.assist=="unknown"||c.primaryFit==null))return "助力或标定未知，仅供描述";
            if(string.IsNullOrWhiteSpace(c.subject)||string.IsNullOrEmpty(c.calibration))return "对象或标定缺失";
            return "";
        }
        public static string Mismatch(SessionInfo a,SessionInfo b)
        {
            if(a.subject!=b.subject)return "匿名对象不同";
            if(a.hand!=b.hand)return "手侧不同";
            if(a.task!=b.task||a.contact!=b.contact)return "任务或模式不同";
            if(a.kind!=b.kind||a.role!=b.role||a.source!=b.source||a.wear!=b.wear)return "来源或采集角色不同";
            if(a.calibration!=b.calibration)return "标定版本不同";
            if(a.assist!=b.assist||a.unit!=b.unit)return "助力状态或单位不同";
            return a.Signature==b.Signature?"":"阈值、标定快照或协议版本不同";
        }
        public static string Compare(string first,string current,string output)=>Compare(first,current,output,out _);
        public static string Compare(string first,string current,string output,out bool available)
        {
            available=false;
            if(Path.GetFullPath(first)==Path.GetFullPath(current))return "请选择另一次完整记录";
            using var a=new Timeline(first);using var b=new Timeline(current);
            a.Advance(double.MaxValue);b.Advance(double.MaxValue);
            foreach(var record in new[]{a,b})
            {
                var reject=Reject(record.Info,record.Result,record.Verified);
                if(reject!="")return reject;
            }
            string mismatch=Mismatch(a.Info,b.Info);
            if(mismatch!="")return mismatch;
            if(a.Info.id==b.Info.id)return "基线和本次是同一次记录";
            using var writer=File.CreateText(output);
            writer.WriteLine("metric,before,after,delta,validBefore,validAfter,minBefore,maxBefore,minAfter,maxAfter,interruptionsBefore,interruptionsAfter");
            string report="";
            void Metric(string label,Func<TrialLedger.Trial,double> value)
            {
                double[] Values(Timeline r)=>r.Session.Ledger.Rows.Where(t=>t.outcome=="complete").Select(value).Where(double.IsFinite).OrderBy(x=>x).ToArray();
                var x=Values(a);var y=Values(b);
                if(x.Length==0||y.Length==0){writer.WriteLine(label+",unavailable");return;}
                double Median(double[] v)=>(v[(v.Length-1)/2]+v[v.Length/2])/2;
                double l=Median(x),r=Median(y);
                writer.WriteLine(FormattableString.Invariant($"{label},{l:R},{r:R},{r-l:R},{x.Length},{y.Length},{x[0]:R},{x[x.Length-1]:R},{y[0]:R},{y[y.Length-1]:R},{a.Result.interruptions},{b.Result.interruptions}"));
                if(label=="hold_s")report=$"中位保持 {l:F2} → {r:F2} 秒，差 {r-l:+0.00;-0.00;0.00} 秒，共 {x.Length} 轮";
            }
            for(int i=0;i<5;i++)Metric(GloveFingers.Names[i],
                t=>a.Info.task!=Exercise.Finger || t.target==i ? t.Spread(i) : double.NaN);
            Metric("hold_s",t=>t.held);Metric("to_qualified_s",t=>t.qualified-t.begin);Metric("release_s",t=>t.Opening);
            Metric("stable_sd",t=>t.Deviation);if(a.Info.task==Exercise.Finger)Metric("non_target",t=>t.spill);
            available=true;
            return report;
        }
    }
}