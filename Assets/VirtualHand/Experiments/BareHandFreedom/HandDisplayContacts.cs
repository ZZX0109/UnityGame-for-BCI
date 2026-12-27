using System;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // Frictionless projections on a disposable display copy, in tracking-space metres.
    // Preserve measured lengths. The thumb saddle stays with the palm during desk contact.
    // Only the visual thumb correction is warm-started. Ownership always uses sensor data.
    internal sealed class HandDisplayContacts
    {
        const int Palm = 5;
        const float FingerLimit = .0079f;
        const float WristLimit = .0045f;
        static readonly float[] Radii = { .0092f, .0079f, .0081f, .0077f, .0069f };
        internal const float MaxPadPush=.014f;
        internal static float PadRadius(int finger,float width) =>
            Radii[finger]*Mathf.Clamp(width/.062f,.65f,1.4f)*.95f;

        internal static float SegmentRadius(float pad,int fromTip) =>
            pad*(fromTip==0?1:fromTip==1?1/.95f:1.1f/.95f);

        struct Capsule
        {
            public Vector3 a, b;
            public float r;
            public int finger;
        }
        readonly Capsule[] segments = new Capsule[19];
        readonly Vector3[] delta = new Vector3[6];
        internal readonly Pose[] BeforeDisplay=new Pose[BareHandJointFrame.JointCount];
        internal readonly Pose[] AfterDisplay=new Pose[BareHandJointFrame.JointCount];
        readonly Quaternion[] bend=new Quaternion[5];
        bool onDesk;
        internal Vector3 WristOffset => delta[Palm];
        internal float Before { get; private set; }
        internal float After { get; private set; }
        internal float MaxCorrection { get; private set; }
        internal void Prepare(Pose[] p, Vector3 dorsal, float width)
        {
            Array.Copy(p,BeforeDisplay,Math.Min(p.Length,BeforeDisplay.Length));
            Array.Clear(delta, 0, delta.Length);
            onDesk=false;
            articulated=false;
            Before = After = MaxCorrection = 0;
            float scale = Mathf.Clamp(width / .062f, .65f, 1.4f);
            for (int f = 0; f < 5; f++)
            {
                int first = 2 + 5*f;
                for (int k = 0; k < 3; k++)
                {
                    Vector3 a = p[first+k].position, b = p[first+k+1].position;
                    float r = SegmentRadius(Radii[f]*scale*.95f,2-k);
                    // XR tips mark the skin end, not the centre of a spherical cap.
                    if (k == 2) b = Vector3.MoveTowards(b, a, r * .85f);
                    segments[f*3+k] = new Capsule { a = a, b = b, r = r, finger = f };
                }
                if (f == 0) continue;
                Vector3 basePoint = p[first-1].position, knuckle = p[first].position;
                segments[14+f] = new Capsule
                {
                    a = basePoint - dorsal * (.004f * scale),
                    b = Vector3.Lerp(basePoint, knuckle, .79f) - dorsal * (.004f * scale),
                    r = .013f * scale, finger = Palm
                };
            }
        }

        internal static void Solve(HandDisplayContacts left, HandDisplayContacts right)
        {
            if (left == null && right == null) return;
            bool close = left != null && right != null &&
                (left.segments[16].a - right.segments[16].a).sqrMagnitude < .16f;
            for (int pass = 0; pass < 4; pass++)
            {
                left?.Project(left, pass);
                right?.Project(right, pass);
                if (close) left.Project(right, pass);
            }
        }

        void Project(HandDisplayContacts other, int pass)
        {
            bool self = other == this;
            for (int i = 0; i < (self ? 15 : segments.Length); i++)
            {
                Capsule a = segments[i];
                for (int j = self ? (a.finger+1)*3 : 0; j < other.segments.Length; j++)
                {
                    Capsule b = other.segments[j];
                    // Shared tissue at knuckles and the thumb saddle isn't a collision.
                    if (self && b.finger == Palm && (i % 3 == 0 || i == 1)) continue;
                    Vector3 shift = delta[a.finger] - other.delta[b.finger];
                    float radius = a.r + b.r;
                    // The thumb pad and distal phalanx taper towards the tips.
                    if (self && a.finger == 0 && b.finger != Palm) radius *= .79f;
                    Vector3 gap = Gap(a.a + shift, a.b + shift, b.a, b.b);
                    if (gap.sqrMagnitude >= radius*radius) continue;
                    float depth = radius - gap.magnitude;
                    if (pass == 0)
                    {
                        Before = Mathf.Max(Before, depth);
                        other.Before = Mathf.Max(other.Before, depth);
                        continue;
                    }
                    if (pass == 3)
                    {
                        After = Mathf.Max(After, depth);
                        other.After = Mathf.Max(other.After, depth);
                        continue;
                    }
                    if (gap.sqrMagnitude < 1e-12f) gap = (a.a + a.b) - (b.a + b.b);
                    if (gap.sqrMagnitude < 1e-12f)
                        gap = segments[15].a - segments[18].a;
                    Vector3 correction = gap.normalized * depth;
                    float split = b.finger == Palm && a.finger != Palm ? 1 :
                        a.finger == Palm && b.finger != Palm ? 0 : .5f;
                    Move(a.finger, correction * split);
                    other.Move(b.finger, -correction * (1f - split));
                }
            }
        }

        void Move(int f, Vector3 offset)
        {
            if (f == Palm)
            {
                Vector3 target = Vector3.ClampMagnitude(delta[f] + offset, WristLimit);
                for (int i = 0; i < 5; i++) Move(i, target - delta[f]);
                delta[f] = target;
            }
            else delta[f] = Vector3.ClampMagnitude(delta[f] + offset, FingerLimit);
        }

        // Solve on the display copy only. Sensor history stays untouched for the contact gate.
        internal void Constrain(TrackedTasks.TrackedDesk desk,Transform space,double sampleTime=double.NaN)
        {
            onDesk=true;
            // The wrist rim extends below the metacarpal capsules in a side grip.
            float lift=0;
            if(desk.Mode<=2)
            {
                var wrist=BeforeDisplay[0].position;
                var across=BeforeDisplay[22].position-BeforeDisplay[7].position;
                if(across.sqrMagnitude>.001f)
                {
                    var localUp=space.InverseTransformDirection(Vector3.up);
                    float lateral=Mathf.Abs(Vector3.Dot(localUp,across.normalized));
                    float radius=Mathf.Lerp(.032f,.036f,lateral*lateral);
                    lift=desk.TablePush(space.TransformPoint(wrist+WristOffset),radius);
                }
            }
            for(int i=0;i<segments.Length;i++)
            {
                var s=segments[i];
                if(s.finger!=Palm && i%3!=0) continue;
                var offset=s.finger==0?WristOffset:delta[s.finger];
                lift=Mathf.Max(lift,desk.TablePush(space.TransformPoint(s.a+offset),s.r));
                if(s.finger==Palm) lift=Mathf.Max(lift,desk.TablePush(space.TransformPoint(s.b+offset),s.r));
            }
            if(lift>0)
            {
                var shift=space.InverseTransformVector(Vector3.up*lift);
                for(int i=0;i<delta.Length;i++) delta[i]+=shift;
            }
            if(desk.Mode<=2)
            {
                SolveSurfaces(desk,space,sampleTime);
                return;
            }
            for(int f=0;f<5;f++)
            {
                var push=Vector3.zero;
                for(int k=0;k<3;k++)
                {
                    var s=segments[3*f+k];
                    var a=space.TransformPoint(s.a+delta[f]);
                    var b=space.TransformPoint(s.b+delta[f]);
                    foreach(var contact in desk.Objects)
                    {
                        var prop=contact.item;
                        float reach=prop.Size.magnitude*.5f+.08f;
                        if((prop.Position-b).sqrMagnitude>reach*reach) continue;
                        for(int j=0;j<3;j++)
                        {
                            var point=Vector3.Lerp(a,b,.5f*j)+push;
                            float gap=contact.Gap(point,s.r,out var n);
                            if(gap<0) push-=n*gap;
                        }
                    }
                }
                push=Vector3.ClampMagnitude(push,MaxPadPush);
                delta[f]+=space.InverseTransformVector(push);
                // Rotate around the base rather than moving the thumb out of the skin.
                // Other fingers flex independently when they reach the tabletop.
                var root=segments[3*f].a;
                var baseOffset=f==0?WristOffset:delta[f];
                var dir=segments[3*f+2].b-root;
                var q=f==0?Quaternion.FromToRotation(dir,dir+delta[f]-baseOffset):Quaternion.identity;
                var up=space.InverseTransformDirection(Vector3.up);
                for(int k=0;k<3;k++)
                {
                    var s=segments[3*f+k];
                    var v=q*(s.b-root);
                    float rise=desk.TablePush(space.TransformPoint(root+baseOffset+v),s.r);
                    if(rise<=0 || v.sqrMagnitude<1e-9f) continue;
                    var flat=Vector3.ProjectOnPlane(v,up).normalized;
                    if(flat.sqrMagnitude<.5f) flat=Vector3.ProjectOnPlane(dir,up).normalized;
                    if(flat.sqrMagnitude<.5f) flat=space.InverseTransformDirection(Vector3.forward);
                    float height=Mathf.Min(v.magnitude,Vector3.Dot(v,up)+rise);
                    var target=up*height+flat*Mathf.Sqrt(Mathf.Max(0,v.sqrMagnitude-height*height));
                    q=Quaternion.FromToRotation(v,target)*q;
                }
                if(f==0)
                {
                    // Enforce the contact normal at each point of the thumb, not just at its tip.
                    for(int pass=0;pass<3;pass++)
                    for(int k=0;k<3;k++)
                    {
                        var s=segments[k];
                        var v=q*(s.b-root);
                        foreach(var contact in desk.Objects)
                        {
                            var point=space.TransformPoint(root+baseOffset+v);
                            var gap=contact.Gap(point,s.r,out var normal);
                            if(gap>=0) continue;
                            var n=space.InverseTransformDirection(normal);
                            var tangent=Vector3.ProjectOnPlane(n,v);
                            if(tangent.sqrMagnitude<.001f) continue;
                            var correction=tangent*(-gap/tangent.sqrMagnitude);
                            if(Vector3.Dot(correction,up)<0 && desk.TablePush(point+space.TransformVector(correction),s.r)>0)
                                correction=Vector3.ProjectOnPlane(correction,up);
                            q=Quaternion.FromToRotation(v,v+correction)*q;
                            v=q*(s.b-root);
                        }
                    }
                }
                bend[f]=q;
            }
        }

        internal static float BoxGap(Vector3 v,Vector3 half,out Vector3 normal)
        {
            var q=new Vector3(Mathf.Abs(v.x),Mathf.Abs(v.y),Mathf.Abs(v.z))-half;
            var edge=Vector3.Max(q,Vector3.zero);
            var axis=edge.sqrMagnitude>1e-12f?edge.normalized:
                q.x>=q.y && q.x>=q.z?Vector3.right:q.y>=q.z?Vector3.up:Vector3.forward;
            normal=Vector3.Scale(axis,new Vector3(Mathf.Sign(v.x),Mathf.Sign(v.y),Mathf.Sign(v.z)));
            return edge.magnitude+Mathf.Min(0,Mathf.Max(q.x,Mathf.Max(q.y,q.z)));
        }

        // Solve in tracking space. Each base stays attached to the hand while
        // the entire digit swings around it. Never use these poses for ownership.
        struct Wall
        {
            public Vector3 centre,axis;
            public float radius,half;
            public bool held,sphere,handle;
            public Vector3 boxHalf;
            public Quaternion rotation;
            // A digit wrapping down the side has a single contact branch at the lip.
            // Switching individual samples to the top plane can flick the thumb up.
            public bool Wraps(Vector3 tip)
            {
                if(sphere || boxHalf.x>0) return false;
                var v=tip-centre;
                float y=Vector3.Dot(v,axis);
                return Mathf.Abs(y)<half && (v-y*axis).sqrMagnitude>radius*radius*.25f;
            }
            public float Depth(Vector3 point,float pad,out Vector3 normal,bool wrap=false,float fingerRadius=0)
            {
                var v=point-centre;
                if(sphere)
                {
                    normal=v.sqrMagnitude>1e-10f?v.normalized:Vector3.up;
                    return radius+pad-v.magnitude;
                }
                if(boxHalf.x>0)
                {
                    float d=BoxGap(Quaternion.Inverse(rotation)*v,boxHalf,out var n);
                    normal=rotation*n;
                    // Keep the finger's full capsule at a handle face. The
                    // vessel rim padding otherwise lifts distal fingers over
                    // the top. The blade, palm and knuckle margins are separate.
                    if(handle && fingerRadius>0 && n.y>.7f)
                        return fingerRadius-d;
                    return pad+.00125f-d;
                }
                float y=Vector3.Dot(v,axis);
                var radial=v-y*axis;
                float distance=radial.magnitude;
                float side=radius-distance,cap=half-Mathf.Abs(y);
                if(wrap && distance>.0001f)
                {
                    normal=radial/distance;
                    if(cap<=-pad) return 0;
                    // Rounded rim of the expanded cylinder, with the same outward normal.
                    float margin=cap<0?Mathf.Sqrt(Mathf.Max(0,pad*pad-cap*cap)):pad;
                    return side+margin;
                }
                if(cap<side) { normal=y<0?-axis:axis;return cap+pad; }
                normal=distance>.00001f?radial/distance:Vector3.right;
                return side+pad;
            }
        }
        // Extra Elena skin above the shaft radius at the base of each digit.
        // Taper this allowance along the first phalanx, not over the pads.
        static readonly float[] KnuckleMargin = { .0065f, .0065f, .007f, .008f, .004f, .004f };
        // The cutting task has a board, a potato, a handle and a thin blade.
        readonly Wall[] walls=new Wall[4];
        readonly bool[] thumbWrap=new bool[4];
        readonly Quaternion[] thumbTurns=new Quaternion[3];
        bool articulated;
        double thumbTime=double.NaN;
        Vector3 lastBase;
        void SolveSurfaces(TrackedTasks.TrackedDesk desk,Transform space,double sampleTime)
        {
            var up=space.InverseTransformDirection(Vector3.up);
            int count=0;
            var palm=BeforeDisplay[1].position;
            foreach(var entry in desk.Objects)
            {
                var p=entry.item;
                var centre=space.InverseTransformPoint(p.Position);
                if((palm-centre).sqrMagnitude>.29f*.29f) continue;
                if(p.Collider is BoxCollider)
                {
                    foreach(var part in p.Profile.colliders)
                    {
                        var t=part.transform;
                        walls[count++]=new Wall{centre=space.InverseTransformPoint(t.position),
                            rotation=Quaternion.Inverse(space.rotation)*t.rotation,
                            handle=p==desk.Suite.Knife && part==p.Profile.colliders[1],
                            boxHalf=t.lossyScale*.5f,held=p.Held};
                    }
                }
                else walls[count++]=new Wall {centre=centre,axis=space.InverseTransformDirection(p.Rotation*Vector3.up),
                    radius=p.Size.x*.5f+.00025f,half=p.Size.y*.5f,held=p.Held,sphere=p.Collider is SphereCollider};
            }
            var tableTop=desk.Suite.Cup.Initial-Vector3.up*desk.Suite.Cup.Size.y*.5f;
            var floor=Vector3.Dot(space.InverseTransformPoint(tableTop),up);
            Vector3 shift=Vector3.zero;
            for(int pass=0;pass<6 && count>0;pass++)
            {
                var previous=shift;
                for(int c=0;c<count;c++)
                {
                    var wall=walls[c];
                    // A single separating plane for the palm prevents the wrist
                    // and knuckles escaping through opposite sides of the cup.
                    var reference=palm+WristOffset+shift;
                    wall.Depth(reference,0,out var outward);
                    // The palm may legitimately be below a falling vessel.
                    bool underside=Vector3.Dot(outward,up)<-.65f;
                    if(underside && desk.TablePush(space.TransformPoint(reference),.035f)>0)
                    {
                        outward=Vector3.ProjectOnPlane(reference-wall.centre,up).normalized;
                        if(outward.sqrMagnitude<.5f) outward=space.InverseTransformDirection(Vector3.back);
                    }
                    float move=0;
                    if(wall.boxHalf.x>0)
                    {
                        // Resolve the wrist rim and fleshy thumb web as part of the palm.
                        var wrist=BeforeDisplay[0].position+WristOffset+shift;
                        var web=Vector3.Lerp(segments[0].a,segments[0].b,.21f)+WristOffset+shift;
                        move=Mathf.Max(move,wall.Depth(wrist,.033f,out _));
                        move=Mathf.Max(move,wall.Depth(web,.023f,out _));
                    }
                    for(int i=0;i<segments.Length;i++)
                    {
                        var s=segments[i];
                        if(s.finger!=Palm && i%3!=0)continue;
                        var d=(i==0?WristOffset:delta[s.finger])+shift;
                        // The fleshy web extends along the first half of the thumb.
                        int samples=s.finger==Palm?3:i==0?2:0;
                        for(int j=0;j<=samples;j++)
                        {
                            var point=Vector3.Lerp(s.a,s.b,i==0?j*.25f:j/3f)+d;
                            // The dorsal surface above the index and middle MCP is
                            // wider than the proximal shaft in the calibrated Elena mesh.
                            float pad=s.r+KnuckleMargin[s.finger];
                            var depth=wall.Depth(point,pad,out var n);
                            if(depth<=0) continue;
                            float along=Vector3.Dot(n,outward);
                            move=Mathf.Max(move,depth/Mathf.Max(.5f,along));
                        }
                    }
                    // If several proximal joints enter an unheld vessel, stop
                    // the reach at the palm instead of folding the fingers back.
                    if(!wall.held)
                    {
                        float deepest=0,second=0;
                        for(int f=1;f<5;f++)
                        {
                            var s=segments[3*f];
                            float depth=wall.Depth(s.b+delta[f]+shift,s.r,out _);
                            second=Mathf.Max(second,Mathf.Min(deepest,depth));
                            deepest=Mathf.Max(deepest,depth);
                        }
                        move=Mathf.Max(move,second-MaxPadPush);
                    }
                    shift+=outward*move;
                }
                float drop=Mathf.Max(0,-Vector3.Dot(shift,up));
                if(drop>0 && desk.TablePush(space.TransformPoint(palm+WristOffset+shift),.025f)>0)
                    shift+=up*drop;
                if((shift-previous).sqrMagnitude<1e-10f)break;
            }
            for(int i=0;i<delta.Length;i++)delta[i]+=shift;
            articulated=true;
            for(int c=0;c<count;c++) thumbWrap[c]=walls[c].Wraps(segments[2].b+WristOffset);
            // Relax the previous correction before projection, never interpolate through
            // an obstacle afterwards. Ignore stale frames and jumps in tracking origin.
            double elapsed=sampleTime-thumbTime;
            var cmc=segments[0].a;
            thumbTurns[0]=elapsed>=0 && elapsed<.075 && (cmc-lastBase).sqrMagnitude<.0016f
                ? Quaternion.RotateTowards(thumbTurns[0],Quaternion.identity,360f*(float)elapsed)
                : Quaternion.identity;
            thumbTime=sampleTime;
            lastBase=cmc;
            thumbTurns[1]=thumbTurns[2]=thumbTurns[0];
            for(int f=0;f<5;f++)
            {
                var basePoint=segments[f*3].a;
                var root=basePoint+(f==0?WristOffset:delta[f]);
                var q=Quaternion.identity;
                for(int pass=0;pass<6;pass++)
                {
                    float max=0;
                    var pivot=Vector3.zero;
                    for(int k=0;k<3;k++)
                    {
                        var s=segments[3*f+k];
                        if(f==0 && k>0 && pass==0)
                        {
                            // Recover towards the measured axis along the chain. A proximal
                            // correction shouldn't lever the tip away from the cup.
                            thumbTurns[k]=Quaternion.RotateTowards(thumbTurns[k-1],Quaternion.identity,12f);
                        }
                        int steps=desk.GuardedPour ? TrackedTasks.CupGuard.Subdivisions((s.b-s.a).magnitude) : 4;
                        for(int j=1;j<=steps;j++)
                        {
                            float t=(float)j/steps;
                            var v=f==0?pivot+thumbTurns[k]*((s.b-s.a)*t):
                                q*(Vector3.Lerp(s.a,s.b,t)-basePoint);
                            // Cover the chord between samples at the joint without
                            // padding the fingertip beyond its measured end.
                            float pad=s.r+(k==2?.0007f:.0015f);
                            if(k==0) pad=Mathf.Lerp(s.r+KnuckleMargin[f],pad,f==0?Mathf.Max(0,t*2-1):t);
                            for(int c=0;c<=count;c++)
                            {
                                Vector3 n=up;
                                float depth=c==count?floor+s.r+.0008f-Vector3.Dot(root+v,up):
                                    walls[c].Depth(root+v,pad,out n,f==0 && thumbWrap[c],k>0?s.r:0);
                                if(depth>0 && c==count && desk.TablePush(space.TransformPoint(root+v),s.r+.0008f)<=0)continue;
                                if(depth<=.00001f || v.sqrMagnitude<1e-10f)continue;
                                max=Mathf.Max(max,depth);
                                // Let MCP/IP absorb distal contact before rotating the whole
                                // thumb at its saddle. Rotate the child chain about each pivot.
                                if(f==0 && k>0 && pass==0)
                                {
                                    var lever=v-pivot;
                                    var tangent=Vector3.ProjectOnPlane(n,lever);
                                    if(tangent.sqrMagnitude>.01f)
                                    {
                                        var turn=Quaternion.FromToRotation(lever,lever+tangent*(depth*.45f));
                                        var relative=Quaternion.Inverse(thumbTurns[k-1])*turn*thumbTurns[k];
                                        var joint=Quaternion.RotateTowards(Quaternion.identity,relative,12f);
                                        turn=thumbTurns[k-1]*joint*Quaternion.Inverse(thumbTurns[k]);
                                        for(int l=k;l<3;l++) thumbTurns[l]=turn*thumbTurns[l];
                                        var moved=turn*lever-lever;
                                        v+=moved;
                                        depth-=Vector3.Dot(moved,n);
                                        if(depth<=0) continue;
                                    }
                                }
                                float h=Vector3.Dot(v,n);
                                var flat=v-n*h;
                                if(flat.sqrMagnitude<1e-10f)flat=Vector3.Cross(n,Mathf.Abs(n.y)>.9f?Vector3.right:Vector3.up);
                                h=Mathf.Min(v.magnitude,h+depth);
                                var target=n*h+flat.normalized*Mathf.Sqrt(Mathf.Max(0,v.sqrMagnitude-h*h));
                                var correction=Quaternion.FromToRotation(v,target);
                                if(f==0)
                                {
                                    pivot=correction*pivot;
                                    for(int l=0;l<3;l++) thumbTurns[l]=correction*thumbTurns[l];
                                }
                                else q=correction*q;
                                v=target;
                            }
                        }
                        if(f==0) pivot+=thumbTurns[k]*(s.b-s.a);
                    }
                    if(max<.00005f)break;
                }
                bend[f]=q;
            }
        }

        internal void Apply(Pose[] display)
        {
            for (int f = 0; f < 5; f++)
            {
                MaxCorrection = Mathf.Max(MaxCorrection, delta[f].magnitude);
                if(f==0 && articulated)
                {
                    for(int j=2;j<=5;j++)
                    {
                        var turn=thumbTurns[Mathf.Min(j-2,2)];
                        display[j].rotation=turn*BeforeDisplay[j].rotation;
                        if(j<5) display[j+1].position=display[j].position+
                            turn*(BeforeDisplay[j+1].position-BeforeDisplay[j].position);
                    }
                    continue;
                }
                int first=2+f*5;
                Vector3 root=display[first].position;
                var rotation=onDesk?bend[f]:Quaternion.identity;
                var shift=onDesk && f==0?Vector3.zero:delta[f]-WristOffset;
                for (int k=first;k<first+4;k++)
                {
                    display[k].position=root+shift+rotation*(display[k].position-root);
                    display[k].rotation=rotation*display[k].rotation;
                }
            }
            Array.Copy(display,AfterDisplay,Math.Min(display.Length,AfterDisplay.Length));
        }

        internal static Vector3 Gap(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Vector3 u = b - a, v = d - c, w = a - c;
            float uu = u.sqrMagnitude, vv = v.sqrMagnitude;
            float uv = Vector3.Dot(u, v), uw = Vector3.Dot(u, w), vw = Vector3.Dot(v, w);
            float det = uu*vv - uv*uv;
            float s = det > 1e-15f ? Mathf.Clamp01((uv*vw - vv*uw) / det) : 0;
            float t = vv > 1e-10f ? Mathf.Clamp01((uv*s + vw) / vv) : 0;
            if (uu > 1e-10f) s = Mathf.Clamp01((uv*t - uw) / uu);
            return w + u*s - v*t;
        }
    }
}
