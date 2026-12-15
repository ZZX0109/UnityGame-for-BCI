"""Generate a temporary, editor-only comparison from this repository's audited baseline."""
from pathlib import Path
import subprocess,hashlib
root=Path(__file__).resolve().parents[1]
out=root/"Assets/VirtualHand/Tests/Editor/HoiLegacyPair.cs"
sha="7688ae4c174e02226b0164ddc3138bb672f4a407"
source="Assets/VirtualHand/Experiments/PhysicalGrasp/BilateralTaskSuite.cs"
old=subprocess.check_output(["git","show",sha+":"+source],cwd=root).decode("utf-8-sig")
assert old.count("namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp")==1
old=old.replace("namespace Neuralife.VirtualHand.Experiments.PhysicalGrasp","namespace Neuralife.VirtualHand.Tests.Baseline")
tests="""
namespace Neuralife.VirtualHand.Tests
{
    using NUnit.Framework;
    using Now=Neuralife.VirtualHand.Experiments.PhysicalGrasp;
    using Before=Neuralife.VirtualHand.Tests.Baseline;

    // Fixed external prop frames isolate scoring only. This harness never runs in a player.
    public class HoiLegacyPair
    {
        [TestCase("CapPen",false)]
        [TestCase("CapPen",true)]
        [TestCase("UnscrewLid",false)]
        [TestCase("UnscrewLid",true)]
        [TestCase("CutPotato",false)]
        [TestCase("CutPotato",true)]
        [TestCase("CarryTray",false)]
        public void SameFixedFramesAfterReset(string task,bool positive)
        {
            var a=new Before.BilateralTaskSuite(()=>Vector3.zero,()=>new Vector3(1,.05f,.8f),_=>{}) {SimDeltaTime=.02f};
            var b=new Now.BilateralTaskSuite(()=>Vector3.zero,()=>new Vector3(1,.05f,.8f),_=>{}) {SimDeltaTime=.02f};
            a.BuildAll();
            b.BuildAll();
            try
            {
                var first=-1;
                for(int trial=0;trial<2;trial++)
                {
                    a.SelectTask((Before.BilateralTaskId)System.Enum.Parse(typeof(Before.BilateralTaskId),task));
                    b.SelectTask((Now.BilateralTaskId)System.Enum.Parse(typeof(Now.BilateralTaskId),task));
                    int start=-1,legacyStart=-1;
                    int transitions=0;
                    bool prior=false;
                    var origin=Vector3.up*.10f;
                    void Frame(Before.BilateralProp x,Now.BilateralProp y,Vector3 p,Quaternion q,SeatedHandSide? h)
                    {
                        x.Root.transform.SetPositionAndRotation(p,q);
                        y.Root.transform.SetPositionAndRotation(p,q);
                        x.Held=y.Held=h.HasValue;
                        x.Holder=y.Holder=h;
                    }
                    for(int tick=0;tick<=140;tick++)
                    {
                        if(task=="CapPen")
                        {
                            var rotation=positive?Quaternion.identity:Quaternion.Euler(180,0,0);
                            Frame(a.Cap,b.Cap,origin,rotation,SeatedHandSide.Left);
                            float separation=positive?.04f-Mathf.Min(tick,33)*.002f:.04f;
                            Frame(a.Pen,b.Pen,origin+Vector3.up*(.07f+(positive?.025f:-.025f)+separation),Quaternion.identity,SeatedHandSide.Right);
                        }
                        if(task=="UnscrewLid")
                        {
                            var rotation=Quaternion.Euler(0,Mathf.Min(tick,110)*10,0);
                            Frame(a.Jar,b.Jar,origin,Quaternion.identity,SeatedHandSide.Left);
                            float rise=positive?Mathf.Clamp(tick-110,0,22)*.002f:0;
                            Frame(a.Lid,b.Lid,origin+Vector3.up*(.062f+rise),rotation,SeatedHandSide.Right);
                        }
                        if(task=="CarryTray")
                        {
                            var center=b.TrayTargetCenter-Vector3.forward*.08f;
                            a.TrayTargetCenter=b.TrayTargetCenter;
                            Frame(a.Tray,b.Tray,center+Vector3.up*.006f,Quaternion.identity,null);
                            Frame(a.CupOnTray,b.CupOnTray,center+Vector3.up*.057f,Quaternion.identity,null);
                        }
                        if(task=="CutPotato")
                        {
                            float h=positive?.06f-Mathf.Min(tick,40)*.002f:-.004f;
                            Frame(a.Board,b.Board,origin-Vector3.up*.0365f,Quaternion.identity,null);
                            Frame(a.Potato,b.Potato,origin,Quaternion.identity,null);
                            Frame(a.Knife,b.Knife,origin+Vector3.up*h,Quaternion.identity,SeatedHandSide.Right);
                        }
                        a.TickTask(); b.TickTask();
                        bool before=a.LidLiftedOff||a.CapSeated||a.TrayDelivered||a.SliceThicknessesM.Count>0;
                        bool after=b.LidLiftedOff||b.CapSeated||b.TrayDelivered||b.SliceThicknessesM.Count>0;
                        if(before && legacyStart<0) legacyStart=tick;
                        if(after && !prior) {start=tick;transitions++;}
                        prior=after;
                    }
                    Debug.Log($"HOI paired {task} positive={positive} reset={trial} firstLegacy={legacyStart} firstNow={start} transitions={transitions}");
                    Assert.AreEqual(positive?1:0,transitions);
                    if(trial==0) first=start;
                    else Assert.AreEqual(first,start);
                    if(!positive) Assert.GreaterOrEqual(legacyStart,0,"Legacy false positive not reproduced");
                }
            }
            finally { a.DestroyAll(); b.DestroyAll(); }
        }
    }
}
"""
text="#if UNITY_EDITOR\n"+old+"\n"+tests+"\n#endif\n"
if out.exists() and out.read_text(encoding='utf8')!=text:
    raise RuntimeError('Move previous generated comparison out of Assets first')
out.write_text(text,encoding="utf8",newline="\n")
Path(str(out)+'.meta').write_text('fileFormatVersion: 2\nguid: '+hashlib.md5(b"hoi-paired-qa").hexdigest()+'\n')
print(sha,hashlib.sha256(text.encode()).hexdigest())
