using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Hands;
using Neuralife.VirtualHand.TrackedTasks;

namespace Neuralife.VirtualHand
{
    // A passive world-space display. Navigation freezes only the text history.
    // No colliders, event handlers, XR commands or time-scale writes.
    internal sealed class GripReadout : IDisposable
    {
        readonly GameObject panel;
        readonly Text text;
        readonly string[] history=new string[120];
        int head,count,back;
        TrackedDesk observed;
        int attempt=-1;
        bool frozen;
        int initialAlert=-1;
        readonly StringBuilder buffer=new StringBuilder(850);

        internal GripReadout(Font font)
        {
            panel=new GameObject("W02 read-only telemetry",typeof(RectTransform),typeof(Canvas),typeof(Image));
            var canvas=panel.GetComponent<Canvas>();
            canvas.renderMode=RenderMode.WorldSpace;
            canvas.sortingOrder=5;
            var rect=(RectTransform)panel.transform;
            rect.sizeDelta=new Vector2(1920,460);
            rect.localScale=Vector3.one*.00034f;
            var background=panel.GetComponent<Image>();
            background.raycastTarget=false;
            background.color=new Color(.012f,.04f,.07f,.95f);
            text=new GameObject("Measurements",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
            text.rectTransform.SetParent(rect,false);
            text.rectTransform.sizeDelta=rect.sizeDelta-new Vector2(48,12);
            text.font=font;
            text.fontSize=34;
            text.color=new Color(.82f,.97f,1);
            text.supportRichText=false;
            text.alignment=TextAnchor.MiddleLeft;
            text.raycastTarget=false;
            text.resizeTextForBestFit=true;
            text.resizeTextMinSize=22;
            text.resizeTextMaxSize=34;
        }

        internal void Keys(bool screenshot)
        {
            if(Input.GetKeyDown(KeyCode.F10) && count>0) { frozen=!frozen; back=0; }
            if(frozen)
            {
                if(Input.GetKeyDown(KeyCode.LeftBracket)) back=Math.Min(count-1,back+1);
                if(Input.GetKeyDown(KeyCode.RightBracket)) back=Math.Max(0,back-1);
            }
            if(screenshot && Input.GetKeyDown(KeyCode.F12))
            {
                string name="w02-"+DateTime.UtcNow.Ticks+".png";
                ScreenCapture.CaptureScreenshot(Application.isMobilePlatform ? name :
                    Path.Combine(Application.persistentDataPath,name));
            }
        }

        static string Vector(Vector3 v)=>$"({v.x:F1},{v.y:F1},{v.z:F1})";

        void Hand(string side,BareHandJointFrame sample,double now)
        {
            double age=(now-sample.UpdatedAt)*1000;
            int missing=0;
            for(int i=0;i<BareHandJointFrame.JointCount;i++)
                if(!sample.TryGetJoint(XRHandJointIDUtility.FromIndex(i),out _)) missing|=1<<i;
            if(initialAlert<0 && (missing!=0 || !(age>=0 && age<150))) initialAlert=Time.frameCount;
            buffer.Append(side).Append("  seq ").Append(sample.Sequence)
                  .Append("   age ").Append(sample.IsTracked?age.ToString("F1"):"--")
                  .Append(" ms   missing 0x").Append(missing.ToString("X7"));
            if(sample.TryGetJoint(XRHandJointID.Wrist,out var wrist))
                buffer.Append("  wrist Z ").Append(Vector(wrist.forward));
            if(sample.TryGetJoint(XRHandJointID.Palm,out var palm))
                buffer.Append("  palm Y ").Append(Vector(palm.up));
            buffer.AppendLine();
        }

        static string Digits(int mask)
        {
            if(mask==0) return "--";
            string s="";
            for(int i=0;i<5;i++) if((mask&(1<<i))!=0) s+="TIMRL"[i];
            return s;
        }

        static string Pair(TrackedDesk.Contact c,int h)
        {
            int mask=c.nearestPair[h];
            if(mask==0) return "--";
            string values="";
            for(int i=0;i<5;i++) if((mask&(1<<i))!=0)
                values+=(values.Length==0?"":"/")+c.digitMm[h][i].ToString("F1");
            return $"{Digits(mask)} {values} mm dot {c.bestDot[h]:F2}";
        }

        internal static string Summary(TrackedDesk.Contact c,double now)
        {
            var item=c.item;
            string owner=item.Held ? ((int)item.Holder.Value==0?"L":"R") : "--";
            string release=c.LastReleaseStep>=0 ? $"{c.LastReleaseStep} {c.LastRelease}" : "--";
            return $"#{item.Id} {c.Phase}   owner {owner}   support {Digits(item.SupportMask)}   weak {c.WeakMilliseconds(now):F0} ms   drift {c.DriftMm:F1} mm   last up {release}\n"+
                $"     L {Pair(c,0)}   R {Pair(c,1)}   confirmed pairs {c.PairBits(0):X}/{c.PairBits(1):X}";
        }

        static string Cross(CrossPalmDisplay.Report r)=>r?.status=="paired" ?
            $"{r.depthBeforeMm:F1} > {r.depthAfterMm:F1} mm  shift {r.displacementMm:F1} mm" : r?.status ?? "off";

        internal void Draw(TrackedDesk desk, Transform table, BareHandFreedomLab lab)
        {
            if(observed!=desk || attempt!=desk.Attempt)
            {
                observed=desk; attempt=desk.Attempt;
                count=head=back=0;
                frozen=false;
                initialAlert=-1;
                panel.transform.SetPositionAndRotation(table.position+table.rotation*new Vector3(0,.50f,.25f),table.rotation);
            }
            if(!frozen)
            {
                double now=Time.realtimeSinceStartupAsDouble;
                buffer.Clear();
                buffer.AppendLine($"W02    frame {Time.frameCount}    physics {desk.ObservedStep}    trial {desk.Attempt}    XR {lab.source.DynamicSequence}    {(desk.ScorePaused?"SCORE PAUSED":"LIVE")}");
                Hand("L",lab.source.Left,now);
                Hand("R",lab.source.Right,now);
                buffer.AppendLine($"Palm depth   L {Cross(lab.dualArms.CrossReport(true))}    R {Cross(lab.dualArms.CrossReport(false))}");
                foreach(var contact in desk.Objects) buffer.AppendLine(Summary(contact,now));
                buffer.Append("First missing / age frame ").Append(initialAlert<0?"--":initialAlert.ToString());
                history[head]=buffer.ToString();
                head=(head+1)%history.Length;
                count=Math.Min(history.Length,count+1);
            }
            var frame=history[(head-1-back+history.Length)%history.Length];
            text.text=frozen ? $"READOUT FROZEN   -{back} frames   [ / ]    F10 live   (task continues)\n"+frame : frame;
        }

        public void Dispose()
        {
            if(!panel) return;
            panel.SetActive(false);
            if(Application.isPlaying) UnityEngine.Object.Destroy(panel);
            else UnityEngine.Object.DestroyImmediate(panel);
        }
    }
}
