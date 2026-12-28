using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Neuralife.G2
{
    [Serializable] public class Link
    {
        public string joint,link,mesh;
        public int drive,parent;
        public float ratio,offset,lower,upper;
        public bool follower;
        public float[] xyz,rpy,axis;
        [NonSerialized] public Vector3 p,u;
        [NonSerialized] public Quaternion r;
        public float Read(float[] q)=>drive<0?0:q[drive]*ratio+offset;
    }

    [Serializable] public class Mechanism
    {
        public Link[] nodes;
        public float[] lo,hi,zero,sign;
        public string[] names;
        public string version;
        public int[] configIndex;
        public static Mechanism Load()
        {
            var m=JsonUtility.FromJson<Mechanism>(Resources.Load<TextAsset>("G2Model").text);
            foreach(var l in m.nodes)
            {
                l.p=new Vector3(l.xyz[0],l.xyz[1],l.xyz[2]);
                l.u=new Vector3(l.axis[0],l.axis[1],l.axis[2]);
                l.r=Quaternion.AngleAxis(l.rpy[2]*Rad2Deg,Vector3.forward)*
                    Quaternion.AngleAxis(l.rpy[1]*Rad2Deg,Vector3.up)*Quaternion.AngleAxis(l.rpy[0]*Rad2Deg,Vector3.right);
            }
            return m;
        }
        public float[] ByName(string[] order,float[] angles)
        {
            if(order?.Length!=angles?.Length || order==null)throw new ArgumentException();
            var q=new float[13];
            for(int d=0;d<13;d++)
            {
                int i=Array.IndexOf(order,names[d]);
                if(i<0||Array.LastIndexOf(order,names[d])!=i||!float.IsFinite(angles[i]))throw new ArgumentException(names[d]);
                q[d]=angles[i];
            }
            return q;
        }
        public bool Legal(float[] q)
        {
            if(q?.Length!=13)return false;
            for(int d=0;d<13;d++)if(!(q[d]>=lo[d] && q[d]<=hi[d]))return false;
            return true;
        }
        public string Limit(float[] q)
        {
            string s="";
            for(int d=0;d<13;d++)
            {
                float v=Clamp(q[d],lo[d],hi[d]);
                if(q[d]!=v)s+=names[d]+(d>=6&&d<=9&&q[d]>v?":DIP-limit ":":range ");
                q[d]=v;
            }
            return s;
        }
    }

    public class FK
    {
        public const float Radius=.006f;
        public Vector3[] p=new Vector3[32],pad=new Vector3[8],normal=new Vector3[8];
        public Quaternion[] r=new Quaternion[32];
        public readonly Mechanism m;
        public int[] sensors=new int[5];
        public FK(Mechanism model)
        {
            m=model;
            int i=0;
            foreach(string finger in new[]{"thumb","index","middle","ring","pinky"})
                sensors[i++]=Array.FindIndex(m.nodes,l=>l.link=="right_"+finger+"_force_sensor");
        }
        public static Vector3 World(Vector3 x)=>new Vector3(x.y,x.z,-x.x);
        public static Quaternion World(Quaternion r)=>new Quaternion(-r.y,-r.z,r.x,r.w);
        public float Gap=>Vector3.Distance(pad[0],pad[1])-2*Radius;
        public float Facing
        {
            get {var dir=(pad[1]-pad[0]).normalized;return Vector3.Dot(dir,normal[0]-normal[1])*.5f;}
        }
        public void Set(float[] q,bool pair=false)
        {
            for(int i=0;i<m.nodes.Length;i++)
            {
                var n=m.nodes[i];int j=n.parent;
                var a=j<0?Quaternion.identity:r[j];
                p[i]=j<0?n.p:p[j]+a*n.p;
                r[i]=a*n.r;
                if(n.drive>=0)r[i]*=Quaternion.AngleAxis(n.Read(q)*Rad2Deg,n.u);
                if(pair && i==sensors[1])break;
            }
            for(int i=0;i<(pair?2:5);i++)
            {
                int j=sensors[i];
                pad[i]=p[j]+r[j]*new Vector3(0,.001f,-.005f);
                normal[i]=r[j]*Vector3.forward;
            }
            for(int i=5;i<8;i++){pad[i]=new Vector3(.026f,(6-i)*.023f,.111f);normal[i]=Vector3.right;}
        }
    }
}
