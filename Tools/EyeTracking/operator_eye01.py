"""Explicit local operator interface. Preview only unless --send and --confirm."""
import argparse
import re
import subprocess
import tempfile
from pathlib import Path

ACTIONS = "system calibrate diagnose next left right up down zero done retry raw start stop".split()

def make_command(a):
    if a.action not in ACTIONS:
        raise ValueError("action")
    if a.action != "start":
        return "CONFIRM " + a.action
    if not re.fullmatch(r"P[0-9]{3,6}", a.participant or "") or a.seed is None:
        raise ValueError("provide --participant Pnnn and independent --seed")
    if not 0 <= a.seed <= 2147483647 or not 0 <= a.mask <= 31:
        raise ValueError("seed or mask out of range")
    if a.arm == "AD" and not a.order:
        raise ValueError("allocate --order AD or DA before the session")
    return "CONFIRM start {} {} {} {} {} {}".format(
        a.participant, a.arm, a.order or "AD", a.seed, "show" if a.show else "blind", a.mask)

def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("action", choices=ACTIONS)
    ap.add_argument("--participant")
    ap.add_argument("--seed", type=int)
    ap.add_argument("--order", choices=["AD", "DA"])
    ap.add_argument("--arm", choices=list("ABCDX")+["AD"], default="AD")
    ap.add_argument("--mask", type=int, default=31)
    ap.add_argument("--adb", default="adb")
    ap.add_argument("--serial")
    for flag in ["hands", "send", "confirm", "show"]:
        ap.add_argument("--"+flag, action="store_true")
    a = ap.parse_args(argv)
    command = make_command(a)
    package = "com.neuralife.eyetrackinglab.study01" + (".hands" if a.hands else "")
    print(package, command)
    if not a.send:
        return
    if not a.confirm or not a.serial:
        ap.error("--send requires --confirm and --serial")
    def adb(*args):
        return subprocess.check_output([a.adb, "-s", a.serial, *args], text=True, errors="replace")
    status = adb("shell", "dumpsys", "activity", "activities")
    if not any(("ResumedActivity" in line or "topResumedActivity" in line)
               and package+"/" in line for line in status.splitlines()):
        raise RuntimeError("Open the selected lab and verify foreground activity first")
    path = "/sdcard/Android/data/"+package+"/files/eye01.cmd"
    with tempfile.TemporaryDirectory() as root:
        local = Path(root)/"eye01.cmd"
        local.write_bytes(command.encode("ascii"))
        adb("shell", "test", "!", "-e", path)
        adb("push", str(local), path+".part")
        adb("shell", "touch", path+".part")
        adb("shell", "mv", path+".part", path)
    print("Queued only. Verify the lab screen or log before proceeding.")

if __name__ == "__main__":
    main()
