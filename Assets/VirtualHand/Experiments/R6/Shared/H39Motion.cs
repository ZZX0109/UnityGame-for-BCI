using UnityEngine;
namespace Neuralife.Integration
{
    public static class H39Motion
    {
        public static readonly string[] Poses={"张手","食指","中指","无名指","小指","拇指","拇食捏","拇中捏","拇小对掌","握笔","半握","柱握","握拳","松开","翻掌","抬臂"};
        public static void Pose(int id,float[] q)
        {
            BHandRig.Gesture(0,q);
            void Bend(int finger,float value)
            {
                int j=4*finger;
                q[j]=value;q[j+1]=value*.78f;q[j+2]=value*.73f;
            }
            if(id>=1&&id<=5)Bend(id%5,.74f);
            if(id>=5&&id<=9)
            {
                Bend(0,id==8?.92f:.78f);q[3]=id==8?.05f:id==7?.2f:.43f;
                if(id>5)Bend(id==7?2:id==8?4:1,.72f);
                if(id==9){Bend(2,.72f);Bend(3,.56f);Bend(4,.58f);}
            }
            if(id>=10&&id<=12)
            {
                for(int i=0;i<5;i++)Bend(i,id==10?.4f:id==11?.69f:.88f);
                q[3]=.39f;
            }
        }
        // B-only synthetic examples from the deterministic pad-centre search.
        // These controls never replace a tracked or recorded pose.
        static readonly float[][] Pinches={
            new[]{0.5672412f,0.5971657f,0.32491833f,0.8629558f,1f,0.68f,1f,0.537538946f},
            new[]{0.9375f,1f,0.22800988f,0.535123467f,0.9375f,0.68f,0.780296147f,0.419043422f},
            new[]{1f,1f,0.5539616f,0.288472533f,1f,0.68f,0.7397273f,1f},
            new[]{0.740871131f,0.4360692f,0.493134439f,0.886969f,1f,0.68f,1f,0.382428735f}
        };
        public static void Demonstration(int id,float[] q){
            Pose(id,q);
            if(id<6||id>9)return;
            var pinch=Pinches[id-6];
            // The fitted pad centres sit inside the actual skinned tips. Stop just
            // before their first surface crossing. The little finger has its own
            // end point within the L carriage travel. User input is never clamped.
            float reach=id==8?.975f:id==7?1f:.913f;
            System.Array.Copy(pinch,0,q,0,4);
            System.Array.Copy(pinch,4,q,id==7?8:id==8?16:4,4);
            for(int i=0;i<20;i++)q[i]=Mathf.Lerp(i%4==3?.5f:0,q[i],reach);
        }
        public static Quaternion Wrist(int id)=>id==14?Quaternion.Euler(0,0,155):Quaternion.identity;
        public static int Cycle(float t,float[] q,float[] a,float[] b,out Quaternion wrist)
        {
            int index=(int)t%Poses.Length,prev=(index+Poses.Length-1)%Poses.Length;
            Pose(prev,a);Pose(index,b);
            float u=Mathf.SmoothStep(0,1,Mathf.Repeat(t,1)*1.55f);
            for(int j=0;j<20;j++)q[j]=Mathf.Lerp(a[j],b[j],u);
            wrist=Quaternion.Slerp(Wrist(prev),Wrist(index),u);return index;
        }
    }
}
