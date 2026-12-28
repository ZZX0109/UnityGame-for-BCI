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

        [MenuItem("Neuralife/VR/双腕截面标定与检查")]
        static void Open()=>GetWindow<WristInspector>("双腕标定");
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
        static readonly string[] Origins = {"缺失", "实测", "估计", "预设"};
        static readonly string[] Sides = {"左腕", "右腕"};
        string status;

        static void Field(string name, ref WristCalibration.Size value)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(name, GUILayout.Width(55));
                value.mm = EditorGUILayout.FloatField(value.mm, GUILayout.MinWidth(48));
                value.origin = (WristCalibration.Origin)EditorGUILayout.Popup((int)value.origin, Origins, GUILayout.Width(76));
                value.quality = EditorGUILayout.FloatField(value.quality, GUILayout.Width(55));
            }
        }
        void OnGUI()
        {
            using (var area = new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll = area.scrollPosition;
                left = GUILayout.Toolbar(left ? 0 : 1, Sides) == 0;
                var s = left ? profile.left : profile.right;
                EditorGUILayout.HelpBox("从腕关节沿前臂向肘量 40 mm，在同一截面测量宽度和厚度。两项均为实测并确认后，下一次加载双臂或生活任务场景时调整该侧腕部外观。缩放限制为 88% 至 112%，超限时会提示。", MessageType.Info);
                EditorGUI.BeginChangeCheck();
                GUILayout.Label("截面　　　 毫米　　　来源　　　质量");
                Field("宽度", ref s.wristWidth);
                Field("厚度", ref s.wristThickness);
                s.confirm40mm = EditorGUILayout.ToggleLeft("已在 40 mm 截面测量，启用本侧标定", s.confirm40mm);
                if (EditorGUI.EndChangeCheck()) status = null;
                bool valid = profile.Valid();
                if (!valid)
                    EditorGUILayout.HelpBox("请检查两侧记录。宽度 15–140 mm，厚度 10–120 mm，质量大于 0 且不超过 1。缺失项两数均填 0。启用时两项均须实测。", MessageType.Warning);
                using (new EditorGUI.DisabledScope(!valid))
                {
                    if (GUILayout.Button("保存双侧标定到本机"))
                    {
                        try
                        {
                            profile.Save(WristCalibration.LocalPath);
                            status = "已保存，重新进入场景时生效。";
                        }
                        catch (System.Exception ex) when (ex is System.IO.IOException || ex is System.UnauthorizedAccessException)
                        {
                            status = "保存失败　" + ex.Message;
                        }
                    }
                }
                if (GUILayout.Button("重新读取本机标定"))
                {
                    profile = WristCalibration.Load(WristCalibration.LocalPath);
                    status = null;
                }
                if (GUILayout.Button("导入 W02 标定副本…"))
                {
                    var path = EditorUtility.OpenFilePanel("选择 wrist02.json", Application.persistentDataPath, "json");
                    if (!string.IsNullOrEmpty(path))
                    {
                        if (WristCalibration.TryLoad(path, out var incoming))
                        {
                            profile = incoming;
                            status = "已载入，检查左右腕后保存。原文件保持不变。";
                        }
                        else status = "标定文件无效，当前设置未改变。";
                    }
                }
                if (!string.IsNullOrEmpty(status)) EditorGUILayout.HelpBox(status, MessageType.Info);
                var rig = Application.isPlaying ? FindObjectOfType<BareHandDualArmRig>() : null;
                var body = rig ? rig.GetComponent<FullBodyPoseController>() : null;
                if (!body) return;
                var w = left ? body.leftWrist : body.rightWrist;
                if (!w) return;
                if (GUILayout.Button("Scene · 正面")) Focus(w,Vector3.forward);
                if (GUILayout.Button("Scene · 侧面")) Focus(w,Vector3.right);
                show = EditorGUILayout.Toggle("诊断叠加", show);
                if (show)
                {
                    wire = EditorGUILayout.Toggle("网格线", wire);
                    axes = EditorGUILayout.Toggle("骨骼轴", axes);
                    colliders = EditorGUILayout.Toggle("碰撞包围盒", colliders);
                    flat = EditorGUILayout.Toggle("中性材质", flat);
                }
                if (GUI.changed) SceneView.RepaintAll();
            }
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
            if (!twist) return;
            var skin=left?twist.leftForearmSkin:twist.rightForearmSkin;
            if(!skin || !skin.enabled)return;
            var body=rig.GetComponent<FullBodyPoseController>();
            if (!body) return;
            var w=left?body.leftWrist:body.rightWrist;
            if (!w) return;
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
                skin.BakeMesh(mesh,false);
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
