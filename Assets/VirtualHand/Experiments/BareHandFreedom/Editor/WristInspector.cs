using Neuralife.VirtualHand.Body;
using Neuralife.VirtualHand.UpperLimb;
using UnityEditor;
using UnityEngine;

namespace Neuralife.VirtualHand.Editor
{
    public sealed class WristInspector : EditorWindow
    {
        [System.NonSerialized] WristCalibration profile;
        bool left=true, wire, axes, colliders, flat, show;
        Vector2 scroll;
        Mesh mesh;
        Material material;

        [MenuItem("Tools/Neuralife/Wrist 02")]
        static void Open()=>GetWindow<WristInspector>("Wrist 02");
        void OnEnable()
        {
            profile=WristCalibration.Load(WristCalibration.LocalPath);
            SceneView.duringSceneGui+=Draw;
        }
        void OnDisable()
        {
            SceneView.duringSceneGui-=Draw;
            if(mesh)DestroyImmediate(mesh);
            if(material)DestroyImmediate(material);
        }
        static void Field(string name,ref WristCalibration.Size value)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(name,GUILayout.Width(90));
            value.mm=EditorGUILayout.FloatField(value.mm,GUILayout.MinWidth(40));
            value.origin=(WristCalibration.Origin)EditorGUILayout.EnumPopup(value.origin,GUILayout.Width(100));
            value.quality=EditorGUILayout.FloatField(value.quality,GUILayout.Width(52));
            EditorGUILayout.EndHorizontal();
        }
        void OnGUI()
        {
            scroll=EditorGUILayout.BeginScrollView(scroll);
            left=GUILayout.Toolbar(left?0:1,new[]{"Left","Right"})==0;
            var s=left?profile.left:profile.right;
            GUILayout.Label("Dimension      mm            Origin           Quality (0,1]");
            Field("Shoulders",ref profile.shoulderWidth);
            Field("Upper arm",ref s.upperArm);
            Field("Forearm",ref s.forearm);
            s.confirm40mm=EditorGUILayout.ToggleLeft("Fit skin at 40 mm (both dimensions measured here)",s.confirm40mm);
            Field("Wrist width",ref s.wristWidth);
            Field("Thickness",ref s.wristThickness);
            Field("Palm width",ref s.palmWidth);
            for(int i=0;i<5;i++)Field("Digit "+(i+1),ref s.fingers[i]);
            profile.lockTorsoYaw=EditorGUILayout.Toggle("Lock torso yaw",profile.lockTorsoYaw);
            EditorGUILayout.HelpBox("Missing = 0 mm and quality 0. 40 mm 同截面宽厚均为 Measured 且已确认时只调整腕部外观，比例范围 0.88–1.12，超限见 Console。 Save before entering Play mode.",MessageType.Info);
            using(new EditorGUI.DisabledScope(!profile.Valid()))
                if(GUILayout.Button("Save local profile for next scene"))profile.Save(WristCalibration.LocalPath);
            if(GUILayout.Button("Reload"))profile=WristCalibration.Load(WristCalibration.LocalPath);
            var rig=FindObjectOfType<BareHandDualArmRig>();
            if(Application.isPlaying && rig)
            {
                if(GUILayout.Button("Full arm"))rig.SetShortWrists(false);
                if(GUILayout.Button("Short wrist"))rig.SetShortWrists(true);
                var body=rig.GetComponent<FullBodyPoseController>();
                var w=left?body.leftWrist:body.rightWrist;
                if(GUILayout.Button("Front"))Focus(w,Vector3.forward);
                if(GUILayout.Button("Side"))Focus(w,Vector3.right);
                show=EditorGUILayout.Toggle("Diagnostic overlay",show);
                wire=EditorGUILayout.Toggle("Wireframe",wire);
                axes=EditorGUILayout.Toggle("Bone axes",axes);
                colliders=EditorGUILayout.Toggle("Collider bounds",colliders);
                flat=EditorGUILayout.Toggle("Neutral surface",flat);
                if(GUI.changed)SceneView.RepaintAll();
            }
            EditorGUILayout.EndScrollView();
        }
        static void Focus(Transform w,Vector3 forward)
        {
            if(SceneView.lastActiveSceneView)
                SceneView.lastActiveSceneView.LookAt(w.position,Quaternion.LookRotation(forward),.16f,true);
        }
        void Draw(SceneView view)
        {
            if(!Application.isPlaying || !show || Event.current.type!=EventType.Repaint)return;
            var rig=FindObjectOfType<BareHandDualArmRig>();
            if(!rig)return;
            var twist=rig.GetComponentInChildren<UpperLimbForearmSkinTwist>();
            var skin=left?twist.leftForearmSkin:twist.rightForearmSkin;
            if(!skin.enabled)return;
            var body=rig.GetComponent<FullBodyPoseController>();
            var w=left?body.leftWrist:body.rightWrist;
            if(axes)
            {
                using(new Handles.DrawingScope(Color.red)) Handles.DrawLine(w.position,w.position+w.right*.06f);
                using(new Handles.DrawingScope(Color.green)) Handles.DrawLine(w.position,w.position+w.up*.06f);
                using(new Handles.DrawingScope(Color.blue)) Handles.DrawLine(w.position,w.position+w.forward*.06f);
            }
            using(new Handles.DrawingScope(Color.yellow))
            {
                if(colliders)foreach(var c in FindObjectsOfType<Collider>())
                    if(c.bounds.SqrDistance(w.position)<.04f)Handles.DrawWireCube(c.bounds.center,c.bounds.size);
                if(!wire && !flat)return;
                if(!mesh)mesh=new Mesh{hideFlags=HideFlags.HideAndDontSave};
                skin.BakeMesh(mesh,true);
                if(flat)
                {
                    if(!material)material=new Material(Shader.Find("Unlit/Color")){hideFlags=HideFlags.HideAndDontSave,color=Color.gray};
                    material.SetPass(0);
                    Graphics.DrawMeshNow(mesh,skin.localToWorldMatrix);
                }
                if(wire)
                {
                    var v=mesh.vertices;
                    var t=mesh.triangles;
                    for(int j=0;j<t.Length;j++)
                        Handles.DrawLine(skin.transform.TransformPoint(v[t[j]]),skin.transform.TransformPoint(v[t[j-j%3+(j+1)%3]]));
                }
            }
        }
    }
}
