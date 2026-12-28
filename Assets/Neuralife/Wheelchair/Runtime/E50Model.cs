using System.Collections.Generic;
using UnityEngine;
using Ring = Neuralife.Wheelchair.E50ModelMesh.Ring;

namespace Neuralife.Wheelchair
{
    // Independent E50 preview, in axle space (+Z forward, +X right). Only profile
    // anchors are calibration inputs. Trim and linkages are illustrative, not CAD.
    public sealed class E50Model : MonoBehaviour
    {
        static readonly Color32 Tyre = new Color32(32,36,42,18);
        static readonly Color32 Tread = new Color32(53,59,66,24);
        static readonly Color32 Carbon = new Color32(43,54,65,65);
        static readonly Color32 Alloy = new Color32(153,169,177,138);
        static readonly Color32 Rim = new Color32(205,215,220,175);
        static readonly Color32 Blue = new Color32(41,113,154,96);
        static readonly Color32 Amber = new Color32(245,142,45,70);
        static readonly Color32 Foam = new Color32(48,56,68,26);
        static readonly Color32 Weave = new Color32(74,83,94,20);
        static readonly Color32 Light = new Color32(92,222,229,83);
        static readonly Color32 Red = new Color32(234,80,49,45);
        static readonly Vector3 X=Vector3.right, Y=Vector3.up, Z=Vector3.forward;
        static Vector3 V(float x,float y,float z) => new Vector3(x,y,z);
        readonly List<Mesh> generated = new List<Mesh>();
        Material coating;

        static Transform Node(Transform parent,string label,Vector3 offset)
        {
            var t=new GameObject(label).transform;
            t.SetParent(parent,false);
            t.localPosition=offset;
            return t;
        }

        void Finish(E50ModelMesh part, Transform anchor)
            => generated.Add(part.Finish(anchor,coating));

        void OnDestroy()
        {
            foreach(var m in generated) Dispose(m);
            Dispose(coating);
        }

        static void Dispose(Object asset)
        {
            if(!asset) return;
            if(Application.isPlaying) Destroy(asset);
            else DestroyImmediate(asset);
        }

        public static OrbitRig Build(Transform axle, WheelchairProfile p)
        {
            var root=Node(axle,"E50 Preview",Vector3.zero);
            var model=root.gameObject.AddComponent<E50Model>();
            // The stereo vertex-colour shader is included by the existing Resources material.
            model.coating=new Material(Shader.Find("Neuralife/Orbit")) {name="E50 trim"};
            var rig=root.gameObject.AddComponent<OrbitRig>();
            rig.seat=Node(root,"SeatAnchor",Y*p.seatHeight);
            rig.eye=Node(root,"EyeAnchor",Y*p.eyeHeight);
            rig.pelvis=Node(root,"PelvisAnchor",V(0,p.seatHeight+.096f,.036f));
            rig.drives=new Transform[2];
            rig.rollers=new Transform[2];
            rig.swivels=System.Array.Empty<Transform>();
            rig.wrists=new Transform[2];
            rig.soles=new Transform[2];
            rig.hinges=new Transform[2];
            model.Chassis(p);
            model.Upholstery(p);
            model.Controller(p.controllerOrigin,rig);
            for(int i=0;i<2;i++)
            {
                int side=2*i-1;
                string suffix=i==0?"_L":"_R";
                rig.wrists[i]=Node(root,"Wrist"+suffix,
                    V(side*p.controllerOrigin.x,p.controllerOrigin.y+.044f,p.controllerOrigin.z-.091f));
                rig.drives[i]=Node(root,"Drive"+suffix,V(side*p.track*.5f,p.radius,0));
                rig.rollers[i]=Node(root,"Omni"+suffix,V(side*p.frontTrack*.5f,p.frontRadius,p.wheelbase));
                model.DriveWheel(p,side,rig.drives[i]);
                model.OmniWheel(p.frontRadius,side,rig.rollers[i]);
                model.Footplate(p,rig,i,side,suffix);
            }
            rig.Bind(axle,p);
            return rig;
        }

