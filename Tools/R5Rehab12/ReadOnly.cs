using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Collections.Generic;
using System.Globalization;
using Neuralife.Rehab;

static partial class Check
{
    // No transport, persistent identity or raw traces in the aggregate output.
    static void Require(bool ok,string reason) {if(!ok)throw new InvalidDataException(reason);}
    static int Milliseconds(double seconds)
    {
        Require(seconds>=0 && seconds<int.MaxValue*.001,"clock");
        return checked((int)Math.Round(seconds*1000));
    }
    static string Str(JsonElement row,string field)=>row.GetProperty(field).GetString();
    static float F(JsonElement row,string field)
    {
        float n=row.GetProperty(field).GetSingle();Require(float.IsFinite(n),"nonfinite");return n;
    }
    static Vector3 V(JsonElement v)=>new Vector3(F(v,"x"),F(v,"y"),F(v,"z"));
    static Pose Wrist(JsonElement frame,out float grip)
    {
        Require(Str(frame,"units")=="m" && frame.GetProperty("isRigidOrigin").GetBoolean(),"space");
        var valid=frame.GetProperty("valid");var tracked=frame.GetProperty("tracked");
        // XR Hands 1.4 ToIndex: Wrist=0, ThumbTip=5, IndexTip=10.
        foreach(int j in new[]{0,5,10})Require(valid[j].GetBoolean(),"missing_joint");
        var q=tracked[0].GetProperty("rotation");
        var raw=new Quaternion(V(q),F(q,"w"));
        Require(Math.Abs(raw.LengthSquared()-1)<.02,"rotation");
        Vector3 Position(int i)=>V(tracked[i].GetProperty("position"));
        grip=Math.Clamp((.085f-Vector3.Distance(Position(5),Position(10)))/.06f,0,1);
        var matrix=frame.GetProperty("trackingToWorld");
        Vector3 Column(int i)=>new Vector3(F(matrix,"e0"+i),F(matrix,"e1"+i),F(matrix,"e2"+i));
        var x=Column(0);var y=Column(1);var z=Column(2);
        Require(Math.Abs(x.Length()-1)<.001 && Math.Abs(y.Length()-1)<.001 && Math.Abs(z.Length()-1)<.001 &&
            Vector3.Distance(Vector3.Cross(x,y),z)<.001,"rigid_transform");
        var transform=Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            x.X,x.Y,x.Z,0,y.X,y.Y,y.Z,0,z.X,z.Y,z.Z,0,0,0,0,1));
        return new Pose(Column(3)+Vector3.Transform(Position(0),transform),transform*raw);
    }
    static object Arms(JsonElement[] rows)
    {
        Require(rows.Length>=2 && rows.Length%2==0,"paired_frames");
        Mirror m=null;
        Vector3 middle=default;Quaternion inv=default;Pose l0=default,r0=default;
        long previous=-1;int last=-1,count=0;double angle=0,error=0;
        for(int i=0;i<rows.Length;i+=2)
        {
            var l=rows[i];var r=rows[i+1];
            Require(Str(l,"side")=="Left" && Str(r,"side")=="Right" &&
                l.GetProperty("frame").GetInt32()==r.GetProperty("frame").GetInt32(),"identity");
            long seq=l.GetProperty("dynamicSequence").GetInt64();
            Require(seq==r.GetProperty("dynamicSequence").GetInt64() && seq>previous,"sequence");
            double tl=l.GetProperty("receivedTime").GetDouble(),tr=r.GetProperty("receivedTime").GetDouble();
            int ms=Milliseconds(tl);
            Require(tr>=0 && Math.Abs(tl-tr)<=.025 && ms>last && (last<0 || ms-last<=150),"stale");
            previous=seq;last=ms;
            Pose lp=Wrist(l,out var lg),rp=Wrist(r,out var rg);
            if(i==0)
            {
                l0=lp;r0=rp;middle=(lp.P+rp.P)*.5f;
                var across=rp.P-lp.P;
                Require(new Vector2(across.X,across.Z).Length()>.1,"neutral_span");
                inv=Quaternion.CreateFromAxisAngle(Vector3.UnitY,(float)Math.Atan2(across.Z,across.X));
                m=new Mirror(Vector3.Transform(lp.P-middle,inv),Vector3.Transform(rp.P-middle,inv))
                    {Condition="mirror",Source="vr08_replay",Playback=true};
            }
            Pose Body(Pose a,Pose neutral)=>new Pose(Vector3.Transform(a.P-middle,inv)+Vector3.UnitZ*.1f,
                inv*a.Q*Quaternion.Inverse(neutral.Q)*Quaternion.Inverse(inv));
            m.Time=ms;
            m.Sample(Body(lp,l0),Body(rp,r0),-1,true,lg,rg);
            if(m.Locked)break;
            count++;angle=Math.Max(angle,m.Metrics["rawDeg"].Value);
            error+=Vector3.Distance(m.Raw.P,m.Display.P)*1000;
            if(m.Done)break;
        }
        return new{module="M02",source="vr08_replay",count,peakObservedDeg=angle,
            rawToDisplayMm=Lab.Ratio(error,count),grip="estimated_pinch",status=m.State,reason=m.Reason};
    }
    static object Assessment(JsonElement[] rows)
    {
        var id=Str(rows[0],"session");var trial=rows[0].GetProperty("trial").GetInt32();
        int seq=0,last=-1;int? target=null,contact=null,lift=null;
        foreach(var row in rows)
        {
            int ms=Milliseconds(row.GetProperty("time").GetDouble());
            Require(Str(row,"schema")=="assessment/06.1" && Str(row,"session")==id &&
                row.GetProperty("trial").GetInt32()==trial && row.GetProperty("seq").GetInt32()==++seq && ms>=last,"trial");
            last=ms;
            string phase=Str(row,"phase");
            Require(phase!="TrackingLost" && phase!="WrongHand","invalid_trial");
            if(phase!="Contact" && phase!="Lift")continue;
            int item=row.GetProperty("objectId").GetInt32();
            Require(Str(row,"quality")=="OK" && (target==null || target==item),"target_or_quality");
            if(phase=="Contact") {target=item;contact=ms;}
            else {Require(contact.HasValue && !lift.HasValue,"lift_without_contact");lift=ms;}
        }
        // Missing cues or motion cannot be inferred from the terminal event alone.
        return new{module="M03",source="assessment_replay",contactMs=contact,liftMs=lift,contactToLiftMs=lift-contact};
    }
    static object Orbit(string[] lines)
    {
        var fields=lines[0].Split(',');
        int At(string name){int i=Array.IndexOf(fields,name);Require(i>=0,"drive_header");return i;}
        int prior=-1,valid=0,missing=0,segments=0;double distance=0;Vector2? last=null;string trial=null,source=null;
        foreach(string line in lines.Skip(1))
        {
            var v=line.Split(',');Require(v.Length==fields.Length,"width");
            string Field(string key)=>v[At(key)];
            trial??=Field("trial_id");source??=Field("input_source");
            int ms=checked((int)(long.Parse(Field("t_us"),CultureInfo.InvariantCulture)/1000));
            Require(trial==Field("trial_id") && source==Field("input_source") && ms>prior,"trial_or_clock");
            bool gap=prior>=0 && ms-prior>150;prior=ms;
            if(!bool.Parse(Field("valid")) || !bool.Parse(Field("authorized")))
            {last=null;missing++;continue;}
            float Read(string k)=>float.Parse(Field(k),CultureInfo.InvariantCulture);
            var p=new Vector2(Read("x_m"),Read("z_m"));
            Require(float.IsFinite(p.Length()) && float.IsFinite(Read("yaw_deg")),"position");
            if(last.HasValue && !gap) {distance+=Vector2.Distance(p,last.Value);segments++;}
            valid++;last=p;
        }
        return new{module="M06",source="orbit_replay",valid,missing,distanceM=segments>0?(double?)distance:null,
            pathRatio=(double?)null};
    }
    static object Emg(JsonElement[] rows)
    {
        var hand=new TerminalHand{Playback=true};int n=0;
        foreach(var row in rows)
        {
            int ms=row.GetProperty("tMs").GetInt32();
            hand.Activation(row.GetProperty("valid").GetBoolean()?F(row,"activation"):(double?)null,
                ms,row.GetProperty("appliedMs").GetInt32(),"emg_replay");
            if(hand.Locked)break;
            n++;
        }
        return new{module="M11",source="emg_replay",n,missing=hand.Missing,reason=hand.Reason,
            modelApertureMm=hand.Missing?null:(double?)(hand.Aperture*1000)};
    }
    static object ReadOnly(string mode,string[] lines)
    {
        Require(lines.Length>0 && lines.Length<=200000,"record_count");
        if(mode=="orbit")return Orbit(lines);
        var rows=lines.Select(s=>JsonSerializer.Deserialize<JsonElement>(s)).ToArray();
        return mode switch {"arms"=>Arms(rows),"assessment"=>Assessment(rows),"emg"=>Emg(rows),
            _=>throw new InvalidDataException("adapter")};
    }
    static int Import(string[] args)
    {
        try
        {
            Require(args.Length==3 && new FileInfo(args[2]).Length<=32*1024*1024,"file");
            var result=ReadOnly(args[1],File.ReadAllLines(args[2]));
            Console.WriteLine(JsonSerializer.Serialize(result));return 0;
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine("Rejected offline data: "+ex.GetType().Name);return 2;
        }
    }
}
