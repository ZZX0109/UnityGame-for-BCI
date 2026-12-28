using System.Collections.Generic;
using UnityEngine;
using Ring = Neuralife.Wheelchair.E50ModelMesh.Ring;

namespace Neuralife.Wheelchair
{
    public sealed partial class E50Model
    {
        // Soft trim is illustrative. The seat datum, pelvis, hands and collision
        // proxies stay on the preview axes when the cover is replaced.
        void Upholstery(WheelchairProfile p)
        {
            var m = new E50ModelMesh();
            var seat = Y*p.seatHeight;
            m.Panel(seat+V(0,-.078f,.081f), V(.458f,.037f,.443f), Carbon,.015f,null,28);
            m.Cushion(seat,false,Foam,Weave);
            m.Cushion(seat,true,Foam,Weave);

            // One-piece backing, clamped to the uprights behind the flexible pad.
            m.Loft(seat,Carbon,.51f,
                new Ring(-.044f,.200f,.023f,-.126f,.024f),
                new Ring(.085f,.219f,.023f,-.161f,.033f),
                new Ring(.211f,.194f,.019f,-.195f,.043f),
                new Ring(.341f,.214f,.018f,-.219f,.047f),
                new Ring(.405f,.202f,.017f,-.222f,.037f),
                new Ring(.436f,.169f,.017f,-.224f,.031f));
            for(int s=-1;s<=1;s+=2)
            {
                var side = X*s;
                for(int j=0;j<2;j++)
                {
                    float h = .057f + .246f*j;
                    var centre = seat + V(.216f*s,h,-.077f-(.030f+h)*.296f);
                    var bearing = Quaternion.AngleAxis(-16.5f,X);
                    m.Panel(centre-.011f*side, V(.055f,.046f,.042f), Carbon,.006f,bearing,16);
                    m.Panel(centre-.011f*side, V(.056f,.032f,.043f), Tyre,.004f,bearing,16);
                    m.Rod(centre+.015f*side,centre+.019f*side,.007f,Alloy);
                    m.Rod(centre+.019f*side,centre+.0197f*side,.0034f,Tyre,6);
                }
            }

            // Folded top hem, pocket body and recessed pull on the attendant side.
            var pocket = seat + V(0,.248f,-.224f);
            m.Loft(pocket,Foam,.31f,
                new Ring(-.111f,.126f,.014f,.033f),
                new Ring(-.106f,.148f,.025f,.026f,.014f),
                new Ring(-.084f,.158f,.028f,.013f,.016f),
                new Ring(.049f,.160f,.022f,-.006f,.015f),
                new Ring(.092f,.157f,.016f,-.009f,.011f),
                new Ring(.100f,.148f,.010f,-.009f,.010f));
            m.Panel(pocket+V(0,.081f,-.024f),V(.303f,.011f,.005f),Tyre,.002f);
            m.Panel(pocket+V(0,.092f,-.024f),V(.311f,.018f,.009f),Foam,.003f);
            m.Panel(pocket+V(.117f,.076f,-.028f),V(.013f,.010f,.006f),Alloy,.002f);
            m.Panel(pocket+V(.113f,.059f,-.033f),V(.009f,.033f,.004f),Carbon,.001f,Quaternion.Euler(5,0,-14));
            Finish(m,Node(transform,"Seat and back",Vector3.zero));
        }
    }

    internal sealed partial class E50ModelMesh
    {
        // A half section starts on the occupant-facing centreline and rolls
        // around the bolster onto the underside. The narrow valleys at the
        // insert and edge model the seam allowance and a raised cord.
        static readonly Vector2[] Cover =
        {
            new Vector2(0,0),new Vector2(.13f,.002f),new Vector2(.27f,.009f),
            new Vector2(.39f,.011f),new Vector2(.49f,.012f),new Vector2(.555f,.016f),
            new Vector2(.590f,.023f),new Vector2(.606f,.035f),new Vector2(.622f,.057f),
            new Vector2(.636f,.099f),new Vector2(.648f,.112f),new Vector2(.660f,.069f),
            new Vector2(.671f,.046f),new Vector2(.682f,.031f),new Vector2(.700f,.017f),
            new Vector2(.742f,-.005f),new Vector2(.800f,-.019f),new Vector2(.852f,-.010f),
            new Vector2(.898f,.028f),new Vector2(.938f,.088f),new Vector2(.967f,.17f),
            new Vector2(.985f,.268f),new Vector2(.991f,.352f),new Vector2(.989f,.389f),
            new Vector2(.996f,.399f),new Vector2(1,.415f),new Vector2(.999f,.431f),
            new Vector2(.994f,.445f),new Vector2(.992f,.516f),new Vector2(.979f,.725f),
            new Vector2(.943f,.875f),new Vector2(.882f,.955f),new Vector2(.768f,.989f),
            new Vector2(.52f,1),new Vector2(.25f,1),new Vector2(0,1)
        };

        static Color32 CoverTone(Color32 c,float k)
        {
            return new Color32((byte)Mathf.Min(255,c.r*k),(byte)Mathf.Min(255,c.g*k),
                (byte)Mathf.Min(255,c.b*k),c.a);
        }