        // Axial ring sections are given from inboard to outboard. The two wheels
        // are mirrored by reversing their local construction axis (no negative scale).
        void DriveWheel(WheelchairProfile p,int side,Transform anchor)
        {
            var m=new E50ModelMesh();
            float r=p.radius, w=(p.width-p.track)*.5f;
            var n=side*X;
            m.Turn(Vector3.zero,n,Tyre,48,true,
                new Ring(-w*.92f,r*.68f),new Ring(-w,r*.82f),new Ring(-w*.81f,r*.94f),
                new Ring(-w*.48f,r),new Ring(w*.48f,r),new Ring(w*.81f,r*.94f),
                new Ring(w,r*.82f),new Ring(w*.92f,r*.68f));
            m.Turn(Vector3.zero,n,Alloy,40,true,
                new Ring(-w*.87f,r*.61f),new Ring(-w*.87f,r*.72f),
                new Ring(w*.98f,r*.72f),new Ring(w*.98f,r*.61f));
            m.Turn(Vector3.zero,n,Blue,40,true,
                new Ring(w*.98f,r*.628f),new Ring(w*.98f,r*.672f),
                new Ring(w,r*.672f),new Ring(w,r*.628f));
            m.Rod(-n*w,n*w*.75f,r*.32f,Carbon,28);
            m.Rod(n*w*.7f,n*w*.92f,r*.245f,Alloy,24);
            m.Rod(n*w*.91f,n*w*.992f,r*.172f,Carbon,24);
            m.Rod(n*w*.99f,n*w,r*.096f,Blue,20);
            for(int k=0;k<6;k++)
            {
                var q=Quaternion.AngleAxis(60*k,n);
                m.Rod(n*w*.66f+q*Y*(r*.18f),n*w*.66f+q*Y*(r*.65f),r*.071f,Alloy,8);
                m.Rod(n*w*.66f+q*Y*(r*.36f),n*w*.66f+q*V(0,r*.57f,r*.29f*side),r*.04f,Alloy,8);
                m.Rod(n*w*.90f+q*Y*(r*.212f),n*w*.97f+q*Y*(r*.212f),.0036f,Tyre,8);
            }
            for(int k=0;k<36;k++)
            {
                var q=Quaternion.AngleAxis(10*k,n);
                foreach(int s in new[]{-1,1})
                {
                    var c=q*Y*(r*.994f);
                    m.Rod(c+n*(s*w*.06f),c+n*(s*w*.52f)+q*Z*.009f,.0014f,Tread,6);
                }
            }
            Finish(m,anchor);
        }

        void OmniWheel(float r,int side,Transform anchor)
        {
            var m=new E50ModelMesh();
            var n=X*side;
            // Closely spaced staggered rollers; axes are tangent to each of the two rings.
            // Their envelope spins about X. Individual transverse slip is not measured.
            m.Rod(-n*.041f,n*.037f,r*.31f,Carbon,24);
            m.Rod(n*.034f,n*.041f,r*.235f,Alloy,24);
            m.Rod(n*.040f,n*.042f,r*.14f,Blue,18);
            m.Turn(Vector3.zero,n,Carbon,36,true,new Ring(-.028f,r*.57f),
                new Ring(-.028f,r*.735f),new Ring(.028f,r*.735f),new Ring(.028f,r*.57f));
            m.Turn(Vector3.zero,n,Alloy,36,true,new Ring(.027f,r*.58f),
                new Ring(.027f,r*.628f),new Ring(.031f,r*.628f),new Ring(.031f,r*.58f));
            for(int i=0;i<8;i++)
            {
                var q=Quaternion.AngleAxis(45*i,n);
                m.Rod(n*.016f+q*Y*(r*.24f),n*.016f+q*Y*(r*.60f),r*.084f,Blue,8);
            }
            for(int i=0;i<24;i++)
            {
                var q=Quaternion.AngleAxis(i*15,n);
                var unit=q*Y;
                var tangent=q*Z;
                var c=unit*(r-.02f)+n*(i%2==0?.021f:-.021f);
                float half=(r-.02f)*.249f;
                m.Rod(unit*(r*.66f),unit*(r-.02f),.007f,Alloy,7);
                m.Rod(c-n*(Vector3.Dot(c,n)),c,.006f,Alloy,7);
                m.Turn(c,tangent,Tread,10,false,
                    new Ring(-half,.011f),new Ring(-half*.72f,.017f),
                    new Ring(0,.020f),new Ring(half*.72f,.017f),new Ring(half,.011f));
            }
            Finish(m,anchor);
        }

