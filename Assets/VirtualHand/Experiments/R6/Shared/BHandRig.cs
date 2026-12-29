using System;
using UnityEngine;

namespace Neuralife.Integration
{
    // B1/B2. Local +Y distal, +Z dorsal. Same SI inputs as Calibration.joints.
    [Serializable]
    public sealed class BFit
    {
        public string version="fit-b/1", subject=Guid.NewGuid().ToString("N");
        public int side,size=1,mechanism;
        public float upper=.285f, forearm=.26f, thumb=.024f, strap=.58f, height=.012f;
        public float tilt,shift,sensor,shoulderY=.16f,plateY,brace=.025f;
        public bool follow=true,returning;
        public float Scale=>size==0?.86f:size==1?1f:1.16f;
        public void Check(){
            if(!(version=="fit-b/1" && !string.IsNullOrEmpty(subject) && side>=0 && side<2 &&
                 size>=0 && size<3 && mechanism>=0 && mechanism<3 && upper>=.245f && upper<=.331f &&
                 forearm>=.223f && forearm<=.302f && thumb>=.012f && thumb<=.04f &&
                 strap>=.25f && strap<=.9f && height>=0 && height<=.04f &&
                 Mathf.Abs(shift)<=.035f && Mathf.Abs(tilt)<=.45f && Mathf.Abs(sensor)<=.05f &&
                 Mathf.Abs(plateY)<=.04f && Mathf.Abs(shoulderY)<=.3f && brace>=.01f && brace<=.04f))
                throw new ArgumentException("装配版本或参数无效");
        }
        public void Resize(int value){
            size=value;upper=.285f*Scale;forearm=.26f*Scale;
        }
    }

    public sealed class BHandRig
    {
        public static readonly int[] Root={2,7,12,17,22};
        static readonly float[] Length={38,28,21,45,25,20,49,30,21,46,28,20,36,21,17};
        static readonly float[] X={0,-31,-10,11,31}, Y={29,86,90,84,74};
        static readonly float[] Range={1.05f,1.18f,1.25f,1.2f,1.35f,1.6f,1.16f,.55f};
        public readonly Vector3[] human=new Vector3[26],exo=new Vector3[26],guide=new Vector3[26];
        public readonly Vector3[] ties=new Vector3[15];
        public Vector3 shoulder,elbow,braceEnd,closest,other;
        public string pair;
        public float clearance,armError;
        public static float Limit(int i)=>Range[(i<4?0:4)+i%4];
        public static Vector3 Grip=>new Vector3(0,.059f,-.04f);
        public static Quaternion Basis=>Quaternion.LookRotation(Vector3.right,Vector3.forward);
        public static void Glove(float[] input,float[] output,int hypothesis,bool returning){
            if(input==null||input.Length!=5||output==null||output.Length!=20||
               hypothesis<0||hypothesis>2||Array.Exists(input,x=>!(x>=0&&x<=1)))
                throw new ArgumentException("聚合输入缺测");
            for(int j=0;j<5;j++){
                for(int k=0;k<3;k++){
                    int order=hypothesis==2&&returning?2-k:k;
                    output[4*j+k]=hypothesis==0?input[j]:Mathf.Clamp01(3*input[j]-order);
                }
                output[4*j+3]=.5f;
            }
        }
        public static void Gesture(int index,float[] q){
            if(index<0||index>12)throw new ArgumentOutOfRangeException();
            float x=index==1?.5f:index==2?1f:index==3?.69f:index>=8?.8f:0;
            for(int j=0;j<5;j++){
                q[4*j]=x;q[4*j+1]=.8f*x;q[4*j+2]=.76f*x;q[4*j+3]=j==0?.5f-.15f*x:.5f;
            }
            if(index>=8){Array.Clear(q,(index-8)*4,3);return;}
            if(index<4)return;
            if(index!=7){q[0]=.76f;q[1]=.52f;q[2]=.31f;}
            if(index!=4){q[4]=.72f;q[5]=.59f;q[6]=.55f;}
            q[3]=index==4?.93f:index==6?.65f:.5f;
        }
        public static void Check(float[] c){
            if(c==null || c.Length!=20)throw new ArgumentException("通道数");
            foreach(float v in c)if(!(v>=0 && v<=1))throw new ArgumentException("输入范围");
        }
        static Vector3 Unit(Vector3 v){
            if(v.sqrMagnitude<1e-15f)throw new ArgumentException("退化骨段");
            return v.normalized;
        }
        public static void Solve(BFit m,float[] c,Vector3[] p,bool device){
            Check(c);
            float sign=m.side==0?1:-1;
            p[0]=Vector3.zero;p[1]=Vector3.up*(.046f*m.Scale);
            for(int i=0;i<5;i++){
                int a=Root[i],j=4*i;
                p[a]=new Vector3((i==0?-m.thumb:X[i]*.001f)*sign,Y[i]*.001f,0)*m.Scale;
                if(i>0)p[a-1]=p[a]*.35f;
                float yaw=(c[j+3]-.5f)*Limit(j+3)+(i==0?.83f:0);
                float bend=0;
                for(int k=0;k<3;k++){
                    float v=c[j+k];
                    if(device && m.mechanism!=2){
                        if(m.mechanism==1 && k==2)v=.72f*c[j+1];
                        v=Mathf.Clamp01(v+(m.returning?1:-1)*(m.mechanism==1?.025f:.008f));
                    }
                    bend+=v*Limit(j+k);
                    Vector3 d=new Vector3(-sign*Mathf.Sin(yaw)*Mathf.Cos(bend),
                        Mathf.Cos(yaw)*Mathf.Cos(bend),-Mathf.Sin(bend));
                    p[a+k+1]=p[a+k]+d*(Length[3*i+k]*.001f*m.Scale);
                }
            }
        }

