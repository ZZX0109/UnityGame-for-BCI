using System.Collections.Generic;
using UnityEngine;

namespace Neuralife.R6
{
    // The render geometry consumes solver poses only. In particular these
    // meshes never register colliders, move the contact pads or advance time.
    public sealed partial class R6Lab
    {
        static readonly Color Steel = new Color(.62f,.71f,.74f), Ink = new Color(.095f,.16f,.21f),
            Oak = new Color(.54f,.31f,.155f), Brass = new Color(.91f,.60f,.20f),
            Porcelain = new Color(.90f,.89f,.80f), Enamel = new Color(.075f,.48f,.49f);
        Mesh cylinder,buttonMesh,bow,tumbler,tumblerLip,cubeMesh;
        readonly List<Mesh> labMeshes = new List<Mesh>();

        // Closed radial section around local Y. Separate bands allow sharp
        // shoulders and an open bore without transparent overlays.
        Mesh Profile(string title,params Vector2[] ring){
            const int count=48;
            var points=new Vector3[ring.Length*count];
            var triangles=new int[points.Length*6];
            int k=0;
            for(int i=0;i<count;i++){
                float a=i*(Mathf.PI*2/count);
                var dir=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                for(int j=0;j<ring.Length;j++){
                    int p=i*ring.Length+j, q=i*ring.Length+(j+1)%ring.Length;
                    int next=(p+ring.Length)%points.Length, corner=(q+ring.Length)%points.Length;
                    points[p]=dir*ring[j].x+Vector3.up*ring[j].y;
                    triangles[k++]=p;triangles[k++]=q;triangles[k++]=next;
                    triangles[k++]=next;triangles[k++]=q;triangles[k++]=corner;
                }
            }
            var result=new Mesh { name=title,vertices=points,triangles=triangles };
            result.RecalculateNormals(); result.RecalculateBounds();
            labMeshes.Add(result);
            return result;
        }
        void PrepareProps(){
            cylinder=Profile("Turned fitting", new Vector2(0,-.5f),new Vector2(.455f,-.5f),
                new Vector2(.5f,-.456f),new Vector2(.5f,.456f),new Vector2(.455f,.5f),new Vector2(0,.5f));
            buttonMesh=Profile("Contact pad",new Vector2(0,-.5f),new Vector2(.25f,-.44f),
                new Vector2(.44f,-.29f),new Vector2(.5f,0),new Vector2(.44f,.29f),
                new Vector2(.25f,.44f),new Vector2(0,.5f));
            bow=Profile("Key bow",new Vector2(.052f,-.047f),new Vector2(.10f,-.047f),
                new Vector2(.12f,-.034f),new Vector2(.12f,.034f),new Vector2(.10f,.047f),
                new Vector2(.052f,.047f),new Vector2(.044f,.034f),new Vector2(.044f,-.034f));
            tumbler=Profile("Ceramic vessel",new Vector2(0,-.2f),new Vector2(.14f,-.2f),
                new Vector2(.156f,-.185f),new Vector2(.165f,.19f),new Vector2(.165f,.2f),
                new Vector2(.153f,.2f),new Vector2(.142f,-.17f),new Vector2(0,-.17f));
            tumblerLip=Profile("Vessel rim",new Vector2(.153f,-.006f),new Vector2(.167f,-.006f),
                new Vector2(.167f,.002f),new Vector2(.164f,.006f),new Vector2(.155f,.006f),new Vector2(.153f,.003f));
        }
        void Rod(Vector3 a,Vector3 b,float diameter,Color color){
            Vector3 delta=b-a;
            if(delta.sqrMagnitude<1e-10f)return;
            Shape((a+b)*.5f,new Vector3(diameter,delta.magnitude,diameter),color,
                Quaternion.FromToRotation(Vector3.up,delta),cylinder);
        }
        void KeyView(Vector3 p,Quaternion q,bool alongZ){
            if(alongZ)q=q*Quaternion.Euler(0,-90,0);
            Shape(p,Vector3.one,Brass,q*Quaternion.Euler(90,0,0),bow);
            Box(p+q*Vector3.right*.22f,new Vector3(.26f,.052f,.04f),Brass,q);
            Box(p+q*new Vector3(.19f,.005f,-.020f),new Vector3(.16f,.012f,.003f),Oak,q);
            for(int i=0;i<4;i++){
                float h=i==2?.045f:i==0?.032f:.018f;
                Box(p+q*new Vector3(.227f+.036f*i,-.024f-h/2,0),new Vector3(.023f,h,.034f),Brass,q);
            }
        }
        void CupView(Vector3 p,Quaternion q){
            Shape(p,Vector3.one,Enamel,q,tumbler);
            Shape(p+q*Vector3.up*.195f,Vector3.one,Porcelain,q,tumblerLip);
            Shape(p+q*Vector3.up*.159f,Vector3.one,Brass,q,tumblerLip);
        }
        void DoorView(Vector3 axis,Quaternion rot,Vector3 handle){
            // Hinge and lever still use the exact simulated pivot and angle.
            Box(axis+rot*Vector3.right*.45f,new Vector3(.9f,1.48f,.06f),Oak,rot);
            for(int i=0;i<2;i++){
                float y=i==0?.342f:-.354f;
                var center=axis+rot*new Vector3(.425f,y,-.034f);
                var border=new Color(.72f,.46f,.26f);
                Box(center,new Vector3(.596f,.546f,.008f),new Color(.43f,.24f,.12f),rot);
                for(int s=-1;s<=1;s+=2){
                    Box(center+rot*Vector3.right*(s*.3f),new Vector3(.021f,.57f,.026f),border,rot);
                    Box(center+rot*Vector3.up*(s*.274f),new Vector3(.60f,.021f,.026f),border,rot);
                }
            }
            for(int i=-1;i<=1;i++){
                var pivot=axis+Vector3.up*(i*.56f);
                Rod(pivot-Vector3.up*.062f,pivot+Vector3.up*.062f,.067f,Steel);
            }
            var forward=rot*Vector3.forward;
            Rod(handle+.052f*forward,handle+.091f*forward,.138f,Ink);
            Rod(handle,handle+.058f*forward,.057f,Steel);
            Vector3 end=handle+rot*Quaternion.Euler(0,0,door.Lever)*Vector3.left*.23f;
            Rod(handle,end,.052f,door.Unlocked?Aqua:Brass);
            Shape(end,Vector3.one*.052f,Steel,rot,buttonMesh);
            for(int s=0;s<2;s++)
                Box(axis+new Vector3(-.055f+s*1.01f,0,.046f),new Vector3(.08f,1.61f,.12f),Steel,Quaternion.identity);
            Box(axis+new Vector3(.45f,.784f,.046f),new Vector3(.94f,.058f,.12f),Steel,Quaternion.identity);
        }
        void CompressionView(Vector3 point){
            var topCenter=new Vector3(0,1.53f,0);
            Box(new Vector3(0,.32f,0),new Vector3(1.32f,.085f,1.32f),Ink,Quaternion.identity);
            Rod(topCenter,point+Vector3.up*.057f,.095f,Steel);
            Rod(topCenter-Vector3.up*.19f,topCenter+Vector3.up*.04f,.185f,Enamel);
            Rod(point,point+Vector3.up*.066f,.20f,Brass);
            Rod(point+Vector3.up*.066f,point+Vector3.up*.089f,.16f,Ink);
            for(int i=0;i<9;i++)
                Box(new Vector3(0,1.12f+.027f*i,-.049f),new Vector3(i%4==0?.058f:.032f,.004f,.004f),Ink,Quaternion.identity);
        }