        void Footplate(WheelchairProfile p,OrbitRig rig,int i,int side,string suffix)
        {
            Vector3 sole=V(side*p.soleRight.x,p.soleRight.y,p.soleRight.z);
            float depth=p.length-p.rearExtent-sole.z;
            Vector3 pivot=sole-V(0,.014f,depth-.009f);
            var hinge=rig.hinges[i]=Node(transform,"Hinge"+suffix,pivot);
            Vector3 top=sole-pivot;
            rig.soles[i]=Node(hinge,"Sole"+suffix,top);
            var m=new E50ModelMesh();
            m.Panel(top-Y*.015f,V(.170f,.024f,2*depth),Carbon,.009f,null,20);
            m.Panel(top-Y*.006f,V(.159f,.007f,2*depth-.018f),Tyre,.003f);
            for(int k=-5;k<=5;k++)
                m.Panel(top-Y*.002f+Z*(k*depth*.153f),V(.148f,.004f,.006f),Weave,.001f,null,8);
            m.Rod(-X*.081f,X*.081f,.012f,Alloy,14);
            m.Panel(top+Z*(depth-.003f)-Y*.014f,V(.078f,.008f,.005f),Amber,.001f);
            Finish(m,hinge);
        }

        static void Coil(E50ModelMesh m, Vector3 lower, Vector3 upper)
        {
            var axis=upper-lower;
            var normal=Vector3.Cross(axis.normalized,X);
            m.Rod(lower,upper,.009f,Alloy);
            m.Rod(lower,lower+.26f*axis,.015f,Carbon);
            m.Rod(upper-.13f*axis,upper,.018f,Carbon);
            Vector3 Helix(float t)
            {
                float phase=t*2*Mathf.PI*6;
                return lower+(.20f+.69f*t)*axis+
                    .0175f*(Mathf.Cos(phase)*X+Mathf.Sin(phase)*normal);
            }
            var a=Helix(0);
            for(int j=1;j<=48;j++)
            {
                var b=Helix(j/48f);
                // Slight overlap closes the joint between adjacent turns.
                m.Rod(a-(b-a)*.08f,b+(b-a)*.08f,.0038f,Amber,6);
                a=b;
            }
        }

