using System.Collections.Generic;
using UnityEngine;
namespace Neuralife.VirtualHand
{
    // Lathed profile adapted for the measured grip and independent threaded lid.
    // Reference: Microsoft WaterBottle, CC0, KhronosGroup/glTF-Sample-Assets.
    internal sealed class DailyFinish : MonoBehaviour
    {
        readonly List<Object> owned=new List<Object>();
        void OnDestroy(){foreach(var asset in owned)if(asset){if(Application.isPlaying)Destroy(asset);else DestroyImmediate(asset);}}
        Material Finish(Color color,float smooth=.35f,float metallic=.05f)
        {
            var m=new Material(standard){color=color};
            m.SetFloat("_Glossiness",smooth);m.SetFloat("_Metallic",metallic);
            owned.Add(m);return m;
        }
        static Vector2 Row(float height,float radius)=>new Vector2(height,radius);
        void Turn(Transform parent,string name,Material finish,bool ribbed,params Vector2[] rows)
        {
            const int n=48;
            var points=new List<Vector3>();var tri=new List<int>();
            for(int k=0;k<rows.Length;k++)
            for(int i=0;i<n;i++)
            {
                float angle=i*2*Mathf.PI/n;
                float r=rows[k].y;
                if(ribbed && r>=24 && i%4==0)r-=.85f;
                points.Add(new Vector3(r*Mathf.Cos(angle),rows[k].x,r*Mathf.Sin(angle))*.001f);
                if(k>0){
                    int a=(k-1)*n+i,b=(k-1)*n+(i+1)%n;
                    tri.AddRange(new[]{a,a+n,b,b,a+n,b+n});
                }
            }
            var mesh=new Mesh{name=name};mesh.SetVertices(points);mesh.SetTriangles(tri,0);mesh.RecalculateNormals();
            owned.Add(mesh);
            var piece=new GameObject(name);piece.transform.SetParent(parent,false);
            piece.AddComponent<MeshFilter>().sharedMesh=mesh;piece.AddComponent<MeshRenderer>().sharedMaterial=finish;
        }

