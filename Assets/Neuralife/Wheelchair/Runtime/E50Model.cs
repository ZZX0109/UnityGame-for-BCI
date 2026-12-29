using System.Collections.Generic;
using UnityEngine;
using Ring = Neuralife.Wheelchair.E50ModelMesh.Ring;

namespace Neuralife.Wheelchair
{
    // Independent E50 preview, in axle space (+Z forward, +X right). Only profile
    // anchors are calibration inputs. Trim and linkages are illustrative, not CAD.
    public sealed partial class E50Model : MonoBehaviour
    {
        static readonly Color32 Tyre = new Color32(32,33,34,18);
        static readonly Color32 Tread = new Color32(43,44,44,24);
        static readonly Color32 Carbon = new Color32(42,44,46,65);
        static readonly Color32 Alloy = new Color32(123,128,131,138);
        static readonly Color32 Rim = new Color32(187,189,190,175);
        static readonly Color32 Ivory = new Color32(212,213,207,96);
        static readonly Color32 Amber = new Color32(179,91,28,70);
        static readonly Color32 Foam = new Color32(45,46,47,26);
        static readonly Color32 Weave = new Color32(61,62,63,20);
        static readonly Color32 Light = new Color32(119,175,136,83);
        static readonly Color32 Red = new Color32(177,36,29,45);
        static readonly Vector3 X=Vector3.right, Y=Vector3.up, Z=Vector3.forward;
        static Vector3 V(float x,float y,float z) => new Vector3(x,y,z);
        readonly List<Mesh> generated = new List<Mesh>();
        Material coating;
        Material contact;

        static Transform Node(Transform parent,string label,Vector3 offset)
        {
            var t=new GameObject(label).transform;
            t.SetParent(parent,false);
            t.localPosition=offset;
            return t;
        }

        void Finish(E50ModelMesh part, Transform anchor)
            => generated.Add(part.Finish(anchor,coating));

        public string CavityStatus { get; private set; }
        public string GeometryFingerprint { get; private set; }
        public bool CavityLoaded { get; private set; }

        // Validate only the initial rest shape, before moving joints or adding
        // non-exported scene details. UV2 rotates with its original rigid part.
        void ApplyCavity()
        {
            var asset=Resources.Load<TextAsset>("E50Cavity");
            CavityLoaded=E50Cavity.TryApply(transform,asset ? asset.bytes : null,
                out string status,out string fingerprint);
            CavityStatus=status;
            GeometryFingerprint=fingerprint;
            if(!CavityLoaded)
                Debug.LogWarning("[E50] Local shading disabled: "+status+" / "+fingerprint,this);
        }

        void OnGUI()
        {
            if(!CavityLoaded && CavityStatus!=null)
                GUI.Box(new Rect(12,Screen.height-46,405,28),"E50  |  Cavity off  /  "+CavityStatus);
        }

        // Only the flat indoor scene gets a floor-contact decal. It is outside
        // the export hierarchy, has no collider and never casts a second shadow.
        internal void FloorContact(WheelchairProfile p)
        {
            indoorProfile=p;
            var surface=Node(transform.parent,"Wheel contact",Y*.001f);
            contact=new Material(Resources.Load<Shader>("E50Contact"));
            var mesh=new Mesh { name="E50 floor contact" };
            generated.Add(mesh);
            var points=new List<Vector3>();
            var colors=new List<Color>();
            var indices=new List<int>();
            void Spot(float x,float z,float w,float d,float opacity)
            {
                int k=points.Count;
                points.Add(V(x,0,z));
                colors.Add(new Color(.032f,.029f,.026f,opacity));
                for(int i=0;i<32;i++)
                {
                    float a=i*Mathf.PI/16;
                    points.Add(V(x+w*Mathf.Cos(a),0,z+d*Mathf.Sin(a)));
                    colors.Add(new Color(.032f,.029f,.026f,0));
                    indices.Add(k);indices.Add(k+1+(i+1)%32);indices.Add(k+1+i);
                }
            }
            Spot(0,.14f,.55f,.62f,.36f);
            foreach(int s in new[]{-1,1})
            {
                Spot(s*p.track/2,0,.123f,.205f,.62f);
                Spot(s*p.frontTrack/2,p.wheelbase,.120f,.196f,.61f);
                Spot(s*p.soleRight.x,p.soleRight.z,.163f,.201f,.24f);
            }
            mesh.SetVertices(points);mesh.SetColors(colors);mesh.SetTriangles(indices,0);
            surface.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=surface.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial=contact;
            r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows=false;
        }