        void Chassis(WheelchairProfile p)
        {
            var m=new E50ModelMesh();
            float seat=p.seatHeight;
            var control=p.controllerOrigin;
            // Removable battery tray, protective rails, keyway and pull.
            m.Panel(V(0,.227f,.037f),V(.367f,.122f,.292f),Carbon,.023f,null,20);
            m.Panel(V(0,.230f,-.112f),V(.284f,.097f,.024f),Tyre,.009f);
            m.Panel(V(0,.240f,-.127f),V(.139f,.047f,.011f),Weave);
            m.Panel(V(0,.240f,-.134f),V(.102f,.021f,.009f),Carbon);
            m.Rod(V(-.098f,.233f,-.122f),V(-.098f,.233f,-.130f),.011f,Rim);
            m.Rod(V(-.189f,.172f,.168f),V(.189f,.172f,.168f),.014f,Alloy);
            m.Rod(V(-.214f,seat-.095f,.255f),V(.214f,seat-.095f,.255f),.015f,Carbon);
            m.Rod(V(-.227f,seat-.095f,-.075f),V(.227f,seat-.095f,-.075f),.017f,Carbon);
            for(int s=-1;s<=1;s+=2)
            {
                var n=X*s;
                var drive=V(s*(p.track-p.width*.5f),p.radius,0);
                var front=V(s*(p.frontTrack*.5f-.057f),p.frontRadius,p.wheelbase);
                var upperRear=V(s*.204f,seat-.096f,-.073f);
                var upperFront=V(s*.204f,seat-.097f,.255f);
                var lower=V(s*.191f,.204f,.218f);
                // Inboard hub motors and two crossing links of each folding side assembly.
                m.Rod(V(s*.177f,p.radius,0),drive+n*.007f,.064f,Carbon,24);
                m.Rod(drive-n*.015f,drive+n*.003f,.068f,Alloy,24);
                m.Rod(drive-n*.025f,lower,.020f,Carbon);
                m.Rod(upperRear,upperFront,.019f,Blue);
                m.Rod(drive-n*.021f,upperFront,.016f,Alloy);
                m.Rod(upperRear-n*.018f,lower-n*.013f,.019f,Blue);
                m.Rod(upperRear,drive-n*.023f,.016f,Carbon);
                m.Rod(lower,upperFront,.015f,Carbon);
                m.Rod(lower-n*.012f,lower+n*.020f,.028f,Carbon,18);
                m.Rod(lower+n*.02f,lower+n*.024f,.015f,Alloy,16);
                m.Rod(lower+n*.024f,lower+n*.027f,.008f,Tyre,8);

                // Passive omni-wheel mount. The spring is ornamental, not a load sensor.
                m.Rod(lower,front,.019f,Blue);
                m.Rod(front-n*.019f,front+n*.02f,.033f,Alloy,20);
                m.Rod(front-n*.024f,front-n*.019f,.019f,Carbon,16);
                var shock=Vector3.Lerp(lower,front,.44f);
                var tower=upperFront+V(s*.020f,0,.047f);
                m.Rod(upperFront,tower,.018f,Carbon);
                m.Rod(shock,shock+n*.043f,.016f,Alloy);
                Coil(m,shock+n*.033f,tower+n*.007f);
                m.Rod(tower-n*.009f,tower+n*.03f,.022f,Blue,16);
                m.Rod(tower+n*.03f,tower+n*.034f,.010f,Rim,8);

                // Rear anti-tip wheel is normally clear of the ground.
                var anti=V(s*.165f,.057f,-p.rearExtent+.04f);
                var pivot=V(s*.187f,.143f,-.059f);
                m.Rod(drive-n*.031f,pivot,.016f,Carbon);
                m.Rod(pivot,anti-n*.023f,.012f,Alloy);
                m.Rod(anti-n*.026f,anti+n*.017f,.015f,Alloy);
                m.Rod(anti-n*.016f,anti+n*.016f,.04f,Tyre,20);
                m.Rod(anti+n*.016f,anti+n*.018f,.021f,Carbon,16);
                // Split folding foot supports.
                float half=p.length-p.rearExtent-p.soleRight.z;
                var foot=V(s*p.soleRight.x,p.soleRight.y-.014f,p.soleRight.z-half+.009f);
                var post=V(s*p.soleRight.x,seat-.095f,.255f);
                m.Rod(post,foot,.014f,Alloy);
                m.Rod(post+n*.045f,foot+n*.045f,.009f,Carbon);
                var calf=Vector3.Lerp(post,foot,.55f);
                m.Panel(calf,V(.152f,.092f,.037f),Foam,.014f,Quaternion.Euler(-32,0,0));

                // Seat recline pivot, curved folding support, arm pad and side latch.
                float x=s*control.x;
                var joint=V(s*.223f,seat-.053f,-.094f);
                var elbow=V(x,control.y-.052f,-.070f);
                m.Rod(upperRear,joint,.022f,Carbon);
                m.Rod(joint,elbow,.018f,Blue);
                m.Rod(joint+n*.015f,elbow+n*.015f,.010f,Alloy);
                m.Rod(joint-n*.025f,joint+n*.031f,.037f,Carbon,20);
                m.Rod(joint+n*.031f,joint+n*.041f,.025f,Blue,18);
                m.Rod(joint+n*.042f,joint+n*.044f,.011f,Rim,8);
                float frontPad=control.z-(s>0?.065f:.036f);
                float armLen=frontPad+.115f;
                var pad=V(x,control.y-.025f,frontPad-armLen*.5f);
                m.Panel(pad-Y*.020f,V(.078f,.026f,armLen-.01f),Carbon,.010f,null,20);
                m.Panel(pad-Y*.007f,V(.084f,.006f,armLen-.01f),Blue,.002f,null,20);
                m.Panel(pad+Y*.010f,V(.090f,.036f,armLen),Foam,.014f,null,20);
                m.Panel(pad+Y*.024f,V(.077f,.009f,armLen-.027f),Weave,.004f,null,20);
                m.Panel(elbow+n*.034f-Y*.02f,V(.014f,.029f,.061f),Amber,.005f);
                m.Rod(V(s*.216f,seat-.03f,-.077f),V(s*.216f,seat+.375f,-.197f),.013f,Carbon);
                // Damped push handles with two short rear reflectors.
                var elbowTop=V(s*.194f,seat+.50f,-.197f);
                m.Rod(V(s*.216f,seat+.365f,-.194f),elbowTop,.013f,Alloy);
                m.Rod(elbowTop,V(s*.194f,seat+.50f,-p.rearExtent),.017f,Tyre,16);
                m.Rod(elbowTop-Z*.009f,elbowTop-Z*.017f,.018f,Blue,16);
                m.Panel(V(s*.17f,seat+.246f,-.228f),V(.069f,.022f,.018f),Red);
            }
            Finish(m,Node(transform,"Frame",Vector3.zero));
        }

