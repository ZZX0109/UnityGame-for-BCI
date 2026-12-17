#if UNITY_STANDALONE_WIN || UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.XR.Hands;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.GloveVR
{
    public sealed partial class GloveVrLab
    {
        void Photo(string name,bool clip=false)
        {
            panel.Draw();Canvas.ForceUpdateCanvases();
            int w=clip?960:1440,h=clip?600:900;
            var rt=RenderTexture.GetTemporary(w,h,24);
            var prev=RenderTexture.active;
            var tex=new Texture2D(w,h,TextureFormat.RGB24,false);
            try{
                head.targetTexture=rt;head.Render();RenderTexture.active=rt;
                tex.ReadPixels(new Rect(0,0,w,h),0,0);tex.Apply();
                File.WriteAllBytes(Path.Combine(Root,name+(clip?".jpg":".png")),clip?tex.EncodeToJPG(89):tex.EncodeToPNG());
            }finally{
                RenderTexture.active=prev;head.targetTexture=null;RenderTexture.ReleaseTemporary(rt);Destroy(tex);
            }
        }
        void Note(string what){
            Debug.Log("VRLAB "+what);
            File.AppendAllText(Root+"/results.txt",what+"\n");
        }
        int failed,shot;
        void Test(string id,Action a){
            try{a();Note(id+" PASS");}
            catch(Exception e){failed++;Note(id+" FAIL "+e);if(log!=null){log.Dispose();log=null;}}
        }
        static void Expect(bool yes,string msg){if(!yes)throw new InvalidOperationException(msg);}
        void Setup(Exercise ex=Exercise.Ball,bool touch=false,DigitInput input=DigitInput.Demo,int hand=1,WristInput mode=WristInput.Simulated){
            task=ex;side=hand;wristMode=mode;digits=input;contact=touch;Configure();Position(true);
        }
        void Tick(double dt=1d/60){
            Step(now+dt);CheckOrigins();CheckOrigins();
            if(!contact||page!=ScreenMode.Live)desk.Feedback(page==ScreenMode.Live?score:null);
        }
        void DwellOn(string key){
            var h=head.transform;
            var hit=new Ray(h.position,panel.Find(key).position-h.position);
            var miss=new Ray(h.position,Vector3.up);
            for(int j=0;j<6;j++)panel.Point(hit,.1f);
            var before=page;panel.Point(miss,.1f);
            for(int j=0;j<6;j++)panel.Point(hit,.1f);
            Expect(page==before,"cancel "+key);
            for(int j=0;j<4;j++)panel.Point(hit,.1f);
            before=page;
            for(int j=0;j<16;j++)panel.Point(hit,.1f);
            Expect(page==before,"latch "+key);
            panel.Point(miss,.1f);
        }
        void Gaze(){
            Setup();DwellOn("align");DwellOn("set");DwellOn("begin");Tick();
            DwellOn("pause");DwellOn("end");DwellOn("cancel");DwellOn("resume");
            Expect(page==ScreenMode.Live&&score.Done==0,"resume");
            Tick();DwellOn("pause");DwellOn("end");DwellOn("stop");DwellOn("again");
            Expect(page==ScreenMode.Align&&log==null,"again");
        }
        void Digits(){
            Setup();
            for(int i=0;i<2;i++){
                var rest=GloveFrame.Neutral(Hand(i),1,GloveProvenance.Preset,"probe");
                Display(i,rest);
                var baseline=Driver(i).LastControls.ToArray();
                var other=Driver(1-i).LastControls.ToArray();
                for(int finger=0;finger<5;finger++){
                    var f=rest.Clone();f.Bend[finger]=1;Display(i,f);
                    var changed=Enumerable.Range(0,20).Where(k=>Math.Abs(Driver(i).LastControls[k]-baseline[k])>.0001f).ToArray();
                    Note("V02 "+Hand(i)+" "+finger+" = "+string.Join(",",changed));
                    Expect(changed.Length>0&&changed.All(k=>k/4==finger)&&other.SequenceEqual(Driver(1-i).LastControls)&&SourceName.Contains("模拟"),"isolation");
                }
            }
        }
        void Move(){
            Setup();
            var h=head.transform;
            var local=head.transform.localRotation;
            var q=space.parent;var old=q.position;var rot=q.rotation;
            var ball=desk.ball.position;var table=desk.root.position;
            try{
                q.SetPositionAndRotation(new Vector3(.4f,.5f,-.1f),Quaternion.Euler(0,41,0));
                h.localRotation=Quaternion.Euler(13,83,0);
                for(int i=0;i<2;i++){
                    var raw=new Pose(new Vector3(.2f,0,.3f),Quaternion.Euler(6,10,19));
                    var want=new Pose(raw.position+Vector3.up*.016f,raw.rotation*Quaternion.Euler(0,12,0));
                    Expect(fit[i].Align(raw,want),"fit");
                    var before=Driver(i).LastControls.ToArray();
                    float pos=0,angle=0;
                    foreach(int deg in new[]{0,160,-25,45}){
                        var r=new Pose(raw.position+Vector3.right*deg*.001f+Vector3.up*Math.Abs(deg)*.001f,Quaternion.Euler(0,0,deg));
                        ApplyLocal(i,r);
                        var expected=q.TransformPoint(r.position+r.rotation*(Quaternion.Inverse(raw.rotation)*(want.position-raw.position)));
                        pos=Mathf.Max(pos,Vector3.Distance(wrist[i].position,expected));
                        angle=Mathf.Max(angle,Quaternion.Angle(wrist[i].rotation,q.rotation*r.rotation*Quaternion.Euler(0,12,0)));
                        Expect(before.SequenceEqual(Driver(i).LastControls)&&ball==desk.ball.position&&table==desk.root.position,"drift");
                    }
                    Note($"V04 {Hand(i)} synthetic max mm={pos*1000:F5} deg={angle:F4}");
                    Expect(pos<.00001&&angle<.1,"double transform");
                }
            }finally{q.SetPositionAndRotation(old,rot);h.localRotation=local;}
        }
        GloveFrame Signal(VrReadOnly d,int seq,double time,float amount=1){
            var f=GloveFrame.Neutral(Hand(1),time,GloveProvenance.Measured,d.Source.Name);
            f.Sequence=seq;f.Bend=VrMath.Demo(Exercise.Ball,0,amount);f.ReceivedS=time;
            return f;
        }
        void Feed(int i,double t,bool fingers){
            var f=Optical(i);f.BeginFrame(t);
            var p=Local(desk.Mark(i));f.SetJoint(XRHandJointID.Wrist,p);
            if(fingers)for(int j=0;j<5;j++)for(int k=0;k<(j==0?4:5);k++)
                f.SetJoint(BareHandJointFrame.FingerStarts[j]+k,new Pose(p.position+p.rotation*new Vector3((j-2)*.015f,0,.02f*(k+1)),p.rotation));
            if(i==0)optical.LeftFresh=true;else optical.RightFresh=true;
        }
        void SourceTest(){
            device.Source.Connect();
            try{
                Setup(Exercise.Ball,false,DigitInput.Device,1,WristInput.Optical);
                optical.DynamicSequence++;Feed(1,now+.02,true);Tick(.02);Expect(Begin(),"device");
                optical.DynamicSequence++;Feed(1,now+.02,true);
                var open=new float[5];Expect(VrMath.Optical(Optical(1),open)&&open.Average()<.3,"open optical");
                Expect(device.Submit(Signal(device,1,now+.02),now+.02,0,.001),"submit");Tick(.02);
                Expect(bends[1].Min()>.99f,"conflicting optical");
                Finish("simulated-adapter");Setup(Exercise.Ball,false,DigitInput.Optical,1,WristInput.Optical);
                optical.DynamicSequence++;Feed(1,now+.02,true);Tick(.02);Expect(Begin(),"optical");
                optical.DynamicSequence++;Feed(1,now+.02,true);Tick(.02);
                Expect(Enumerable.Range(0,5).All(i=>Mathf.Abs(bends[1][i]-rig.Fit[1].Normalize(i,open[i]))<1e-5f)&&liveWrites==1,"residual");Finish("simulated-joints");
            }finally{device.Source.Disconnect();}
        }
        void Cadence(){
            string first=null;
            foreach(int hz in new[]{72,90,120}){
                Setup();Expect(Begin(),"begin");
                string stages="";
                for(int k=0;k<13*hz&&page==ScreenMode.Live;k++){
                    var last=score.Stage;Tick(1d/hz);
                    if(last!=score.Stage)stages+=score.Stage+" ";
                }
                Note("V06 "+hz+" Hz "+score.Done+" "+stages+Last);
                Expect(score.Done==3&&(first==null||first==stages),"cadence");first=stages;
                VrRecord.Review(Last);
                if(hz==90){
                    var outDir=VrRecord.Export(Last,Path.Combine(Root,"FlexExport"));
                    Expect(VrRecord.Review(outDir).Length==liveWrites,"flex export");
                    Photo("flex-result");
                }
            }
        }
        void Lost(){
            var s=new ExerciseSession(new SessionInfo{hand=Hand(1)});
            void FeedAt(double t,float amount){
                var f=GloveFrame.Neutral(Hand(1),t,GloveProvenance.Preset,"demo");f.Bend=VrMath.Demo(Exercise.Ball,0,amount);
                s.Ingest(f,null);
            }
            FeedAt(0,0);for(int j=1;j<=5;j++)FeedAt(j*.1,1);
            Expect(Math.Abs(s.Held-.4)<.001,"hold");s.Break("disconnect");
            for(int j=0;j<16;j++)FeedAt(4.5+j*.1,1);
            Expect(s.Stage==Phase.Open&&s.Done==0,"lost");FeedAt(6.1,0);
            Expect(s.Stage==Phase.Approach&&s.Done==0,"reopened");
        }
        void Negative(){
            foreach(string fault in new[]{"hover","one","split","pre","deep","sameSide"}){
                var s=new ExerciseSession(new SessionInfo{hand=Hand(1),contact=true});
                string reason="";
                for(int k=0;k<40;k++){
                    var p=new PadContact[6];
                    var f=GloveFrame.Neutral(Hand(1),k*.05,GloveProvenance.Preset,"sim");
                    for(int j=0;j<6;j++){
                        var n=j==0||fault=="sameSide"?Vector3.right:j==1?Vector3.left:new Vector3(-.6f,.8f,0);
                        bool touch=(k>0||fault=="pre")&&k<36&&j<3&&fault!="hover"&&(fault!="one"||j==0);
                        p[j]=new PadContact{valid=true,digit=j,generation=1,side=f.Hand,target=fault=="split"&&j>0?"other":s.ObjectId,
                            normal=n,gap=touch?(fault=="deep"?-3:0):5};
                    }
                    s.Sense(f,p,p.Min(x=>x.gap));if(k==32)reason=s.Support.Reason+" "+s.Stage;
                    s.Ingest(f,null);
                }
                Note("V08 "+fault+" "+reason+" "+s.Done);Expect(s.Done==0,fault);
            }
        }
        void SurfaceTest(int hand){
            Setup(Exercise.Ball,true,DigitInput.Demo,hand,WristInput.Optical);
            var ball=desk.ball.position;
            var mark=desk.Mark(hand);
            float lowest=100,worst=100,peak=0,jump=0;int deep=0;
            Vector3 prior=default;
            var sampler=Driver(hand).GetComponent<Neuralife.VirtualHand.Interaction.Geometry.ElenaSkinContactSampler>();
            void PoseAt(float penetration,float wave,bool verify=true){
                optical.DynamicSequence++;Feed(hand,now+.02,false);
                var w=mark;w.position+=mark.rotation*new Vector3(0,-penetration,0);
                Optical(hand).SetJoint(XRHandJointID.Wrist,Local(w));
                DemoTime=wave;Tick(.02);
                if(!verify)return;
                Expect(page==ScreenMode.Live&&desk.ball.position==ball,"target moved");
                Expect((history[hand].Latest.pose.position-Local(w).position).magnitude<.00001f,"wrist evidence");
                Expect(sampler.TryReadBakedSkin(out var pts,out _),"skin read");
                float gap=(Mathf.Sqrt(pts.Min(v=>(v-ball).sqrMagnitude))-.036f)*1000;
                lowest=Mathf.Min(gap,lowest);worst=Mathf.Min(worst,desk.Gap);
                peak=Mathf.Max(peak,desk.Push.magnitude*1000);
                Expect(gap>=-.06f,"visible penetration "+gap);
                if(desk.Gap< -2){
                    deep++;
                    Expect(score.Stage==Phase.Approach&&score.Held==0&&score.Done==0&&score.Reason=="contact_depth","overrun counted");
                    Expect(!Prompt.Contains("分离")&&ContactTitle=="调整手位","misleading hint "+Prompt);
                }
            }
            PoseAt(-.075f,0,false);Expect(Begin(),"begin");
            PoseAt(.035f,0,false);
            Expect(score.Stage==Phase.Open&&score.Reason=="contact_depth","pre-contact armed");
            deep++;
            PoseAt(-.075f,0);
            for(int j=-10;j<=49;j++){
                PoseAt(j*.001f,0);
                if(j> -10)jump=Mathf.Max(jump,Vector3.Distance(prior,wrist[hand].position)*1000);
                prior=wrist[hand].position;
                if(j==46)Photo("guard-"+hand);
            }
            for(int j=0;j<62;j++)PoseAt(.049f,0);
            for(int j=48;j>=0;j--)PoseAt(j*.001f,0);
            Note($"Surface {hand} measuredMinMm={worst:F3} displayMinMm={lowest:F3} maxStopMm={peak:F2} maxStepMm={jump:F3} rejected={deep}");
            Expect(deep>50&&worst< -30&&score.Done==0,"no overrun challenge");
            Expect(jump<5,"wrist jumped during approach");
            for(int j=0;j<36;j++)PoseAt(0,1);
            Expect(score.Stage==Phase.Hold&&score.Held>0,"early hold");
            PoseAt(.034f,1);
            Expect(score.Held==0&&score.Stage==Phase.Approach&&score.Done==0,"old credit");
            for(int j=0;j<38;j++)PoseAt(0,1);
            Expect(score.Stage==Phase.Hold&&score.Held<.8,"new hold");
            for(int j=0;j<37;j++)PoseAt(0,1);
            Expect(score.Stage==Phase.Release&&Prompt.Contains("握满"),"cannot regrip "+score.Stage);
            Photo("success-"+hand);
            PoseAt(-.075f,0);
            Expect(score.Done==1&&desk.Push==Vector3.zero,"release");
            Finish("surface-test");
            var rows=VrRecord.Review(Last);
            Expect(rows.Count(r=>r.why=="contact_depth"&&r.visibleGapMm>=-.06f&&
                (hand==1?r.displayShiftR:r.displayShiftL).magnitude>.0019f)==deep,"recorded guard");
            Replay(Last);Playback(.8f);
            var row=rows[timeline.Count-1];
            Expect(Vector3.Distance(wrist[hand].position,desk.root.TransformPoint(hand==1?row.right+row.displayShiftR:row.left+row.displayShiftL))<1e-5f,"replay shift");
            Playback(15);Expect(timeline.Verified&&timeline.Session.Done==1,"guard replay");
        }
        void QueueTest(){
            var d=new VrReadOnly();d.Source.Connect();var h=new WristHistory();
            h.Add(WristSample.At(1,1,1,Pose.identity));h.Add(WristSample.At(2,1,1.04,Pose.identity));
            for(int j=1;j<=8;j++)Expect(d.Submit(Signal(d,j,j*.005),1.05,1,.001),"queue");
            for(int j=1;j<=8;j++){
                Expect(d.Pop(Hand(1),1.05,out var f,out var st)&&f.Sequence==j&&h.Match(f.TimeS,st.error,out var w)&&w.seq==(j==8?2:1),"future");
            }
            Expect(!h.Match(.99,0,out _)&&!h.Match(1.095,.001,out _),"stale");
            void Bad(int seq,string why){
                Expect(!d.Submit(Signal(d,seq,1.06),1.07,0,.001),why);
                bool read=d.Pop(Hand(1),1.07,out var f,out _);
                Expect(why=="duplicate"?!read:read&&f.Fault==why,why);
            }
            Bad(8,"duplicate");Bad(7,"order");Bad(10,"missing");
            for(int j=11;j<=267;j++)d.Submit(Signal(d,j,1.1+j*.001),1.5,0,.001);
            Expect(d.Pop(Hand(1),1.5,out var over,out _)&&over.Fault=="overflow"&&d.Source.Pending==0,"overflow");
            Note($"V11 submitted {d.Submitted} delivered {d.Delivered} refused {d.Refused} overwritten {d.Source.Overwrites} range {over.MissingFrom}-{over.MissingTo}");
            Expect(d.Submitted==d.Delivered+d.Refused+d.Source.Overwrites,"accounting");
        }
        void Tracking(){
            Setup(Exercise.Ball,true,DigitInput.Demo,1,WristInput.Optical);
            void Wrist(bool tracked){
                optical.DynamicSequence++;optical.LeftFresh=false;optical.RightFresh=false;
                optical.Left.Clear();optical.Right.Clear();
                if(tracked)Feed(1,now+.02,false);
                Tick(.02);
            }
            Wrist(true);Expect(Begin(),"wrist only");
            for(int j=0;j<62;j++)Wrist(true);
            Expect(page==ScreenMode.Live&&liveWrites==62&&!wrist[0].gameObject.activeSelf,"one hand");
            Wrist(false);Expect(page==ScreenMode.Paused&&score.Held==0&&score.Stage==Phase.Open&&!score.Support.Stable,"lost");
            Wrist(true);Resume();Wrist(true);
            Recenter(null);Expect(!Aligned&&page==ScreenMode.Align,"origin");
            Act("set");Wrist(true);Resume();Wrist(true);Interrupt("suspend");
            Expect(page==ScreenMode.Paused&&score.Done==0,"suspend");
            Wrist(true);Resume();Wrist(true);Finish("recovered");VrRecord.Review(Last);
        }
        void Clip(int n=1){for(int i=0;i<n;i++)Photo("frames/"+(++shot).ToString("D4"),true);}
        string example;
        IEnumerator ContactRun(){
            yield return null;
            Setup(Exercise.Ball,true);Photo("menu");Act("align");Photo("align");Clip(5);
            Act("set");Clip(4);Expect(Begin(),"contact start");
            var ball=desk.ball.position;int paused=0;float peak=0;bool recovered=false;
            for(int j=0;j<850&&page==ScreenMode.Live;j++){
                Tick();peak=Mathf.Max(peak,desk.Peak);
                Expect(desk.ball.position==ball,"moved target");
                if(j%6==0){yield return null;Clip();}
                if(j==74){
                    yield return null;Photo("grasp");var t=head.transform;var p=t.position;var q=t.rotation;
                    t.position=ball+new Vector3(-.215f,.073f,.106f);t.LookAt(ball,Vector3.up);
                    Photo("side");t.SetPositionAndRotation(p,q);
                }
                if(j==187){yield return null;Photo("released");recovered=score.Done==1&&desk.Peak<.001f;}
                if(score.Done==1&&score.Stage==Phase.Hold&&score.Held>.37&&paused==0){
                    paused++;Interrupt("wrist");yield return null;Photo("interruption");Clip(8);
                    now+=4;Resume();Tick();yield return null;Photo("recovery");Clip(3);
                }
            }
            yield return null;Photo("result");Clip(6);
            Note($"V09 {score.Done} interrupted {paused} peak mm {peak:F4} recovered {recovered} {Last}");
            Expect(score.Done==3&&score.Interruptions==1&&paused==1&&recovered&&peak>0,"contact cycle");
            example=Last;VrRecord.Review(example);
        }
        void Rerun(){
            Expect(example!=null,"no contact");
            var old=Directory.GetDirectories(Root).Length;
            Replay(example);Playback(1.2f);Act("freeze");double stamp=clock;
            Playback(5);Expect(clock==stamp,"pause");Photo("replay");
            Act("freeze");Act("fast");Playback(.5f);Expect(Math.Abs(clock-stamp-1)<.001,"speed");Playback(30);
            Expect(timeline.Verified&&timeline.Session.Done==3,"finish");
            Act("repeat");Playback(60);
            Expect(timeline.Verified&&timeline.Session.Done==3&&timeline.Session.Interruptions==1&&Directory.GetDirectories(Root).Length==old,"repeat");
        }
        void Publish(){
            var dir=Path.Combine(Root,"Exports");
            var a=VrRecord.Export(example,dir);var b=VrRecord.Export(example,dir);
            Expect(a==b&&Directory.GetDirectories(dir).Length==1&&VrRecord.Review(a).Count(x=>x.why=="wrist")==1,"export");
            Note("V15 "+a);
        }
        IEnumerator Full(Exercise ex,bool spatial=false,DigitInput input=DigitInput.Demo,int hand=1){
            Setup(ex,spatial,input,hand);Expect(Begin(),"start");
            for(int k=0;k<1250&&page==ScreenMode.Live;k++){
                Tick();if(k==77){yield return null;Photo(ex+"-"+input+"-"+hand+(spatial?"-contact":""));}
            }
            Note($"full {ex} {input} {hand} contact={spatial} {score.Done} {page} {Last}");
            Expect(score.Done==score.Info.goal&&page==ScreenMode.Result,"unfinished "+Reason+" "+score.Stage);
            VrRecord.Review(Last);
        }
        IEnumerator FailCase(Exercise ex){
            Setup(ex,ex==Exercise.Opposition);Expect(Begin(),"start negative");
            for(int k=0;k<217;k++){
                now+=1d/60;sequence++;Capture(now,true);
                var a=Synthetic(1,now);var b=Dual?Synthetic(0,now):null;
                float x=VrMath.Wave(k/60d);
                a.Bend=VrMath.Demo(ex==Exercise.Opposition?ex:Exercise.Ball,0,x);
                if(ex==Exercise.Opposition){
                    var p=Local(desk.Mark(1));p.position+=Vector3.up*.2f;
                    history[1].Reset();history[1].Add(WristSample.At(sequence,origin,now,p));
                }
                if(ex==Exercise.Cup&&k>47)a.Bend=VrMath.Demo(ex,0,1);
                if(ex==Exercise.Both&&k==76){Interrupt("wrist");break;}
                Consume(a,b,default,default);
                if(k==75){yield return null;Photo("negative-"+ex);}
            }
            Finish("negative-"+ex);Note($"negative {ex} {score.Done} {Last}");
            Expect(score.Done==0,"false positive");VrRecord.Review(Last);
        }
        void MirrorProof(){
            Expect(VrRecord.Review(Last).All(x=>x.mirrored&&!x.validR&&x.rightSeq==0),"mirror sample");
            Setup(Exercise.Ball,true,DigitInput.Demo,1,WristInput.Fixed);
            Expect(!contact&&Begin(),"fixed wrist");Tick();Photo("fixed");Finish("fixed");
            Expect(VrRecord.Review(Last).All(x=>!x.geometry),"fixed contact");
        }
        IEnumerator Run(string name,IEnumerator sequenceTest){
            while(true){
                try{if(!sequenceTest.MoveNext()){Note(name+" PASS");yield break;}}
                catch(Exception e){failed++;Note(name+" FAIL "+e);log?.Dispose();log=null;yield break;}
                yield return sequenceTest.Current;
            }
        }
        IEnumerator Proof(){
            yield return new WaitForEndOfFrame();
            Directory.CreateDirectory(Root+"/frames");Note("PROOF "+Root+" "+revision);
            Test("V02",Digits);Test("V03",SourceTest);Test("V04",Move);Test("V05",Gaze);
            Test("V06",Cadence);Test("V07",Lost);Test("V08",Negative);
            yield return null;
            yield return Run("V09",ContactRun());Test("V10",Rerun);Test("V11",QueueTest);Test("V12",Tracking);
            yield return null;
            foreach(var ex in new[]{Exercise.Finger,Exercise.Opposition,Exercise.Cup,Exercise.Both}){
                yield return Run("V13 "+ex,Full(ex,ex==Exercise.Opposition));
                yield return Run("V13 negative "+ex,FailCase(ex));yield return null;
            }
            yield return Run("V13 flex opposition",Full(Exercise.Opposition));
            yield return Run("left contact",Full(Exercise.Ball,true,DigitInput.Demo,0));
            yield return Run("V14 mirror",Full(Exercise.Ball,false,DigitInput.Mirror,0));
            Test("V14",MirrorProof);Test("V15 PC",Publish);
            Test("V15 embedded",()=>{var sample=VrRecord.Sample(exampleData,Root);Replay(sample);Playback(60);
                Expect(timeline.Verified&&timeline.Session.Done==3&&timeline.Session.Interruptions==1,"fixture");});
            Test("incomplete",()=>{Setup();Expect(Begin(),"partial");Tick();var path=log.Folder+".part";log.Dispose();log=null;
                Expect(SessionFiles.Recover(Root)>0&&File.Exists(path+"/incomplete.txt"),"recover");
                try{VrRecord.Review(path);throw new Exception("incomplete accepted");}catch(IOException){}});
            Test("Grip menu",()=>{
                Setup();DwellOn("task");DwellOn("t1");Expect(task==Exercise.Finger&&!desk.ball.gameObject.activeSelf,"finger");
                DwellOn("ball");
                void Hands(){optical.DynamicSequence++;Feed(1,now+.02,true);Tick(.02);}
                Hands();Expect(page==ScreenMode.Grip&&contact&&desk.ball.gameObject.activeSelf&&PreviewReady&&score==null,"entry");
                Photo("entry");
                foreach(var key in new[]{"stationary","reach"}){
                    Act("ball");DwellOn(key);DwellOn("set");Hands();
                    Expect(contact==(key=="reach")&&OpticalDigits&&desk.ball.gameObject.activeSelf,"ball mode");
                    DwellOn("begin");Hands();Expect(page==ScreenMode.Live&&liveWrites==1,"start");
                    Finish("preview");
                }
            });
            Test("Optical response",()=>{
                var f=DefaultResponse("check");
                float Mean(float[] a)=>a.Select((x,i)=>f.Normalize(i,x)).Average();
                Expect(f.Valid("check")&&Mean(new[]{.51f,.67f,.64f,.58f,.50f})>.60f&&
                    Mean(new[]{.22f,.09f,.09f,.07f,.06f})<.20f&&f.Normalize(0,.26f)<.2f,"range");
                var w=new CurlWindow();
                for(int i=0;i<20;i++)w.Add(0,f.open);
                Expect(!w.Read(0,out _),"duplicate");
                for(int i=1;i<20;i++)w.Add(i*.02,f.open);
                Expect(w.Read(.39,out var m)&&m.SequenceEqual(f.open)&&!w.Read(.6,out _),"fresh");
                w.Add(.4,f.closed);Expect(!w.Read(.41,out _),"unstable");
                w.Add(.8,f.closed);Expect(!w.Read(.81,out _),"gap");
                f.closed[4]=.49f;CalibrationStore.CommitOptical(Root+"/fixture-fit.json","check",f);
                f.closed[4]=.20f;
                try{CalibrationStore.CommitOptical(Root+"/fixture-fit.json","check",f);throw new Exception("span");}
                catch(InvalidDataException){}
                const string trial="1,-1,0.4,1,2,3,4,complete,5,6,7,8,9,10,11,,-1,,12,13,14,15,16";
                Expect(ReplayAudit.SameVrTrial(trial.Replace("0.4","0.4000000001"),trial)&&
                    !ReplayAudit.SameVrTrial(trial.Replace("complete","lost"),trial)&&
                    !ReplayAudit.SameVrTrial(trial.Replace("0.4","0.401"),trial),"trial tolerance");
            });
            Test("Surface R",()=>SurfaceTest(1));Test("Surface L",()=>SurfaceTest(0));
            Note("finished failures="+failed);
            Application.Quit(failed==0?0:2);
        }
    }
}
#endif