        // Closest points on two finite segments. Include parallel and point cases.
        public static float Distance(Vector3 a,Vector3 b,Vector3 c,Vector3 d,out Vector3 u,out Vector3 v){
            Vector3 x=b-a,y=d-c,r=a-c;
            float xx=x.sqrMagnitude,yy=y.sqrMagnitude,xy=Vector3.Dot(x,y);
            float xr=Vector3.Dot(x,r),yr=Vector3.Dot(y,r);
            float det=xx*yy-xy*xy;
            float s=det>1e-7f*xx*yy?Mathf.Clamp01((xy*yr-xr*yy)/det):0;
            float t=yy>1e-14f?Mathf.Clamp01((xy*s+yr)/yy):0;
            s=xx>1e-14f?Mathf.Clamp01((xy*t-xr)/xx):0;
            u=a+x*s;v=c+y*t;
            return Vector3.Distance(u,v);
        }
        void Gap(Vector3 a,Vector3 b,Vector3 c,Vector3 d,float radii,string type,int i,int j){
            float gap=Distance(a,b,c,d,out var x,out var y)-radii;
            if(gap<clearance){
                clearance=gap;closest=x;other=y;pair=type+" "+(i+1)+" / "+(j+1);
            }
        }
        public void Update(BFit m,float[] c,Vector3 grip,Quaternion wrist){
            m.Check();Solve(m,c,human,false);Solve(m,c,exo,true);
            var tilt=Quaternion.AngleAxis(m.tilt*Mathf.Rad2Deg,Vector3.right);
            var rotation=wrist*Basis;
            var origin=grip-rotation*(Grip*m.Scale);
            for(int a=0;a<26;a++){
                exo[a]=tilt*exo[a]+Vector3.right*m.shift;
                guide[a]=exo[a]+new Vector3(0,m.plateY,m.height);
            }
            if(m.follow)for(int i=0;i<5;i++){
                int a=Root[i];
                float yaw=(c[4*i+3]-.5f)*Limit(4*i+3)+(i==0?.83f:0);
                var tangent=tilt*new Vector3(Mathf.Cos(yaw),Mathf.Sin(yaw)*(m.side==0?1:-1),0);
                Vector3 Normal(int j)=>Unit(Vector3.Cross(tangent,exo[j+1]-exo[j]));
                for(int j=a;j<a+4;j++)
                    guide[j]=exo[j]+Vector3.up*m.plateY+
                        m.height*Unit(Normal(Math.Max(a,j-1))+Normal(Math.Min(a+2,j)));
            }
            for(int i=0;i<26;i++){
                human[i]=origin+rotation*human[i];exo[i]=origin+rotation*exo[i];
                guide[i]=origin+rotation*guide[i];
            }
            shoulder=new Vector3(m.side==0?.19f:-.19f,m.shoulderY,-.34f);
            var ray=origin-shoulder;
            float span=Mathf.Clamp(ray.magnitude,Mathf.Abs(m.upper-m.forearm)+1e-6f,m.upper+m.forearm);
            armError=Mathf.Abs(ray.magnitude-span);
            float along=(m.upper*m.upper-m.forearm*m.forearm+span*span)/(2*span);
            var plane=Vector3.ProjectOnPlane(Vector3.down,ray).normalized;
            elbow=shoulder+ray.normalized*along+plane*Mathf.Sqrt(Mathf.Max(0,m.upper*m.upper-along*along));
            braceEnd=guide[0]+rotation*Vector3.forward*m.brace;
            clearance=float.PositiveInfinity;
            float radius=m.mechanism==1?.001f:.002f;
            for(int i=0;i<15;i++){
                int a=Root[i/3]+i%3;
                ties[i]=Vector3.Lerp(guide[a],guide[a+1],m.strap);
                Gap(guide[0],braceEnd,human[a],human[a+1],.011f,"腕托 / 指",0,a);
                for(int j=0;j<15;j++){
                    int b=Root[j/3]+j%3;
                    Gap(guide[a],guide[a+1],human[b],human[b+1],radius+.006f,"导向 / 指",a,b);
                    if(i/3<j/3)Gap(guide[a],guide[a+1],guide[b],guide[b+1],2*radius,"导向 / 导向",a,b);
                }
            }
        }
    }
}