        void Upholstery(WheelchairProfile p)
        {
            var m=new E50ModelMesh();
            var seat=Y*p.seatHeight;
            m.Panel(seat+V(0,-.078f,.081f),V(.458f,.037f,.443f),Carbon,.015f,null,24);
            m.Loft(seat+Z*.081f,Foam,.33f,
                new Ring(-.07f,.209f,.202f),new Ring(-.065f,.228f,.219f),
                new Ring(-.044f,.235f,.225f),new Ring(-.022f,.231f,.223f),
                new Ring(-.006f,.217f,.207f),new Ring(-.002f,.196f,.186f));
            m.Panel(seat+V(0,-.005f,.087f),V(.345f,.010f,.382f),Weave,.004f,null,24);
            for(int s=-1;s<=1;s+=2)
            {
                m.Panel(seat+V(.195f*s,-.004f,.080f),V(.055f,.024f,.369f),Foam,.012f,null,16);
                m.Rod(seat+V(.167f*s,.000f,-.09f),seat+V(.167f*s,.000f,.25f),.0018f,Carbon,8);
            }
            // Curved shell, two floating lumbar pads and softly bolstered upper back.
            m.Loft(seat,Carbon,.59f,new Ring(-.044f,.205f,.030f,-.128f,.027f),
                new Ring(.105f,.224f,.025f,-.165f,.032f),
                new Ring(.252f,.198f,.022f,-.206f,.043f),
                new Ring(.379f,.218f,.021f,-.218f,.050f),
                new Ring(.435f,.172f,.018f,-.224f,.031f));
            m.Loft(seat,Foam,.48f,new Ring(-.012f,.182f,.037f,-.126f,.017f),
                new Ring(.028f,.217f,.051f,-.131f,.028f),
                new Ring(.129f,.205f,.057f,-.143f,.030f),
                new Ring(.161f,.189f,.050f,-.153f,.022f),
                new Ring(.168f,.168f,.039f,-.153f,.024f));
            m.Loft(seat,Foam,.50f,new Ring(.172f,.161f,.038f,-.159f,.022f),
                new Ring(.195f,.193f,.047f,-.169f,.029f),
                new Ring(.347f,.221f,.048f,-.189f,.058f),
                new Ring(.419f,.199f,.044f,-.205f,.049f),
                new Ring(.457f,.163f,.037f,-.211f,.024f),
                new Ring(.462f,.143f,.026f,-.212f,.024f));
            m.Loft(seat,Weave,.49f,new Ring(.188f,.090f,.008f,-.120f,.010f),
                new Ring(.215f,.122f,.016f,-.126f,.014f),
                new Ring(.345f,.147f,.020f,-.142f,.024f),
                new Ring(.416f,.123f,.016f,-.160f,.019f),
                new Ring(.432f,.093f,.009f,-.165f,.015f));
            m.Loft(seat,Weave,.48f,new Ring(.011f,.095f,.013f,-.100f,.008f),
                new Ring(.033f,.119f,.020f,-.090f,.010f),
                new Ring(.114f,.115f,.021f,-.098f,.009f),
                new Ring(.150f,.103f,.018f,-.103f,.007f));
            for(int s=-1;s<=1;s+=2)
            {
                for(int i=0;i<5;i++)
                {
                    float h=.229f+i*.028f;
                    float z=-.110f-(h-.215f)*.012f/.130f;
                    var a=seat+V(s*.021f,h,z+.0007f);
                    var b=seat+V(s*.059f,h,z+.0036f);
                    var c=seat+V(s*.098f,h,z+.009f);
                    m.Rod(a,b,.00165f,Foam,8);
                    m.Rod(b,c,.00165f,Foam,8);
                }
            }
            m.Panel(seat+V(0,.271f,-.227f),V(.270f,.194f,.035f),Carbon,.016f,Quaternion.Euler(-6f,0,0),20);
            m.Panel(seat+V(0,.371f,-.243f),V(.273f,.012f,.019f),Blue);
            m.Panel(seat+V(0,.397f,-.245f),V(.084f,.011f,.006f),Rim);
            Finish(m,Node(transform,"Seat and back",Vector3.zero));
        }

