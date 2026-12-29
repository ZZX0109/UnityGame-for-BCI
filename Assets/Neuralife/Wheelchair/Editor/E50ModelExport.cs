using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Neuralife.Wheelchair.Editor
{
    // Writes only the generated, unoccupied preview. Never reads the active scene,
    // source FBX files, controller links, participant objects or trial logs.
    public static class E50ModelExport
    {
        [MenuItem("Neuralife/E50/Export preview GLB and PNG")]
        public static void Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Export the E50 preview outside Play mode.");
            var args=Environment.GetCommandLineArgs();
            int index=Array.IndexOf(args,"-e50ExportDir");
            var project=Path.GetDirectoryName(Application.dataPath);
            var dir=Path.GetFullPath(index>=0 && index+1<args.Length ? args[index+1] :
                Path.Combine(project,"BuildOutput","E50"));
            string assets=Path.GetFullPath(Application.dataPath)+Path.DirectorySeparatorChar;
            if((dir+Path.DirectorySeparatorChar).StartsWith(assets,StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose an output directory outside Assets.");
            Directory.CreateDirectory(dir);
            string name=Path.Combine(dir,"E50");
            for(int n=2;File.Exists(name+".glb")||File.Exists(name+".png");n++)
                name=Path.Combine(dir,"E50-"+n);

            Scene scene=EditorSceneManager.NewPreviewScene();
            GameObject Create(string label)
            {
                var obj=EditorUtility.CreateGameObjectWithHideFlags(label,HideFlags.HideAndDontSave);
                SceneManager.MoveGameObjectToScene(obj,scene);
                return obj;
            }
            try
            {
                var profile=WheelchairProfile.E50Preview();
                var root=Create("Axle").transform;
                var rig=E50Model.Build(root,profile);
                var binding=rig.GetComponent<E50Model>();
                Debug.Log("[E50] geometry="+binding.GeometryFingerprint+" cavity="+binding.CavityStatus);
                var model=new Glb().Encode(rig.transform);
                var camera=Create("Catalogue").AddComponent<Camera>();
                camera.scene=scene;
                var sun=Create("Key").AddComponent<Light>();
                sun.type=LightType.Directional;
                sun.transform.rotation=Quaternion.Euler(44,218,0);
                sun.intensity=.95f;
                var image=Render(camera,Create("Contact shadows"),profile);
                void Save(string extension,byte[] data)
                {
                    using var stream=File.Open(name+extension,FileMode.CreateNew,FileAccess.Write);
                    stream.Write(data,0,data.Length);
                }
                Save(".glb",model);
                Save(".png",image);
                Debug.Log("[E50] Exported uncalibrated preview: "+name+".glb and "+name+".png");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        static byte[] Render(Camera camera,GameObject floor,WheelchairProfile p)
        {
            const int size=1500;
            var target=RenderTexture.GetTemporary(size,size,24,RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Default,4);
            var pixels=new Texture2D(size,size,TextureFormat.RGB24,false);
            var old=RenderTexture.active;
            var shade=new Mesh {name="Contact shadow"};
            var ink=new Material(Shader.Find("Sprites/Default"));
            try
            {
                // Faded contact ellipses are present only in the catalogue view.
                var points=new List<Vector3>();
                var colors=new List<Color>();
                var faces=new List<int>();
                void Shadow(float x,float z,float w,float d,float opacity)
                {
                    int start=points.Count;
                    points.Add(new Vector3(x,-.001f,z));
                    colors.Add(new Color(.11f,.16f,.20f,opacity));
                    for(int k=0;k<48;k++)
                    {
                        var a=k*2f*Mathf.PI/48;
                        points.Add(new Vector3(x+w*Mathf.Cos(a),-.001f,z+d*Mathf.Sin(a)));
                        colors.Add(Color.clear);
                        faces.Add(start);
                        faces.Add(start+1+(k+1)%48);
                        faces.Add(start+1+k);
                    }
                }
                Shadow(-.025f,.14f,.50f,.61f,.23f);
                for(int s=-1;s<=1;s+=2)
                {
                    Shadow(s*p.track/2,0,.102f,.16f,.64f);
                    Shadow(s*p.frontTrack/2,p.wheelbase,.099f,.16f,.60f);
                }
                shade.SetVertices(points);
                shade.SetTriangles(faces,0);
                shade.SetColors(colors);
                floor.AddComponent<MeshFilter>().sharedMesh=shade;
                floor.AddComponent<MeshRenderer>().sharedMaterial=ink;
                camera.enabled=false;
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color(.90f,.92f,.94f);
                camera.fieldOfView=35.9f;
                camera.nearClipPlane=.05f;
                camera.farClipPlane=8;
                var aim=new Vector3(0,.438f,.138f);
                camera.transform.position=aim+new Vector3(1.34f,.89f,1.71f);
                camera.transform.LookAt(aim);
                camera.targetTexture=target;
                camera.Render();
                RenderTexture.active=target;
                pixels.ReadPixels(new Rect(0,0,size,size),0,0);
                return pixels.EncodeToPNG();
            }
            finally
            {
                camera.targetTexture=null;
                RenderTexture.active=old;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(pixels);
                Object.DestroyImmediate(shade);
                Object.DestroyImmediate(ink);
            }
        }

        // Small glTF 2.0 writer scoped to E50's rigid, single-submesh assemblies.
        // +Y remains up. Mirror X, transform normals and reverse triangle winding.
        // A mesh's local origin remains its articulation pivot after interchange.
        sealed class Glb
        {
            readonly List<string> nodes=new List<string>();
            readonly List<string> meshes=new List<string>();
            readonly List<string> views=new List<string>();
            readonly List<string> accessors=new List<string>();
            readonly MemoryStream data=new MemoryStream();
            static string F(float x) => x.ToString("R",CultureInfo.InvariantCulture);
            static string Vec(Vector3 v) => $"[{F(v.x)},{F(v.y)},{F(v.z)}]";
            static Vector3 Mirror(Vector3 v) => new Vector3(-v.x,v.y,v.z);
            static string Items(List<string> items) => "["+string.Join(",",items)+"]";
            static string Material(string name,float metal,float rough)
                => "{\"name\":\""+name+"\",\"pbrMetallicRoughness\":{\"metallicFactor\":"+F(metal)+
                    ",\"roughnessFactor\":"+F(rough)+"}}";

            int Accessor(int start,int count,bool indices,string bounds="")
            {
                int view=views.Count;
                views.Add("{\"buffer\":0,\"byteOffset\":"+start+",\"byteLength\":"+
                    (data.Length-start)+",\"target\":"+(indices?34963:34962)+"}");
                accessors.Add("{\"bufferView\":"+view+",\"componentType\":"+(indices?5125:5126)+
                    ",\"count\":"+count+",\"type\":\""+(indices?"SCALAR":"VEC3")+"\""+bounds+"}");
                return accessors.Count-1;
            }

            int WriteMesh(Mesh mesh)
            {
                using var writer=new BinaryWriter(data,Encoding.UTF8,true);
                int VectorData(Vector3[] values,bool position)
                {
                    int offset=(int)data.Length;
                    var min=Vector3.positiveInfinity;
                    var max=Vector3.negativeInfinity;
                    foreach(var v in values)
                    {
                        var s=Mirror(v);
                        writer.Write(s.x);writer.Write(s.y);writer.Write(s.z);
                        if(position) { min=Vector3.Min(min,s); max=Vector3.Max(max,s); }
                    }
                    return Accessor(offset,values.Length,false,position?",\"min\":"+Vec(min)+",\"max\":"+Vec(max):"");
                }
                int pos=VectorData(mesh.vertices,true);
                int normal=VectorData(mesh.normals,false);
                int start=(int)data.Length;
                Color32[] paint=mesh.colors32;
                foreach(Color32 pixel in paint)
                {
                    Color c=((Color)pixel).linear;
                    writer.Write(c.r); writer.Write(c.g); writer.Write(c.b);
                }
                int color=Accessor(start,paint.Length,false);
                var triangles=mesh.triangles;
                var groups=new List<string>();
                // In the Unity shader alpha stores surface gloss, not opacity.
                for(int mat=0;mat<E50Cavity.SurfaceCount;mat++)
                {
                    start=(int)data.Length;
                    int count=0;
                    for(int i=0;i<triangles.Length;i+=3)
                    {
                        int surface=E50Cavity.Surface(paint[triangles[i]].a);
                        if(surface!=mat) continue;
                        writer.Write(triangles[i]);writer.Write(triangles[i+2]);writer.Write(triangles[i+1]);
                        count+=3;
                    }
                    if(count==0) continue;
                    groups.Add("{\"attributes\":{\"POSITION\":"+pos+",\"NORMAL\":"+normal+
                        ",\"COLOR_0\":"+color+"},\"indices\":"+Accessor(start,count,true)+",\"material\":"+mat+"}");
                }
                meshes.Add("{\"name\":\""+mesh.name+"\",\"primitives\":"+Items(groups)+"}");
                return meshes.Count-1;
            }

            int Visit(Transform t)
            {
                var link=new List<int>();
                foreach(Transform child in t) link.Add(Visit(child));
                var q=t.localRotation;
                string node="{\"name\":\""+t.name+"\",\"translation\":"+Vec(Mirror(t.localPosition))+
                    ",\"rotation\":["+F(q.x)+","+F(-q.y)+","+F(-q.z)+","+F(q.w)+"],\"scale\":"+Vec(t.localScale);
                if(link.Count>0)node+=",\"children\":["+string.Join(",",link)+"]";
                var f=t.GetComponent<MeshFilter>();
                if(f) node+=",\"mesh\":"+WriteMesh(f.sharedMesh);
                nodes.Add(node+"}");
                return nodes.Count-1;
            }

            public byte[] Encode(Transform root)
            {
                int index=Visit(root);
                string text="{\"asset\":{\"version\":\"2.0\",\"generator\":\"Neuralife E50 uncalibrated preview\"},"+
                    "\"scene\":0,\"scenes\":[{\"nodes\":["+index+"]}],\"nodes\":"+Items(nodes)+
                    ",\"meshes\":"+Items(meshes)+",\"materials\":["+Material("Textile",0,.86f)+","+Material("Rubber",0,.68f)+","+
                    Material("Metal",.78f,.32f)+","+Material("Paint",.16f,.31f)+","+
                    Material("Indicator",.08f,.25f)+","+Material("Polymer",.01f,.49f)+"],\"buffers\":[{\"byteLength\":"+
                    data.Length+"}],\"bufferViews\":"+Items(views)+",\"accessors\":"+Items(accessors)+"}";
                byte[] json=Encoding.UTF8.GetBytes(text);
                int padded=(json.Length+3)&~3;
                using var buffer=new MemoryStream();
                using var stream=new BinaryWriter(buffer);
                stream.Write(0x46546c67);stream.Write(2);stream.Write(28+padded+(int)data.Length);
                stream.Write(padded);stream.Write(0x4e4f534a);stream.Write(json);
                for(int i=json.Length;i<padded;i++)stream.Write((byte)32);
                stream.Write((int)data.Length);stream.Write(0x004e4942);data.WriteTo(buffer);
                return buffer.ToArray();
            }
        }
    }
}
