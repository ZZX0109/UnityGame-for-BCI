"""Offline suite. Requires .NET 8, Python 3.9+, git and the reviewed base commit."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from kitchen import run as kitchen
from report import audit, require

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]


def check_failed_trial(folder):
    """Preserve a legitimate failed attempt, reject success after an interruption."""
    path = folder/"events.jsonl"
    original = path.read_text()
    events = list(map(json.loads,original.splitlines()))
    detachment = next(row for row in events if row["event"] == "unclamp")
    end = next(row for row in events if row["event"] == "release")
    placed = events.pop()
    require(placed["event"] == "placed", "unexpected fixture order")
    lost = dict(detachment,event="lost",reason="joint_lost",valid=False)

    def verify(data, reject=False):
        path.write_text("\n".join(map(json.dumps,data)))
        try:
            outcome = audit(folder)
        except ValueError:
            if reject:
                return
            raise
        require(not reject, "reported plate success after grip interruption")
        require(not outcome["placed"] and outcome["active_clamp"] == 0 and
                outcome["rejected"] == [(lost["step"], "joint_lost")], "lost failure evidence")

    try:
        interrupted = [lost if row is detachment else row for row in events]
        verify([dict(row,event="slip") if row is end else row for row in interrupted])
        verify(interrupted+[placed], reject=True)
        release = dict(detachment,event="tool_release",handle_owner=0,object_id=0,
                       reason="release",seq=placed["seq"])
        verify(events+[release,dict(placed,seq=placed["seq"]+1)], reject=True)
    finally:
        path.write_text(original)


def check_handoffs(root):
    """Use the C# emitter, including its same-step release/grab order."""
    outcomes = set()
    rejected = 0
    for folder in root.iterdir():
        summary = audit(folder)
        path = folder/"events.jsonl"
        original = path.read_text()
        rows = list(map(json.loads, original.splitlines()))
        release = next(i for i, row in enumerate(rows) if row["event"] == "release")
        giver, recipient = rows[release], rows[release+1]
        require(giver["side"] != recipient["side"] and recipient["event"] == "grab", "bad exchange fixture")
        require(summary["handoffs"] == 1, "missing handoff")
        success = bool(summary["placed"])
        outcomes.add((giver["side"],success))
        if not success:
            continue
        require(rows[-1]["side"] == recipient["side"], "settlement lost receiver identity")
        for index, key, bad in [
            (release, "side", recipient["side"]), (release,"handoff_to",0),
            (release+1,"owner",0), (release+1,"side",giver["side"]),
            (release+1,"event","lift"), (-1,"side",giver["side"]), (-1,"transported",False)
        ]:
            damaged = [dict(row) for row in rows]
            damaged[index][key] = bad
            path.write_text("\n".join(map(json.dumps,damaged)))
            try:
                audit(folder)
            except ValueError:
                rejected += 1
            else:
                raise AssertionError(f"accepted bad exchange {index} {key}")
            finally:
                path.write_text(original)
    require(len(outcomes)==4 and rejected==14,"incomplete exchange coverage")
    print("PASS 4 handoff trials, 14 corrupt exchanges rejected")


def main():
    subprocess.run([sys.executable, str(HERE/"baseline.py")], cwd=ROOT, check=True)
    revision = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    with tempfile.TemporaryDirectory() as temp:
        subprocess.run(["dotnet","run","--project",str(HERE/"Check.csproj"),"--",temp,revision],
                       cwd=ROOT, check=True)
        check_handoffs(Path(temp)/"exchange")
        reports = {r["condition"]:r for r in (audit(path.parent) for path in Path(temp).glob("*/events.jsonl"))}
        require(set(reports)=={"Off","Fake","Visual","Unsupported"}, "missing comparison")
        for condition, report in reports.items():
            require(report["placed"]==[310] and report["build"]==revision, "unexpected result")
            print(condition, report["events"])
        fake = Path(temp)/reports["Fake"]["trial_id"]
        cases = [
            ("placed","seq",1), ("placed","t_us",0), ("placed","trial_id","mix"),
            ("simulated","source_seq",-1), ("simulated","measurement",2),
            ("simulated","event","driver_ack"), ("simulated","amplitude",2),
            ("simulated","amplitude",.15), ("simulated","valid",False),
            ("request","valid",False), ("request","amplitude",True),
            ("clamp","side","left"), ("clamp","valid",False),
            ("unclamp","tool_id",302), ("unclamp","handle_owner",1),
            ("unclamp","event","lost"), ("unclamp","clamp_owner",310),
            ("placed","valid",False), ("placed","tool_id",302),
        ]
        accepted = []
        for event, key, new in cases:
            path = fake/("feedback.jsonl" if event in {"request","simulated"} else "events.jsonl")
            original = path.read_text()
            data = list(map(json.loads,original.splitlines()))
            next(row for row in data if row["event"] == event)[key] = new
            path.write_text("\n".join(map(json.dumps,data)))
            try:
                audit(fake)
            except ValueError:
                pass
            else:
                accepted.append((event,key,new))
            finally:
                path.write_text(original)
        require(not accepted, f"accepted corrupt evidence {accepted}")
        check_failed_trial(Path(temp)/reports["Off"]["trial_id"])
        print(f"PASS 4 condition comparisons, 1 loss variant retained, {len(cases)+2} corrupted streams rejected")
    kitchen()
    print("PASS offline checks (no Unity, hardware or physical outcomes)")


if __name__ == "__main__":
    main()