        Material standard;
        public static DailyFinish For(Transform root){
            var f=root.gameObject.AddComponent<DailyFinish>();
            var renderer=root.GetComponentInChildren<MeshRenderer>();
            f.standard=renderer.sharedMaterial;
            foreach(var r in root.GetComponentsInChildren<MeshRenderer>())r.enabled=false;
            return f;
        }
#if UNITY_EDITOR
        internal static System.Action<MeshCollider,List<Object>> TestCupBase;
#endif
        public void Pour(bool jug){
#if UNITY_EDITOR
            if(!jug && TestCupBase!=null)
                TestCupBase(transform.Find("Base").GetComponent<MeshCollider>(),owned);
#endif
            var navy=Finish(new Color(.055f,.14f,.23f));
            var teal=Finish(new Color(.10f,.46f,.49f));
            var cream=Finish(new Color(.99f,.97f,.89f));
            var enamel=Finish(new Color(.92f,.85f,.70f));
            var glass=new GameObject("Vessel profile").transform;
            glass.SetParent(transform,false);
            glass.localPosition=Vector3.up*.094f;
            if(!jug){
                Turn(glass,"Glazed tumbler",teal,false,Row(-94,0),Row(-94,39),Row(-92,43),Row(-88,44),Row(-60,45),
                    Row(91,45),Row(93,44.7f),Row(94,43.5f),Row(94,42.7f),Row(92,42),Row(-90,42),Row(-91,0));
                Turn(glass,"Rim",enamel,false,Row(80,45.1f),Row(91,45.1f),Row(94,44),Row(94.2f,42.4f),Row(91,41.95f));
                Turn(glass,"Foot ring",navy,false,Row(-91,43.7f),Row(-87,44.1f),Row(-82,44.4f));
                }else{
                Turn(glass,"Porcelain milk carafe",cream,false,Row(-94,0),Row(-94,40),Row(-93,43),Row(-89,45),
                    Row(58,45),Row(65,44),Row(75,40),Row(82,40),Row(92,45),Row(94,44),Row(94,42),
                    Row(82,37),Row(74,37),Row(59,42),Row(-91,42),Row(-91,0));
                Turn(glass,"Cobalt glaze",navy,false,Row(65,44.2f),Row(75,40.2f),Row(82,40.2f),Row(93,45.6f),Row(94.2f,44),Row(94.2f,42));
                Turn(glass,"Blue line",navy,false,Row(52,45.1f),Row(55,45.1f));
                Turn(glass,"Blue foot",navy,false,Row(-91,44.3f),Row(-88,45.2f),Row(-82,45.2f));

            }
        }
        public void Flask(bool lid){
            var navy=Finish(new Color(.07f,.135f,.19f));
            var silver=Finish(new Color(.81f,.87f,.90f),.5f,.38f);
            var teal=Finish(new Color(.085f,.49f,.55f));
            if(lid){
                Turn(transform,"Knurled lid",navy,true,Row(-25,19),Row(-25,24),Row(-24,25),Row(22,25),Row(25,23),Row(25,0));
                Turn(transform,"Insert",silver,false,Row(25,18),Row(25.5f,17),Row(25.5f,0));
                var mark=GameObject.CreatePrimitive(PrimitiveType.Cube);
                DestroyImmediate(mark.GetComponent<Collider>());
                mark.transform.SetParent(transform,false);
                mark.transform.localPosition=new Vector3(0,.0258f,-.014f);
                mark.transform.localScale=new Vector3(.005f,.001f,.016f);
                mark.GetComponent<Renderer>().sharedMaterial=Finish(new Color(1,.65f,.2f));
            }else{
                Turn(transform,"Steel flask",teal,false,Row(-84,0),Row(-84,30),Row(-81,34),Row(70,34),Row(77,32),Row(82,24),Row(84,15),Row(97,15),Row(98,13),Row(62,13),Row(62,0));
                Turn(transform,"Foot",navy,false,Row(-83,33),Row(-80,34.2f),Row(-69,34.2f));
                Turn(transform,"Shoulder",silver,false,Row(63,34.2f),Row(70,34.2f),Row(77,32.2f),Row(82,24.3f),Row(84.3f,15.2f));
                for(int i=0;i<3;i++)Turn(transform,"Thread",silver,false,Row(85+i*4,15),Row(86+i*4,16),Row(87+i*4,15));
            }
        }
        public void Marker(bool cap){
            var axis=new GameObject("Barrel axis").transform;
            axis.SetParent(transform,false);axis.localRotation=Quaternion.Euler(0,0,-90);
            var gold=Finish(new Color(.94f,.69f,.32f),.5f,.25f);
            var ink=Finish(new Color(.055f,.14f,.23f));
            var teal=Finish(new Color(.10f,.46f,.49f));
            if(cap){
                Turn(axis,"Cap",teal,false,Row(-24,10),Row(-24,13),Row(-23,14),Row(20,14),Row(24,11),Row(24,0));
                Turn(axis,"Socket",ink,false,Row(0,0),Row(0,10),Row(-24,10));
                Turn(axis,"Pinch band",ink,false,Row(9,14.2f),Row(15,14.2f));
                Turn(axis,"Cap rim",gold,false,Row(-23,14.1f),Row(-19,14.1f));
            }else{
                Turn(axis,"Lacquer",ink,false,Row(-60,0),Row(-60,11),Row(-57,14),Row(57,14),Row(60,12),Row(60,0));
                Turn(axis,"Grip",teal,false,Row(15,14.1f),Row(48,14.1f));
                Turn(axis,"Trim",gold,false,Row(48,14.2f),Row(52,14.2f));
                Turn(axis,"Ferrule",gold,false,Row(60,6),Row(74,6),Row(80,3));
                Turn(axis,"Nib",ink,false,Row(80,3),Row(84,2),Row(85,0));
            }
        }
        public void Wood(Renderer r){
            var timber=Finish(new Color(.64f,.36f,.18f),.25f);
                var tex=new Texture2D(256,128,TextureFormat.RGB24,true);
                for(int y=0;y<128;y++)for(int x=0;x<256;x++){
                    float grain=Mathf.PerlinNoise(x*.022f,y*.33f+Mathf.Sin(x*.06f+y*.035f));
                    tex.SetPixel(x,y,Color.white*(.68f+.32f*grain));
                }
                tex.Apply(true,true);owned.Add(tex);timber.mainTexture=tex;

            r.SetPropertyBlock(null);r.sharedMaterial=timber;r.enabled=true;
        }
    }
}
