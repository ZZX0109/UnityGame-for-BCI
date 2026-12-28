using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Neuralife.VirtualHand.RehabGlove
{
    public partial class PracticeReview
    {
        static PointerEventData Pointer(GameObject target)
        {
            Canvas.ForceUpdateCanvases();
            var rt=(RectTransform)target.transform;
            var e=new PointerEventData(EventSystem.current){ pointerId=193,
                position=RectTransformUtility.WorldToScreenPoint(null,rt.TransformPoint(rt.rect.center)) };
            var hits=new List<RaycastResult>();
            EventSystem.current.RaycastAll(e,hits);
            if(hits.Count==0 || !hits[0].gameObject.transform.IsChildOf(rt))
                throw new Exception("Covered "+target.name+" by "+(hits.Count>0?hits[0].gameObject.name:"nothing"));
            return e;
        }
        void Down(string name,bool on,bool leave=false)
        {
            var o=GameObject.Find(name);
            var e=Pointer(o);
            if(leave)ExecuteEvents.Execute(o,e,ExecuteEvents.pointerExitHandler);
            else if(on)ExecuteEvents.Execute(o,e,ExecuteEvents.pointerDownHandler);
            else ExecuteEvents.Execute(o,e,ExecuteEvents.pointerUpHandler);
        }
        IEnumerator BothViews(string id)
        {
            yield return Shot(id+"-front",.001f);
            Click("View");
            yield return Shot(id+"-side",.001f);
            Click("View");Click("View");
        }
        void Expect(bool condition,string note)
        {
            Debug.Log($"CHECK {note} {condition} {h.State} {h.Current} {h.Count} {h.Message}");
            if(!condition)failed=true;
        }
        IEnumerator Survey(bool left,bool pinch)
        {
            bool check=Array.IndexOf(Environment.GetCommandLineArgs(),"-wearCheck")>=0;
            if(check)Click("Model");
            if(left)Click("Side");
            Click(pinch?"Task2":"Task0");Click("Contact");
            yield return Shot("setup");
            Click("Start");yield return new WaitForSecondsRealtime(.4f);
            yield return BothViews("01-open");
            Down("Thumb",true);
            yield return new WaitForSecondsRealtime(.56f);
            yield return BothViews("02-thumb");
            Expect(h.Count==0 && !h.Scoring.Support.Stable && h.Stage.PeakMm==0,"thumb no grasp");
            Down("Thumb",false,true);
            yield return new WaitForSecondsRealtime(.6f);
            Expect(h.Scoring.Support.Clear,"pointer exit");
            Down("Hold",true);yield return new WaitForSecondsRealtime(.19f);
            yield return BothViews("03-approach");
            yield return new WaitForSecondsRealtime(.47f);
            yield return BothViews("04-support");
            if(check){
                int mask=h.Scoring.Support.Mask;
                Click("Model");yield return Shot("diagnostic");
                Expect(h.Model==GloveView.Diagnostic&&mask!=0&&h.Scoring.Support.Mask==mask,"wearable support");
            }
            Click("Pause");yield return Shot("pause");Click("Pause");
            yield return new WaitForSecondsRealtime(.6f);
            Expect(!h.Pressing && h.Count==0 && h.Scoring.Support.Clear,"pause clears hold");
            Down("Hold",true);yield return new WaitForSecondsRealtime(.91f);
            Click("Link");
            yield return BothViews("07-lost");
            yield return new WaitForSecondsRealtime(4);
            Click("Link");
            yield return new WaitForSecondsRealtime(.65f);
            Expect(h.Count==0,"disconnect no point");
            if(check){Click("Model");Click("Model");}
            for(int i=0;i<3;i++)
            {
                if(i==1)Click("Goal");
                Down("Hold",true);
                yield return new WaitForSecondsRealtime(.98f);
                if(i==0)yield return BothViews("05-hold");
                yield return new WaitForSecondsRealtime(.85f);
                Expect(h.Current==Phase.Release && h.Stage.PeakMm>0,"held "+i);
                Down("Hold",false);
                yield return new WaitForSecondsRealtime(.65f);
                if(i==0)yield return BothViews("06-release");
                Expect(h.Count==i+1,"count "+i);
            }
            if(h.State==GloveHud.Page.Live)Click("End");
            yield return null;
            Expect(h.Audited,"sealed");
            Click("Baseline");yield return Shot("baseline-refused");
            Click("Export");yield return Shot("receipt");
            Click("Replay");yield return new WaitForSecondsRealtime(.55f);
            Click("Speed");Click("GoGap");yield return Shot("replay");
            Click("Speed");
            yield return new WaitForSecondsRealtime(19);
            Expect(h.ReplayDone&&h.Count==3&&h.Message.Contains("虚拟接触已复核"),"full contact replay");
            Click("Back");
        }
    }
}
