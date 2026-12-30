using UnityEngine;

namespace Neuralife.Integration
{
    public sealed partial class H39Mount
    {
        public float[] CableMm=new float[3];
        public float[] CableTravelMm=new float[3];
        public float ThumbSpread,ThumbFlex,ThumbMcp;
        readonly float[] neutralCable=new float[3];
        public bool ShowRuler;
        internal float Opposition;
        Mesh RoundSection()
        {
            int n=Level==0?10:Level==1?7:5;
            var v=new Vector3[2*n];var f=new int[12*n-12];int k=0;
            for(int i=0;i<n;i++)
            {
                var a=i*2*Mathf.PI/n;
                v[i]=new Vector3(.5f*Mathf.Cos(a),.5f*Mathf.Sin(a),-.5f);v[i+n]=v[i]+Vector3.forward;
                int j=(i+1)%n;
                f[k++]=i;f[k++]=j;f[k++]=j+n;f[k++]=i;f[k++]=j+n;f[k++]=i+n;
                if(i>0&&i<n-1){f[k++]=0;f[k++]=j;f[k++]=i;f[k++]=n;f[k++]=i+n;f[k++]=j+n;}
            }
            var mesh=new Mesh{name="H39 axle",vertices=v,triangles=f};
            mesh.RecalculateNormals();return mesh;
        }
        static readonly int[] pulleys={34,36,38};
        public void BindCableZero()=>Thumb(false);
        void Thumb(bool draw)
        {
            var a=Fingers[4,0].position;var b=Fingers[4,1].position;var c=Fingers[4,2].position;
            var tip=Fingers[4,3].position;
            var radial=Frame*Vector3.left*S;
            var above=Frame*Vector3.up;
            var outward=(radial+.32f*above).normalized;
            var q=Quaternion.LookRotation(c-b,outward);
            // Transfer the previous shell normal as the distal axis approaches
            // the radial up-vector. A raw look-at can reverse all three clamp lanes.
            var tangent=(tip-c).normalized;
            float weight=Detail?Mathf.SmoothStep(0,1,Mathf.InverseLerp(.62f,.90f,Mathf.Abs(Vector3.Dot(tangent,outward)))):0;
            var dorsal=Quaternion.FromToRotation(c-b,tangent)*(q*Vector3.up);
            var r=Quaternion.LookRotation(tip-c,Vector3.Lerp(outward,dorsal,weight));
            ThumbSpread=Vector3.SignedAngle(Frame*Vector3.forward,b-a,above)*S;
            ThumbFlex=Vector3.Angle(c-b,tip-c);
            ThumbMcp=Vector3.Angle(b-a,c-b);
            // The B-only saddle turns with the additional opposition DOF.
            // Keep the distal normal anatomical. The three guides fan out along
            // the saddle axis to clear the thenar eminence on the return too.
            float roll=Detail?Mathf.SmoothStep(0,1,Mathf.InverseLerp(.5f,1,Opposition)):0;
            q*=Quaternion.AngleAxis(S*(ShortSocket?50:45)*roll,Vector3.forward);
            var socket=(b+c)/2+q*Vector3.up*(.008f+roll*(LongSocket?.0045f:.0035f));
            var cap=c+(tip-c)*.49f+r*new Vector3(-.001f*S,ShortSocket?.022f:.0195f,-.0085f);
            var axle=Frame*Vector3.right;
            if(draw)
            {
                // Reuse both half shells as spaced dorsal saddles. Keep the grasp side open.
                // M uses a lower seat under the raised guide. Keep the two
                // shells rigidly spaced while #32 folds past #39.
                var seat=socket-q*Vector3.up*(!ShortSocket&&!LongSocket?.003f*roll:0);
                Cad(35,teal,seat-q*Vector3.forward*.006f,q*Quaternion.AngleAxis(180,Vector3.forward),.82f);
                Cad(39,steel,seat+q*Vector3.forward*.006f,q,.82f);
                Cad(32,shell,cap,r,.83f);
                Box("Thumb liner",cap-r*Vector3.up*.012f,cap+r*Vector3.up*.002f,.014f,.015f,r*Vector3.forward,pad);
            }
            for(int k=0;k<3;k++)
            {
                // Stagger the three guide drums without moving their bases.
                // A line from the inside guide otherwise cuts through its neighbour.
                float step=Detail?k*.00225f:0;
                var drum=Centre+Frame*new Vector3(S*(-.028f+k*.008f),.013f+step,-.024f);
                var feed=drum+above*.0061f;
                // Fixed lateral outrigger on the palm bracket clears the folded thumb.
                float offset=Detail?(ShortSocket?.017f:LongSocket?.048f:.028f):0;
                var eye=Centre+Frame*new Vector3(S*(-.060f-offset+k*.0015f),.012f,.005f+k*.004f);
                // Stagger the outer small-size fairlead along the local saddle.
                // This clears the middle cable through the full opposition arc.
                var guide=socket+q*new Vector3(S*(k-1)*.006f,.013f,(Detail&&ShortSocket&&k==2?-.002f:0)-.003f*k*roll);
                var ferrule=cap+r*new Vector3(S*(k-1)*.006f,.011f,0);
                float length=1000*((feed-eye).magnitude+(eye-guide).magnitude+(guide-ferrule).magnitude);
                if(!draw){neutralCable[k]=length;continue;}
                CableMm[k]=length;CableTravelMm[k]=length-neutralCable[k];
                string id="Cable"+k;
                Cad(pulleys[k],k==1?ink:amber,drum,Frame,.34f);
                Pin(id+" hub",drum,axle,Detail?.0046f:.006f,.0016f);
                Rod(id+" riser",drum,drum-above*(.009f+step),.003f,ink);
                Rod(id+" route",feed,eye,.00125f,amber);
                // The angled root keeps the return cable outside both neighbouring
                // posts, including the large glove under full opposition.
                var post=Detail?eye+Frame*new Vector3(.003f*S,-.002f,0):eye;
                if(Detail)Rod(id+" post",eye,post,.0032f,ink);
                Rod(id+" fairlead",post,eye+Frame*new Vector3((.024f+offset)*S,-.009f,0),.0032f,ink);
                Rod(id+" exit",eye,guide,.0013f,amber);
                Rod(id+" end",guide,ferrule,.0013f,amber);
                Rod(id+" guide",guide,guide-q*Vector3.up*.005f,.0028f,ink);
                Rod(id+" clamp",ferrule,ferrule-r*Vector3.up*.005f,.0028f,teal);
            }
        }
        // Synthetic hand-relative targets. No ownership state or physics.
        // No measured winding direction. The three drums are stationary guides.
        public void Inspect(bool exploded,bool stockOnly)
        {
            foreach(var item in Items){
                if(!item.Value.enabled)continue;
                if(!item.Key.StartsWith("H39_")){
                    if(stockOnly)item.Value.enabled=false;
                    continue;
                }
                if(!exploded)continue;
                var part=item.Value.transform;
                int id=int.Parse(item.Key.Substring(4));
                var delta=item.Value.bounds.center-Centre;
                part.position+=.52f*delta+Frame*new Vector3(0,.019f*(id%4+1),.009f*((id%3)-1));
            }
        }
        public void DrawReference(int kind)
        {
            var x=Frame*Vector3.right;
            if(kind==1)
            {
                var q=Vector3.Lerp(Fingers[4,3].position,Fingers[0,3].position,.5f);
                var pen=(x*S+Frame*new Vector3(0,.4f,-.38f)).normalized;
                Rod("Q39 ink",q-.053f*pen,q+.074f*pen,.009f,teal);
                Rod("Q39 nib",q-.061f*pen,q-.053f*pen,.004f,amber);
                return;
            }
            // Locate the same rigid inspection prop from the synthetic palm size. BCup is independent.
            var c=Palm.position+Frame*new Vector3(S*.010f,-.048f,ShortSocket?.07654f:.089f);
            var a=c-.052f*x;var b=c+.052f*x;
            Rod("Q39 cup",a,b,.047f,shell);
            Rod("Q39 rim",b,b+.004f*x,.050f,teal);
            Rod("Q39 inside",b+.004f*x,b+.0045f*x,.043f,ink);
            Rod("Q39 base",a-.004f*x,a,.045f,teal);
        }
        partial void Extras(int count,bool arm)
        {
            if(count>=5)Thumb(true);
            if(arm)Arm();
            if(!ShowRuler)return;
            for(int i=0;i<10;i++)
            {
                var start=Palm.position+Frame*new Vector3(-.095f,0,.04f+i*.01f);
                Box("10mm "+i,start,start+Frame*Vector3.forward*.01f,.006f,.002f,Frame*Vector3.up,i%2==0?teal:shell);
            }
        }
        partial void Arm();
    }
}
