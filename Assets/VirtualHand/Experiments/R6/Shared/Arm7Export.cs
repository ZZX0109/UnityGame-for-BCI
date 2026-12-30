using System;
using System.Text;
using System.IO;
using System.Linq;
using UnityEngine;
using static Neuralife.Integration.Arm7;

namespace Neuralife.Integration
{
    public static class Arm7Export
    {
        [Serializable] class Angles
        {
            public double shoulderFlexionRad,shoulderAbductionRad,shoulderRotationRad,elbowFlexionRad,
                forearmPronationRad,wristFlexionRad,wristDeviationRad,clavicleElevationRad,clavicleProtractionRad;
            public Angles(double[] v){
                shoulderFlexionRad=v[0];shoulderAbductionRad=v[1];shoulderRotationRad=v[2];
                elbowFlexionRad=v[3];forearmPronationRad=v[4];wristFlexionRad=v[5];wristDeviationRad=v[6];
            }
        }
        [Serializable] class Pose
        {
            public string recordType="upper_limb_motion_frame",bodyFrame="pelvis_bodySpace(+Y-up,+X-wearer-right,+Z-forward)",
                angleUnit="rad",canonicalAngleUnit="rad",positionUnit="m",sourceId="B.Arm7.synthetic";
            public int schemaVersion=6,elbowFlexionConventionVersion=1,epoch=1,revision,side,provenance=0,inputFrameStatus=0,trunkMode=0;
            public bool hasPose=true,isValid=true,hasKinematicReferencePose=true,hasWristPosePrediction=false,hasAssistance=false;
            public double timestampS;
            public Angles finalOutputAnglesRad,jointVelocityRadS,jointAccelerationRadS2;
            public Vector3 kinematicShoulderPositionBodyM,kinematicElbowPositionBodyM,kinematicWristPositionBodyM;
        }
        [Serializable] class Support{public int epoch=1,revision;public double t_s,support_n;}
        [Serializable] class Trial
        {
            public string schema="arm7-trial/1",origin="synthetic",motion_sha256,
                clock="unity.timestampS",geometry="fixed-base-lab-axes";
            public double payload_kg;
            public int side;
            public Support[] frames;
        }
        public static Vector3 Unity(V p)=>new Vector3((float)p.z,(float)p.y,(float)p.x);
        // Independent Unity quaternion FK, not a copy of inverse-dynamics positions.
        public static Quaternion[] FK(Frame f)
        {
            var rot=Quaternion.identity;var local=Local(f.side);var basis=new Quaternion[3];
            for(int i=0;i<7;i++){
                int j=Order[i];
                rot*=Quaternion.AngleAxis((float)(f.q_rad[j]*180/Math.PI),-Unity(local[j]));
                if(i==2||i==4||i==6)basis[i/2-1]=rot;
            }
            return basis;
        }
        public static string Write(Arm7Run run,string folder)
        {
            Require(run.Origin=="synthetic"&&run.Mode.StartsWith("L3"),"requires authoritative synthetic q/dq/ddq");
            Require(!Directory.Exists(folder),"use a new folder");
            Directory.CreateDirectory(folder);
            var loads=new Trial{side=run.Side,payload_kg=run.Rows[0].payload_kg,frames=new Support[run.Rows.Length]};
            var raw=Path.Combine(folder,"motion.ndjson");var utf=new UTF8Encoding(false);
            using(var stream=new StreamWriter(raw+".partial",false,utf))
            for(int i=0;i<run.Rows.Length;i++){
                var f=run.Rows[i];var basis=FK(f);
                var shoulder=new Vector3(f.side==2?.17f:-.17f,.46f,0);
                var elbow=shoulder+basis[0]*Vector3.down*(float)run.Profile.lengths_m[0];
                var wrist=elbow+basis[1]*Vector3.down*(float)run.Profile.lengths_m[1];
                Require(Vector3.Distance(elbow-shoulder,Unity(f.Joint(1)))<=.001f&&
                    Vector3.Distance(wrist-shoulder,Unity(f.Joint(2)))<=.001f,"FK mismatch");
                var pose=new Pose{side=f.side,revision=i+1,timestampS=f.t_s,finalOutputAnglesRad=new Angles(f.q_rad),
                    jointVelocityRadS=new Angles(f.dq_rad_s),jointAccelerationRadS2=new Angles(f.ddq_rad_s2),
                    kinematicShoulderPositionBodyM=shoulder,kinematicElbowPositionBodyM=elbow,kinematicWristPositionBodyM=wrist};
                stream.WriteLine(JsonUtility.ToJson(pose));
                loads.frames[i]=new Support{revision=i+1,t_s=f.t_s,support_n=f.support_n};
            }
            File.Move(raw+".partial",raw);
            loads.motion_sha256=BCup.Digest(File.ReadAllBytes(raw));
            File.WriteAllText(Path.Combine(folder,"aligned.json"),JsonUtility.ToJson(loads),utf);
            File.WriteAllText(Path.Combine(folder,"profile.json"),JsonUtility.ToJson(run.Profile),utf);
            File.WriteAllText(Path.Combine(folder,"source.txt"),run.SourceHash+"\n"+run.Mode+"\n"+DateTime.UtcNow.ToString("o"),utf);
            return loads.motion_sha256;
        }
    }
}
