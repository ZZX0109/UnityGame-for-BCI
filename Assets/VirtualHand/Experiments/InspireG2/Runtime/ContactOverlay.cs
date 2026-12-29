using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    public partial class InspireLab
    {
        bool debug;
        int radiusOption=1,offsetOption;
        const string Missing="—";
        static readonly string[] digits={"拇指","食指","中指","环指","小指","掌 1","掌 2","掌 3"};
        public void Trial(string action)
        {
            if(source!=Feed.Manual)return;
            if(setup.movable){if(action=="Release")OpenLoad();return;}
            calib=false;debug=true;
            setup.selfTest=false;
            notice="每次先点起点并等到位，再选动作。夹具固定，不评估提起或滑移";
            if(action=="Release")
            {
                // Pinch(0) still bends index MCP. From the grazing pose its first
                // two steps would drive the pad ~4.7 mm into the box edge.
                // Release toward neutral through the same swept collision gate.
                knobs=new float[13];pinch=0;
            }
            else
            {
                setup.wrap=action=="Wrap";setup.fixture=setup.wrap?Fixture.Cylinder:Fixture.Foam;
                setup.diameter=setup.wrap?.030f+radiusOption*.008f:.038f;
                setup.thickness=setup.wrap?.1f:.026f;
                setup.eccentricity=(action=="Wrap"||action=="Tripod")?(offsetOption==2?.030f:offsetOption*.008f):0;
                if(action=="Open"||action=="Start"||action=="Approach")setup.fixture=Fixture.Air;
                switch(action)
                {
                    case "Open":knobs=new float[13];pinch=0;break;
                    case "Start":SetPinch(0);break;
                    case "Approach":case "Edge":
                        knobs=new float[13];knobs[4]=.6f;knobs[5]=.15f;knobs[9]=action=="Edge"?.77f:.70f;
                        selected=9;pinch=0;break;
                    case "Pinch":pinch=1;knobs=GraspPose.Pinch(model,setup);break;
                    case "Tripod":knobs=GraspPose.Tripod(model,setup);break;
                    case "Wrap":knobs=GraspPose.Wrap(model,setup);break;
                }
            }
            setup.request=action=="Pinch"?"PinchIK":action;
        }
        void GeometryHeader()
        {
            var y=shown?.feedback;var config=shown?.setup;
            var contacts=y?.valid==true?y.contacts:null;
            ContactSample At(int i)=>contacts!=null&&i<contacts.Length&&contacts[i].valid?contacts[i]:null;
            string Mm(float meters)=>(1000*meters).ToString("0.00");
            var middle=At(2);
            T(330,90,"请求  "+(string.IsNullOrEmpty(config?.request)?"自由输入":config.request)+
                "    /    中指间隙  "+(middle==null?Missing:Mm(middle.gap)+" mm"),14,teal,390);
            T(728,90,"反馈  "+(y?.stamp>=0?y.stamp.ToString("F3")+" s":Missing),13,muted,190);
        }
        void GeometryPanel(float scale)
        {
            var y=shown?.feedback;var config=shown?.setup;
            var contacts=y?.valid==true?y.contacts:null;
            ContactSample At(int i)=>contacts!=null&&i<contacts.Length&&contacts[i].valid?contacts[i]:null;
            string Mm(float meters)=>(1000*meters).ToString("0.00");
            T(24,284,"mm",13,muted);T(83,284,"候选",13,muted);T(152,284,"最终",13,muted);T(223,284,"压入趋势",13,muted);
            for(int i=0;i<8;i++)
            {
                int row=309+21*i;
                var p=At(i);
                Color color=p==null?muted:p.touching?amber:teal;
                T(24,row,digits[i],13,color);T(83,row,p==null?Missing:Mm(p.candidateGap),13,color);
                T(152,row,p==null?Missing:Mm(p.gap),13,color);T(223,row,p==null?Missing:Mm(p.compression),13,color);
            }
            int phalanx=0;bool thumb=false;
            if(contacts!=null)for(int i=0;i<contacts.Length;i++)
            {
                var c=At(i);if(c==null||i>=8&&!c.touching)continue;
                if(i>=8){phalanx++;thumb|=c.finger==0;}
                Vector2 Project(Vector3 v)
                {
                    var p=cam.WorldToScreenPoint(stand.TransformPoint(FK.World(config.movable?shown.motion.hand+shown.motion.Attitude*v:v)));
                    return new Vector2((p.x-Screen.width*.5f)/scale+640,(Screen.height*.5f-p.y)/scale+360);
                }
                var origin=Project(c.center);var point=Project(c.point);
                var rect=new Rect(318,118,625,409);
                float radius=c.radius/cam.orthographicSize*.5f*Screen.height/scale;
                var col=c.touching?amber:teal;
                Vector2 Circle(int k)=>origin+radius*new Vector2(Cos(k*PI/12),Sin(k*PI/12));
                for(int j=1;j<=24;j++)
                {
                    var a=Circle(j-1);var b=Circle(j);
                    if(rect.Contains(a)&&rect.Contains(b)){Line(a,b,ink,3);Line(a,b,col,1.5f);}
                }
                if(!rect.Contains(point)||!rect.Contains(origin))continue;
                Line(origin,point,ink,1.3f);
                Box(point.x-3.5f,point.y-3.5f,7,7,ink);
                Box(point.x-2.5f,point.y-2.5f,5,5,Color.white);
                var tip=Project(c.point+c.normal*.013f);
                if(!rect.Contains(tip))continue;
                Line(point,tip,ink,3.6f);Line(point,tip,amber,1.8f);
                var u=(tip-point).normalized;var v=new Vector2(-u.y,u.x);
                if((tip-point).magnitude>6){Line(tip,tip-5*u+3*v,amber);Line(tip,tip-5*u-3*v,amber);}
            }
            T(24,478,config?.wrap==true?"触及指节代理 "+phalanx+(thumb?" · 含拇指节":" · 无拇指节"):
                "圆环代理球  ·  白点最近点  ·  橙箭头法向",13,muted,278);
            T(24,501,"限位通道   "+(string.IsNullOrEmpty(y?.limits)?"—":y.limits),13,muted);
            GUI.enabled=source==Feed.Manual&&config?.movable!=true;
            if(Btn(22,531,87,"张手起点"))Trial("Open");
            if(Btn(114,531,87,"捏合起点"))Trial("Start");
            if(Btn(206,531,92,"释放"))Trial("Release");
            if(Btn(22,562,64,"预备"))Trial("Approach");
            if(Btn(91,562,64,"擦边"))Trial("Edge");
            if(Btn(160,562,64,"两指"))Trial("Pinch");
            if(Btn(229,562,69,"三指"))Trial("Tripod");
            if(Btn(22,593,87,"直径 "+(30+8*radiusOption)))radiusOption=(radiusOption+1)%3;
            if(Btn(114,593,87,"偏心 "+(offsetOption==2?30:8*offsetOption)))offsetOption=(offsetOption+1)%3;
            if(Btn(206,593,92,"圆柱包覆"))Trial("Wrap");
            for(int i=0;i<2;i++)if(Btn(22+140*i,624,136,i==0?"几何探头":"单区自检",config?.fixture==Fixture.Probe&&config.selfTest==(i==1)))
            {
                setup.fixture=Fixture.Probe;setup.wrap=false;setup.selfTest=i==1;
                setup.request=i==0?"Probe":"Self test";setup.probe=probe;
            }
            GUI.enabled=true;
            T(24,655,"本帧  "+(config==null?Missing:config.fixture==Fixture.Air?"空载":config.fixture+"  "+(config.thickness*1000).ToString("F0")+" mm  偏心 "+Mm(config.eccentricity)),13,teal);
            T(24,679,paused?"已暂停，参数更改下一帧生效":config?.movable==true?"移动物体  /  请在搬运页发指令":"固定支撑  /  抓起与滑移未评估",13,muted);
        }
    }
}
