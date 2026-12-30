using System;
using UnityEngine;
using System.IO;
using System.Collections.Generic;
using static Neuralife.G2.FK;

namespace Neuralife.G2
{
    public sealed partial class BenchView
    {
        readonly Transform[] actual=new Transform[32],goal=new Transform[32],dots=new Transform[8];
        readonly List<UnityEngine.Object> owned=new List<UnityEngine.Object>();
        readonly Camera cam;
        readonly Transform block,foam,probe,table,shadow,landing;
        Vector3 stageFocus;
        readonly FK fk,desired;
        readonly Material idle,active,missing;
        public bool detailed;
        public float distance=.228f,yaw=24,pitch=6;
        public bool close;
        public Vector3 Focus=>close?World(new Vector3(.108f,.035f,.15f)):new Vector3(.022f,.101f,-.042f);
        Material Paint(Color c)
        {
            var m=new Material(Shader.Find("Standard")){color=c};owned.Add(m);
            m.SetFloat("_Metallic",.22f);
            m.SetFloat("_Glossiness",.45f);
            if(c.a<1)
            {
                m.SetInt("_SrcBlend",5);m.SetInt("_DstBlend",10);m.SetInt("_ZWrite",0);
                m.EnableKeyword("_ALPHABLEND_ON");m.renderQueue=3000;
            }
            return m;
        }
        static Transform Shape(PrimitiveType type,Transform root,Material m,float size)
        {
            var g=GameObject.CreatePrimitive(type);g.transform.SetParent(root,false);
            UnityEngine.Object.Destroy(g.GetComponent<Collider>());
            g.transform.localScale=Vector3.one*size;g.GetComponent<Renderer>().sharedMaterial=m;
            return g.transform;
        }
        Mesh Read(BinaryReader b)
        {
            b.ReadBytes(80);int count=checked(b.ReadInt32()*3);
            if(count<3||count>1000000)throw new InvalidDataException();
            var v=new Vector3[count];var t=new int[count];
            for(int k=0;k<count;k+=3)
            {
                b.ReadBytes(12);
                for(int j=0;j<3;j++)
                {
                    v[k+j]=World(new Vector3(b.ReadSingle(),b.ReadSingle(),b.ReadSingle()));
                    t[k+j]=k+2-j;
                }
                b.ReadUInt16();
            }
            var mesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32,vertices=v,triangles=t};
            mesh.RecalculateNormals();mesh.RecalculateBounds();owned.Add(mesh);return mesh;
        }
#if UNITY_EDITOR
        // B 641266c5. Local validation only, never copy the model to Resources.
        static byte[] ReadEditorGeometry(string path)
        {
            if(!string.IsNullOrWhiteSpace(path))
            {
                const string expected="255834CC908F62432D662F304BB6B7733BB024DF2669EE4E5C5A97D5C9463403";
                if(!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//") ||
                    Path.GetFileName(path)!="G2Geometry.bytes")
                    throw new InvalidDataException("Expected an absolute local G2Geometry.bytes path");
                using var file=File.OpenRead(path);
                if(file.Length!=35979488)throw new InvalidDataException("Unexpected G2 mesh size");
                using var reader=new BinaryReader(file);
                var bytes=reader.ReadBytes((int)file.Length);
                using var hash=System.Security.Cryptography.SHA256.Create();
                if(BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","")!=expected)
                    throw new InvalidDataException("Unverified G2 mesh revision");
                Debug.Log("G2 Editor local geometry verified "+expected);
                return bytes;
            }
            return null;
        }
#endif
        public BenchView(Transform root,Camera camera,Mechanism m)
        {
            cam=camera;fk=new FK(m);desired=new FK(m);
            var white=Paint(new Color(.68f,.75f,.82f));var dark=Paint(new Color(.24f,.31f,.4f));
            idle=Paint(new Color(.09f,.47f,.55f));active=Paint(new Color(1,.39f,.07f));missing=Paint(Color.gray);
            var ghost=Paint(new Color(.13f,.8f,.95f,.29f));
            var asset=Resources.Load<TextAsset>("G2Geometry");detailed=asset;
#if UNITY_EDITOR
            var local=asset?null:ReadEditorGeometry(Environment.GetEnvironmentVariable("NEURALIFE_G2_GEOMETRY"));
            detailed|=local!=null;
            using(var b=detailed?new BinaryReader(new MemoryStream(asset?asset.bytes:local,false)):null)
#else
            using(var b=asset?new BinaryReader(new MemoryStream(asset.bytes)):null)
#endif
            for(int i=0;i<32;i++)
            {
                var link=m.nodes[i];
                Mesh mesh=detailed?Read(b):null;
                var mat=link.link.Contains("sensor")?idle:link.drive>=0||link.link.Contains("palm")?white:dark;
                for(int k=0;k<2;k++)
                {
                    var group=k==0?actual:goal;var paint=k==0?mat:ghost;
                    var g=new GameObject((k==0?"Actual ":"Target ")+link.link);group[i]=g.transform;g.transform.SetParent(root,false);
                    if(mesh)
                    {
                        g.AddComponent<MeshFilter>().sharedMesh=mesh;
                        g.AddComponent<MeshRenderer>().sharedMaterial=paint;
                    }
                    else
                    {
                        if(i==1)
                        {
                            var palm=Shape(PrimitiveType.Cube,g.transform,paint,1);
                            palm.localPosition=World(new Vector3(.006f,0,.089f));palm.localScale=new Vector3(.082f,.123f,.031f);
                        }
                        if(i>1 && i<30)
                        {
                            Shape(PrimitiveType.Sphere,g.transform,paint,.014f);
                            foreach(var child in m.nodes)if(child.parent==i)
                            {
                                var d=World(child.p);
                                var rod=Shape(PrimitiveType.Cylinder,g.transform,paint,.012f);
                                rod.localPosition=d*.5f;rod.localRotation=Quaternion.FromToRotation(Vector3.up,d);
                                rod.localScale=new Vector3(.013f,d.magnitude*.5f,.013f);
                            }
                        }
                    }
                }
            }
            for(int j=0;j<8;j++)dots[j]=Shape(PrimitiveType.Sphere,root,idle,.009f);
            // This is a support plane for the payload, not a solid desk collider
            // for the wrist. Show a reference grid rather than hiding the base.
            table=new GameObject("Landing surface").transform;table.SetParent(root,false);
            var grid=Paint(new Color(.10f,.20f,.28f));
            var stripe=Paint(new Color(.23f,.45f,.52f));
            void Rule(float x,float z,float width,float depth,Material mat)
            {
                var rail=Shape(PrimitiveType.Cube,table,mat,1);
                rail.localPosition=new Vector3(x,-.00055f,z);
                rail.localScale=new Vector3(width,.001f,depth);
            }
            for(int i=-4;i<=4;i++)Rule(i*.05f,0,.0009f,.20f,i==0?stripe:grid);
            for(int i=-2;i<=2;i++)Rule(0,i*.05f,.40f,.0009f,i==-2?stripe:grid);
            table.gameObject.SetActive(false);
            landing=Shape(PrimitiveType.Cube,root,Paint(new Color(.05f,.51f,.45f)),1);
            landing.name="100 mm landmark";landing.gameObject.SetActive(false);
            shadow=Shape(PrimitiveType.Cylinder,root,Paint(new Color(.03f,.07f,.11f,.68f)),1);
            shadow.name="Footprint";shadow.gameObject.SetActive(false);
            var orange=Paint(new Color(.92f,.52f,.24f));
            block=Shape(PrimitiveType.Cylinder,root,orange,1);
            foam=Shape(PrimitiveType.Cube,root,orange,1);
            probe=Shape(PrimitiveType.Sphere,root,orange,2*ContactGeometry.ProbeRadius);
        }
        public void CameraPose()
        {
            if(cam.stereoEnabled||Application.platform==RuntimePlatform.Android)return;
            cam.orthographic=true;cam.orthographicSize=distance;
            cam.transform.rotation=Quaternion.Euler(pitch,yaw,0);
            if(robot&&robot.gameObject.activeSelf)
            {
                cam.transform.rotation=block.parent.rotation*cam.transform.rotation;
                cam.transform.position=block.parent.TransformPoint(Focus+stageFocus)-cam.transform.forward*1.3f;
            }
            else cam.transform.position=Focus+stageFocus-cam.transform.forward*.52f;
        }
        public void Draw(float[] q,float[] target,Feedback f,Setup setup,Vector3 center,Vector3 axis,bool overlay,MotionFrame motion=null,SolidFrame solid=null)
        {
            bool arena=solid!=null&&setup.arena!=Arena.None;
            bool showHand=!arena||DexterityWorld.HandScene(setup.arena);
            bool activeBody=setup.movable&&motion!=null;
            Vector3 hand=activeBody?motion.hand:solid?.wrist??Vector3.zero;
            var attitude=solid?.wristQ??Quaternion.identity;
            stageFocus=Vector3.zero;
            table.gameObject.SetActive(activeBody);shadow.gameObject.SetActive(activeBody);landing.gameObject.SetActive(activeBody);
            if(activeBody)
            {
                var rest=center;
                var a=Vector3.Cross(Vector3.up,axis).normalized;
                var b=Vector3.Cross(axis,a);
                float bottom=rest.z-(setup.wrap?ContactGeometry.Radius(setup):
                    .019f*(Mathf.Abs(a.z)+Mathf.Abs(b.z))+.5f*setup.thickness*Mathf.Abs(axis.z));
                var plane=new Vector3(rest.x,rest.y,bottom);
                table.localPosition=World(plane);
                landing.localScale=new Vector3(.120f,.0007f,.062f);
                landing.localPosition=World(plane)+Vector3.right*.10f;
                center+=motion.position;
                shadow.localScale=new Vector3(setup.wrap?.098f:.046f,.0002f,.04f);
                shadow.localPosition=World(new Vector3(center.x,center.y,bottom+.0007f));
                stageFocus=close?World(center)-Focus:World(rest+new Vector3(0,.045f,.026f))-Focus;
            }
            fk.Set(q);if(target!=null)desired.Set(target);
            for(int i=0;i<32;i++)
            {
                if(actual[i].gameObject.activeSelf!=showHand)actual[i].gameObject.SetActive(showHand);
                actual[i].SetLocalPositionAndRotation(World(hand+attitude*fk.p[i]),World(attitude*fk.r[i]));
                var arm=setup.arm?solid?.arm:null;
                bool changed=target!=null && ((fk.p[i]-desired.p[i]).sqrMagnitude>1e-7f || Quaternion.Angle(fk.r[i],desired.r[i])>.6f);
                if(arm!=null&&(arm.angleError>.2f||arm.positionError>.0003f))changed=true;
                goal[i].gameObject.SetActive(showHand&&overlay&&changed);
                if(target!=null)goal[i].SetLocalPositionAndRotation(World((arm?.goal??hand)+(arm?.rotation??attitude)*desired.p[i]),World((arm?.rotation??attitude)*desired.r[i]));
            }
            for(int i=0;i<8;i++)
            {
                var zone=f?.zones[i];
                var mat=f==null||!f.valid||zone==null||!zone.valid?missing:zone.level>0?active:idle;
                dots[i].gameObject.SetActive(showHand&&!arena);
                dots[i].localPosition=World(hand+fk.pad[i]+fk.normal[i]*FK.Radius);
                dots[i].GetComponent<Renderer>().sharedMaterial=mat;
                if(detailed&&i<5)actual[fk.sensors[i]].GetComponent<Renderer>().sharedMaterial=mat;
            }
            block.gameObject.SetActive(setup.fixture==Fixture.Cylinder);
            probe.gameObject.SetActive(setup.fixture==Fixture.Probe&&!setup.selfTest);
            int probeIndex=Mathf.Clamp(setup.probe,0,7);
            probe.localPosition=World(hand+ContactGeometry.ProbeCenter(fk,probeIndex));
            foam.gameObject.SetActive(setup.fixture!=Fixture.Air && setup.fixture!=Fixture.Cylinder && setup.fixture!=Fixture.Probe);
            foam.localPosition=World(center);
            foam.localRotation=Quaternion.LookRotation(World(axis),World(Vector3.up));
            foam.localScale=new Vector3(.038f,.038f,setup.thickness);
            block.localPosition=World(center);block.localRotation=Quaternion.FromToRotation(Vector3.up,World(axis));
            block.localScale=new Vector3(ContactGeometry.Radius(setup)*2,setup.thickness*.5f,ContactGeometry.Radius(setup)*2);
            SolidView(arena?setup.arena:Arena.None,solid,setup);
            DrawArm(setup,solid,overlay);
            CameraPose();
        }
        public void Dispose(){foreach(var x in owned)UnityEngine.Object.Destroy(x);}
    }
}
