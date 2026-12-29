using UnityEngine;
using Ring = Neuralife.Wheelchair.E50ModelMesh.Ring;

namespace Neuralife.Wheelchair
{
    public sealed partial class E50Model
    {
#if UNITY_EDITOR
        // Keep audit ranges in original mesh order without adding draw calls.
        public readonly Vector2Int[] FrameArmVertices=new Vector2Int[2];
        public int FrameCableStart { get; private set; }
#endif
        // The pale swept cheeks, battery lid and black frame follow the reference
        // silhouette. All pivot, panel and fastener sizes are illustrative.
        static void Fastener(E50ModelMesh m,Vector3 at,Vector3 n,float r)
        {
            m.Turn(at,n,Alloy,16,false,new Ring(-.002f,r),new Ring(.001f,r),new Ring(.002f,r*.8f));
            m.Rod(at+n*.002f,at+n*.0024f,r*.46f,Tyre,6);
        }

        void Chassis(WheelchairProfile p)
        {
            var m=new E50ModelMesh();
            float seat=p.seatHeight;
            var control=p.controllerOrigin;
            // Ribbed battery enclosure with a recessed seam and overhanging latch lid.
            m.Loft(V(0,0,.100f),Carbon,.24f,new Ring(.159f,.158f,.164f),
                new Ring(.175f,.184f,.187f),new Ring(.292f,.194f,.198f),new Ring(.306f,.19f,.197f));
            m.Panel(V(0,.239f,.289f),V(.344f,.116f,.026f),Alloy,.012f,null,32);
            for(int j=-17;j<=17;j++)
            {
                var point=V(.0082f*j,.238f,.302f);
                var tilt=V(.014f,.047f,0);
                m.Rod(point-tilt,point+tilt,.0016f,Carbon,6);
            }
            m.Panel(V(0,.307f,.10f),V(.393f,.018f,.406f),Tyre,.005f,null,32);
            m.Panel(V(0,.326f,.10f),V(.396f,.028f,.408f),Amber,.009f,null,36);
            m.Panel(V(0,.343f,.10f),V(.374f,.008f,.379f),Carbon,.003f,null,24);
            m.Panel(V(0,.236f,-.103f),V(.268f,.102f,.031f),Tyre,.012f,null,24);
            m.Panel(V(0,.238f,-.12f),V(.141f,.036f,.013f),Carbon);
            m.Rod(V(-.090f,.237f,-.117f),V(-.090f,.237f,-.124f),.010f,Alloy);
            m.Rod(V(-.21f,.17f,.11f),V(.21f,.17f,.11f),.02f,Carbon);
            m.Rod(V(-.183f,.122f,.424f),V(.183f,.122f,.424f),.011f,Carbon,16);
            for(int j=0;j<3;j++)
            {
                float z=-.079f+.144f*j;
                m.Rod(V(-.209f,seat-.107f,z),V(.209f,seat-.107f,z),.012f,Carbon,16);
            }
            for(int s=-1;s<=1;s+=2)
            {
                Vector3 n=X*s;
                var drive=V(s*(p.track-p.width*.5f),p.radius,0);
                var front=V(s*(p.frontTrack*.5f-.057f),p.frontRadius,p.wheelbase);
                var rear=V(s*.206f,seat-.106f,-.081f);
                var baseRail=V(s*.191f,.185f,.234f);
                var pivot=V(s*.216f,seat-.070f,-.096f);
                // Each side member is swept through progressively narrower sections.
                m.Loft(V(s*.209f,0,0),Ivory,.45f,
                    new Ring(.243f,.020f,.034f,.346f),new Ring(.272f,.026f,.043f,.339f),
                    new Ring(.307f,.028f,.055f,.322f),new Ring(.328f,.028f,.074f,.296f),
                    new Ring(.344f,.029f,.108f,.252f),new Ring(.357f,.029f,.150f,.195f),
                    new Ring(.370f,.029f,.211f,.115f),new Ring(.385f,.028f,.204f,.082f),
                    new Ring(.398f,.027f,.167f,.044f),new Ring(.406f,.026f,.113f,-.009f),
                    new Ring(.414f,.021f,.048f,-.081f),new Ring(.416f,.017f,.041f,-.081f));
                m.Rod(rear,drive-n*.024f,.023f,Carbon,20);
                m.Rod(drive-n*.021f,baseRail,.021f,Carbon,20);
                m.Rod(drive-n*.059f,drive+n*.004f,.077f,Carbon,32);
                m.Rod(drive-n*.031f,drive-n*.025f,.078f,Alloy,32);
                m.Rod(rear,pivot,.024f,Carbon);
                m.Rod(baseRail,front,.021f,Carbon,18);
                m.Rod(front-n*.019f,front+n*.019f,.039f,Carbon,24);
                var shoe=V(s*.194f,.249f,.345f);
                m.Rod(shoe,front,.023f,Carbon,20);
                m.Rod(shoe-Y*.008f,shoe+Y*.010f,.025f,Tread,24);
                m.Rod(front, V(s*.178f,.122f,.424f),.017f,Carbon);
                var low=V(s*.180f,.174f,.34f);
                var high=V(s*.180f,.317f,.31f);
                m.Rod(low+n*.017f,low-n*.020f,.017f,Carbon,18);
                m.Rod(high+n*.030f,high-n*.020f,.019f,Carbon,18);
                Coil(m,low,high);
                Fastener(m,V(s*.237f,.376f,.004f),n,.0055f);
                Fastener(m,V(s*.237f,.340f,.290f),n,.0055f);

                // Anti-tip roller and folding foot support.
                var anti=V(s*.165f,.057f,-p.rearExtent+.04f);
                m.Rod(drive-n*.031f,anti-n*.022f,.012f,Carbon);
                m.Rod(anti-n*.027f,anti+n*.015f,.012f,Alloy);
                m.Rod(anti-n*.016f,anti+n*.016f,.04f,Tyre,24);
                m.Rod(anti+n*.016f,anti+n*.018f,.021f,Carbon,18);
                Fastener(m,anti+n*.018f,n,.007f);
                float half=p.length-p.rearExtent-p.soleRight.z;
                var foot=V(s*p.soleRight.x,p.soleRight.y-.014f,p.soleRight.z-half+.009f);
                var hanger=V(s*.151f,.154f,.319f);
                m.Rod(baseRail,hanger,.015f,Carbon,16);
                m.Rod(hanger,foot+n*.041f,.014f,Carbon,16);
                m.Rod(foot+n*.041f,foot+n*.041f+Z*.087f-Y*.012f,.009f,Carbon,12);
                m.Rod(foot-n*.012f,foot+n*.063f,.015f,Carbon,16);
                Fastener(m,foot+n*.081f,n,.009f);
                m.Rod(front-n*.036f,hanger,.012f,Carbon,16);

                // Narrow support with an inset hinge and a separate soft arm pad.
#if UNITY_EDITOR
                int armStart=m.VertexCount;
#endif
                float x=s*control.x;
                var elbow=V(x,control.y-.051f,-.070f);
                var joint=pivot+n*.026f;
                m.Rod(pivot-n*.019f,joint+n*.013f,.034f,Carbon,24);
                m.Rod(joint+n*.013f,joint+n*.018f,.026f,Tread,24);
                Fastener(m,joint+n*.018f,n,.010f);
                m.Loft(V(s*.256f,0,-.077f),Carbon,.38f,
                    new Ring(seat-.067f,.017f,.025f,-.014f),new Ring(seat-.015f,.018f,.031f,-.012f),
                    new Ring(seat+.057f,.015f,.021f,-.019f),new Ring(control.y-.106f,.014f,.022f,-.012f),
                    new Ring(control.y-.072f,.017f,.028f,.005f),new Ring(control.y-.049f,.019f,.037f,.018f));
                m.Rod(elbow-n*.031f,elbow+n*.029f,.022f,Carbon,24);
                Fastener(m,elbow+n*.029f,n,.011f);
                float frontPad=control.z-(s>0?.065f:.036f);
                float len=(frontPad+.115f)*.5f;
                var pad=V(x,control.y-.025f,frontPad-len);
                m.Panel(pad-Y*.021f,V(.071f,.021f,2*len-.012f),Carbon,.007f,null,28);
                m.Loft(pad,Tyre,.39f,new Ring(-.013f,.039f,len-.006f),
                    new Ring(-.010f,.044f,len-.001f),new Ring(.006f,.045f,len),
                    new Ring(.015f,.043f,len-.003f),new Ring(.022f,.035f,len-.012f),
                    new Ring(.025f,.025f,len-.028f),new Ring(.026f,.016f,len-.045f));
                m.Panel(pad-Y*.012f,V(.084f,.002f,2*len-.01f),Tread,.0008f,null,24);
                // Low profile backrest hardware, without tall attendant handles.
#if UNITY_EDITOR
                FrameArmVertices[(s+1)/2]=new Vector2Int(armStart,m.VertexCount);
#endif
                var strut=V(s*.216f,seat-.03f,-.077f);
                m.Rod(pivot,strut,.016f,Carbon);
                m.Rod(strut,V(s*.216f,seat+.317f,-.180f),.012f,Carbon,16);
                m.Panel(V(s*.202f,seat+.156f,-.178f),V(.027f,.078f,.023f),Tread,.007f);
                m.Panel(V(s*.202f,seat+.154f,-.191f),V(.017f,.051f,.004f),Red,.001f);
            }
            // Jacketed cable with an intentional slack bend below the right arm.
#if UNITY_EDITOR
            FrameCableStart=m.VertexCount;
#endif
            Vector3 Cable(float t)
            {
                float k=1-t;
                return k*k*k*(control+V(0,-.050f,-.040f))+3*k*k*t*V(.268f,.579f,.137f)+
                    3*k*t*t*V(.267f,.705f,-.119f)+t*t*t*V(.244f,.557f,-.09f);
            }
            for(int i=0;i<27;i++)m.Rod(Cable(i/27f),Cable((i+1)/27f),.0034f,Tyre,8);
            m.Rod(V(.244f,.557f,-.09f),V(.216f,.312f,-.076f),.0034f,Tyre,8);
            Finish(m,Node(transform,"Frame",Vector3.zero));
        }
    }
}