        void OnDestroy()
        {
            foreach(var m in generated) Dispose(m);
            Dispose(coating);
            Dispose(contact);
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
            // Direct Resources reference also includes the stereo shader in Android builds.
            model.coating=new Material(Resources.Load<Shader>("E50Surface")) {name="E50 trim"};
            var rig=root.gameObject.AddComponent<OrbitRig>();
            rig.seat=Node(root,"SeatAnchor",Y*p.seatHeight);
            rig.eye=Node(root,"EyeAnchor",Y*p.EffectiveEyeHeight);
            rig.pelvis=Node(root,"PelvisAnchor",V(0,p.seatHeight+.096f,.036f));
            rig.drives=new Transform[2];
            rig.rollers=new Transform[2];
            rig.swivels=System.Array.Empty<Transform>();
            rig.wrists=new Transform[2];
            rig.soles=new Transform[2];
            rig.hinges=new Transform[2];
            model.Chassis(p);
            model.Upholstery(p);
            model.Controller(p.controllerOrigin,rig,p);
            for(int i=0;i<2;i++)
            {
                int side=2*i-1;
                string suffix=i==0?"_L":"_R";
                rig.wrists[i]=Node(root,"Wrist"+suffix,
                    V(side*p.controllerOrigin.x,p.controllerOrigin.y+.044f+(i==1?p.stickHeight-.083f:0),p.controllerOrigin.z-.091f));
                rig.drives[i]=Node(root,"Drive"+suffix,V(side*p.track*.5f,p.radius,0));
                rig.rollers[i]=Node(root,"Omni"+suffix,V(side*p.frontTrack*.5f,p.frontRadius,p.wheelbase));
                model.DriveWheel(p,side,rig.drives[i]);
                model.OmniWheel(p.frontRadius,side,rig.rollers[i]);
                model.Footplate(p,rig,i,side,suffix);
            }
            model.ApplyCavity();
            rig.Bind(axle,p);
            return rig;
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
                m.Panel(top-Y*.002f+Z*(k*depth*.153f),V(.148f,.004f,.006f),Tread,.001f,null,8);
            m.Rod(-X*.081f,X*.081f,.012f,Alloy,14);
            m.Panel(top+Z*(depth-.003f)-Y*.014f,V(.078f,.005f,.005f),Carbon,.001f);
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
                m.Rod(a-(b-a)*.08f,b+(b-a)*.08f,.0034f,Red,8);
                a=b;
            }
        }

        void Controller(Vector3 mount,OrbitRig rig,WheelchairProfile profile)
        {
            rig.controller=Node(transform,"ControllerAnchor",mount);
            var m=new E50ModelMesh();
            m.Panel(V(0,-.026f,.025f),V(.098f,.060f,.172f),Carbon,.022f,null,24);
            m.Panel(V(0,-.007f,.025f),V(.098f,.003f,.170f),Tread,.001f,null,32);
            m.Panel(V(0,-.004f,.025f),V(.095f,.003f,.166f),Alloy,.001f,null,32);
            m.Panel(V(0,-.030f,-.047f),V(.052f,.032f,.079f),Carbon,.01f,null,24);
            for(int s=-1;s<=1;s+=2)
            {
                var port=V(s*.048f,-.024f,.027f);
                m.Rod(port-X*s*.001f,port+X*s*.001f,.0048f,Alloy,16);
                m.Rod(port+X*s*.001f,port+X*s*.0014f,.0021f,Tyre,6);
            }
            m.Panel(V(0,-.001f,.025f),V(.089f,.011f,.16f),Tyre,.005f,null,24);
            m.Panel(V(0,.004f,.081f),V(.071f,.004f,.031f),Carbon,.001f);
            // Static faceplate artwork, not vehicle speed / battery telemetry.
            for(int key=0;key<3;key++)
            {
                var at=V((key-1)*.026f,.004f,.049f);
                m.Rod(at,at+Y*.004f,.010f,key==1?Tread:Carbon,16);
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
            m.Panel(V(0,.006f,.081f),V(.060f,.001f,.019f),Tyre,.0004f);
            for(int i=0;i<7;i++)
                m.Panel(V(.0063f*(i-3),.0067f,.081f),V(.004f,.0005f,.005f),i<4?Light:Carbon,.0002f,null,8);
            m.Turn(Vector3.zero,Y,Tyre,40,false,new Ring(0,.031f),new Ring(.006f,.034f),
                new Ring(.008f,.033f),new Ring(.011f,.024f),new Ring(.013f,.028f),
                new Ring(.015f,.028f),new Ring(.018f,.018f),new Ring(.020f,.022f),
                new Ring(.022f,.022f),new Ring(.025f,.012f),new Ring(.027f,.015f),
                new Ring(.029f,.015f),new Ring(.031f,.008f));
            Finish(m,rig.controller);
            rig.handle=Node(transform,"Handle",mount);
            m=new E50ModelMesh();
            m.Rod(Vector3.zero,Y*(.073f+(profile.stickHeight-.083f)),.0074f,Alloy,18);
            Finish(m,Node(rig.handle,"Stem",Vector3.zero));
            rig.grip=Node(rig.handle,"Grip",Y*profile.stickHeight);
            m=new E50ModelMesh();
            // Preserve the engaged Elena grasp envelope, independent of the throw.
            m.Turn(Vector3.zero,Y,Tyre,24,false,new Ring(-.0205f,.009f),
                new Ring(-.017f,.0131f),new Ring(.007f,.0131f),
                new Ring(.017f,.012f),new Ring(.0205f,.009f));
            Finish(m,rig.grip);
            m=new E50ModelMesh();
            m.Turn(Vector3.zero,Y,Tread,32,false,new Ring(-.002f,.010f),
                new Ring(.0006f,.010f),new Ring(.002f,.0085f),new Ring(.0026f,.005f));
            Finish(m,Node(rig.handle,"Top",Y*profile.CapHeight));
        }
    }
}