        void Seat(Vector3 hip){
            Vector3 center=hip+new Vector3(0,-.108f,-.043f);
            Box(center,new Vector3(.28f,.066f,.458f),Slate,Quaternion.identity);
            Box(center-Vector3.up*.040f,new Vector3(.274f,.023f,.45f),Ink,Quaternion.identity);
            for(int i=-1;i<=1;i+=2){
                var back=center+new Vector3(i*.119f,0,.189f);
                var front=back-Vector3.forward*.378f;
                var rearFoot=back+new Vector3(0,-.4f,.012f);
                var foreFoot=front+new Vector3(0,-.4f,-.012f);
                Rod(rearFoot,back+Vector3.up*.416f,.032f,Steel);
                Rod(foreFoot,front,.032f,Steel);
                Rod(rearFoot,foreFoot,.031f,Ink);
            }
            Box(center+new Vector3(0,.306f,.189f),new Vector3(.335f,.245f,.046f),Slate,Quaternion.identity);
        }
        void Brace(Vector3 shoulder,Vector3 e,Vector3 w){
            var side=Vector3.right;
            Vector3 off=side*.085f,axis=e+off;
            Rod(shoulder+off,axis,.042f,Enamel);
            Rod(axis,w+off,.042f,Enamel);
            Rod(axis-side*.025f,axis+side*.025f,.108f,Ink);
            Rod(axis+side*.025f,axis+side*.038f,.086f,Steel);
            Rod(axis+side*.037f,axis+side*.044f,.036f,Brass);
            for(int i=0;i<2;i++){
                var center=i==0 ? (shoulder+e)*.5f : (e+w)*.5f;
                var along=(i==0 ? e-shoulder : w-e).normalized;
                Rod(center+side*.05f,center+off,.052f,Steel);
                Rod(center-along*.026f,center+along*.026f,i==0 ? .137f : .118f,Slate);
                Rod(center-along*.009f,center+along*.009f,i==0 ? .14f : .121f,Ink);
            }
        }

        // Keep the subject to the right of the live control panel. Uniformly
        // scale the controls on small displays instead of hiding the model.
        float PanelScale=>Mathf.Min(1f,Mathf.Min(Screen.width*.46f/704f,Screen.height/499f));
        void PlaceView(){
            if(!view || Screen.height<=0)return;
            bool close=Page==3 && !railPanel && chain==0 && !full && link==0;
            float panel=704f*PanelScale;
            float aspect=Mathf.Max(.1f,(Screen.width-panel)/Screen.height);
            float half=close ? .65f : 1.04f;
            float width=close || Page>=4 ? .75f : (Page==0 && link==1 ? 1.38f : 1.07f);
            view.orthographicSize=Mathf.Max(half,width/aspect);
            var center=new Vector3(Page==0 && link!=1 ? .16f : 0,close ? .62f : .76f,0);
            view.transform.position=center-view.transform.forward*3.5f
                -view.transform.right*(panel/Screen.height*view.orthographicSize);
        }
    }
}