        public void Cushion(Vector3 datum,bool back,Color32 surround,Color32 insert)
        {
            // t is distance along the pad. Add intermediate rings only at the
            // rolled ends and around the sculpted cross seams.
            float length = back ? .471f : .450f;
            var rows = new List<float> {0,.002f,.006f,.012f,.020f,.032f};
            float[] joints = back ? new[]{.076f,.156f,.239f,.319f,.389f} : new[]{.082f,.155f,.232f,.309f,.381f};
            foreach(float y in joints)
                foreach(float d in new[]{-.022f,-.010f,-.004f,-.0015f,.0015f,.004f,.010f,.022f})
                    rows.Add(y+d);
            foreach(float d in new[]{.032f,.020f,.012f,.006f,.002f,0}) rows.Add(length-d);

            // Local +Z is normal to the contact face. Rotate the seat's local
            // +Y towards the rear so both pads can use the same winding.
            Vector3 Map(float x,float y,float z) => datum + (back ?
                new Vector3(x,y-.009f,z) : new Vector3(x,z,.306f-y));
            int half=Cover.Length-1, ring=half*2, previous=-1;
            var seam = new List<Vector3>[2] {new List<Vector3>(),new List<Vector3>()};
            for(int i=0;i<rows.Count;i++)
            {
                float t=rows[i], f=t/length;
                float edge=Mathf.Min(t,length-t);
                float round=1-Mathf.Sqrt(1-Mathf.Pow(Mathf.Max(0,1-edge/.038f),2));
                float lumbar=Mathf.Exp(-Mathf.Pow((f-.207f)/.194f,2));
                float shoulder=Mathf.Exp(-Mathf.Pow((f-.735f)/.187f,2));
                float width=back ? .198f+.018f*lumbar+.023f*shoulder-.015f*Mathf.Pow(f,8) : .235f;
                width-=round*(back ? .047f : .041f);
                float contact=back ? -.087f-.069f*f+.026f*lumbar : -.004f;
                float thickness=back ? .082f+.010f*lumbar : .065f;
                float curve=back ? .025f+.022f*shoulder : .014f;
                float join=0;
                for(int j=0;j<joints.Length;j++)
                {
                    float d=Mathf.Abs(t-joints[j]);
                    float compression=1-Mathf.SmoothStep(0,1,Mathf.Clamp01((d-.001f)/.012f));
                    join=Mathf.Max(join,compression*(back && j==1?1f:.62f));
                }
                int start=points.Count;
                for(int k=0;k<ring;k++)
                {
                    int ix=k<=half?k:ring-k;
                    float side=k<=half?1:-1;
                    float u=Cover[ix].x, depth=Cover[ix].y;
                    float centre=1-Mathf.SmoothStep(0,1,Mathf.Clamp01((u-.56f)/.105f));
                    float outer=1-Mathf.Clamp01(depth);
                    float taper=Mathf.Min(1,edge/.045f);
                    float saddle=back?curve*u*u:curve*Mathf.Pow(u,3);
                    float channel=join*centre*outer;
                    // Fade the seam valleys into a convex lip. Extending the
                    // channels right through the end would fold its cap fan.
                    float lip=ix<=17 ? .42f+.008f*u*u : .42f+.16f*depth;
                    float height=contact-thickness*Mathf.Lerp(depth,lip,round)
                        +saddle*(1-round)-channel*(back?.008f:.005f);
                    // Draw the front pleats slightly upwards at either end.
                    float rise=(back?.014f:.010f)*taper*outer*Mathf.Min(u*u*2.3f,1f);
                    float shade=1f-.31f*channel;
                    if(ix==9||ix==10) shade*=.48f;
                    if(ix==8||ix==11||ix==23) shade*=.77f;
                    if(ix==25||ix==26) shade*=1.32f;
                    if(ix==13) shade*=1.27f;
                    if(depth>.54f) shade*=.86f;
                    Point(Map(side*width*u,t+rise,height),CoverTone(ix<10?insert:surround,shade));
                }
                if(i>0)
                    for(int k=0;k<ring;k++)
                    {
                        int next=(k+1)%ring;
                        Tri(previous+k,previous+next,start+next);
                        Tri(previous+k,start+next,start+k);
                    }
                previous=start;
                if(edge>=.032f)
                {
                    seam[0].Add(points[start+14]);
                    seam[1].Add(points[start+ring-14]);
                }
                if(i==0||i==rows.Count-1)
                {
                    int pivot=points.Count;
                    Point(Map(0,t,contact-thickness*.5f),surround);
                    for(int k=0;k<ring;k++)
                    {
                        int a=start+k,b=start+(k+1)%ring;
                        if(i==0) Tri(pivot,b,a);
                        else Tri(pivot,a,b);
                    }
                }
            }
            // The stitches follow the actual curved bolster seam. A pair of
            // low ridges per stitch catches light without drawing floating lines.
            var up=back ? Vector3.forward : Vector3.up;
            var thread=new Color32(102,102,99,20);
            foreach(var path in seam)
            {
                float phase=0;
                for(int j=1;j<path.Count;j++)
                {
                    Vector3 a=path[j-1], b=path[j];
                    float len=(b-a).magnitude;
                    for(;phase+.0037f<len;phase+=.0058f)
                    {
                        Vector3 p=Vector3.Lerp(a,b,phase/len);
                        Vector3 q=Vector3.Lerp(a,b,(phase+.0037f)/len);
                        Vector3 dx=Vector3.right*.00050f;
                        int v=points.Count;
                        var dark=CoverTone(thread,.70f);
                        Point(p-dx,dark); Point(p+up*.00072f,thread); Point(p+dx,dark);
                        Point(q-dx,dark); Point(q+up*.00072f,thread); Point(q+dx,dark);
                        Tri(v,v+1,v+4); Tri(v,v+4,v+3);
                        Tri(v+1,v+2,v+5); Tri(v+1,v+5,v+4);
                    }
                    phase-=len;
                    if(phase<0)phase+=.0058f;
                }
            }
        }
    }
}
