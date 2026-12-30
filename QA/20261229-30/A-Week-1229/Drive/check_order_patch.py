"""Produce an optional patch and verify temporary source copies. No git or Unity commands."""
import csv
import difflib
import hashlib
import os
from pathlib import Path
import subprocess
import tempfile
from run_order_probe import HERE,DLL,CSC,build,command


ROOT=HERE.parent.parent/"A-Sim-1229"
RUNTIME=Path("Assets/GooseCove/Breakfast/Runtime")
TESTS=Path("Assets/Neuralife/Wheelchair/Tests/Editor")
TEST_NAME="BreakfastAwaitingClearTests.cs"
NUNIT=ROOT/"Library/PackageCache/com.unity.ext.nunit@1.0.6/net35/unity-custom/nunit.framework.dll"
HASHES={
    "Order":"6155086636fcff87fb59e8a57e163905f76bdaf23a4b730cf215050936159600",
    "Facts":"2eda1d114b9d808f52e564760a73369dbe03ac1f5ab0ca539927f759058d003f",
    "Dock":"99276b9e3fc1c121cd329f87b796f750e14b69cd2d1b3e99635eafe6d48481ac"
}
META="""fileFormatVersion: 2
guid: 220e8d1e00b849ccbd843f597f0c54b5
MonoImporter:
  externalObjects: {}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {instanceID: 0}
  userData:
  assetBundleName:
  assetBundleVariant:
"""
RUNNER="""
using System;
using GooseCove.Breakfast;
using Neuralife.Wheelchair.Tests;

class EditProbe
{
    public static int Main(string[] args)
    {
        int fail=0;
        Console.WriteLine("target,scenario,check,reason");
        void Call(string name,Action run)
        {
            try {run();Console.WriteLine(args[0]+","+name+",PASS,");}
            catch(Exception e)
            {
                fail++;
                Console.WriteLine(args[0]+","+name+",FAIL,"+e.GetType().Name+" "+e.Message.Trim()
                    .Replace(',',' ').Replace((char)13,' ').Replace((char)10,' '));
            }
        }
        var old=new BreakfastPermissionTests();
        var add=new BreakfastAwaitingClearTests();
        Call("existing_blocked",()=>old.SimulatedPermitCannotUnlockLinkedOrders(2,Layout.Blocked));
        Call("existing_side",()=>old.SimulatedPermitCannotUnlockLinkedOrders(3,Layout.Side));
        Call("existing_supported",()=>old.TimeoutRequiresFreshEmptyHand(false));
        Call("existing_empty",()=>old.TimeoutRequiresFreshEmptyHand(true));
        Call("new_begin_5",()=>add.NoNewTicketUntilFreshUnsupportedOpen(5));
        Call("new_begin_3",()=>add.NoNewTicketUntilFreshUnsupportedOpen(3));
        Call("new_push",add.BoxCannotMoveWhileExternalHandStillOccupied);
        Call("new_hold_id",add.RejectedExternalStartDoesNotConsumeHoldIdOrReplaceHolder);
        Call("new_mouse",()=>add.NewPointerPressAfterTimeoutDoesNotNeedExternalOpen(Source.Mouse));
        Call("new_synthetic",()=>add.NewPointerPressAfterTimeoutDoesNotNeedExternalOpen(Source.Synthetic));
        return fail==0?0:2;
    }
}
"""


def diff(file,before,after):
    path=file.as_posix()
    return (f"diff --git a/{path} b/{path}\n"+("new file mode 100644\n" if not before else "")+
            "".join(difflib.unified_diff(before.splitlines(True),after.splitlines(True),
                                         fromfile="a/"+path if before else "/dev/null",tofile="b/"+path)))


def replace_once(src,a,b):
    if src.count(a)!=1:raise RuntimeError("unexpected baseline")
    return src.replace(a,b)


def save(name,rows):
    with (HERE/name).open("w",encoding="utf-8-sig",newline="") as dst:
        w=csv.DictWriter(dst,fieldnames=list(rows[0]))
        w.writeheader()
        w.writerows(rows)


def checked_copy(path,folder,expected):
    raw=path.read_bytes()
    if hashlib.sha256(raw).hexdigest()!=expected:raise RuntimeError("unexpected "+path.name)
    out=folder/path.name
    out.write_bytes(raw)
    return "-r:"+str(out)


