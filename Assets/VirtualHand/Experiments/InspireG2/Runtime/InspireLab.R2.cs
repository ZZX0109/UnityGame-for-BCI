#if UNITY_EDITOR
using Neuralife.VirtualHand;
using UnityEngine;
using UnityEditor;

namespace Neuralife.G2
{
    // Isolated visual reference for the same intent. It never enters the solver.
    public partial class InspireLab
    {
        GameObject referenceRoot;
        Camera referenceCamera;
        RenderTexture referenceImage;
        HandRigDriver referenceHand;
        bool? previousIntent;

        void UpdateReference()
        {
            if(shown?.input.intentSource==null)
            {
                if(referenceRoot) ReleaseReference();
                return;
            }
            bool closed=shown.input.intentCommand=="CLOSE" || shown.input.intentCommand=="HOLD";
            if(previousIntent==closed) return;
            if(!referenceRoot)
            {
                var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab");
                referenceRoot=Instantiate(prefab,new Vector3(0,8,0),Quaternion.identity);
                referenceHand=referenceRoot.GetComponentInChildren<HandRigDriver>();
                referenceHand.SetControls(PoseLibrary.OpenPose(referenceHand));
                var nodes=referenceRoot.GetComponentsInChildren<Transform>();
                Vector3 Bone(string prefix)=>System.Array.Find(nodes,t=>t.name.StartsWith(prefix,System.StringComparison.Ordinal)).position;
                var wrist=Bone("hand.R_02");
                var along=(Bone("middle_01.R_")-wrist).normalized;
                var across=(Bone("index_01.R_")-Bone("pinky_01.R_")).normalized;
                var normal=Vector3.Cross(along,across).normalized;
                var direction=(-normal*.44f+across*.93f-along*.18f).normalized;
                var up=Vector3.Cross(direction,along).normalized;
                var rotation=Quaternion.LookRotation(direction,up);
                float length=Vector3.Distance(wrist,Bone("middle_03.R_end"));
                var origin=wrist+along*(length*.29f);
                var cameraObject=new GameObject("Elena | virtual preset");
                referenceCamera=cameraObject.AddComponent<Camera>();
                referenceCamera.enabled=false;
                referenceCamera.orthographic=true;
                referenceCamera.orthographicSize=length*.49f;
                referenceCamera.nearClipPlane=.01f;
                referenceCamera.farClipPlane=length*6f;
                referenceCamera.clearFlags=CameraClearFlags.SolidColor;
                referenceCamera.backgroundColor=ink;
                referenceCamera.transform.SetPositionAndRotation(origin-direction*(length*3f),rotation);
                referenceImage=new RenderTexture(560,280,24);
                referenceCamera.targetTexture=referenceImage;
            }
            referenceHand.SetControls(closed?PoseLibrary.PinchPose(referenceHand):PoseLibrary.OpenPose(referenceHand));
            referenceCamera.Render();
            previousIntent=closed;
        }

        void ReleaseReference()
        {
            if(referenceCamera) Destroy(referenceCamera.gameObject);
            if(referenceRoot) Destroy(referenceRoot);
            if(referenceImage) Destroy(referenceImage);
            previousIntent=null;
        }

        bool DrawReference()
        {
            if(!referenceImage || shown?.input.intentSource==null) return false;
            GUI.DrawTexture(new Rect(21,99,280,140),referenceImage);
            T(23,70,"Elena  ·  同步意图 / 预设手型",14,teal);
            return true;
        }
    }
}
#endif