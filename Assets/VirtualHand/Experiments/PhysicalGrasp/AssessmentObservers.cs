using System;
using System.Collections;
using System.Collections.Generic;
using Neuralife.EyeTracking;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Geometry;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    public sealed partial class FunctionalAssessment
    {
        PhysicalGraspGaze gaze;
        bool restoreMonitor,previewMouse;
        string gazeStatus;
        readonly List<(Renderer renderer,MaterialPropertyBlock previous)> tinted=new List<(Renderer,MaterialPropertyBlock)>();
        BilateralProp highlighted;
        bool previouslyBlocked,previouslySupported,tilted;
        int pending=-1;
        readonly float[] pre=new float[2];
        readonly int[] masks=new int[2];
        readonly bool[] acquired=new bool[2];
        int lastOwner;
        void InitObservers()
        {
            pending=lastOwner=-1;
            previouslyBlocked=previouslySupported=tilted=acquired[0]=acquired[1]=false;
            gaze=GetComponent<PhysicalGraspGaze>();
            restoreMonitor=gaze && gaze.enabled;
            if(restoreMonitor) gaze.enabled=false; // suppress independent F8 highlighting in the baseline
            gazeStatus="眼动未接入 · 可手动完成";
            if(Trial.Task==FunctionTask.Cylinder) StartCoroutine(AfterSolve());
        }
        void ClearHighlight()
        {
            foreach(var entry in tinted)
                if(entry.renderer) entry.renderer.SetPropertyBlock(entry.previous);
            tinted.Clear();highlighted=null;
        }
        void Highlight(BilateralProp prop)
        {
            if(prop==highlighted) return;
            ClearHighlight();
            if(prop==null||Trial.Lane!=TestLane.Highlight) return;
            highlighted=prop;
            Trial.MarkHighlight(Now,prop.Id);
            var overlay=new MaterialPropertyBlock();
            foreach(var r in prop.Root.GetComponentsInChildren<MeshRenderer>())
            {
                var original=new MaterialPropertyBlock();
                r.GetPropertyBlock(original);tinted.Add((r,original));
                r.GetPropertyBlock(overlay);overlay.SetColor("_Color",new Color(.18f,1f,.48f));
                r.SetPropertyBlock(overlay);
            }
        }
        void LateUpdate()
        {
            if(!Running||!Trial.Cued||!gaze||!gaze.sensor||!gaze.sensor.view||Trial.Lost)
            { ClearHighlight();return; }
            var sensor=gaze.sensor;
            if(!previewMouse&&sensor.source!=GazeSource.OpenXREye)
            { ClearHighlight();return; }
            var f=previewMouse
                ? new GazeFrame(Now,GazeSource.SimulatedMouse,sensor.view.ScreenPointToRay(Input.mousePosition),
                    default,Input.mousePresent&&sensor.view.pixelRect.Contains(Input.mousePosition),false,"preview")
                : sensor.Sample();
            ObserveRay(f);
        }
        public void PreviewRay(Ray ray)
        {
            if(!Running || Trial.GazeSource=="OpenXREye") return;
            ObserveRay(new GazeFrame(Now,GazeSource.SimulatedMouse,ray,default,true,false,"preview"));
        }
        void ObserveRay(GazeFrame frame)
        {
            if(!Running||!Trial.Cued) return;
            if(!frame.Valid||frame.Source==GazeSource.HeadDirection||Trial.Lost)
            {
                gazeStatus="眼动不可用 · 本次可手动完成";ClearHighlight();return;
            }
            string source=frame.Source.ToString();
            if(Trial.GazeSource!="Missing" && Trial.GazeSource!=source)
            {ClearHighlight(); Trial.End(Now,"SourceChanged",false);return;}
            if(Trial.GazeSource=="Missing")
            {
                Trial.GazeSource=source;
                Trial.Event(Now,"GazeAvailable",source);
            }
            gazeStatus=frame.Source==GazeSource.OpenXREye?"OpenXR 眼动":"模拟视线";
            BilateralProp seen=null;
            if(Physics.Raycast(frame.Ray,out var hit,4f,~0,QueryTriggerInteraction.Ignore))
                foreach(var p in props) if(hit.rigidbody==p.Body){seen=p;break;}
            if(seen==null){ClearHighlight();return;}
            var target=Trial.Task==FunctionTask.Pour && menu.ActiveSuite.Cup.Held?props[1]:props[0];
            bool correct=Trial.Task==FunctionTask.Blocks||seen==target;
            Trial.Look(Now,correct,seen.Id,source);
            Highlight(correct?seen:null);
        }
        void ReadPour(double now)
        {
            var s=menu.ActiveSuite;
            if(s==null){Trial.End(now,"SourceChanged",false);return;}
            for(int i=0;i<2;i++)
            {
                var p=props[i];
                if(p.Held && p.Holder!=Side(i)) Trial.Once(now,"WrongHand",i.ToString(),p.Id);
                if(p.SupportMask!=0) Trial.Once(now,"Contact",i==0?"Left":"Right",p.Id);
                if(p.Held!=acquired[i])
                {
                    Trial.Event(now,p.Held?"Acquired":"Release",lab.contactDriver.ManualIntent[i]?"Requested":"Open",p.Id);
                    acquired[i]=p.Held;
                }
            }
            if(s.BothSupported!=previouslySupported)
            {
                Trial.Event(now,s.BothSupported?"Hold":"SupportLost");
                previouslySupported=s.BothSupported;
            }
            bool blocked=s.PourBlocked||!s.BothSupported&&tilted;
            if(blocked!=previouslyBlocked)
            {
                Trial.Event(now,blocked?"Blocked":"Recovered");
                previouslyBlocked=blocked;
            }
            float angle=Vector3.Angle(s.Jug.Root.transform.up,-Physics.gravity);
            if(!tilted&&angle>=BilateralTaskSuite.PourTiltThresholdDeg && s.Jug.Held)
            { tilted=true; Trial.Event(now,"Move","Tilt",s.Jug.Id); }
            if(tilted&&angle<=BilateralTaskSuite.PourReturnDeg&&s.BothSupported)
            { tilted=false;Trial.Event(now,"Upright","",s.Jug.Id); }
            Trial.Pour(now,s.MilkInCupL*1000,s.MilkSpilledL*1000,s.BothSupported,s.PourInterrupted,s.PourSuccess);
        }
        void BeforeSolve()
        {
            var p=props[0];
            pending=lab.ManualStep;
            for(int h=0;h<2;h++)
            {
                var ok=lab.contactDriver.TryGetManualGraspProximity((FingerContactHand)h,p.Id,out var c);
                pre[h]=ok?c.MinimumSkinDistanceM:float.NaN;
                masks[h]=ok?c.SupportMask:0;
            }
        }
        IEnumerator AfterSolve()
        {
            var wait=new WaitForFixedUpdate();
            while(Running)
            {
                yield return wait;
                if(!Running||pending<0||pending!=lab.ManualStep)continue;
                var p=props[0];
                int owner=Owner(p.Id);
                for(int h=0;h<2;h++)
                {
                    var sampler=lab.ManualSampler(Side(h));
                    float after=sampler.TryReadBakedSkin(out var vertices,out _)?
                        ElenaSkinContactSampler.MeasurePropClearance(lab.ManualTargets[0],vertices,Matrix4x4.identity):float.NaN;
                    string role=lastOwner==h&&owner!=h?"Outgoing":owner==h?(lastOwner==h?"Owner":"Incoming"):"Other";
                    Trial.Depth(Now,p.Id,h,role,masks[h],pre[h],after,Time.fixedDeltaTime);
                }
                lastOwner=owner; pending=-1;
            }
        }
    }
}
