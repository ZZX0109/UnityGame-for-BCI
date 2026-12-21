using System;
using System.IO;
using UnityEngine;

namespace Neuralife.VirtualHand
{
    // Session input, never filled by a solver. Zero Missing values have no physical meaning.
    [Serializable]
    public sealed class WristCalibration
    {
        public enum Origin { Missing, Measured, Estimated, Preset }
        [Serializable]
        public struct Size
        {
            public float mm, quality;
            public Origin origin;
            public float Metres(float fallback) => origin==Origin.Missing ? fallback : mm*.001f;
            internal bool Valid(float min,float max) => origin==Origin.Missing
                ? mm==0 && quality==0
                : Enum.IsDefined(typeof(Origin),origin) && mm>=min && mm<=max && quality>0 && quality<=1;
        }

        [Serializable]
        public sealed class Side
        {
            public bool confirm40mm;
            public Size upperArm, forearm, wristWidth, wristThickness, palmWidth;
            public Size[] fingers=new Size[5]; // thumb to little, chain lengths
            internal bool Valid()
            {
                if (!upperArm.Valid(50,600) || !forearm.Valid(50,600) ||
                    !wristWidth.Valid(15,140) || !wristThickness.Valid(10,120) ||
                    !palmWidth.Valid(35,115) || fingers==null || fingers.Length!=5) return false;
                foreach(var f in fingers) if(!f.Valid(15,180)) return false;
                return true;
            }
        }

        public int version=1;
        public string unit="mm";
        public Side left=new Side(),right=new Side();
        public Size shoulderWidth;
        public bool lockTorsoYaw;
        public bool Valid()=>version==1 && unit=="mm" && shoulderWidth.Valid(100,750)
            && left!=null && right!=null && left.Valid() && right.Valid();

        public static string LocalPath=>Path.Combine(Application.persistentDataPath,"wrist02.json");
        public WristCalibration Snapshot()
        {
            if(!Valid()) throw new ArgumentException("Invalid bilateral dimensions or metadata");
            return JsonUtility.FromJson<WristCalibration>(JsonUtility.ToJson(this));
        }
        public void Save(string path)
        {
            string data=JsonUtility.ToJson(Snapshot(),true);
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllText(temp,data);
                if(File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            finally { if(File.Exists(temp)) File.Delete(temp); }
        }
        public static WristCalibration Load(string path)
        {
            if(File.Exists(path))
            {
                try
                {
                    var config=JsonUtility.FromJson<WristCalibration>(File.ReadAllText(path));
                    if(config!=null && config.Valid()) return config;
                }
                catch(Exception e) when(e is IOException || e is ArgumentException || e is UnauthorizedAccessException) {}
                Debug.LogWarning("[W02] Invalid local calibration, using rig defaults.");
            }
            return new WristCalibration();
        }
    }

    public enum WristSegment { Torso, LeftUpper, LeftForearm, RightUpper, RightForearm }
    [Serializable]
    public struct SegmentSample
    {
        public WristSegment segment;
        public double sampleTime;
        public Quaternion sensor, boneInSensor;
        public bool present, synchronized;
        internal void Read(IWristSegmentSource source,int index,double now)
        {
            this=default;
            segment=(WristSegment)index;
            present=source!=null && !double.IsInfinity(now) && !double.IsNaN(now) && source.TrySample(segment,now,out sensor,out boneInSensor,out sampleTime);
            bool valid=present && !double.IsNaN(sampleTime) && !double.IsInfinity(sampleTime) &&
                Mathf.Abs(Quaternion.Dot(sensor,sensor)-1)<.001f &&
                Mathf.Abs(Quaternion.Dot(boneInSensor,boneInSensor)-1)<.001f;
            if(!valid) this=new SegmentSample{segment=(WristSegment)index};
            else synchronized=Math.Abs(now-sampleTime)<=.03;
        }
    }

    public interface IWristSegmentSource
    {
        // Rotations in tracking space. Timestamps use the same monotonic seconds as the XR frame.
        bool TrySample(WristSegment segment,double frameTime,out Quaternion sensor,out Quaternion boneInSensor,out double sampleTime);
    }
}
