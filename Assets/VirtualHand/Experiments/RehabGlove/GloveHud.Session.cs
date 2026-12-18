using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed partial class GloveHud
    {
        void Begin()
        {
            if (State != Page.Ready) return;
            if(info.contact&&(info.task!=Exercise.Ball&&info.task!=Exercise.Opposition || info.kind==InputKind.Mirror))
            {notice="请选择单手采集或手动模拟";return;}
            if(calibrationInvalid || !ValidFit(Side) || info.task==Exercise.Both && !ValidFit(1-Side))
            { notice="需要有效标定才能开始";return; }
            if (Measured && (!sensor.IsConnected || runtime.Fit[Side] == null ||
                info.task == Exercise.Both && runtime.Fit[1 - Side] == null))
            { notice = "需要已连接且标定有效的采集侧"; return; }
            CancelFit(); notice = error = ""; debug = false;
            info.mirrorGain=runtime.mirrorGain;
            epoch=Measured?sensor.Epoch:1;
            if(Measured)sensor.Discard();
            verified=false;info.id = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            info.goal = info.task == Exercise.Finger ? 5 : 3;
            info.maxAge = (float)runtime.maxAge;
            info.smoothing = runtime.smoothingAlpha; info.maxRate = runtime.rateLimitPerSec;
            info.primaryFit = CalibrationStore.Copy(runtime.Fit[Side]); info.secondaryFit = CalibrationStore.Copy(runtime.Fit[1-Side]);
            if (Measured && info.task == Exercise.Both) info.calibration = info.primaryFit.version + "/" + info.secondaryFit.version;
            practice.Connect();
            info.source=Source.Name;
            training.Begin(info); score = training.Session;
            assessment.assessedHand = info.hand;
            assessment.ResetSession(GloveProvenance.Estimated);
            rawMetrics = new GlovePerformanceAnalyzer(info.hand, Source.Provenance);
            try { log = new PracticeLog(Root, score); Folder = log.Folder; }
            catch (Exception e) { Fail(e); score = null; assessment.EndSession(); return; }
            var profile = (FitProfile[])runtime.Fit.Clone();
            runtime.Bind(Source); Array.Copy(profile, runtime.Fit, 2);
            sessionStart = Time.unscaledTimeAsDouble;
            elapsed = 0; ClearInput(); ResetTrace();
            State = Page.Live; Refresh();
        }

        void Fail(Exception e)
        {
            error = e is InvalidDataException ? "记录冲突  "+e.Message : "文件操作失败，请检查目录或记录完整性";
            Debug.LogWarning("Practice: " + e.Message);
        }
        internal bool Checking {get; private set;}
        CanvasGroup resultButtons;

        // Only file reads, numeric reconstruction and comparison run off-thread.
        // Geometry re-evaluation is confined to interactive replay on the Unity thread.
        static bool Recompute(string directory)
        {
            using var reader=new Timeline(directory);
            reader.Advance(double.MaxValue);
            return reader.Verified;
        }
        async void CheckRecording(string directory)
        {
            try
            {
                Checking=true;
                if(!resultButtons)resultButtons=results.AddComponent<CanvasGroup>();
                resultButtons.interactable=false;
                notice="正在逐条复核记录…";
                bool ok=await Task.Run(()=>Recompute(directory));
                if(!this || State!=Page.Result || directory!=Folder)return;
                verified=ok;
                notice=result.exclusionPolicy!=""?result.exclusionPolicy:"原始重算一致  ·  "+(Measured?"只读观测":"模拟演示");
            }
            catch(Exception e){if(this)Fail(e);}
            finally
            {
                Checking=false;
                if(resultButtons)resultButtons.interactable=true;
            }
        }
        void Finish(string reason)
        {
            if (State != Page.Live && State != Page.Paused) return;
            State = Page.Result;stage.Guide=false;
            assessment.EndSession(); ClearInput();
            var metrics = rawMetrics.Build();
            result = new Summary
            {
                seconds = elapsed,
                match = info.Match,
                end = reason,
                count = score.Done,
                rawSpan = metrics.FrameCount == 0 ? null : metrics.Rom,
                samples = metrics.FrameCount,
                pairs = metrics.ValidPairs,
                exclusion = metrics.Exclusion,
                independence = metrics.ValidPairs == 0 ? "unknown" : metrics.Individuation.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                interruptions = score.Interruptions
            };
            try
            {
                log?.Finish(result);
                if(log!=null && reason!="reset" && reason!="io")
                {
                    if(log.Count>1200)CheckRecording(Folder);
                    else
                    {
                        verified=Recompute(Folder);
                        notice=result.exclusionPolicy!=""?result.exclusionPolicy:"原始重算一致  ·  "+(Measured?"只读观测":"模拟演示");
                    }
                }
            }
            catch (Exception e) { Fail(e); }
            finally
            {
                try { log?.Dispose(); } catch (IOException e) { Fail(e); }
                log = null;
            }
            Refresh();
        }
        void OnDestroy()
        {
            if (chart) Destroy(chart);
            try { log?.Dispose(); replay?.Dispose(); } catch (IOException e) { Debug.LogWarning(e.Message); }
        }
        void Pause()
        {
            if (State == Page.Playback) { freeze = !freeze; return; }
            if (State == Page.Live)
            {
                State = Page.Paused; ClearInput(); score.Break("pause"); runtime.ClearObservations(); sensor?.Discard();
                Save("pause");
            }
            else if (State == Page.Paused) { State = Page.Live; ClearInput(); sensor?.Discard();sessionStart = Time.unscaledTimeAsDouble; }
            Refresh();
        }
        void OnApplicationFocus(bool focus)
        {
            if (focus || practice == null) return;
            ClearInput();
            if (State == Page.Live) Pause();
            else if (State == Page.Ready) CancelFit();
        }
        void ToggleLink()
        {
            if (State != Page.Live || Measured) return;
            lost = !lost; ClearInput();
            if (lost) { practice.Disconnect(); runtime.ClearObservations(); score.Break("disconnect"); Save("disconnect"); }
            else { practice.Connect();epoch++; }
        }
        void Save(string reason)
        {
            try { log.Write(elapsed, reason, runtime.Raw, runtime.Processed, pose[0], pose[1], false, runtime.Channels(0), runtime.Channels(1),runtime.Pipeline.Smooth,runtime.Received,epoch); }
            catch (Exception e) { Fail(e); Finish("io"); }
        }
        bool InfoBoth=>info.task==Exercise.Both;
        void Consume(double time,bool live)
        {
                long begin=review?System.Diagnostics.Stopwatch.GetTimestamp():0;
                int backlog=review&&Measured?sensor.Pending:0;
                runtime.Tick(time);
                long processed=review?System.Diagnostics.Stopwatch.GetTimestamp():0;
                for (int i = 0; i < 2; i++)
                    if (runtime.TryGetBends(i == 1 ? SeatedHandSide.Right : SeatedHandSide.Left, out var values))
                        pose[i] = values;
                if (Measured && live)
                    for (int i = 0; i < 2; i++)
                        if (runtime.Processed[i] != null && runtime.Processed[i].TimeS < sessionStart) runtime.Processed[i] = null;
                var frame = runtime.Processed[Side];
                ObserveRate(frame);
                if (live)
                {
                    var status = runtime.Status[Side];
                    if (info.task == Exercise.Both && (int)runtime.Status[1 - Side] > (int)status) status = runtime.Status[1 - Side];
                    string reason = lost ? "disconnect" : status == SampleStatus.Disconnected ? "device_lost" :
                        status == SampleStatus.Stale ? "stale" : status == SampleStatus.Invalid ? "invalid" : "";
                    if (frame != null)
                    {
                        assessment.TickAssessment(time);
                        rawMetrics.Observe(runtime.Raw[Side]);
                    }
                    int before = Count;
                    if (reason != "")
                    {
                        var rejected=runtime.Received[Side];
                        if(InfoBoth && string.IsNullOrEmpty(rejected?.Fault))rejected=runtime.Received[1-Side];
                        if(!string.IsNullOrEmpty(rejected?.Fault))reason=rejected.Fault;
                        score.Break(reason);runtime.Pipeline.Reset(0);runtime.Pipeline.Reset(1);
                    }
                    else
                    {
                        if(info.contact && frame!=null)
                        {
                            stage.Measure(score,frame);
                            try
                            {
                                foreach(var pad in stage.Pads)
                                    log.Contact(ContactRecord.Line(pad,frame.TimeS,frame.Sequence,log.Count+1,score.Support.State,stage.MinGap));
                            }
                            catch(Exception e){Fail(e);Finish("io");return;}
                        }
                        reason = score.Ingest(frame, runtime.Processed[1 - Side]);
                    }
                    if (info.task == Exercise.Finger && Count != before && Count < 5) stage.BakeGuide(Count);
                    Save(reason);
                    if(review)review.Processed(begin,processed,System.Diagnostics.Stopwatch.GetTimestamp(),backlog);
                    if (Current == Phase.Complete) Finish("complete");
                }
                else if(Measured && (!sensor.IsConnected || fitEpoch!=sensor.Epoch))CancelFit();
                else if (capture != null && frame != null && capture.Add(runtime.Raw[Side], out var mean))
                    CompleteFit(mean);
        }

        void SelectBaseline()
        {
            try
            {
                var files=Directory.Exists(Library)?Directory.GetFiles(Library,"*.txt",SearchOption.AllDirectories):Array.Empty<string>();
                if(files.Length==0){notice="没有可选基线";return;}
                Array.Sort(files,StringComparer.Ordinal);
                string directory=File.ReadAllText(files[selection++%files.Length]);
                var id=Path.GetFileName(directory);
                if(id=="."||id==".."||string.IsNullOrEmpty(id))throw new InvalidDataException("基线编号无效");
                baselineFolder=Path.Combine(Root,id);
                notice="已选择基线 "+Path.GetFileName(baselineFolder);
            }
            catch(Exception e){Fail(e);}
        }
        void Compare(bool save)
        {
            var reason=BaselinePolicy.Reject(info,result,verified);
            if(reason!=""){notice=reason;return;}
            try
            {
                if(save)
                {
                    using var check=new Timeline(Folder);check.Advance(double.MaxValue);
                    if(!check.Verified)return;
                    // Only the directory index is shortened. Comparison still checks the full signature.
                    var dir=Path.Combine(Library,info.Signature.Substring(0,16));
                    Directory.CreateDirectory(dir);
                    using(var stream=new StreamWriter(new FileStream(Path.Combine(dir,Guid.NewGuid().ToString("N")+".txt"),FileMode.CreateNew)))
                        stream.Write(info.id);
                    baselineFolder=Folder;notice="已保存"+(Measured?"只读":"演示")+"基线 "+info.id;return;
                }
                if(string.IsNullOrEmpty(baselineFolder)){notice="请先选择基线";return;}
                if(baselineFolder==Folder){notice="请选择另一次完整记录";return;}
                var path=Path.Combine(Folder,"comparison.csv");
                notice=BaselinePolicy.Compare(baselineFolder,Folder,path,out bool available);
                if(available)ShowComparison(path);
            }
            catch(Exception e){Fail(e);}
        }
        void Export()
        {
            try
            {
                string dest = Path.Combine(reviewPath ?? (useDesktop ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) :
                    Application.persistentDataPath), "Neuralife-Exports", Path.GetFileName(Folder));
                // A second export must neither replace a previous snapshot nor mix its files.
                if(Directory.Exists(dest))dest+="_"+Guid.NewGuid().ToString("N").Substring(0,6);
                var temp=dest+".part";
                if(Directory.Exists(temp))throw new IOException("Unfinished export");
                Directory.CreateDirectory(temp);
                foreach (string file in Directory.GetFiles(Folder))
                    File.Copy(file, Path.Combine(temp, Path.GetFileName(file)));
                SessionFiles.Publish(temp,dest);
                notice = reviewPath == null ? "已导出至 " + (useDesktop ? "桌面" : "本地数据目录") + " / Neuralife-Exports" : "已导出至验收目录 / Neuralife-Exports";
                error = "";
            }
            catch (Exception e) { Fail(e); }
        }
        bool useDesktop = true;
        SessionInfo returnInfo;
        int example;
        static readonly string[] exampleNames = { "success", "disconnect", "partial", "finger", "coordination", "cup", "pair" };
        void Example()
        {
            string dir = Application.isEditor ? "evidence/GLM-GLOVE-REHAB/FirstPass/Samples" :
                Path.Combine(Application.dataPath, "..", "Samples");
            Play(Path.Combine(dir, exampleNames[example++ % exampleNames.Length]));
        }
        void JumpGap()
        {
            try
            {
                var gap=File.ReadLines(Path.Combine(Folder,"events.csv")).Skip(1).Select(x=>x.Split(','))
                    .FirstOrDefault(r=>r[1]=="device_lost"||r[1]=="disconnect"||r[1]=="pause"||r[1]=="stale");
                if(gap==null){notice="本次没有信号中断";return;}
                var priorSpeed=speed;Play(Folder);speed=priorSpeed;elapsed=Math.Max(0,double.Parse(gap[0],System.Globalization.CultureInfo.InvariantCulture)-.35);
            }
            catch(Exception e){Fail(e);}
        }
        void Play(string folder)
        {
            try
            {
                error=""; var next = new Timeline(folder,stage);
                returnInfo ??= info;
                replay?.Dispose(); replay = next;
                speed=1;
                State = Page.Playback; freeze = lost = false; ResetTrace(); notice = error = "";
                Folder = folder; elapsed = 0; info = next.Info; score = next.Session;
                runtime.Fit[Side] = info.primaryFit; runtime.Fit[1 - Side] = info.secondaryFit;
                runtime.presentation = info.task;
                stage.Setup(info);
            }
            catch (Exception e) { Fail(e); }
        }
        int history;
        void History()
        {
            try
            {
                if (!Directory.Exists(Root)) { notice = "暂无历史记录"; return; }
                var dirs = Directory.GetDirectories(Root).Where(x=>File.Exists(Path.Combine(x,"result.json"))&&!x.EndsWith(".part")).ToArray();
                Array.Sort(dirs, StringComparer.Ordinal);
                if (dirs.Length == 0) { notice = "暂无历史记录"; return; }
                Play(dirs[dirs.Length - 1 - history++ % dirs.Length]);
            }
            catch (Exception e) { Fail(e); }
        }
    }
}
