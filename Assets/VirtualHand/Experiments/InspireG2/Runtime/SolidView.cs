using UnityEngine;
using static Neuralife.G2.FK;

namespace Neuralife.G2
{
    public sealed partial class BenchView
    {
        Transform space,marker,second,trail;
        Arena previous;
        Mesh spoolMesh,beadMesh,adaptiveMesh,gateMesh;
        int profile;
        float diameter;
        bool barrier;

        Mesh DisplayMesh(Vector3[] vertices,int[] indices,bool marks)
        {
            for(int i=0;i<indices.Length;i+=3)(indices[i],indices[i+2])=(indices[i+2],indices[i]);
            var mesh=new Mesh{vertices=System.Array.ConvertAll(vertices,World),triangles=indices};
            mesh.RecalculateNormals();mesh.RecalculateBounds();owned.Add(mesh);
            if(marks)
            {
                var plain=new System.Collections.Generic.List<int>();
                var accent=new System.Collections.Generic.List<int>();
                for(int i=0;i<indices.Length;i+=3)
                {
                    int face=i/6,section=face/MeshWorkpiece.Facets,sector=face%MeshWorkpiece.Facets;
                    var set=section==1||sector==5||sector==6?accent:plain;
                    set.Add(indices[i]);set.Add(indices[i+1]);set.Add(indices[i+2]);
                }
                mesh.subMeshCount=2;mesh.SetTriangles(plain,0);mesh.SetTriangles(accent,1);
            }
            return mesh;
        }

