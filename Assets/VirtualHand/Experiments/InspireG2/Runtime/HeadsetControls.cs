using UnityEngine;
using System;
using System.IO;

namespace Neuralife.G2
{
    public partial class InspireLab
    {
        // A head ray, not eye tracking. Starting a recording requires a second distinct target.
        readonly TextMesh[] menu=new TextMesh[4];
        int hovered=-1;
        float dwell,armUntil;
        bool fired,placed;
        public bool Armed=>armUntil>Time.realtimeSinceStartup;
        void CancelDwell(){hovered=-1;dwell=armUntil=0;fired=false;placed=false;}
        public void HeadCommand(int item)
        {
            if(source!=Feed.OpenXR)return;
            switch(item)
            {
                case 0:
                    if(RecordingActive){StopLog();armUntil=0;}
                    else armUntil=Time.realtimeSinceStartup+8;
                    break;
                case 1:
                    if(!RecordingActive&&Armed){armUntil=0;BeginLog();}
                    break;
                case 2:
                    armUntil=0;setup.fixture=setup.fixture==Fixture.Foam?Fixture.Air:Fixture.Foam;
                    setup.thickness=.026f;setup.eccentricity=0;setup.wrap=false;
                    break;
                case 3:CancelDwell();break;
            }
        }
        void CreateHeadsetMenu()
        {
            TextMesh Label(Transform parent,Vector3 pos,string text)
            {
                var t=new GameObject("Head target").AddComponent<TextMesh>();
                t.transform.SetParent(parent,false);t.transform.localPosition=pos;
                t.characterSize=.00175f;t.fontSize=48;t.transform.localScale=.18f*Vector3.one;
                t.anchor=TextAnchor.MiddleCenter;t.text=text;return t;
            }
            Label(cam.transform,new Vector3(0,0,.42f),"+").color=Color.cyan;
            for(int i=0;i<4;i++)menu[i]=Label(stand,new Vector3(.21f,.19f-.05f*i,-.03f),"");
        }
        void HeadsetUpdate()
        {
            var head=cam.transform;
            if(!placed)
            {
                var forward=Vector3.ProjectOnPlane(head.forward,Vector3.up);
                if(forward.sqrMagnitude<.01f)return;
                var rot=Quaternion.LookRotation(forward.normalized,Vector3.up);
                stand.SetPositionAndRotation(head.position+rot*new Vector3(0,-.15f,.66f),rot);
                placed=true;
            }
            int hover=-1;
            var ray=new Ray(head.position,head.forward);
            var plane=new Plane(stand.forward,menu[0].transform.position);
            if(plane.Raycast(ray,out float enter))
            {
                var p=stand.InverseTransformPoint(ray.GetPoint(enter));
                for(int i=0;i<4;i++)
                {
                    Vector3 d=p-menu[i].transform.localPosition;
                    if(Mathf.Abs(d.x)<.073f&&Mathf.Abs(d.y)<.019f)hover=i;
                }
            }
            if(hover!=hovered){hovered=hover;dwell=0;fired=false;}
            if(hover>=0&&!fired)
            {
                dwell+=Mathf.Min(.06f,Time.unscaledDeltaTime);
                if(dwell>=1.35f){HeadCommand(hover);fired=true;}
            }
            menu[0].text=RecordingActive?"STOP + SAVE":"ARM RECORD";
            menu[1].text=Armed?"CONFIRM REC":"-";
            menu[2].text=setup.fixture==Fixture.Foam?"USE AIR":"USE FOAM";
            menu[3].text="RECENTER";
            for(int i=0;i<4;i++)
            {
                menu[i].color=hover==i?Color.cyan:Color.white;
                if(i==hover&&!fired)menu[i].text+=" "+(int)(dwell/1.35f*100)+"%";
            }
            string trackingStatus=shown?.target.valid==true?"RIGHT "+(fk.Gap*1000).ToString("F1")+" mm":"TRACKING LOST";
            headset.text="RH5DG2  /  OPENXR  /  SIM  "+engine.map.cal.version+"\n"+
                trackingStatus+"   "+setup.fixture+"   "+(RecordingActive?"REC "+cursor:Armed?"CONFIRM WITHIN 8s":"NOT RECORDING")+"\n"+
                "Head pointer 1.35s   "+notice;
        }
    }
}
