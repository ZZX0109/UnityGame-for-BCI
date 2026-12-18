using System;
using System.IO;
using UnityEngine;
using Neuralife.VirtualHand.RehabGlove;

namespace Neuralife.VirtualHand.GloveVR
{
    public sealed partial class GloveVrLab
    {
        public string NameTask=>new[]{"握球训练","单指训练","拇食协同","固定持杯","双手协作"}[(int)task];
        public string WristName=>new[]{"光学腕","模拟腕","固定腕"}[(int)wristMode];
        public string DigitName=>new[]{"模拟示范","光学估算","手动模拟","只读手套","模拟镜像","光学镜像"}[(int)digits];
        public string SideName=>Dual?"双手":side==1?"右手":"左手";
        public string SourceName=>SideName+"   /   "+WristName+"   /   "+DigitName+(contact?"   /   虚拟接触":"   /   屈伸");
        static readonly string[] Names={"拇指","食指","中指","环指","小指"};
        string FingerHint(){
            int target=Math.Min(score.Done,4),other=-1;
            var a=bends[side];
            for(int j=0;j<5;j++)if(j!=target&&a[j]>.2f&&(other<0||a[j]>a[other]))other=j;
            return other<0?"弯"+Names[target]+"至 55%，保持 1 秒":"弯"+Names[target]+"，放松"+Names[other]+"至 20% 以下";
        }
        string FingerLevels(){
            var a=bends[side];
            string levels="";
            for(int j=0;j<5;j++){
                bool pad=page==ScreenMode.Live&&contact&&(score.Support.Mask&(1<<j))!=0;
                levels+=(pad?" ●":"  ")+Names[j][0]+Mathf.RoundToInt(100*a[j])+"%";
            }
            return levels;
        }
        double closeUntil,adjustUntil,nextDirection;
        string adjustText="";
        bool Touching=>page==ScreenMode.Live&&contact&&score!=null;
        bool Adjusting=>Touching&&score.Stage!=Phase.Hold&&score.Stage!=Phase.Release&&
                        (score.Reason=="contact_depth"||now<adjustUntil&&score.Support.Mask==0);
        bool Nearby=>Touching&&(score.Support.Mask!=0||now<closeUntil);
        public int ContactInk=>!Touching?0x137BBE:Adjusting?0xF38321:
            score.Stage==Phase.Release?0x15B873:score.Stage==Phase.Hold?0x049884:
            Nearby?0x06B5DB:0x137BBE;
        public string ContactTitle=>Adjusting?"调整手位":score.Stage==Phase.Release?"握稳了 · 松手":
            score.Stage==Phase.Hold?"握住不动":score.Stage==Phase.Open?"准备握球":
            Nearby?"轻轻包住球":"张手找球";
        void ObserveContact(){
            if(desk.Gap<12||score.Support.Mask!=0)closeUntil=now+.32;
            if(score.Reason!="contact_depth"){
                if(score.Support.Mask!=0||desk.Gap>16)adjustUntil=0;
                return;
            }
            // Use the correction in seated coordinates, not the current head tilt.
            if(now>=nextDirection||now>=adjustUntil){
                var d=desk.root.InverseTransformDirection(desk.Push);
                var x=Mathf.Abs(d.x);var y=Mathf.Abs(d.y);var z=Mathf.Abs(d.z);
                string move=x>=y&&x>=z?(d.x>0?"往右移":"往左移"):
                    y>=z?(d.y>0?"往上抬":"往下移"):(d.z>0?"往前移":"往回收");
                adjustText="碰到球了，手"+move+"一点";
                nextDirection=now+.38;
            }
            adjustUntil=now+.20;
        }
        string BallHint(){
            if(Adjusting)return adjustText;
            if(score.Stage==Phase.Release)return "已握满 1 秒，张开手并收回";
            if(score.Stage==Phase.Hold)return "保持不动   "+score.Held.ToString("F1")+" / 1 秒";
            if(score.Stage==Phase.Open)return "先张开手，放在球旁边";
            if(score.Support.Reason=="settling")return "已经碰到两侧，稳住";
            if(task==Exercise.Opposition)return Nearby?"拇指和食指轻捏球的两侧":"张开拇指和食指，对准小球";
            if(!Nearby)return side==1?"从球的右侧伸手，拇指朝上":"从球的左侧伸手，拇指朝上";
            int mask=score.Support.Mask;
            if(mask==0)return "轻轻弯指，包住蓝球的两侧";
            if((mask&1)==0)return "手指碰到了，拇指贴住另一侧";
            if((mask&30)==0)return "拇指碰到了，食指中指轻轻合拢";
            return "让拇指对面至少有两根手指贴球";
        }
        public string Prompt
        {
            get{
                if(note!="")return note;
                if(page==ScreenMode.Paused)return Reason switch{
                    "wrist"=>"手腕暂时看不到，恢复后请重新张开","unsynced"=>"找不到同时刻的腕姿，请检查追踪",
                    "disconnect"=>"手套已断开","joints"=>"手指被遮挡，请展示完整手掌",
                    "pause"=>"恢复时请先张开手掌","origin"=>"请重新对齐座位",_=>"输入已中断，请确认来源后恢复"};
                if(page==ScreenMode.Result)return "已完成 "+score.Done+" / "+score.Info.goal+"    中断 "+score.Interruptions+" 次";
                if(page==ScreenMode.Replay)return "历史回放   "+clock.ToString("F1")+" s    "+speed+"×    "+timeline.Session.Done+" 次";
                if(page==ScreenMode.Grip)return "低头看桌上的球，头向停留选择握球方式";
                if(page==ScreenMode.Tasks)return "选择训练项目";
                if(page==ScreenMode.Settings&&OpticalDigits)return "手型保持半秒，先采集张开，再采集握合";
                if(page==ScreenMode.Settings)return "掌心朝下，手腕放在同侧标志上方约 6 厘米";
                if(page==ScreenMode.Align)return "平视前方，对齐后桌面保持固定";
                if(page==ScreenMode.Stop)return "保留已完成次数并结束本次训练？";
                if(page==ScreenMode.Confirm)return contact?"张手放在球旁，开始后轻握 1 秒":"确认手侧和来源后开始";
                if(page!=ScreenMode.Live)return digits==DigitInput.Device&&!device.Source.IsConnected?"只读设备未连接":contact?"张手包住球，握稳 1 秒再松开":"选择手侧和输入，再对齐座位";
                if(clip.Enabled)return "模拟回放  ·  "+clip.Source+"   "+clip.Command+(contact?"":"   ·   屈伸评估，无物理接触");
                if(contact)return BallHint();
                if(score.Stage==Phase.Approach&&task==Exercise.Finger)return FingerHint();
                if(score.Stage==Phase.Approach&&score.Feedback!="")return score.Feedback;
                if(score.Stage==Phase.Open&&task==Exercise.Finger){
                    var a=bends[side];int max=0;
                    for(int j=1;j<5;j++)if(a[j]>a[max])max=j;
                    return a[max]>.25f?"先放松"+Names[max]+"至 25% 以下":"请保持张开";
                }
                if(score.Stage==Phase.Open)return "请张开手掌";
                if(score.Stage==Phase.Release||score.Stage==Phase.Confirm)return "松开并保持";
                if(score.Stage==Phase.Hold)return "保持动作   "+score.Held.ToString("F1")+" / 1 秒";
                if(task==Exercise.Opposition)return "只弯拇指和食指";
                if(task==Exercise.Cup)return score.Feedback+"   45% – 85%";
                return Dual?"请同时握合双手":"五指平均握合至 60%，保持 1 秒";
            }
        }
        public string Detail{
            get{
                if(page==ScreenMode.Replay)return timeline.Info.id==Path.GetFileName(playbackFolder)&&playbackFolder.Contains("Samples")?"随包模拟示例 · 不计新成绩":"历史记录 · 不计新成绩";
                if(page==ScreenMode.Live&&debug)return $"腕 {history[side].Latest.seq}   指 {liveWrites}   代次 {origin}   间距 {desk.Gap:F2} mm";
                if(Follow)return "蓝色为镜像目标，位置示意 · 对侧未测量";
                if(OpticalDigits&&(page==ScreenMode.Grip||page==ScreenMode.Confirm||page==ScreenMode.Align||page==ScreenMode.Settings)){
                    if(!PreviewReady)return "未看清"+SideName+"五指，请把整只手放进视野";
                    return (rig.Fit[side]?.version=="optical-v2"?"预设":"已标定")+FingerLevels();
                }
                if(page==ScreenMode.Live&&task==Exercise.Finger)return FingerLevels();
                if(page==ScreenMode.Live&&contact)return (Adjusting?"橙色 · 调整手位":"● 已碰球")+FingerLevels();
                if(page==ScreenMode.Live&&task==Exercise.Ball)return "平均 "+Mathf.RoundToInt(ExerciseSession.Mean(bends[side])*100)+"%"+FingerLevels();
                if(page==ScreenMode.Live&&Dual)return $"共同保持 {score.Held:F1} s    差值 {score.Difference:P0}   时差 {score.Skew*1000:F0} ms";
                if(page==ScreenMode.Settings&&wristMode==WristInput.Optical&&history[side].Latest.valid){
                    var p=desk.Mark(side);var q=desk.root.rotation*Quaternion.Euler(0,side==1?-12:12,0);
                    return $"参考偏移 {Vector3.Distance(wrist[side].position,p.position-Vector3.up*.048f)*1000:F0} mm   转角 {Quaternion.Angle(wrist[side].rotation,q):F0}°   桌高差 {below*100:F0} cm   距离 {distance*100:F0} cm";
                }
                if(page==ScreenMode.Settings)return $"桌高差 {below*100:F0} cm   距离 {distance*100:F0} cm   {SideName}";
                if(task==Exercise.Cup)return "固定杯 · 仅屈伸区间，不测握力";
                if(wristMode==WristInput.Fixed)return "固定腕 · 空间接触已关闭";
                return simulation?(digits==DigitInput.Manual?"手动模拟   ·   空格握合   /   数字键 1–5 单指":"桌面预览   ·   鼠标选择"):"头向选择   ·   停留确认，移开取消";
            }}
        string playbackFolder;
        public void Replay(string dir)
        {
            if(dir==null||!File.Exists(dir+"/vr.json")){note="没有可用的历史记录";return;}
            var rows=VrRecord.Review(dir);
            var meta=JsonUtility.FromJson<VrMeta>(File.ReadAllText(dir+"/vr.json"));
            wristMode=(WristInput)Enum.Parse(typeof(WristInput),meta.wrist);
            digits=(DigitInput)Enum.Parse(typeof(DigitInput),meta.digits);
            if(rows.Length==0){note="没有有效帧";return;}
            timeline?.Dispose();timeline=new Timeline(dir);playbackFolder=dir;
            replay=rows;clock=0;speed=1;freeze=false;
            side=timeline.Info.hand==SeatedHandSide.Right?1:0;
            task=timeline.Info.task;contact=timeline.Info.contact;desk.Place();VisualSource();
            Page(ScreenMode.Replay);Playback(0);
        }
        public void Playback(float dt)
        {
            if(freeze)return;
            clock+=dt*speed;
            timeline.Advance(clock);
            if(timeline.Count>0){
                var row=replay[timeline.Count-1];
                for(int i=0;i<2;i++){
                    wrist[i].gameObject.SetActive((i==0?row.validL:row.validR)||row.mirrored&&i!=side);
                    WriteWrist(i,new Pose(desk.root.TransformPoint(i==0?row.left+row.displayShiftL:row.right+row.displayShiftR),desk.root.rotation*(i==0?row.rotL:row.rotR)));
                    Driver(i).SetControls(i==0?timeline.ChannelsL:timeline.ChannelsR);
                    Array.Copy(i==0?timeline.Left:timeline.Right,bends[i],5);
                }
            }
            if(timeline.Ended){freeze=true;note="回放完成   "+timeline.Session.Done+" 次 · 记录重算一致";}
        }
        void Adjust(float height,float range)
        {
            below=Mathf.Clamp(below+height,.28f,.62f);distance=Mathf.Clamp(distance+range,.29f,.59f);
            Position(false);
        }
        void FitWrist()
        {
            var raw=history[side].Latest;
            if(!raw.valid||now-raw.time>.15||wristMode!=WristInput.Optical){note="需要当前光学腕姿";return;}
            var flat=desk.Mark(side);
            flat.rotation=desk.root.rotation*Quaternion.Euler(0,side==1?-12:12,0);
            flat.position-=Vector3.up*.048f;
            if(!fit[side].Align(raw.pose,Local(flat))){note="偏移过大，请对准同侧标记";return;}
            PlayerPrefs.SetString(Key(side),JsonUtility.ToJson(fit[side]));PlayerPrefs.Save();note=SideName+"腕姿已标定";
        }
        float[] open;
        string openKey;
        void FitDigits(bool closed)
        {
            if(!OpticalDigits||!Optical(side).IsTracked||now-Optical(side).UpdatedAt>.15){note="请选光学手指并完整展示手掌";return;}
            if(!window.Read(now,out var a)){note="保持手型半秒再采集";return;}
            window.Reset();
            if(!closed)for(int i=0;i<5;i++)if(a[i]>.35f){note="请再伸展"+Names[i]+"，重新采集张开";return;}
            if(!closed){open=a;openKey=FingerKey(side);note="已采集张开，请握合";return;}
            if(open==null||openKey!=FingerKey(side)){note="请先采集张开";return;}
            for(int i=0;i<5;i++)if(a[i]-open[i]<.25f){note=Names[i]+"跨度不足，请重新握合";return;}
            var fitDraft=new FitProfile{key=openKey,version=Guid.NewGuid().ToString("N"),open=open,closed=a};
            try{rig.Fit[side]=CalibrationStore.CommitOptical(FingerFile(side),openKey,fitDraft);open=null;note="五指范围已保存";}
            catch(InvalidDataException){note="标定跨度不足，请重新采集";}
        }
        public void Act(string key)
        {
            if(key=="visual"){
                View=(GloveView)(((int)View+1)%3);
                if(!wear[0]||!wear[1]){View=GloveView.Bare;note=(!wear[0]?"左":"右")+"手模型缺失";}
                return;
            }
            note="";
            switch(key){
                case "ball":QuickGrip(true);break;
                case "gripSide":side=1-side;QuickGrip(true);break;
                case "reach":QuickGrip(true);Page(ScreenMode.Align);break;
                case "stationary":QuickGrip(false);Page(ScreenMode.Align);break;
                case "task":Page(ScreenMode.Tasks);break;
                case "t0":case "t1":case "t2":case "t3":case "t4":
                    task=(Exercise)(key[1]-'0');if(Dual&&Follow)digits=DigitInput.Demo;Configure();break;
                case "side":side=1-side;Configure();break;
                case "mode":if(wristMode==WristInput.Fixed||task!=Exercise.Ball&&task!=Exercise.Opposition){note="当前仅支持屈伸";return;}
                    contact=!contact;Configure();break;
                case "wrist":wristMode=(WristInput)(((int)wristMode+1)%3);Configure();break;
                case "digits":digits=(DigitInput)(((int)digits+1)%6);
                    if(digits==DigitInput.Manual&&!simulation)digits=DigitInput.Device;
                    Configure();break;
                case "settings":Page(ScreenMode.Settings);break;
                case "home":Configure();break;
                case "align":Page(ScreenMode.Align);break;
                case "set":Position(true);Page(log==null?ScreenMode.Confirm:ScreenMode.Paused);break;
                case "begin":Begin();break;
                case "pause":Interrupt("pause");break;
                case "resume":Resume();break;
                case "end":Page(ScreenMode.Stop);break;
                case "cancel":Page(ScreenMode.Paused);break;
                case "stop":Finish("stopped");break;
                case "again":Configure();Page(ScreenMode.Align);break;
                case "debug":debug=!debug;if(!simulation)Interrupt("pause");break;
                case "higher":Adjust(-.02f,0);break;
                case "lower":Adjust(.02f,0);break;
                case "far":Adjust(0,.025f);break;
                case "near":Adjust(0,-.025f);break;
                case "fit":FitWrist();break;
                case "open":FitDigits(false);break;
                case "closed":FitDigits(true);break;
                case "resetFit":PlayerPrefs.DeleteKey(Key(side));open=null;window.Reset();rig.Fit[side]=OpticalDigits?DefaultResponse(FingerKey(side)):null;fit[side]=new WristFit{side=side,source=wristMode.ToString()};
                    if(File.Exists(FingerFile(side)))File.Move(FingerFile(side),FingerFile(side)+"."+DateTime.UtcNow.Ticks+".bak");note="已恢复默认标定";break;
                case "replay":Replay(Last??VrRecord.Sample(exampleData,Root));break;
                case "example":Replay(VrRecord.Sample(exampleData,Root));break;
                case "repeat":Replay(playbackFolder);break;
                case "freeze":freeze=!freeze;note=freeze?"回放暂停":"";break;
                case "fast":speed=speed==1?2:1;break;
                case "export":VrRecord.Export(Last,Path.Combine(Root,"Exports"));note="已校验并导出至 Exports";break;
            }
        }
    }
}
