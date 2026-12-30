using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.XR.Management;
using UnityEngine.XR.Management;
using UnityEditor.SceneManagement;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using Neuralife.R6;
using Neuralife.Rehab;
using Neuralife.Integration;

public static class UnifiedBuild
{
    public static string Revision(){
        var info=new System.Diagnostics.ProcessStartInfo("git","rev-parse HEAD"){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,
            WorkingDirectory=Directory.GetParent(Application.dataPath).FullName};
        try{using(var p=System.Diagnostics.Process.Start(info)){
            string rev=p.StandardOutput.ReadToEnd().Trim();
            if(p.WaitForExit(4000)&&p.ExitCode==0&&rev.Length==40)return rev;
        }}catch(Exception e){Debug.LogWarning(e.Message);}
        // A clean validation copy has no .git. The build runner may supply
        // the previously verified source revision, never a fabricated label.
        var source=Environment.GetEnvironmentVariable("NEURALIFE_SOURCE_REVISION");
        if(source!=null && source.Length==40 && source.All(Uri.IsHexDigit)) return source;
        return "Git SHA unavailable";
    }
    public static string Branch(){
        var info=new System.Diagnostics.ProcessStartInfo("git","branch --show-current"){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,
            WorkingDirectory=Directory.GetParent(Application.dataPath).FullName};
        try{using(var p=System.Diagnostics.Process.Start(info)){
            var name=p.StandardOutput.ReadToEnd().Trim();
            if(p.WaitForExit(4000)&&p.ExitCode==0&&name.Length>0)return name;
        }}catch(Exception e){Debug.LogWarning(e.Message);}
        return "branch unavailable";
    }
    public static void Windows(){
        Neuralife.R6.Editor.ProjectDashboard.ValidateEntries();
        string output=Environment.GetEnvironmentVariable("NEURALIFE_UNIFIED_EXE");
        if(!Application.isBatchMode || string.IsNullOrEmpty(output)||!Path.IsPathRooted(output)||File.Exists(output))
            throw new InvalidOperationException("Provide a new absolute NEURALIFE_UNIFIED_EXE in batch mode");
        // Only PourMilk reads an external input. Never copy an entire trial directory.
        const string fixture="PourMilk.ndjson.gz";
        string source=Path.Combine(Directory.GetParent(Application.dataPath).FullName,"Trajectories",fixture);
        string folder=Path.Combine(Path.GetDirectoryName(output),"Trajectories");
        if(!File.Exists(source)||File.Exists(Path.Combine(folder,fixture)))
            throw new IOException("Missing input or occupied output for "+fixture);
        var signal=Path.Combine(Path.GetDirectoryName(output),"Signal");
        var workers=Directory.GetFiles("Tools/EEGStudio/runtime","*.py");
        if(!workers.Any(p=>Path.GetFileName(p)=="worker.py") || Directory.Exists(signal))
            throw new IOException("Studio source missing or Signal output already exists");
        var sha=Revision();
        var branch=Branch();
        var tmp=AssetDatabase.GenerateUniqueAssetPath("Assets/UnifiedBuildScenes");
        AssetDatabase.CreateFolder("Assets",Path.GetFileName(tmp));
        var list=new List<string>();
        void Generate(string name,Action<GameObject> build){
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var root=new GameObject(name);
            build(root);
            string path=tmp+"/"+name+".unity";
            if(!EditorSceneManager.SaveScene(scene,path))throw new IOException(path);
            list.Add(path);
        }
        void CameraForGui(){
            var camera=new GameObject("Interface").AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.035f,.085f,.135f);
            camera.cullingMask=0;camera.gameObject.AddComponent<AudioListener>();
        }
        // This build is for a flat desktop. Keep the original VR providers in
        // the project but omit their native startup probes from this player.
        var xr=XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
        var manager=xr?xr.Manager:null;
        var providers=manager?manager.activeLoaders.ToList():null;
        string originalVersion=PlayerSettings.bundleVersion;
        try{
            if(sha.Length==40)PlayerSettings.bundleVersion="1.0+"+sha;
            if(manager && !manager.TrySetLoaders(new List<XRLoader>()))
                throw new InvalidOperationException("Cannot isolate the desktop XR loader list");
            Generate("Neuralife",root=>{CameraForGui();var desk=root.AddComponent<UnifiedDesk>();desk.revision=sha;desk.branch=branch;});
            list.AddRange(UnifiedDesk.Paths);
            for(int i=0;i<6;i++)Generate("R6_"+i,root=>Neuralife.R6.Editor.OpenLab.AddLab(root,i));
            for(int i=1;i<=12;i++)Generate("R5_"+i,root=>{CameraForGui();root.AddComponent<RehabView>().module="M"+i.ToString("00");});
            Generate(UnifiedDesk.Classic,root=>UnifiedDesk.SetupGame(root,false));
            Generate(UnifiedDesk.Breakfast,root=>UnifiedDesk.SetupGame(root,true));
            if(list.Select(p=>Path.GetFileNameWithoutExtension(p)).Distinct().Count()!=list.Count)
                throw new InvalidDataException("Duplicate scene name");
            if(list.Any(path=>!File.Exists(path)))throw new IOException("Missing launch scene");
            var report=BuildPipeline.BuildPlayer(list.ToArray(),output,BuildTarget.StandaloneWindows64,BuildOptions.None);
            if(report.summary.result!=BuildResult.Succeeded)throw new Exception(report.summary.result.ToString());
            Directory.CreateDirectory(folder);
            File.Copy(source,Path.Combine(folder,fixture),false);
            Directory.CreateDirectory(signal);
            foreach(var script in workers) File.Copy(script,Path.Combine(signal,Path.GetFileName(script)),false);
            Debug.Log("[UnifiedBuild] "+sha+" "+list.Count+" scenes "+report.summary.totalSize+" bytes");
        }finally{
            PlayerSettings.bundleVersion=originalVersion;
            if(manager && !manager.TrySetLoaders(providers))Debug.LogError("Cannot restore desktop XR loaders");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            AssetDatabase.DeleteAsset(tmp);
        }
    }

    public static void CheckScenes(){
        if(!Application.isBatchMode)throw new InvalidOperationException("Batch only");
        Neuralife.R6.Editor.ProjectDashboard.ValidateEntries();
        Neuralife.R6.Editor.MenuLayoutCheck.Run();
        int failures=0;
        foreach(var path in AssetDatabase.FindAssets("t:Scene t:Prefab",new[]{"Assets"}).Select(AssetDatabase.GUIDToAssetPath)
            .Where(p=>p.EndsWith(".unity")||p.EndsWith(".prefab"))){
            var roots=path.EndsWith(".unity")?EditorSceneManager.OpenScene(path).GetRootGameObjects():
                new[]{AssetDatabase.LoadAssetAtPath<GameObject>(path)};
            int count=0;
            foreach(var go in roots){
                if(!go){failures++;continue;}
                foreach(var c in go.GetComponentsInChildren<Component>(true)){
                    if(!c){Debug.LogError("Missing script: "+path);failures++;continue;}
                    count++;
                    using(var so=new SerializedObject(c)){
                        var it=so.GetIterator();
                        while(it.Next(it.propertyType!=SerializedPropertyType.ManagedReference)){
                            if(it.propertyType==SerializedPropertyType.ObjectReference &&
                                it.objectReferenceInstanceIDValue!=0 && !it.objectReferenceValue){
                                Debug.LogError("Broken reference: "+path+" "+c.name+" "+it.propertyPath);failures++;
                            }
                        }
                    }
                }
            }
            Debug.Log("[ReferenceAudit] "+path+" "+count);
        }
        if(failures>0)throw new InvalidDataException("Missing "+failures);
    }
}
