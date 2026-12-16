using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;

namespace Neuralife.VirtualHand.RehabGlove
{
    public sealed partial class GloveHud
    {
        GameObject offline;
        Text sourceName,quality,reading;
        Button subject,startOffline;
        Image seek;
        ObservationImport observations;
        EegRecording predictions;
        int importChoice;
        double origin,duration,cursorS;
        bool running;
        void BuildImports()
        {
            subject=ActionButton(menu.transform,"Participant","",356,551,156,43,()=>{
                info.subject=info.subject=="DEMO01"?"DEMO02":info.subject=="DEMO02"?"DEMO03":"DEMO01";
                baselineFolder=null;ResetPage();
            });
            ActionButton(menu.transform,"Imports","离线观测",521,551,138,43,()=>{CancelFit();importChoice=0;OpenFile();});
            offline=Group("ReadOnly");
            var p=offline.transform;
            Panel(p,0,0,1280,720,new Color(.04f,.09f,.2f,.55f)).raycastTarget=true;
            Panel(p,180,101,920,508,Color.white);
            Label(p,"离线观测    /    只读预览",220,133,470,48,27,Ink);
            Label(p,"独立时间轴    ·    不驱动设备    ·    不计分",675,132,386,48,16,Blue);
            sourceName=Label(p,"",220,190,830,53,19,Blue);
            quality=Label(p,"",220,246,830,68,18,Ink);
            Panel(p,220,332,840,99,Pale);
            reading=Label(p,"",242,337,791,85,20,Ink,true);
            Panel(p,220,463,840,8,Pale);seek=Panel(p,220,463,840,8,Blue);
            startOffline=ActionButton(p,"Observe","播放",220,502,183,50,()=>{if(cursorS>=duration)cursorS=0;running=!running;},true);
            ActionButton(p,"NextFile","下一份文件",422,502,215,50,()=>{importChoice++;OpenFile();});
            ActionButton(p,"ImportPath","打开导入目录",656,502,212,50,()=>Application.OpenURL(new Uri(Path.GetFullPath(Imports)).AbsoluteUri));
            ActionButton(p,"ReturnMenu","返回",887,502,173,50,()=>offline.SetActive(false));
            Label(p,"将单一来源的 CSV 观测或 eeg-hand/1 预测 .jsonl 放入导入目录，再点击「下一份文件」。",220,561,830,33,15,Ink);
            offline.SetActive(false);
        }
        string Imports=>Path.Combine(Root,"Imports");
        void OpenFile()
        {
            offline.SetActive(true);
            observations=null;predictions=null;startOffline.interactable=false;
            quality.text=sourceName.text=reading.text="";
            seek.rectTransform.sizeDelta=new Vector2(0,8);
            cursorS=0;running=false;
            try
            {
                Directory.CreateDirectory(Imports);
                string bundled=Application.isEditor?"evidence/GLM-GLOVE-REHAB/SecondPass/Imports":Path.Combine(Application.dataPath,"..","Imports");
                var paths=Directory.GetFiles(Imports).OrderBy(x=>x,StringComparer.Ordinal).Concat(
                    Directory.Exists(bundled)?Directory.GetFiles(bundled).OrderBy(x=>x,StringComparer.Ordinal).ToArray():Array.Empty<string>())
                    .Where(x=>x.EndsWith(".csv")||x.EndsWith(".jsonl")).ToArray();
                if(paths.Length==0){quality.text="目录中暂无可识别文件";return;}
                int i=importChoice%paths.Length;
                string path=paths[i];
                sourceName.text=$"{i+1} / {paths.Length}      "+Path.GetFileName(path);
                sourceName.supportRichText=false;
                if(new FileInfo(path).Length>16000000)throw new IOException();
                if(path.EndsWith(".csv"))
                {
                    using var file=File.OpenText(path);
                    observations=ObservationImport.Read(file);
                    quality.text=observations.Report;
                    origin=observations.Points[0].time/1e6;
                    duration=(observations.Points.Last().time-observations.Points[0].time)/1e6;
                }
                else
                {
                    predictions=PredictionPreview.Load(path);
                    quality.supportRichText=false;reading.supportRichText=false;
                    quality.text=$"EEG 预测    {predictions.Dataset} / {predictions.Subject} / {predictions.Session} / {predictions.Run}    右手\n{predictions.Decisions.Count} 段   ·   {predictions.Mode}    无同步观测，无法比较";
                    origin=predictions.Decisions[0].Time;
                    duration=predictions.Decisions.Last().End-origin;
                }
                startOffline.interactable=true;
            }
            catch(Exception e)
            {
                quality.text="文件未接入    ·    "+(e is InvalidDataException?e.Message:"请检查格式、顺序、权限和大小（上限 16 MB）");
                observations=null;predictions=null;
            }
        }
        void InspectFile()
        {
            if(Input.GetKeyDown(KeyCode.Escape)){offline.SetActive(false);return;}
            if(!startOffline.interactable)return;
            double factor=duration<1?.02:1;
            if(running)cursorS=Math.Min(duration,cursorS+Time.unscaledDeltaTime*factor);
            if(cursorS>=duration)running=false;
            Set(startOffline,running?"暂停":cursorS>=duration?"从头播放":"播放");
            seek.rectTransform.sizeDelta=new Vector2(duration==0?840:(float)(840*cursorS/duration),8);
            double time=cursorS+origin;
            string label;
            if(observations!=null)
            {
                var sample=observations.Points[Math.Max(0,observations.At((long)Math.Round(time*1e6)))];
                label=time-sample.time/1e6>.3?"间断  ·  无当前观测":$"#{sample.seq}     {sample.Display}"+(sample.discontinuity?"    /    新片段":"");
            }
            else
            {
                var item=PredictionPreview.At(predictions,time);
                label=item==null?"无当前预测":item.TrialId+"    "+item.Action+"    "+(item.Grip>=0?item.Grip.ToString("P0"):item.Fingers!=null?
                    string.Join("   ",item.Fingers.Select(v=>v.ToString("P0"))):"置信度 "+item.Score.ToString("P0"));
            }
            reading.text=$"{time:F3} 秒    /    {factor:F2}x\n"+label;
        }
    }
}
