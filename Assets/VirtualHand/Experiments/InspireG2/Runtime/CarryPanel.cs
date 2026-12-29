using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    public partial class InspireLab
    {
        bool carryPanel;
        public void StartCarry(bool cylinder=false)=>StartCarry(cylinder,cylinder);

        public void StartCarry(bool cylinder,bool freeWrist)
        {
            setup=new Setup{movable=true,wrap=cylinder,freeReturn=cylinder&&freeWrist,fixture=cylinder?Fixture.Cylinder:Fixture.Foam,
                diameter=.038f,thickness=cylinder?.10f:.026f};
            knobs=new float[13];pinch=0;
            Switch(Feed.Manual);carryPanel=true;debug=calib=false;speed=1;
            ResetView(20,false);view.pitch=11;view.distance=.232f;
            notice="先抓紧，等到对夹或包覆，再抬起。青色落区距起点 100 mm";
        }

        public void CloseLoad(bool two=false)
        {
            if(!setup.movable||source!=Feed.Manual)return;
            setup.request=setup.wrap?"Wrap":two?"PinchIK":"Tripod";
            var center=ContactGeometry.Center(setup)+(shown?.motion?.Relative??Vector3.zero);
            if(shown?.motion!=null)center=Quaternion.Inverse(shown.motion.Attitude)*center;
            knobs=setup.wrap?GraspPose.Wrap(model,setup,center):two?GraspPose.Pinch(model,setup,center):GraspPose.Tripod(model,setup,center);
        }
        public void OpenLoad()
        {
            if(!setup.movable||source!=Feed.Manual)return;
            setup.request="Release";knobs=new float[13];pinch=0;
        }
        public void HandTarget(Vector3 meters)
        {
            if(!setup.movable||source!=Feed.Manual||!Retarget.Finite(meters))return;
            setup.handGoal=new Vector3(Clamp(meters.x,-.08f,.08f),Clamp(meters.y,-.18f,.18f),Clamp(meters.z,0,.16f));
        }
        void TransportPanel()
        {
            T(23,283,"移动物体   /   离线仿真",15,teal);
            if(Btn(23,315,90,"泡棉 26",!setup.wrap)&&setup.wrap)StartCarry(false);
            if(Btn(117,315,90,"圆柱 38",setup.wrap)&&!setup.wrap)StartCarry(true);
            if(Btn(211,315,86,"重置"))StartCarry(setup.wrap,setup.freeReturn);
            if(setup.wrap)
            {
                if(Btn(23,349,90,setup.freeReturn?"切固定·重置":"切自由·重置"))
                    StartCarry(true,!setup.freeReturn);
            }
            else if(Btn(23,349,90,"双指捏"))CloseLoad(true);
            if(Btn(117,349,90,setup.wrap?"包覆":"三指捏"))CloseLoad();
            if(Btn(211,349,86,"松开"))OpenLoad();
            var goal=setup.handGoal;
            if(Btn(23,383,90,"抬起"))goal.z=.08f;
            if(Btn(117,383,90,"右移"))goal.y=.10f;
            if(Btn(211,383,86,"放下"))goal.z=0;
            float Adjust(int y,string label,float v,float lo,float hi,string format)
            {
                T(23,y,label+"   "+v.ToString(format),13);
                return Slider(141,y,151,v,lo,hi);
            }
            T(23,419,setup.wrap?(setup.freeReturn?"自由腕目标 / mm":"固定腕目标 / mm"):"腕台目标 / mm",14,teal);
            if(setup.wrap && Btn(166,415,61,"73 mm")){goal.x=-.023f;goal.y=.073f;}
            if(setup.wrap && Btn(232,415,65,"回零"))goal=Vector3.zero;
            goal.z=.001f*Adjust(446,"高度",goal.z*1000,0,160,"F0");
            goal.y=.001f*Adjust(476,"左右",goal.y*1000,-180,180,"F0");
            goal.x=.001f*Adjust(506,"前后",goal.x*1000,-80,80,"F0");
            HandTarget(goal);
            setup.friction=Adjust(542,"静摩擦系数",setup.friction,0,1.5f,"F2");
            setup.mass=Clamp(.001f*Adjust(572,"质量 g",setup.mass*1000,10,1000,"F0"),.01f,1);
            if(Btn(23,606,134,"降低摩擦至 0.02"))setup.friction=.02f;
            if(Btn(163,606,134,"恢复摩擦至 0.85"))setup.friction=.85f;
            if(Btn(23,642,274,"返回固定夹具"))
            {
                setup=new Setup();SetPinch(.2f);Switch(Feed.Manual);speed=1;carryPanel=debug=calib=false;ResetView(24,false);
            }
            if (setup.wrap && setup.request=="Release")
            {
                var check = WrapReturnCheck.Measure(shown);
                string info=shown?.motion!=null && Abs(shown.motion.pitchRad)>.001f
                    ? $"自由腕避让 {shown.motion.pitchRad*Rad2Deg:F1}°"+(check.Blocked?" · 固定腕受阻":"")
                    : check.Caption();
                T(23,676,info,13,check.PalmClear ? teal : amber,274);
            }
            else T(23,676,paused?"已暂停，改动将在下一帧生效":"换物体或重置会结束当前录制",13,muted);
        }
        static string Status(MotionFrame m)
        {
            if(m.slipping&&!m.dropped)return "相对滑移";
            if(m.grip)return m.supported?"已抓紧 · 仍在台面":Abs(m.velocity.y)>.008f?"搬运中":"已抬离台面";
            if(m.state=="Dropped")return m.supported?"掉落 · 已触地":"失握掉落";
            if(m.state=="Released")return m.supported?"松开 · 已触地":"已松开";
            return m.supported?"台面支撑":"自由下落";
        }
        void CarryReadout(MotionFrame m)
        {
            T(336,577,Status(m),17,m.grip&&!m.slipping?teal:amber,170);
            T(510,577,$"离台  {m.position.z*1000:F1} mm    横移  {m.position.y*1000:F1} mm    滑移  {m.slip*1000:F1} mm",15,Color.white,410);
            T(336,607,$"腕台高  {m.hand.z*1000:F1} mm    物速  {m.velocity.magnitude*1000:F0} mm/s    静摩擦上限  {m.limitN:F2} N    触点  {m.contacts}",14,muted,582);
        }
    }
}
