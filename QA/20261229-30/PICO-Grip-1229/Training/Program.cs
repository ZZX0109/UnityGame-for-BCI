using System;
using System.Globalization;
using System.IO;
using System.Linq;
using F=XRHandSubsystem.UpdateSuccessFlags;
using U=XRHandSubsystem.UpdateType;
using Side=SeatedHandSide;
static class Program {
  static StreamWriter rows, limits;
  static int bad,total;
  static XRHand Frame(string mode="full"){
    return new XRHand{ isTracked=mode!="lost",missing=mode=="little"?XRHandJointID.LittleTip:mode=="thumb"?XRHandJointID.ThumbTip:mode=="wrist"?XRHandJointID.Wrist:XRHandJointID.Invalid };
  }
  static void Limit(string name,object actual, object expected){
    bool ok=Object.Equals(actual,expected);
    limits.WriteLine(string.Join(",",name,actual,expected,ok));
    total++;if(!ok){bad++;Console.WriteLine("FAIL "+name+" got "+actual+" expected "+expected);}
  }
  static string View(Training.Contact c)=>c.Owner<0?"none":((Side)c.Owner).ToString();
  static Training.Entry Stable(){
    var rig=new Training.Entry();
    foreach(double t in new[]{.01,.02}){
       rig.Source.Inject(Frame(),Frame(),t);
       rig.Tick(t);
    }
    if(!rig.training.objects[0].item.Held || rig.training.objects[0].Owner!=0 || rig.training.objects[1].Owner!=1)throw new Exception("Need both confirmed owners");
    return rig;
  }
  static void Case(int repeat,int h,string mode){
    var side=(Side)h;
    var src=new Adl.BareHandTrackingSource{Epoch=8};
    var adl=new Adl.DailyInput(src.Left,src.Right,false){IsRunning=true};
    var rig=Stable();
    var c=rig.training.objects[h];
    var other=rig.training.objects[1-h];
    foreach(double t0 in new[]{.01,.02}){
       src.Inject(Frame(),Frame(),t0);
       if(!adl.TryGetJoints(Side.Left,out _) || !adl.TryGetJoints(Side.Right,out _))throw new Exception("ADL startup");
    }
    bool swallowed=mode.StartsWith("covered_");
    var eventType=swallowed?mode.Substring("covered_".Length):mode;
    var l=h==0?Frame(eventType):Frame();
    var r=h==1?Frame(eventType):Frame();
    F flag=mode!="missing_flag"?F.Both:h==0?F.RightHandJoints:F.LeftHandJoints;
    var picked=h==0?rig.Source.Left:rig.Source.Right;
    var firstEpoch=adl.GetSourceEpoch(side);
    var stamp=h==0?src.Left:src.Right;
    int before=rig.probes;
    rig.Source.Inject(l,r,.03,flag);
    src.Inject(l,r,.03,flag);
    int count=picked.ValidJointCount;
    bool wrist=picked.IsTracked;
    int mask=0;
    for(int i=0;i<26;++i)if(picked.TryGetJoint(XRHandJointIDUtility.FromIndex(i),out _))mask|=1<<i;
    if(swallowed){
       rig.Source.Inject(Frame(),Frame(),.031);
       src.Inject(Frame(),Frame(),.031);
    }
    bool publish=adl.TryGetJoints(side,out var samples);
    bool otherPublished=adl.TryGetJoints((Side)(1-h),out _);
    var secondEpoch=adl.GetSourceEpoch(side);
    var otherEpoch=adl.GetSourceEpoch((Side)(1-h));
    rig.Tick(.032);
    string state=c.Phase.ToString(),events=rig.training.events[h],reason=c.ReleaseReason??"";
    int owner=c.Owner; bool gate=rig.accepted[h];
    string rightAuthority=other.Authority,actual=c.Authority;
    bool locked=c.IsBlocked(h);
    rig.Source.Inject(Frame(),Frame(),.04);rig.Tick(.04);
    src.Inject(Frame(),Frame(),.04);
    bool returnPublish=adl.TryGetJoints(side,out _);
    int after=c.Owner;
    rig.kind[h]="clear"; rig.Source.Inject(Frame(),Frame(),.05);rig.Tick(.05);
    rig.kind[h]="hold"; rig.Source.Inject(Frame(),Frame(),.06);rig.Tick(.06);int one=c.Owner;
    rig.Source.Inject(Frame(),Frame(),.07);rig.Tick(.07);int two=c.Owner;
    bool cancelled=!swallowed && mode!="full";
    bool interrupted=eventType!="missing_flag" && eventType!="full";
    int expectedCount=eventType=="lost"?0:interrupted?25:26;
    bool ok=before==4 && gate==!cancelled && count==expectedCount &&
      (owner==(cancelled?-1:h)) && (actual==(cancelled?"none":side.ToString())) &&
      (cancelled?state=="Lost" && reason=="tracking_lost" && events=="Cancel+Cancel" && locked:state=="Held" && !locked) &&
      after==(cancelled?-1:h) && one==-1 && two==h &&
      other.Owner==1-h && rightAuthority==((Side)(1-h)).ToString() && otherPublished && otherEpoch==1 &&
      publish==(!cancelled) && (!publish || samples.Length==26) && returnPublish &&
      firstEpoch==1 && secondEpoch==(interrupted?2:1) && rig.Source.Epoch==8;
    rows.WriteLine(string.Join(",",repeat,side,c.item.Id,mode,count,mask.ToString("X7"),wrist,gate,state,actual,events,reason,locked,rig.Source.Epoch,rightAuthority,after,one,two,publish,firstEpoch,secondEpoch,otherEpoch,returnPublish,ok));
    if(!ok){bad++;Console.WriteLine("FAIL "+mode+" "+side+" "+state+" "+events+" "+reason+" owner="+owner+" after="+after+" one="+one+" two="+two);}
    total++;
  }
  static void NegativeControls(){
    Limit("joint_count",Training.BareHandJointFrame.JointCount,26);
    var g=new Training.Admission.Gate();
    Limit("gate_accept",g.Accept(4,2,true,.08f,.04f),true);
    Limit("gate_same_observation",g.Accept(4,2,true,.08f,.04f),false);
    Limit("gate_stale_epoch",g.Accept(3,4,true,.08f,.04f),false);
    Limit("gate_new_epoch",g.Accept(5,1,true,.08f,.04f),true);
    var rig=Stable();var c=rig.training.objects[0];
    int probes=rig.probes;
    rig.Tick(.025);
    Limit("fixed_repeat_no_probe",rig.probes,probes);
    Limit("fixed_repeat_no_new_sample",rig.training.isFresh,false);
    rig.Source.Inject(Frame("lost"),Frame(),.028,F.Both,U.BeforeRender);rig.Tick(.028);
    Limit("render_no_probe",rig.probes,probes);
    Limit("render_ignored",c.Authority,"Left");
    double at=rig.Source.DynamicAt;
    rig.Tick(at+.044999); Limit("at_44_999ms_stale",rig.training.isStale,false);
    rig.Tick(at+.045); Limit("at_45ms_stale",rig.training.isStale,true);
    Limit("at_45ms_owner_idle",c.Authority,"Left");
    Limit("at_149_99ms_timely",Training.Admission.Timely(rig.Source.Left,at+.14999),true);
    Limit("at_151ms_timely",Training.Admission.Timely(rig.Source.Left,at+.151),false);
    rig.Tick(at+.151);Limit("stalled_owner_151ms",c.Authority,"none");
    rig=Stable();c=rig.training.objects[0];
    rig.Source.Epoch++;rig.Source.Inject(Frame(),Frame(),.03);rig.Tick(.03);
    Limit("source_epoch_invalidates_left",c.Authority,"none");
    Limit("source_epoch_invalidates_right",rig.training.objects[1].Authority,"none");
    foreach(int ms in new[]{0,30,50,64,65,66}){
      rig=Stable();c=rig.training.objects[0];rig.kind[0]="weak";
      double start=.03125;
      rig.Source.Inject(Frame(),Frame(),start);rig.Tick(start);
      Limit("weak_support_"+ms+"ms_first",c.Phase.ToString(),"Recovering");
      Limit("weak_support_"+ms+"ms_zero_mask",c.item.SupportMask,0);
      double now=start+ms/1000d;
      rig.Tick(now);
      Limit("weak_stall_"+ms+"ms_owner",c.Authority,ms<65?"Left":"none");
      Limit("weak_stall_"+ms+"ms_phase",c.Phase.ToString(),ms<65?"Recovering":"Slipped");
      if(ms>=65)Limit("weak_stall_"+ms+"ms_reason",c.ReleaseReason,"support_timeout");
    }
    foreach(var mode in new[]{"open","separate","weak","lost","recover"}){
       rig=Stable();c=rig.training.objects[0];rig.kind[0]="weak";
       rig.Source.Inject(Frame(),Frame(),.03);rig.Tick(.03);
       rig.kind[0]=mode=="recover"?"hold":mode;
       rig.Source.Inject(Frame(mode=="lost"?"lost":"full"),Frame(),.04);rig.Tick(.04);
       Limit(mode+"_during_recovery_owner",c.Authority,mode=="weak" || mode=="recover"?"Left":"none");
       Limit(mode+"_during_recovery_phase",c.Phase.ToString(),mode=="weak"?"Recovering":mode=="recover"?"Held":mode=="open"?"Opened":mode=="lost"?"Lost":"Slipped");
       Limit(mode+"_other_still_owned",rig.training.objects[1].Authority,"Right");
    }
    rig=Stable(); c=rig.training.objects[0];rig.kind[0]="weak";
    foreach(double t in new[]{.03125,.06125,.08125,.09725}){rig.Source.Inject(Frame(),Frame(),t);rig.Tick(t);}
    Limit("repeated_weak_cannot_renew",c.Authority,"none");
    Limit("repeated_weak_reason",c.ReleaseReason,"support_timeout");
  }
  static void Main(){
    CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
    using(rows=new StreamWriter("cases.csv"))
    using(limits=new StreamWriter("boundaries.csv")){
       rows.WriteLine("trial,side,object,stimulus,raw_count,raw_valid_mask,raw_wrist,training_gate,training_phase,training_owner,events,reason,blocked,training_source_epoch,other_owner,owner_first_recovered,owner_first_regrasp,owner_second_regrasp,adl_publish,adl_epoch_before,adl_epoch_after,adl_other_epoch,adl_publish_next,ok");
       limits.WriteLine("check,actual,expected,ok");
       for(int i=1;i<=3;++i)for(int h=0;h<2;++h)
       foreach(var name in new[]{"full","little","thumb","wrist","lost","missing_flag","covered_little","covered_thumb","covered_wrist","covered_lost"})Case(i,h,name);
       NegativeControls();
    }
    Console.WriteLine("offline comparisons "+total+" mismatches "+bad);
    Environment.ExitCode=bad==0?0:2;
  }
}

