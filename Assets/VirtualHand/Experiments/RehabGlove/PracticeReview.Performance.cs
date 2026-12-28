using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Clock=System.Diagnostics.Stopwatch;

namespace Neuralife.VirtualHand.RehabGlove
{
    public partial class PracticeReview
    {
        readonly List<double> processing=new(),submit=new(),writes=new();
        int depth,pausedTimes,submittedSamples;
        double lastProcess;
        long firstMemory,peakAllocated;
        internal void Processed(long start,long processed,long written,int queue)
        {
            if(!measure)return;
            depth=Math.Max(depth,queue);
            processing.Add((processed-start)*1000.0/Clock.Frequency);
            writes.Add((written-processed)*1000.0/Clock.Frequency);
            lastProcess=processed;
        }
        IEnumerator Benchmark(int duration,bool diagnostics)
        {
            // Use the normal desktop input and recording path. Never identify a synthetic soak as a device stream.
            Click("Contact");Click("Start");
            if(diagnostics)Click("Debug");
            yield return new WaitForSecondsRealtime(.5f);
            var marker=Path.Combine(folder,"heartbeat.csv");
            File.WriteAllText(marker,"wall_sec,frames,samples,managed,allocated,page\n");
            var start=Clock.StartNew();
            double next=0;
            firstMemory=GC.GetTotalMemory(false);
            measure=true;
            var end=new WaitForEndOfFrame();
            while(start.Elapsed.TotalSeconds<duration)
            {
                double t=start.Elapsed.TotalSeconds;
                if(t>=next)
                {
                    long allocated=UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                    peakAllocated=Math.Max(peakAllocated,allocated);
                    File.AppendAllText(marker,FormattableString.Invariant($"{t:F3},{samples.Count},{processing.Count},{GC.GetTotalMemory(false)},{allocated},{h.State}\n"));
                    next+=duration>60?30:5;
                }
                if(h.State==GloveHud.Page.Paused){pausedTimes++;Click("Pause");}
                if(h.State!=GloveHud.Page.Live)throw new Exception("Unexpected state "+h.State);
                // Repeated short contacts, held below one second, keep one unbroken file.
                bool close=(t%3)<.88;
                if(h.Pressing!=close)Down("Hold",close);
                yield return end;
                if(lastProcess>0)
                {
                    submit.Add((Clock.GetTimestamp()-lastProcess)*1000.0/Clock.Frequency);
                    lastProcess=0;
                }
                yield return null;
            }
            start.Stop();measure=false;
            double actual=start.Elapsed.TotalSeconds;
            if(h.Pressing)Down("Hold",false);
            submittedSamples=h.SavedRows;
            long managed=GC.GetTotalMemory(false);
            var final=Clock.StartNew();Click("End");
            double blockingMs=final.Elapsed.TotalMilliseconds;
            while(h.Checking && final.Elapsed.TotalSeconds<120)yield return null;
            final.Stop();
            Expect(h.State==GloveHud.Page.Result && h.Audited && h.Count==0,"stress finalized");
            long bytes=Directory.GetFiles(h.Folder).Sum(q=>new FileInfo(q).Length);
            int rows=File.ReadLines(Path.Combine(h.Folder,"samples.csv")).Count()-1;
            string Stats(string label,IEnumerable<double> items)
            {
                var a=items.OrderBy(x=>x).ToArray();
                double P(double x)=>a[Math.Max(0,(int)Math.Ceiling(a.Length*x)-1)];
                return FormattableString.Invariant($"{label},{a.Length},{P(.5):F4},{P(.95):F4},{P(.99):F4},{a.Last():F4}\n");
            }
            var summary="metric_ms,n,p50,p95,p99,max\n"+Stats("frame",samples.Select(x=>(double)x))+
                Stats("sample_to_processed",processing)+Stats("processed_to_end_of_frame",submit)+Stats("postprocess_incl_write",writes);
            File.WriteAllText(Path.Combine(folder,"timings.csv"),summary);
            string run=FormattableString.Invariant($"wall_s={actual:F3} size={Screen.width}x{Screen.height} diagnostics={diagnostics} target={duration} vSync={QualitySettings.vSyncCount} frames={samples.Count} issued={processing.Count} submitted={submittedSamples} persisted={rows} lost={submittedSamples-rows} peakPending={depth} managedStart={firstMemory} peakManaged={peak} managedEnd={managed} peakAllocated={peakAllocated} bytes={bytes} pause={pausedTimes} sealBlocking_ms={blockingMs:F2} sealAndVerify_ms={final.Elapsed.TotalMilliseconds:F2} verified={h.Audited} host={SystemInfo.operatingSystem} gpu={SystemInfo.graphicsDeviceName} cpu={SystemInfo.processorType} unity={Application.unityVersion}");
            File.WriteAllText(Path.Combine(folder,"benchmark.txt"),run);
            Debug.Log("PERF "+run);
            Application.Quit(failed?2:0);
        }
    }
}
