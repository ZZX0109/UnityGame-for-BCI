using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Neuralife.VirtualHand;
using Neuralife.VirtualHand.Experiments.PhysicalGrasp;
[InitializeOnLoad]
public static class NeuralifeSplitEntry
{
    static string Root => Directory.GetParent(Application.dataPath).FullName;
    static string FileAt(string name) => Path.Combine(Root,"Library","NeuralifeSplit."+name);
    const string Key="NeuralifeSplit.pending";
    static int ticks;
    static double next;
    static NeuralifeSplitEntry() { if(!Application.isBatchMode) EditorApplication.update+=Tick; }
    static string SceneOf(string mode) {
        var route=HandTaskShelf.Items.SingleOrDefault(x=>x.action==mode);
        if(route!=null)return route.path;
        throw new Exception("Unsupported mode");
    }
    static void Set(string stage) {SessionState.SetString(Key,stage);ticks=0;}
    static void Reply(string line) {
        File.WriteAllText(FileAt("reply"),line);
        Debug.Log("[DualView] "+line);
    }
    static void Layout(){
        var path=Path.Combine(Root,"NeuralifeSplit.wlt");
        var type=typeof(EditorWindow).Assembly.GetType("UnityEditor.WindowLayout");
        var method=type.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static)
          .Where(m=>m.Name=="LoadWindowLayout" && m.GetParameters().Length>=1 && m.GetParameters()[0].ParameterType==typeof(string) && m.GetParameters().Skip(1).All(p=>p.ParameterType==typeof(bool)))
          .OrderBy(m=>m.GetParameters().Length).First();
        object result=method.Invoke(null,method.GetParameters().Select(p=>p.ParameterType==typeof(string)?(object)path:(object)false).ToArray());
        if(result is bool && !(bool)result) throw new Exception("Cannot load layout");
    }
    static void Tick(){
        if(EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.timeSinceStartup<next)return;
        var stage=SessionState.GetString(Key,"");
        try {
            if(stage==""){
                next=EditorApplication.timeSinceStartup+.5;
                if(!File.Exists(FileAt("request")))return;
                var request=File.ReadAllText(FileAt("request")).Trim();File.Delete(FileAt("request"));
                if(EditorApplication.isPlayingOrWillChangePlaymode||Enumerable.Range(0,SceneManager.sceneCount).Any(i=>SceneManager.GetSceneAt(i).isDirty)) throw new Exception("Stop Play or save unsaved work first");
                var sc=SceneOf(request);
                if(!File.Exists(Path.Combine(Root,sc)))throw new Exception("Missing "+sc);
                Reply("Preparing "+request);
                Layout();
                Set("open:"+request);return;
            }
            var parts=stage.Split(':');var mode=parts[1];var scene=SceneOf(mode);
            if(parts[0]=="open"){
                EditorSceneManager.OpenScene(scene,OpenSceneMode.Single);
                Set("play:"+mode);EditorApplication.isPlaying=true;return;
            }
            if(!EditorApplication.isPlaying){
                if(!EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("Play did not start");
                return;
            }
            if(++ticks<10)return;
            if(SceneManager.GetActiveScene().path!=scene)throw new Exception("Scene changed");
            var lab=UnityEngine.Object.FindObjectOfType<PhysicalGraspLabDriver>();
            var menu=UnityEngine.Object.FindObjectOfType<BilateralTaskMenu>();
            var hand=UnityEngine.Object.FindObjectOfType<InHandManipulationLabDriver>();
            bool adl=Enum.TryParse<BilateralTaskId>(mode,out var task);
            bool replay=Enum.TryParse<InHandManipulationScenario>(mode,out var preset);
            var shelf=UnityEngine.Object.FindObjectOfType<HandTaskShelf>();
            if(!shelf)throw new Exception("Missing hand menu");
            if(parts[0]=="play"){
                if(!shelf.EnterLoaded(mode))throw new Exception("Task not started");
                Set("verify:"+mode);return;
            }
            if(shelf.Current!=mode)throw new Exception("Task changed");
            var sv=Resources.FindObjectsOfTypeAll<SceneView>().FirstOrDefault(v=>v.docked);
            var gv=Resources.FindObjectsOfTypeAll<EditorWindow>().FirstOrDefault(v=>v.GetType().Name=="GameView" && v.docked);
            if(!sv||!gv||sv.position.x>=gv.position.x)throw new Exception("Layout not split");
            if(adl && (!menu||!menu.GetComponent<AdlPresetPlayer>()||menu.GetComponent<AdlPresetPlayer>().Running||menu.Selected!=task||menu.FreeCup||menu.HasScored||menu.HasAnyBinding))throw new Exception("Task mismatch");
            if((adl||mode=="BlueLeft"||mode=="Manual") && (!lab||!lab.ManualMode||lab.autoRun||lab.ManualArms==null)) throw new Exception("Manual control missing");
            if(replay && (hand.autoRun||hand.SelectedScenario!=preset))throw new Exception("Preset mismatch");
            sv.drawGizmos=false;sv.in2DMode=false;sv.orthographic=false;
            if(scene==HandTaskShelf.Legs)sv.LookAtDirect(new Vector3(0,.85f,0),Quaternion.Euler(12,151,0),1.12f);else sv.LookAtDirect(new Vector3(0,.085f,.045f),Quaternion.Euler(38,-26,0),.54f);
            sv.Repaint();gv.Focus();gv.Repaint();
            Set("");
            Reply("OK "+mode+" "+scene+" scene="+sv.position+" game="+gv.position+" input="+(menu?menu.RightSource:"")+" status="+(menu?menu.Status:""));
        }catch(Exception ex){Set("");Reply("ERROR "+ex.GetBaseException());}
    }
}

