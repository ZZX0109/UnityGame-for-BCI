using UnityEngine;

namespace Neuralife.Integration
{
    public sealed partial class H39Mount
    {
        bool detailed;
        public bool Detail {
            get=>detailed;
            set {if(value==detailed)return;detailed=value;BindCableZero();}
        }
        public float SupportFraction=.8f;
        // Display-only actuator pairs on the replica. No anatomical attachment claims.
        public void Groups(Arm7.Frame f,int channel)
        {
            for(int j=0;j<7;j++){
                var a=j<3?Upper.position:j<5?Fore.position:Palm.position;
                var b=j<3?Fore.position:j<5?Palm.position:Fingers[1,0].position;
                var along=(b-a).normalized;
                var across=Vector3.ProjectOnPlane(ElbowAxis,along).normalized;
                if(across.sqrMagnitude<.5f)across=Vector3.Cross(along,Frame*Vector3.up).normalized;
                for(int k=0;k<2;k++){
                    int i=2*j+k;
                    var n=Quaternion.AngleAxis((j<3?j-1:j<5?j-3.5f:j-5.5f)*24,along)*across;
                    var off=n*((k==0?1:-1)*(j<3?.097f:j<5?.081f:.046f));
                    float value=channel==1?(float)f.fatigue[i]:channel==2?(float)f.force_n[i]/300:(float)f.activation[i];
                    Rod("group"+i,Vector3.Lerp(a,b,.12f)+off,Vector3.Lerp(a,b,.87f)+off,
                        .004f+.018f*Mathf.Clamp01(value),k==0?amber:teal);
                }
            }
        }
        public Vector3 ElbowAxis{get;private set;}
        public float ElbowAngle{get;private set;}
        public float RailStroke{get;private set;}
        public Vector3 ShoulderAnchor{get;private set;}
        public Vector3 ElbowPin{get;private set;}
        public Vector3 WristPort{get;private set;}
        void Pad(string id,Vector3 p,Quaternion q,float width,float height,float depth,Material surface)
            =>Part("A39 "+id,Shape("box"),surface,p,q,new Vector3(width,height,depth));
        void Shell(string id,Vector3 p,Quaternion q,float width,float height,float length,Material surface)
            =>Part("A39 "+id,Shape("cuff"),surface,p,q,new Vector3(width,height,length));
        void Sleeve(string id,Vector3 p,Quaternion rot,float radius,float length)
        {
            var back=rot*Vector3.up;var side=rot*Vector3.right*S;
            var along=rot*Vector3.forward;
            Shell(id+" soft",p,rot,radius*1.96f,radius*2,length+.009f,pad);
            Shell(id+" shell",p,rot,radius*2.1f,radius*2.14f,length,shell);
            for(int k=-1;k<=1;k+=2)
            {
                var c=p+along*k*length*.32f;
                Shell(id+" strap"+k,c,rot,radius*2.18f,radius*2.22f,.014f,ink);
                var latch=c+back*radius*.965f+side*radius*.49f;
                Pad(id+" clasp"+k,latch,rot,.022f,.009f,.019f,teal);
                Pad(id+" catch"+k,latch+back*.005f,rot,.013f,.003f,.012f,steel);
            }
        }
        Mesh ShoulderCup()
        {
            if(sections.TryGetValue("shoulder",out var found))return found;
            int around=Level==0?32:16,rings=Level==0?9:5;
            var points=new Vector3[around*(rings+1)];
            var tris=new int[around*rings*6];int k=0;
            for(int j=0;j<=rings;j++)
            {
                float a=.01f+Mathf.PI*.645f*j/rings;
                for(int i=0;i<around;i++)
                {
                    float t=2*Mathf.PI*i/around;
                    int index=j*around+i,adj=j*around+(i+1)%around;
                    points[index]=new Vector3(Mathf.Cos(t)*Mathf.Sin(a),Mathf.Sin(t)*Mathf.Sin(a),-Mathf.Cos(a));
                    if(j==rings)continue;
                    tris[k++]=index;tris[k++]=adj;tris[k++]=index+around;
                    tris[k++]=adj;tris[k++]=adj+around;tris[k++]=index+around;
                }
            }
            var mesh=new Mesh{name="A39 socket",vertices=points,triangles=tris};
            mesh.RecalculateNormals();sections.Add("shoulder",mesh);return mesh;
        }
        partial void Arm()
        {
            Vector3 s=Upper.position,e=Fore.position,w=Palm.position;
            var u=(e-s).normalized;var v=(w-e).normalized;
            ElbowAngle=Vector3.Angle(u,v);
            var lateral=Upper.parent?Upper.parent.root.right*S:Vector3.right*S;
            var cross=Vector3.Cross(v,u);
            if(Vector3.Dot(cross,lateral)<0)cross=-cross;
            var prev=ElbowAxis.sqrMagnitude>.5f?ElbowAxis:lateral;
            if(Vector3.Dot(cross,prev)<0)cross=-cross;
            var prior=Vector3.ProjectOnPlane(prev,u).normalized;
            if(prior.sqrMagnitude<.5f)prior=Vector3.ProjectOnPlane(Vector3.forward,u).normalized;
            var x=ElbowAxis=Vector3.Slerp(prior,cross.normalized,Mathf.InverseLerp(.015f,.14f,cross.magnitude)).normalized;
            var upperQ=Quaternion.LookRotation(u,x);
            var lowerQ=Quaternion.LookRotation(v,x);
            var hinge=ElbowPin=e+x*.058f;
            var shoulder=ShoulderAnchor=s+x*.086f;
            Part("A39 acromion",ShoulderCup(),ink,s,upperQ,new Vector3(.096f,.097f,.084f));
            Shell("shoulder pad",s+u*.032f,upperQ,.181f,.181f,.021f,pad);
            Shell("shoulder trim",s+u*.030f,upperQ,.198f,.198f,.009f,teal);
            var chest=Upper.parent?Upper.parent.position:s-x*.15f;
            // The proximal anchor belongs to the torso. The lateral frame follows the humerus.
            var padTop=chest+Vector3.up*.045f+x*.062f;
            Box("A39 yoke",padTop,s+Vector3.up*.073f,.054f,.014f,Vector3.up,pad);
            Box("A39 shoulder belt",padTop+Vector3.up*.01f,s+Vector3.up*.082f,.042f,.008f,Vector3.up,ink);
            Box("A39 socket",s+Vector3.up*.088f,shoulder,.045f,.02f,Vector3.forward,teal);
            Rod("A39 pivot base",shoulder-x*.015f,shoulder+x*.012f,.05f,ink);
            Rod("A39 joint",shoulder+x*.012f,shoulder+x*.017f,.04f,teal);
            Pin("A39 proximal",shoulder,x,.04f,.011f);
            Sleeve("humerus",Vector3.Lerp(s,e,.48f),upperQ,.069f,.098f);
            Box("A39 upper bar",shoulder,hinge,.03f,.014f,x,ink);
            Box("A39 upper inlay",shoulder+x*.008f,hinge+x*.008f,.017f,.003f,x,steel);
            var sleeve=Vector3.Lerp(e,w,.42f);
            Sleeve("forearm",sleeve,lowerQ,.054f,.076f);
            var distal=w-v*.028f;
            Shell("wrist lining",distal,lowerQ,LongSocket?.085f:.075f,LongSocket?.081f:.071f,.034f,pad);
            Shell("single wrist",distal,lowerQ,LongSocket?.091f:.081f,LongSocket?.087f:.077f,.028f,teal);
            var end=distal+x*.053f;
            var channel=hinge+x*.014f;
            var slider=channel+(end-channel).normalized*.129f;
            Box("A39 rail",channel,slider,.029f,.014f,x,ink);
            Box("A39 moving rail",slider,end,.018f,.01f,x,steel);
            Box("A39 cable guide",channel+x*.008f,slider+x*.008f,.006f,.004f,x,teal);
            Pad("carriage",slider,lowerQ,.035f,.021f,.025f,teal);
            Pin("A39 rail end",end,x,.02f,.012f);
            RailStroke=1000*Vector3.Distance(slider,end);
            Rod("A39 elbow spacer",hinge-x*.012f,hinge+x*.022f,.056f,ink);
            Rod("A39 elbow bearing",hinge+x*.021f,hinge+x*.024f,.049f,steel);
            Rod("A39 elbow cap",hinge+x*.024f,hinge+x*.029f,.038f,teal);
            Pin("A39 flexion",hinge+x*.01f,x,.045f,.014f);
            Pad("elbow stop",hinge+u*.024f,upperQ,.015f,.032f,.012f,amber);
            var wristTop=distal+Vector3.ProjectOnPlane(Frame*Vector3.up,v).normalized*.039f;
            var port=WristPort=Centre-Frame*Vector3.forward*.036f+Frame*Vector3.up*.007f;
            Box("A39 wrist bridge",wristTop,port,.023f,.009f,Frame*Vector3.up,steel);
            Pin("A39 wrist",wristTop,Frame*Vector3.right,.031f,.011f);
            Pin("A39 palm",port,Frame*Vector3.right,.028f,.008f);
            if(Detail)
            {
                // Independent bearing layers. The support marker follows the forearm, never the headset.
                var mid=Vector3.Lerp(s,e,.33f)+x*.086f;
                Pad("upper lock",mid,upperQ,.039f,.022f,.027f,teal);
                Pin("A39 upper lock screw",mid,x,.028f,.006f);
                Pin("A39 medial",e-x*.055f,x,.021f,.018f);
                Shell("elbow guard",e-u*.039f,upperQ,.115f,.122f,.022f,pad);
                var neutral=Vector3.ProjectOnPlane(Frame*Vector3.up,v).normalized;
                var spin=Quaternion.LookRotation(v,neutral);
                Shell("rotation core",w-v*.077f,lowerQ,.095f,.094f,.03f,ink);
                Shell("rotation dial",w-v*.077f,spin,.098f,.097f,.017f,steel);
                Pad("pronation index",w-v*.077f+neutral*.049f,spin,.017f,.006f,.009f,amber);
                var contact=Vector3.Lerp(e,w,SupportFraction);
                Pad("support",contact-x*.053f,lowerQ,.043f,.014f,.058f,teal);
                Rod("A39 support bolt",contact-x*.052f,contact-x*.063f,.011f,steel);
                var bend=Vector3.Lerp(wristTop,port,.48f)+neutral*.014f;
                Rod("A39 cable flex",wristTop,bend,.004f,ink);
                Rod("A39 cable relief",bend,port,.004f,ink);
                Pin("A39 deviation",port+Frame*Vector3.up*.0065f,Frame*Vector3.up,.012f,.006f);
                Armor(s,upperQ,shoulder,hinge,x,channel,slider,end,v,neutral,w);
                if(debug){
                    Rod("A39 shoulder flex",s-x*.11f,s+x*.11f,.004f,red);
                    Rod("A39 shoulder swing",s-upperQ*Vector3.right*.10f,s+upperQ*Vector3.right*.10f,.004f,teal);
                    Rod("A39 shoulder twist",s-u*.11f,s+u*.11f,.004f,amber);
                }
            }
            if(debug)
            {
                Rod("A39 anatomical axis",e-x*.076f,e+x*.095f,.002f,red);
                Rod("A39 anatomy",s,e,.002f,amber);
            }
        }
    }
}
