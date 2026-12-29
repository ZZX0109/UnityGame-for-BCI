using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Neuralife.Integration
{
    // Work only on copies. No trial in this class can issue a real device command.
    public sealed class BStudy
    {
        public static readonly string[] Examples={"正常","动作停滞","提前张手","断流","失追","错侧"};
        public static readonly string[] Methods={"无助力","原计时","进展按需"};
        public readonly List<BCup.Tick>[] paths=new[]{new List<BCup.Tick>(),new List<BCup.Tick>(),new List<BCup.Tick>()};
        public readonly Stats[] measures=new Stats[3];
        public readonly string Sample,Hash,FitHash,Session;
        public readonly int Dwell,FirstDifference;
        public readonly float Strength;
        public readonly BFit Profile;
        public readonly byte[] Input;
        public const int StallFrom=2170,StallTo=2480,FaultFrame=234;
        public sealed class Stats
        {
            public int enter=-1,exit=-1,totalMs,losses,limitMs,interventionMs;
            public float peakMm,peakChannel;
            public string outcome;
            public bool complete;
            public Stats(List<BCup.Tick> trace)
            {
                bool previous=false;
                foreach(var t in trace)
                {
                    bool on=t.aid.sqrMagnitude>1e-16f||Array.Exists(t.assist,a=>Mathf.Abs(a)>1e-8f);
                    if(enter<0&&on)enter=t.ms/10;
                    if(exit<0&&previous&&!on)exit=t.ms/10;
                    if(on)totalMs+=10;
                    if(t.reason=="recovery_limit")limitMs+=10;
                    if(on||t.reason=="recovery_limit")interventionMs+=10;
                    if(t.lost!=0)losses++;
                    if(t.request.Length==20)
                    {
                        peakMm=Mathf.Max(peakMm,1000*Vector3.Distance(t.hand,t.goal));
                        for(int j=0;j<20;j++)peakChannel=Mathf.Max(peakChannel,Mathf.Abs(t.q[j]-t.request[j]));
                    }
                    previous=on;
                }
                var end=trace.Last();complete=end.complete;
                outcome=complete?"complete":!string.IsNullOrEmpty(end.fault)?end.fault:"unfinished_stage_"+end.phase;
            }
        }

        public static BStudy Example(int index,int dwell=60,float strength=.55f,int sampleMs=25)
        {
            if(index<0||index>=Examples.Length)throw new ArgumentOutOfRangeException(nameof(index));
            return new BStudy(BWearSample.Capture(index==2,sampleMs),new BFit{subject="B.demo.M"},strength,index,dwell);
        }
        public static BStudy FromVerified(BCup.Comparison original,byte[] raw,int dwell)
        {
            var verified=BCup.ReadVerified(original,raw);
            return new BStudy(raw,verified.fit,verified.strength,-1,dwell);
        }
        BStudy(byte[] raw,BFit m,float strength,int sample,int dwell)
        {
            Input=(byte[])raw.Clone();
            Hash=BCup.Digest(Input);Strength=strength;Dwell=dwell;
            string fitJson=JsonUtility.ToJson(m);
            Profile=JsonUtility.FromJson<BFit>(fitJson);
            FitHash=BCup.Digest(Encoding.UTF8.GetBytes(fitJson));
            var doc=JsonUtility.FromJson<DualPanel.Snapshot>(Encoding.UTF8.GetString(Input));
            Sample=sample<0?"本机已核对记录":"合成 · "+Examples[sample];Session=doc.session;
            var rows=doc.recorded;
            for(int k=0;k<paths.Length;k++)
            {
                var solver=BCup.Study(Profile,strength,k,dwell);
                var path=paths[k];int i=0;
                for(int t=0;t<=rows.Last().ms;t+=10)
                {
                    while(i+1<rows.Count&&rows[i+1].ms<=t)i++;
                    bool loss=sample==3&&t>=FaultFrame*10-250;
                    // Stop receiving new frames. Last valid sample at 2075 ms expires at 2330 ms.
                    var input=loss?rows.Last(r=>r.ms<FaultFrame*10-250):rows[i];
                    if(sample==5&&t==FaultFrame*10)
                    {
                        input=JsonUtility.FromJson<DualPanel.InputRow>(JsonUtility.ToJson(input));
                        input.side=1-input.side;
                    }
                    var tick=solver.ReplayStep(input,t,sample==1&&t>=StallFrom&&t<StallTo,
                        !(sample==4&&t==FaultFrame*10));
                    path.Add(tick);
                    if(tick.fault!="")break;
                }
                measures[k]=new Stats(path);
            }
            FirstDifference=First(paths[0],paths[2]);
        }
        public static int First(List<BCup.Tick> a,List<BCup.Tick> b)
        {
            int n=Math.Min(a.Count,b.Count);
            for(int i=0;i<n;i++)
                if(a[i].hand!=b[i].hand||!a[i].q.SequenceEqual(b[i].q)||a[i].phase!=b[i].phase||
                   a[i].pads!=b[i].pads||a[i].fault!=b[i].fault)return i;
            return a.Count==b.Count?-1:n;
        }
        public BCup.Comparison View(int policy)
        {
            if(policy<1||policy>2)throw new ArgumentOutOfRangeException(nameof(policy));
            var baseline=paths[0];var candidate=paths[policy];
            int failed=baseline.Concat(candidate).Where(t=>t.fault!="").Select(t=>t.ms).DefaultIfEmpty(-1).Min();
            int f=First(baseline,candidate);
            return new BCup.Comparison{schema="B-study/1",sourceSession=Session,sha256=Hash,fit=Profile,
                strength=Strength,revision=Sample,policies="无助力 / "+Methods[policy],
                none=baseline,need=candidate,first=f<0?-1:f*10,failure=failed};
        }
    }
}