def edit_tests(folder,target,files):
    # Unity's net35 NUnit references CallContext, available on Framework only.
    fx=Path(os.environ["SystemRoot"])/"Microsoft.NET/Framework64/v4.0.30319"
    exe=folder/(target+".exe")
    refs=["-r:"+str(fx/n) for n in ("mscorlib.dll","System.dll","System.Core.dll","netstandard.dll")]
    result=command([CSC,"-nologo","-nostdlib+","-target:exe","-out:"+str(exe),*refs,*files],folder)
    if result.returncode:raise RuntimeError(result.stdout+result.stderr)
    result=subprocess.run([exe,target],cwd=folder,capture_output=True,encoding="utf8",errors="replace",
                          creationflags=subprocess.CREATE_NO_WINDOW)
    rows=list(csv.DictReader(result.stdout.splitlines()))
    if len(rows)!=10 or result.returncode not in (0,2):raise RuntimeError(result.stdout+result.stderr)
    print(target,len(rows),"checks",[(r["scenario"],r["reason"]) for r in rows if r["check"]!="PASS"])
    return rows


def run():
    snippets=[]
    with tempfile.TemporaryDirectory(prefix="a3-order-copy-",dir=HERE) as folder:
        folder=Path(folder)
        original=[]
        guarded=[]
        for kind,h in HASHES.items():
            path=RUNTIME/("Breakfast"+kind+".cs")
            src=(ROOT/path).read_text(encoding="utf8")
            if hashlib.sha256(src.encode()).hexdigest()!=h:raise RuntimeError("unexpected A3 "+kind)
            original.append(ROOT/path)
            if kind=="Order":
                fixed=replace_once(src,"                if (s.motion == Motion.Push) return Push(s, now);",
                    "                if (AwaitingClear) return false;\n                if (s.motion == Motion.Push) return Push(s, now);")
            elif kind=="Facts":
                fixed=replace_once(src,"if (game.Busy || string.IsNullOrWhiteSpace(f.holdId)",
                                        "if (game.Busy || game.AwaitingClear || string.IsNullOrWhiteSpace(f.holdId)")
            else:fixed=src
            if fixed!=src:snippets.append(diff(path,src,fixed))
            dst=folder/path.name
            dst.write_bytes(fixed.encode())
            guarded.append(dst)
        for file,content in [(TEST_NAME,(HERE/TEST_NAME).read_text(encoding="utf8")),(TEST_NAME+".meta",META)]:
            if (ROOT/TESTS/file).exists():raise RuntimeError("test name in use")
            snippets.append(diff(TESTS/file,"",content))
            (folder/file).write_bytes(content.encode())
        binary=checked_copy(DLL,folder,"96673f5573b42ddb8088e6900daf209179b9c70168b2d8cd087b939663efdaf7")
        nunit=checked_copy(NUNIT,folder,"e388e140954de12970384331d1730e95b4613ef53c3326b6f8fa0fffdbc9314f")
        edit=folder/"EditProbe.cs"
        edit.write_text(RUNNER,encoding="utf8")
        test=[ROOT/TESTS/"BreakfastPermissionTests.cs",folder/TEST_NAME,nunit]
        base=build(folder,"A3",[binary])
        source=build(folder,"A3src",original)
        patched=build(folder,"A3patch",guarded)
        for a,b in zip(base,source):
            if {**a,"target":"A3src"}!=b:raise RuntimeError("A3 source differs from shipped order behavior")
        save("order-patch-42.csv",base+source+patched)
        before=edit_tests(folder,"A3oldTests",[*original,edit,*test])
        after=edit_tests(folder,"A3newTests",[*guarded,edit,*test])
        save("order-patch-edit.csv",before+after)
        if {r["scenario"] for r in base if r["check"]=="FAIL"}!={"direct_regrasp","facts_regrasp"}:
            raise RuntimeError("missing known baseline regression")
        if {r["scenario"] for r in before if r["check"]=="FAIL"}!={"new_begin_5","new_begin_3","new_push","new_hold_id"}:
            raise RuntimeError("unexpected EditMode baseline")
        if any(r["check"]!="PASS" for r in patched+after):raise RuntimeError("candidate failed")
    (HERE/"A3-AwaitingClear.patch").write_bytes("".join(snippets).encode())
    print("Optional patch only. Existing 4 tests unchanged. No worktree writes.")


if __name__=="__main__":
    run()
