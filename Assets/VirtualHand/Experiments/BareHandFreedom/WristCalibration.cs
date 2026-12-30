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
                if (confirm40mm && (wristWidth.origin != Origin.Measured || wristThickness.origin != Origin.Measured))
                    return false;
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

        public static string LocalPath=>Path.Combine(Application.persistentDataPath,"wrist02-unified.json");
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
        public static bool TryLoad(string path, out WristCalibration config)
        {
            try
            {
                config = JsonUtility.FromJson<WristCalibration>(File.ReadAllText(path));
                if (config != null && config.Valid()) return true;
            }
            catch (Exception e) when (e is IOException || e is ArgumentException || e is UnauthorizedAccessException) {}
            config = null;
            return false;
        }

        public static WristCalibration Load(string path)
        {
            if (File.Exists(path))
            {
                if (TryLoad(path, out var config)) return config;
                Debug.LogWarning("[W02] Invalid local calibration, using rig defaults.");
            }
            return new WristCalibration();
        }

        // Opt in independently per side, only while binding the private display mesh.
        // Never consume an older project's local settings without an explicit import.
        internal static bool ApplyLocal(Mesh mesh, Transform elbow, Transform wrist, Vector3 across, bool left)
        {
            if (!File.Exists(LocalPath)) return false;
            var profile = Load(LocalPath);
            var side = left ? profile.left : profile.right;
            if (!side.confirm40mm) return false;
            if (profile.Apply(mesh, elbow, wrist, across, left)) return true;
            Debug.LogWarning($"[W02] {(left ? "左" : "右")}腕截面未通过校验，使用默认腕形。");
            return false;
        }

        internal bool Apply(Mesh mesh, Transform elbow, Transform wrist, Vector3 across, bool isLeft)
        {
            if (!Valid() || !mesh || !elbow || !wrist || mesh.bindposes.Length == 0 ||
                !mesh.name.EndsWith(" (wrist bend skin)", StringComparison.Ordinal)) return false;
            var fromBone = mesh.bindposes[0].inverse;
            var origin = fromBone.MultiplyPoint3x4(elbow.InverseTransformPoint(wrist.position));
            var axis = fromBone.MultiplyPoint3x4(Vector3.zero) - origin;
            return Fit(mesh, origin, axis, fromBone.MultiplyVector(elbow.InverseTransformVector(across)),
                       isLeft ? left : right);
        }

        // Reapplying a saturated measurement must not compound the scale.
        // Cache only meshes for which a profile was actually accepted.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Mesh,Vector3[]> reference =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Mesh,Vector3[]>();

        // A measured section across the graft 40 mm proximal to the wrist.
        // No scaling outside the transition band or on the graft seam.
        internal static bool Fit(Mesh mesh, Vector3 wrist, Vector3 axis, Vector3 across, WristCalibration.Side side)
        {
            if(side==null || !side.confirm40mm || !side.Valid() ||
               side.wristWidth.origin!=WristCalibration.Origin.Measured ||
               side.wristThickness.origin!=WristCalibration.Origin.Measured)return false;
            if (!mesh || !float.IsFinite(wrist.sqrMagnitude) || !float.IsFinite(axis.sqrMagnitude) ||
                !float.IsFinite(across.sqrMagnitude) || axis.sqrMagnitude < 1e-8f ||
                Vector3.Cross(axis,across).sqrMagnitude < 1e-8f) return false;
            axis=axis.normalized;
            var y=Vector3.Cross(axis,across).normalized;
            var x=Vector3.Cross(y,axis);
            var tags=mesh.uv3;
            if(tags.Length!=mesh.vertexCount||mesh.normals.Length!=mesh.vertexCount)return false;
            var p=reference.TryGetValue(mesh,out var raw)?(Vector3[])raw.Clone():mesh.vertices;
            if(p.Length!=mesh.vertexCount)return false;
            var lo=Vector2.positiveInfinity;
            var hi=Vector2.negativeInfinity;
            var tri=mesh.triangles;
            for(int i=0;i<tri.Length;i++){
                var a=p[tri[i]]-wrist;
                var b=p[tri[i%3==2?i-2:i+1]]-wrist;
                float da=Vector3.Dot(a,axis), db=Vector3.Dot(b,axis);
                if((da<.04f)==(db<.04f))continue;
                var v=Vector3.Lerp(a,b,Mathf.InverseLerp(da,db,.04f));
                var q=new Vector2(Vector3.Dot(v,x),Vector3.Dot(v,y));
                lo=Vector2.Min(lo,q);hi=Vector2.Max(hi,q);
            }
            var span=hi-lo;
            if(span.x<.005f || span.y<.005f)return false;
            var mid=(lo+hi)*.5f;
            float width=side.wristWidth.Metres(0)/span.x, thickness=side.wristThickness.Metres(0)/span.y;
            if(!float.IsFinite(width)||!float.IsFinite(thickness))return false;
            float sx=Mathf.Clamp(width,.88f,1.12f),sy=Mathf.Clamp(thickness,.88f,1.12f);
            if(raw==null)reference.Add(mesh,(Vector3[])p.Clone());
            if(width!=sx || thickness!=sy)
                Debug.LogWarning($"[W02] {mesh.name} 40 mm 截面已限幅。请求 {width:F3} × {thickness:F3}，实际 {sx:F3} × {sy:F3}。仅调整腕部外观。");
            sx-=1;sy-=1;
            var old=mesh.normals;
            for(int i=0;i<p.Length;i++){
                if(tags[i]==Vector2.up || tags[i]==Vector2.right)continue;
                var v=p[i]-wrist;
                float d=Vector3.Dot(v,axis);
                float w=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.012f,.038f,d))*
                         Mathf.SmoothStep(1,0,Mathf.InverseLerp(.042f,.068f,d));
                p[i]+=w*(x*(Vector3.Dot(v,x)-mid.x)*sx+y*(Vector3.Dot(v,y)-mid.y)*sy);
            }
            mesh.vertices=p;
            mesh.RecalculateNormals();
            var n=mesh.normals;
            for(int i=0;i<p.Length;i++)if(tags[i]==Vector2.up || tags[i]==Vector2.right || Vector3.Dot(p[i]-wrist,axis)<=.012f || Vector3.Dot(p[i]-wrist,axis)>=.068f)n[i]=old[i];
            mesh.normals=n;
            mesh.RecalculateBounds();
            return true;
        }
    }
}