        void Controller(Vector3 mount,OrbitRig rig)
        {
            rig.controller=Node(transform,"ControllerAnchor",mount);
            var m=new E50ModelMesh();
            m.Panel(V(0,-.026f,.025f),V(.098f,.060f,.172f),Carbon,.022f,null,24);
            m.Panel(V(0,-.007f,.025f),V(.098f,.007f,.170f),Blue,.003f,null,24);
            m.Panel(V(0,-.001f,.025f),V(.089f,.011f,.16f),Tyre,.005f,null,24);
            m.Panel(V(0,.004f,.081f),V(.071f,.004f,.031f),Carbon,.001f);
            // Static faceplate artwork, not vehicle speed / battery telemetry.
            for(int key=0;key<3;key++)
            {
                var at=V((key-1)*.026f,.004f,.049f);
                m.Rod(at,at+Y*.004f,.010f,key==1?Blue:Weave,16);
                if(key==1)
                {
                    Vector3 Arc(int segment) => at+Y*.0042f+
                        Quaternion.AngleAxis(38+segment*(284f/16),Y)*Z*.0042f;
                    for(int segment=0;segment<16;segment++)
                        m.Rod(Arc(segment),Arc(segment+1),.00065f,Rim,6);
                    m.Panel(at+V(0,.0042f,.003f),V(.0013f,.001f,.006f),Rim,.0002f,null,8);
                }
                else
                {
                    m.Panel(at+Y*.0042f,V(.009f,.0008f,.0016f),Rim,.0002f,null,8);
                    if(key==2)m.Panel(at+Y*.0042f,V(.0016f,.001f,.009f),Rim,.0002f,null,8);
                }
            }
            m.Panel(V(0,.006f,.081f),V(.039f,.001f,.002f),Light,.0004f);
            m.Turn(Vector3.zero,Y,Carbon,24,false,new Ring(0,.031f),new Ring(.007f,.034f),
                new Ring(.013f,.026f),new Ring(.016f,.027f),new Ring(.022f,.018f),
                new Ring(.025f,.019f),new Ring(.029f,.009f));
            Finish(m,rig.controller);
            rig.handle=Node(transform,"Handle",mount);
            m=new E50ModelMesh();
            m.Rod(Vector3.zero,Y*.073f,.0074f,Alloy,18);
            Finish(m,Node(rig.handle,"Stem",Vector3.zero));
            rig.grip=Node(rig.handle,"Grip",Y*.083f);
            m=new E50ModelMesh();
            // Preserve the engaged Elena grasp envelope, independent of the throw.
            m.Turn(Vector3.zero,Y,Tyre,24,false,new Ring(-.0205f,.009f),
                new Ring(-.017f,.0131f),new Ring(.007f,.0131f),
                new Ring(.017f,.012f),new Ring(.0205f,.009f));
            Finish(m,rig.grip);
            m=new E50ModelMesh();
            m.Rod(-Y*.002f,Y*.002f,.010f,Amber,20);
            Finish(m,Node(rig.handle,"Top",Y*.103f));
        }
    }
}
