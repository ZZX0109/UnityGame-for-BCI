"""Stage extra assertions only for -neuralifeSmoke. Use --apply on the intended project."""
from pathlib import Path
import argparse, difflib
parser = argparse.ArgumentParser()
parser.add_argument("project", type=Path)
parser.add_argument("--apply", action="store_true")
a = parser.parse_args()
p = a.project / "Assets/VirtualHand/Experiments/R6/Shared/UnifiedDesk.cs"
original = p.read_bytes()
data = original.decode("utf8")
nl = "\r\n" if "\r\n" in data else "\n"
data = data.replace("\r\n","\n")
old = data
def replace(x,y):
    global data
    if data.count(x) != 1:
        raise ValueError("Check revised source: " + x)
    data = data.replace(x,y)
replace('''                    if(current!=ArmIndex||!FindObjectOfType<Neuralife.G2.InspireLab>())Debug.LogError("arm page");''',
'''                    // Opening the G2 scene alone also shows a bare hand. Check
                    // that the requested EX05 constrained-arm mode has started.
                    var lab=FindObjectOfType<Neuralife.G2.InspireLab>();
                    if(current!=ArmIndex || !lab || !armRequested || Panel!=null || Camera.allCamerasCount==0 ||
                       lab.source!=Neuralife.G2.Feed.Manual || lab.setup==null ||
                       lab.setup.arena!=Neuralife.G2.Arena.Adaptive || !lab.setup.arm ||
                       !lab.setup.planSweep || lab.setup.armQ?.Length!=7 ||
                       !Array.TrueForAll(lab.setup.armQ,float.IsFinite))
                        Debug.LogError("[Dual] EX05 arm mode missing");
                    else {
                        Debug.Log("[Dual] EX05 manual, planned sweep, seven finite axes");
                        CaptureCamera(Path.Combine(output,"EX05.png"));
                    }''')
replace('''                    var id=Panel.State.session;''',
'''                    if(Panel==null || Panel.Page!=n || Panel.State.page!=n || armRequested){
                        Debug.LogError("[Dual] wrong page "+n);
                        ReturnHome();
                        yield break;
                    }
                    var id=Panel.State.session;''')
replace('''                    if(Panel.State.session==id||Panel.State.stopped)Debug.LogError("restart");''',
'''                    if(Panel.Page!=n || Panel.State.session==id || Panel.State.stopped || Panel.State.ms!=0)
                        Debug.LogError("restart");''')
replace('''                if(!room || room.profile.IsE50!=e50 || room.Authorized || room.AtTable || room.Task.Docked)''',
'''                var stations=FindObjectsOfType<BreakfastStation>(true);
                if(!room || room.profile.IsE50!=e50 || room.Authorized || room.AtTable || room.Task.Docked ||
                   stations.Length!=(e50?1:0) || (e50 && (!stations[0].isActiveAndEnabled ||
                   stations[0].gameObject!=room.gameObject || stations[0].Pending || !stations[0].HandsFree)))''')
replace('''                if(loading || SceneManager.GetActiveScene().name!=name || classic!=(name==Classic) ||''',
'''                if(loading || SceneManager.GetActiveScene().name!=name || classic!=(name==Classic) ||
                   FindObjectsOfType<BreakfastStation>(true).Length!=0 ||
                   (order && order.Game!=null && (order.Game.Count!=0 || order.Game.Busy)) ||''')
if a.apply:
    if original != p.read_bytes():
        raise RuntimeError("source changed")
    p.write_bytes(data.replace("\n",nl).encode("utf8"))
else:
    print("\n".join(difflib.unified_diff(old.splitlines(),data.splitlines(),lineterm="")))
