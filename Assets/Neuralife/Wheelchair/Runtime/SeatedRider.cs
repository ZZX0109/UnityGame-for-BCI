using System.Linq;
using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Render-only seated adaptation. The original Elena hand and the chair keep input authority.
    internal sealed class SeatedRider
    {
        readonly Transform axle, model;
        readonly SeatedDriver driver;
        readonly Renderer[] portrait;
        readonly Transform[] bones;
        readonly Transform shoulder, elbow, wrist;
        readonly Vector3 gripOrigin;
        readonly Quaternion shoulderRest, elbowRest;
        readonly Vector3 rightPole, rightTarget;
        readonly Transform rightBand;
        Vector3 lastOffset;
        public bool Female { get; }
        public bool Training { get; }
        Transform Bone(string key) => bones.Single(t=>t.name==key);

        public SeatedRider(Transform axle, SeatedDriver driver, bool female, bool training)
        {
            this.axle=axle;
            this.driver=driver;
            Female=female;
            Training=training;
            string id=female?"Iris":"Atlas";
            model=Object.Instantiate(Resources.Load<GameObject>("Motion/"+id+"Rider"),axle,false).transform;
            bones=model.GetComponentsInChildren<Transform>();
            var matte=Resources.Load<Material>("Motion/Porcelain");
            driver.SetHandMaterial(training?Resources.Load<Material>("Motion/"+id+"Skin"):matte);
            var skins=model.GetComponentsInChildren<SkinnedMeshRenderer>();
            portrait=skins.Where(r=>training?(r.name=="Portrait"||r.name=="Gaze"):r.name=="Form").ToArray();
            foreach(var r in skins)
            {
                r.enabled=r.name=="Performance";
                r.updateWhenOffscreen=true;
                r.sharedMaterials=r.sharedMaterials.Select(m=>{
                    string n=m.name;
                    if(!training){
                        if(n=="Jersey"||n=="Trim"||n=="Ice")n="Panel";
                        if(n=="Skin")return matte;
                    }
                    if(n=="Skin"||n=="Lips"||n=="Jersey") n=id+n;
                    if(n=="Iris")n="Pupil";
                    return Resources.Load<Material>("Motion/"+n);
                }).ToArray();
            }
            var trunk=Bone("spine_01");
            trunk.rotation=Quaternion.AngleAxis(-7f,axle.right)*trunk.rotation;
            var head=Bone("head");
            head.rotation=Quaternion.AngleAxis(14f,axle.right)*head.rotation;
            var hipCentre=(Bone("thigh_l").position+Bone("thigh_r").position)*.5f;
            model.position+=driver.Rig.pelvis.position-hipCentre-axle.forward*.028f-axle.up*(female ? .0069f : .0169f);
            for(int i=0;i<2;i++)
            {
                string suffix=i==0?"_l":"_r";
                // Fit the relaxed shoulder to the armrest, preserving the elbow-to-wrist length.
                var upper=Bone("upperarm"+suffix);
                var fore=Bone("lowerarm"+suffix);
                var hand=Bone("hand"+suffix);
                float arm=Vector3.Distance(upper.position,fore.position);
                float span=Vector3.Distance(fore.position,hand.position);
                var end=driver.Rig.wrists[i].position-axle.up*(i==0?.015f:.002f);
                var centre=end-axle.forward*span+axle.up*(i==0?.0138f:-.001f);
                var band=Object.Instantiate(Resources.Load<GameObject>("Motion/TrainingBand"),model,false).transform;
                band.rotation=axle.rotation*Quaternion.Euler(90,0,0);
                band.localScale=i==0?new Vector3(.043f,.044f,.034f):new Vector3(.039f,.044f,.040f);
                band.position=end-axle.forward*.128f+axle.up*(i==0?.009f:.002f);
                var mr=band.GetComponentInChildren<MeshRenderer>();
                mr.sharedMaterials=mr.sharedMaterials.Select(m=>Resources.Load<Material>("Motion/"+m.name)).ToArray();
                if(i==1)rightBand=band;
                var aim=Vector3.ProjectOnPlane(centre-upper.position,axle.up);
                upper.position=centre-aim+axle.up*Mathf.Sqrt(Mathf.Max(0,arm*arm-aim.sqrMagnitude));
                var pole=centre-upper.position;
                if(i==0) Fit(upper,fore,hand,end,pole);
                else {
                    rightPole=axle.InverseTransformDirection(pole);
                    rightTarget=axle.InverseTransformPoint(end);
                }
                var hip=Bone("thigh"+suffix);
                var knee=Bone("calf"+suffix);
                var ankle=Bone("foot"+suffix);
                var rest=ankle.rotation;
                var footTarget=driver.Rig.soles[i].position+axle.up*(female?.0704f:.0725f)-axle.forward*.069f;
                Fit(hip,knee,ankle,footTarget,axle.forward+axle.up);
                ankle.rotation=rest;
            }
            shoulder=Bone("upperarm_r");elbow=Bone("lowerarm_r");wrist=Bone("hand_r");

            shoulderRest=shoulder.localRotation;elbowRest=elbow.localRotation;
            gripOrigin=axle.InverseTransformPoint(driver.Rig.grip.position);
            lastOffset=Vector3.positiveInfinity;
            Follow(false);
        }

        static void Fit(Transform a,Transform b,Transform c,Vector3 end,Vector3 pole)
        {
            var axis=end-a.position;
            float upper=Vector3.Distance(b.position,a.position), lower=Vector3.Distance(c.position,b.position);
            float span=Mathf.Clamp(axis.magnitude,Mathf.Abs(upper-lower)+.0001f,upper+lower-.0001f);
            float along=(span*span+upper*upper-lower*lower)/(2*span);
            var bend=Vector3.ProjectOnPlane(pole,axis).normalized;
            var mid=axis.normalized*along+bend*Mathf.Sqrt(Mathf.Max(0,upper*upper-along*along));
            a.rotation=Quaternion.FromToRotation(b.position-a.position,mid)*a.rotation;
            b.rotation=Quaternion.FromToRotation(c.position-b.position,end-b.position)*b.rotation;
        }

        public void Follow(bool external)
        {
            foreach(var r in portrait) if(r.enabled!=external)r.enabled=external;
            Vector3 delta=axle.InverseTransformPoint(driver.Grip)-gripOrigin;
            if((delta-lastOffset).sqrMagnitude<1e-10f)return;
            lastOffset=delta;
            shoulder.localRotation=shoulderRest; elbow.localRotation=elbowRest;
            rightBand.position=axle.TransformPoint(rightTarget+delta+new Vector3(0,.002f,-.128f));
            Fit(shoulder,elbow,wrist,axle.TransformPoint(rightTarget+delta),
                axle.TransformDirection(rightPole));
        }

        public void Remove(){model.gameObject.SetActive(false);Object.Destroy(model.gameObject);}
    }
}