        public Vector3 ScreenPoint(Vector3 p)=>cam.WorldToScreenPoint(block.parent.TransformPoint(World(p)));
        Transform Node(Transform parent,string name)
        {
            var t=new GameObject(name).transform;t.SetParent(parent,false);return t;
        }
        static Vector3 Size(Vector3 half)=>new Vector3(half.y,half.z,half.x)*2;
        // Stripe and dot are attached in object coordinates so rotation remains visible on a sphere.
        Transform BodyNode(SolidPose pose,Material surface,Material stripe,string name)
        {
            var body=Node(space,name);
            var scale=Size(pose.half);
            if(pose.shape==SolidShape.Mesh)
            {
                if(previous==Arena.Adaptive)
                {
                    if(adaptiveMesh){owned.Remove(adaptiveMesh);Object.Destroy(adaptiveMesh);}
                    var handle=new MeshWorkpiece(profile,diameter);
                    adaptiveMesh=DisplayMesh(handle.vertices,handle.indices,true);
                    body.gameObject.AddComponent<MeshFilter>().sharedMesh=adaptiveMesh;
                    body.gameObject.AddComponent<MeshRenderer>().sharedMaterials=new[]{surface,stripe};
                    return body;
                }
                bool bead=previous==Arena.Bead;
                ref Mesh surfaceMesh=ref (bead?ref beadMesh:ref spoolMesh);
                if(!surfaceMesh)
                {
                    var work=new MeshWorkpiece(bead);
                    var indices=work.indices;
                    for(int i=0;i<indices.Length;i+=3)
                        (indices[i],indices[i+2])=(indices[i+2],indices[i]);
                    surfaceMesh=new Mesh{vertices=System.Array.ConvertAll(work.vertices,World),triangles=indices};
                    surfaceMesh.RecalculateNormals();surfaceMesh.RecalculateBounds();owned.Add(surfaceMesh);
                    if(bead)
                    {
                        var plain=new System.Collections.Generic.List<int>();
                        var accent=new System.Collections.Generic.List<int>();
                        for(int k=0;k<indices.Length;k+=3)
                        {
                            var p=work.vertices[indices[k]];
                            var set=Mathf.Abs(p.z)<.0013f||(p.z>.006f&&p.x>.011f&&p.y<0)?accent:plain;
                            set.Add(indices[k]);set.Add(indices[k+1]);set.Add(indices[k+2]);
                        }
                        surfaceMesh.subMeshCount=2;
                        surfaceMesh.SetTriangles(plain,0);surfaceMesh.SetTriangles(accent,1);
                    }
                }
                body.gameObject.AddComponent<MeshFilter>().sharedMesh=surfaceMesh;
                var renderer=body.gameObject.AddComponent<MeshRenderer>();
                if(bead){renderer.sharedMaterials=new[]{surface,stripe};return body;}
                renderer.sharedMaterial=surface;
                for(int i=0;i<3;i++)
                {
                    var stripeNode=Shape(PrimitiveType.Cube,body,stripe,1);
                    stripeNode.localScale=new Vector3(.011f,.00022f,.0023f);
                    var rot=Quaternion.Euler(0,120*i+20,0);
                    stripeNode.localRotation=rot;
                    stripeNode.localPosition=rot*new Vector3(.014f,MeshWorkpiece.HalfHeight,0);
                }
            }
            else if(pose.shape==SolidShape.Ball)
            {
                Shape(PrimitiveType.Sphere,body,surface,scale.x);
                var hoop=Shape(PrimitiveType.Cylinder,body,stripe,1);
                hoop.localRotation=Quaternion.AngleAxis(90,Vector3.forward);
                hoop.localScale=new Vector3(scale.x+.00025f,.00115f,scale.x+.00025f);
                var dot=Shape(PrimitiveType.Sphere,body,stripe,.008f);
                dot.localPosition=new Vector3(-.014f,.005f,-.009f).normalized*(pose.half.x-.0015f);
            }
            else if(pose.shape==SolidShape.Drum)
            {
                var drum=Shape(PrimitiveType.Cylinder,body,surface,1);
                drum.localScale=new Vector3(scale.y,scale.x*.5f,scale.y);
                drum.localRotation=Quaternion.Euler(0,0,90);
                var stripeNode=Shape(PrimitiveType.Cube,body,stripe,1);
                stripeNode.localScale=new Vector3(scale.x+.0003f,.003f,scale.y*.5f);
                stripeNode.localPosition=Vector3.back*scale.y*.25f;
                var cap=Shape(PrimitiveType.Cube,body,stripe,1);
                cap.localScale=new Vector3(scale.x+.0004f,scale.y+.0003f,.002f);
            }
            else
            {
                Shape(PrimitiveType.Cube,body,surface,1).localScale=scale;
                var ribbon=Shape(PrimitiveType.Cube,body,stripe,1);
                ribbon.localScale=new Vector3(.0033f,scale.y+.00035f,scale.z+.00035f);
                ribbon.localPosition=Vector3.right*scale.x*.2f;
            }
            return body;
        }
        Material floorPaint,bumpPaint,orangePaint,otherPaint,stripePaint,rulePaint;
        void SolidView(Arena mode,SolidFrame frame,Setup setup)
        {
            if(mode==Arena.None)
            {
                if(space)space.gameObject.SetActive(false);
                return;
            }
            if(!floorPaint)
            {
                floorPaint=Paint(new Color(.10f,.23f,.29f,.74f));bumpPaint=Paint(new Color(.16f,.47f,.53f));
                rulePaint=Paint(new Color(.25f,.44f,.48f));orangePaint=Paint(new Color(.98f,.39f,.09f));
                otherPaint=Paint(new Color(.12f,.78f,.72f));stripePaint=Paint(new Color(.13f,.10f,.17f));
            }
            if(mode!=previous||!space||mode==Arena.Adaptive&&(profile!=setup.profile||diameter!=setup.diameter||barrier!=setup.barrier))
            {
                profile=setup.profile;diameter=setup.diameter;barrier=setup.barrier;
                if(space){space.gameObject.SetActive(false);Object.Destroy(space.gameObject);}
                previous=mode;space=Node(block.parent,"Rigid experiment");
                if(mode==Arena.Adaptive&&barrier)
                {
                    var wall=Node(space,"Mesh aperture");
                    if(!gateMesh)
                    {
                        var rim=new MeshGate(null);
                        gateMesh=DisplayMesh(rim.vertices,rim.indices,false);
                    }
                    wall.gameObject.AddComponent<MeshFilter>().sharedMesh=gateMesh;
                    wall.gameObject.AddComponent<MeshRenderer>().sharedMaterial=bumpPaint;
                }
                var geometry=DexterityWorld.Environment(mode);
                for(int j=0;j<geometry.Length;j++)
                {
                    var s=geometry[j];
                    var rail=Shape(PrimitiveType.Cube,space,j==0?floorPaint:bumpPaint,1);
                    rail.SetLocalPositionAndRotation(World(s.p),World(s.q));rail.localScale=Size(s.half);
                }
                for(int j=-5;j<=5;j++)
                {
                    var line=Shape(PrimitiveType.Cube,space,rulePaint,1);
                    line.localPosition=World(new Vector3(DexterityWorld.Transfer(mode)?0:.105f,.05f*j,DexterityWorld.TableHeight(mode)+.00005f));
                    line.localScale=new Vector3(.00055f,.0001f,DexterityWorld.Transfer(mode)?.48f:.24f);
                }
                marker=BodyNode(frame.item,orangePaint,stripePaint,"Primary");
                if(mode==Arena.Impact)second=BodyNode(frame.other,otherPaint,stripePaint,"Secondary");
                trail=Shape(PrimitiveType.Cylinder,space,PaintOnce(),1);
            }
            space.gameObject.SetActive(true);
            var body=frame.item;
            marker.SetLocalPositionAndRotation(World(body.p),World(body.q));
            if(mode==Arena.Impact)second.SetLocalPositionAndRotation(World(frame.other.p),World(frame.other.q));
            bool palm=DexterityWorld.HandScene(mode);
            trail.localScale=new Vector3(.035f,.0001f,.035f);
            trail.localPosition=World(new Vector3(body.p.x,body.p.y,DexterityWorld.TableHeight(mode)+.00025f));
            Vector3 focus=palm?new Vector3(.057f,.011f,.120f):new Vector3(.105f,0,.068f);
            if(DexterityWorld.Transfer(mode))focus=new Vector3(body.p.x*.55f,body.p.y*.65f,.102f);
            if(mode==Arena.Adaptive)focus=new Vector3(.021f+body.p.x*.45f,body.p.y*.55f,.124f);
            stageFocus=World(close?body.p:focus)-Focus;
        }
        Material shadowPaint;
        Material PaintOnce()=>shadowPaint?shadowPaint:(shadowPaint=Paint(new Color(.03f,.07f,.11f,.6f)));
    }
}
