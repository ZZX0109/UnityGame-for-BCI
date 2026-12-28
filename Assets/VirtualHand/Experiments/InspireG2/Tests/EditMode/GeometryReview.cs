using System;
using System.Linq;
using System.IO;
using System.Globalization;
using NUnit.Framework;
using UnityEngine;
namespace Neuralife.G2.Tests
{
    public class GeometryReview
    {
        Mechanism m;
        [SetUp]public void Init(){m=Mechanism.Load();}
        [Test]public void ClosestFeature()
        {
            var s=new Setup{fixture=Fixture.Foam};
            var c=ContactGeometry.Center(s);var z=ContactGeometry.Axis(s);
            var x=Vector3.Cross(Vector3.up,z).normalized;var y=Vector3.Cross(z,x);
            void Check(float a,float b,float h,float mm)
            {
                var p=c+.001f*(a*x+b*y+h*z);
                float d=ContactGeometry.Distance(p,s,c,.006f,out var hit,out var n);
                Assert.AreEqual(mm,d*1000,.00008);
                Assert.AreEqual(1,n.magnitude,.00005);
                Assert.Less((hit+(d+.006f)*n-p).magnitude,.000001f);
            }
            Check(25,0,0,0);Check(0,0,19,0);Check(24,24,0,Mathf.Sqrt(50)-6);
            Check(24,24,18,Mathf.Sqrt(75)-6);
            Check(22,23,25,7);Check(0,0,0,-19);Check(0,0,18,-1);Check(0,0,20,1);
            s.fixture=Fixture.Cylinder;
            Check(25,0,0,0);Check(0,0,19,0);Check(22,0,17,-1);Check(24,0,18,Mathf.Sqrt(50)-6);
            Check(0,0,0,-19);Check(0,0,20,1);
        }
        [Test]public void GrazingIsNotAStop()
        {
            var b=new Bench(m);var q=new float[13];q[4]=.6f;q[5]=.15f;q[9]=.70f;
            var x=new Target{valid=true,q=q};var s=new Setup{fixture=Fixture.Air,delay=0};
            for(int i=0;i<24;i++)b.Tick(x,i*.025,s);
            s.fixture=Fixture.Foam;
            int n=24;
            foreach(float v in new[]{.70f,.75f,.76f,.77f,.76f,.75f,.70f})
            {
                q[9]=v;var y=b.Tick(x,n++*.025,s);
                Assert.AreEqual(v,y.q[9],1e-6);Assert.Greater(y.contacts[1].gap,.001f);
                Assert.AreEqual(0f,y.zones[1].level);
                if(v==.77f)Assert.AreEqual(.001603f,y.contacts[1].gap,.00001f);
            }
        }
        [Test]public void SeparateProbeCoverage()
        {
            var b=new Bench(m);var x=new Target{valid=true,q=Inputs.Pinch(1)};var s=new Setup{fixture=Fixture.Probe};
            Feedback f=null;
            for(int i=0;i<32;i++)f=b.Tick(x,.025*i,s);
            Assert.Greater(f.zones[0].level,0);Assert.Greater(f.zones[1].level,0);
            Assert.AreEqual(.005091f,f.contacts[1].gap+.009f,1e-5);
            Assert.True(f.contacts[0].touching&&f.contacts[1].touching);
            Assert.False(f.bilateral);Assert.False(f.tripod);
            s.selfTest=true;
            for(int k=0;k<8;k++)
            {
                s.probe=k;var y=b.Tick(x,.8+.025*k,s);
                for(int j=0;j<8;j++)Assert.AreEqual(k==j,y.zones[j].level>0);
                Assert.False(y.contacts.Any(c=>c.touching));
            }
        }
        [Test] public void ProbeLossClearsEveryZoneWithoutCarryingTouchTime()
        {
            var b=new Bench(m);
            var x=new Target{valid=true,q=new float[13]};
            var s=new Setup{fixture=Fixture.Probe};
            int frame=0;
            for(int i=0;i<8;i++)
            {
                s.probe=i;
                var hit=b.Tick(x,.025*frame++,s);
                Assert.AreEqual(-ContactGeometry.ProbeRadius*.5f,hit.contacts[i].gap,1e-7f);
                Assert.AreEqual("start",hit.zones[i].state);
                Assert.AreEqual(.025f,hit.zones[i].seconds,1e-6f);
                s.dropEvery=1;
                Assert.True(b.Tick(x,.025*frame++,s).zones.All(z=>!z.valid&&z.seconds==0));
                s.dropEvery=0;
                var missing=b.Tick(new Target{valid=false},.025*frame++,s);
                Assert.False(missing.bilateral||missing.wrapContact);
                Assert.True(missing.zones.All(z=>!z.valid&&z.seconds==0));
                Assert.True(missing.contacts.All(c=>!c.valid&&!c.touching));
            }
            s.fixture=Fixture.Missing;
            var one=b.Tick(x,.025*frame,s);
            Assert.False(one.zones[1].valid||one.bilateral);
        }
        [Test] public void EndCapSameSideAndDuplicateContactsDoNotQualify()
        {
            ContactSample Side(int i)=>new ContactSample{finger=i,part=i==5?"palm":"middle",
                touching=true,valid=true,normal=i==5?Vector3.left:Vector3.right,facing=1};
            var c=new[]{Side(0),Side(1),Side(2),Side(3),Side(5)};
            Assert.True(Bench.SideWrap(c,Vector3.up));
            c[0].normal=Vector3.up;Assert.False(Bench.SideWrap(c,Vector3.up));
            c[0].normal=new Vector3(.65f,.76f,0).normalized;Assert.False(Bench.SideWrap(c,Vector3.up));
            c[0].normal=Vector3.left;Assert.False(Bench.SideWrap(c,Vector3.up));
            c[0]=Side(0);c[3]=Side(2);Assert.False(Bench.SideWrap(c,Vector3.up));
            c[3]=Side(3);c[4].valid=false;Assert.False(Bench.SideWrap(c,Vector3.up));
        }
        [Test]public void SupportMatrix()
        {
            Directory.CreateDirectory("Results/InspireG2");
            using var w=new StreamWriter("Results/InspireG2/grasp_matrix.csv");
            w.WriteLine("case,start,thickness_mm,diameter_mm,offset_mm,thumb,index,middle,ring,pinky,thumb_gap_mm,index_gap_mm,middle_gap_mm,ring_gap_mm,pinky_gap_mm,engaged_proxies,limits,bilateral,tripod,wrapContact,supported,lift,first_contact_frame,release_frame,request_rad,held_rad,min_gap_mm,thumb_segment_gap_mm,thumb_segment_axis_dot,palm_gap_mm,thumb_index_dot,thumb_middle_dot,index_middle_spacing_mm,middle_facing,tail_match_frames,digits_clear_frame");
            int tri=0,wrap=0;
            foreach(bool open in new[]{false,true})
            {
                float[] start=open?new float[13]:Inputs.Pinch(0);
                Feedback Trial(string name,Setup s,float[] v)
                {
                    Assert.True(m.Legal(v));
                    var b=new Bench(m);var cmd=new Target{valid=true,q=start};
                    var air=new Setup();
                    for(int j=0;j<32;j++)b.Tick(cmd,j*.025,air);
                    cmd.q=v;int first=-1,tail=0;Feedback f=null;float low=1;
                    for(int j=0;j<83;j++)
                    {
                        f=b.Tick(cmd,(j+32)*.025,s);
                        if(first<0&&f.zones.Any(z=>z.level>0))first=j;
                        low=Mathf.Min(low,f.contacts.Min(a=>a.gap));
                        bool match=name.Contains("wrap")?f.wrapContact:name.Contains("tripod")?f.tripod:f.bilateral;
                        tail=match?tail+1:0;
                    }
                    cmd.q=start;int release=-1,clear=-1;
                    for(int j=0;j<32;j++)
                    {
                        var a=b.Tick(cmd,(j+115)*.025,s);
                        if(release<0&&a.zones.Any(z=>z.state=="release"))release=j;
                        if(clear<0&&!a.contacts.Any(p=>p.finger<5&&p.touching))clear=j;
                    }
                    string N(float n)=>n.ToString("G7",CultureInfo.InvariantCulture);
                    string Angles(float[] q)=>string.Join("|",q.Select(N));
                    string zones=string.Join(",",f.zones.Take(5).Select(z=>N(z.level)));
                    string gaps=string.Join(",",f.contacts.Take(5).Select(a=>N(a.gap*1000)));
                    string points=string.Join("|",f.contacts.Where(a=>a.touching).Select(a=>a.finger+"-"+a.part).Distinct());
                    var proxy=f.contacts.Skip(8).Where(a=>a.finger==0).OrderBy(a=>a.gap).FirstOrDefault();
                    var t=f.contacts[0];var i=f.contacts[1];var m2=f.contacts[2];
                    w.WriteLine(string.Join(",",name,open?"open":"pinch0",N(s.thickness*1000),
                        s.fixture==Fixture.Cylinder?N(s.diameter*1000):"",N(s.eccentricity*1000),zones,gaps,
                        points,f.limits,f.bilateral,f.tripod,f.wrapContact,f.supported,"not_evaluated",first,release,
                        Angles(v),Angles(f.q),N(low*1000),proxy==null?"":N(proxy.gap*1000),
                        proxy==null?"":N(Vector3.Dot(proxy.normal,b.axis)),
                        N(1000*f.contacts.Where(a=>a.part=="palm").Min(a=>a.gap)),
                        N(Vector3.Dot(t.normal,i.normal)),N(Vector3.Dot(t.normal,m2.normal)),
                        N(1000*Vector3.Distance(i.point,m2.point)),N(m2.facing),tail,clear));
                    w.Flush();
                    Assert.True(f.supported);
                    Assert.GreaterOrEqual(low,-ContactGeometry.Touch);
                    if(f.wrapContact||f.tripod||name=="pinch_ik")
                    {
                        Assert.GreaterOrEqual(tail,40,"At least 1 second of continuous qualifying contacts");
                        Assert.GreaterOrEqual(clear,0,"Finger proxies should clear after release");
                    }
                    if(f.wrapContact)
                    {
                        Assert.NotNull(proxy);Assert.True(proxy.touching);
                        Assert.Less(Mathf.Abs(Vector3.Dot(proxy.normal,b.axis)),.2f);
                        Assert.False(t.touching,"Thumb contact is on the link, not the fingertip");
                    }
                    return f;
                }
                var foam=new Setup{fixture=Fixture.Foam};
                var direct=Trial("pinch",foam,Inputs.Pinch(1));
                Assert.AreEqual(!open,direct.bilateral);
                Assert.Greater(direct.zones[0].level,0);Assert.Greater(direct.zones[1].level,0);
                var pair=Trial("pinch_ik",foam,GraspPose.Pinch(m,foam));
                Assert.True(pair.bilateral);Assert.False(pair.tripod);
                Assert.Greater(pair.contacts[2].gap,.05f);
                var preset=Inputs.Pinch(.89f);preset[2]=1.15f;preset[8]=.22f;
                Assert.False(Trial("old_tripod",foam,preset).tripod);
                var legacy=m.hi.Select((v,i)=>i==3||i==5?0:.86f*v).ToArray();
                Assert.False(Trial("old_wrap",new Setup{fixture=Fixture.Cylinder},legacy).wrapContact);
                foreach(float e in new[]{0f,.008f,.030f})
                {
                    foam.eccentricity=e;
                    var p=Trial("tripod",foam,GraspPose.Tripod(m,foam));
                    if(e==0&&p.tripod)tri++;
                    Assert.AreEqual(e<.030f,p.tripod);
                }
                foreach(float d in new[]{.030f,.038f,.046f})
                foreach(float e in new[]{0f,.008f})
                {
                    var cylinder=new Setup{fixture=Fixture.Cylinder,wrap=true,thickness=.10f,diameter=d,eccentricity=e};
                    var hand=Trial("wrap",cylinder,GraspPose.Wrap(m,cylinder));
                    if(e==0&&hand.wrapContact)wrap++;
                    if(e>0)Assert.False(hand.wrapContact);
                }
            }
            Assert.AreEqual(2,tri,"Both centred tripod starts should reach three contacts");
            Assert.AreEqual(6,wrap,"All centred cylinder trials should reach opposing stages");
        }
    }
}
