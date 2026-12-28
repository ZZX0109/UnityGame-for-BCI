using System;
using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp
{
    // Evidence is sampled at fixed ticks. All distances in metres in this classifier.
    public struct TransferObservation
    {
        public int id,owner,mask;
        // Optional, signed, post-solve skin distance. Missing samples are not zero.
        public float? skinGapM;
        public float bottom, displacement, nearEdge, farEdge, speed, tilt;
        public bool surfaceMoving;
        public bool commanded, aligned, contact, overGoal, fromSource, inCorridor;
    }

    public sealed partial class AssessmentTrial
    {
        public const float LiftM=.025f, DividerM=.055f, TravelM=.065f, StableS=.12f;
        readonly HashSet<int> counted=new HashSet<int>();
        readonly HashSet<int> rejected=new HashSet<int>();
        int heldId, settlingId;
        bool stable,lifted,moved,crossed,wasClosing,blocked;
        double supportSince=-1,quietSince=-1,releaseTime;
        public bool IsCounted(int id)=>counted.Contains(id);

        public void Reject(double time,string reason,int id)
        {
            if(Done) return;
            if(rejected.Add(id)) Event(time,reason,"",id,"Invalid");
            if(Task!=FunctionTask.Blocks) End(time,reason,false);
            if(id==heldId||id==settlingId) ResetGrip();
        }
        void ResetGrip()
        {
            heldId=settlingId=0;
            stable=lifted=moved=crossed=blocked=above=false;
            quietSince=supportSince=-1;
        }
        public void CloseInput(double time,bool close,bool any)
        {
            if(!close&&wasClosing&&!any&&heldId==0&&settlingId==0&&!hadOwner)
                Event(time,"EmptyGrip");
            if(!close) hadOwner=false;
            hadOwner|=any;
            wasClosing=close;
        }
        bool hadOwner;
        bool cylinderAcquired;
        float? minimumGap;
        int nearestMask,nearestStep,nearestObject;
        public float? MissedCylinderGapM=>Task==FunctionTask.Cylinder && !cylinderAcquired ? minimumGap : null;
        void RecordCylinderMiss(double time)
        {
            if(MissedCylinderGapM is float gap)
                Event(time,"CylinderApproach",FormattableString.Invariant(
                    $"minSkinMm={1000*gap:F3};maskAtMin={nearestMask};stepAtMin={nearestStep}"),nearestObject,"Observed");
        }
        public void Transfer(double time,TransferObservation s)
        {
            if(!Cued||Done||Lost||s.id<=0||counted.Contains(s.id)) return;
            // Missing geometry cannot prove movement, divider clearance or a quiet return.
            if(!float.IsFinite(s.bottom) || !float.IsFinite(s.speed) || s.speed<0 ||
               !float.IsFinite(s.tilt) || !float.IsFinite(s.displacement) ||
               !float.IsFinite(s.nearEdge) || !float.IsFinite(s.farEdge))
            {
                Reject(time,"InvalidMotion",s.id);
                return;
            }
            if(Task==FunctionTask.Cylinder){
                cylinderAcquired|=s.owner==Hand;
                if(s.commanded && s.owner<0 && s.skinGapM is float gap && float.IsFinite(gap)
                    && (!minimumGap.HasValue || gap<minimumGap.Value)){
                    minimumGap=gap;
                    nearestMask=s.mask;
                    nearestStep=Step;
                    nearestObject=s.id;
                }
            }
            bool box=Task==FunctionTask.Blocks;
            if(s.owner<0 && rejected.Remove(s.id)) return;
            if(rejected.Contains(s.id)) return;
            if(s.owner>=0 && s.owner!=Hand){Reject(time,"WrongHand",s.id);return;}
            if(s.owner>=0 && !s.aligned){Reject(time,"WrongObject",s.id);return;}
            if(s.id==settlingId)
            {
                if(s.owner>=0||!s.overGoal||s.bottom<-.003f||s.tilt>20&&!box||time-releaseTime>2)
                { Reject(time,"Drop",s.id); return; }
                if(s.surfaceMoving||s.speed>.035f||s.bottom>.004f){quietSince=-1;return;}
                if(quietSince<0) quietSince=time;
                if(time-quietSince>=.18)
                {
                    counted.Add(s.id); ValidCount++;
                    Event(time,"Placed","",s.id);
                    ResetGrip();
                    if(!box) End(time,"Placed",true);
                }
                return;
            }
            if(s.owner<0 && s.id!=heldId)
            {
                if(s.contact) Once(time,"Contact","",s.id);
                return;
            }
            if(heldId==0)
            {
                if(!s.fromSource){Reject(time,"WrongOrigin",s.id);return;}
                if(settlingId!=0){Reject(time,"PrematureGrip",s.id);return;}
                heldId=s.id; Event(time,"Acquired","",s.id);
            }
            if(s.id!=heldId){Reject(time,"MultiGrip",s.id);return;}
            if(s.owner<0)
            {
                if(s.commanded || blocked || !stable || !lifted || !moved || !s.overGoal ||
                    (box && !crossed) || (!box&&(s.bottom>.022f || s.tilt>20)))
                { Reject(time,s.commanded?"Slip":"Drop",s.id);return; }
                Event(time,"Release","Active",s.id);
                heldId=0;settlingId=s.id;releaseTime=time;
                return;
            }
            if(!s.contact || (s.mask & (s.mask-1) & 31)==0)
            {
                supportSince=-1;
                if(stable && s.commanded) blocked=true;
                return;
            }
            if(blocked){Reject(time,"SupportLost",s.id);return;}
            if(supportSince<0) supportSince=time;
            if(!stable && time-supportSince>=StableS)
            {
                stable=true; Event(time,"Hold","TwoOrMore",s.id);
            }
            if(!stable) return;
            if(!lifted && s.bottom>=LiftM){lifted=true;Event(time,"Lift","",s.id);}
            if(box&&!crossed)
            {
                if(s.farEdge>=-.004f && s.nearEdge<=.004f)
                {
                    if(!s.inCorridor||s.bottom<DividerM) {Reject(time,"Divider",s.id);return;}
                    above=true;
                }
                if(s.nearEdge>.004f) {if(!above){Reject(time,"Bypass",s.id);return;} crossed=true;}
            }
            if(lifted&&!moved&&s.displacement>=TravelM&&(!box||crossed))
            {
                moved=true;Event(time,"Move","",s.id);
            }
            if(moved&&s.overGoal&&(!box?s.bottom<=.022f:true)) Once(time,"InTarget","",s.id);
        }
        bool above;
    }
}
