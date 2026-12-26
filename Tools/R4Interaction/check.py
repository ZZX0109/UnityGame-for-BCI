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


def main():
    subprocess.run([sys.executable, str(HERE/"baseline.py")], cwd=ROOT, check=True)
    revision = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    with tempfile.TemporaryDirectory() as temp:
        subprocess.run(["dotnet","run","--project",str(HERE/"Check.csproj"),"--",temp,revision],
                       cwd=ROOT, check=True)
        reports = {r["condition"]:r for r in (audit(path) for path in Path(temp).iterdir())}
        require(set(reports)=={"Off","Fake","Visual","Unsupported"}, "missing comparison")
        for condition, report in reports.items():
            require(report["placed"]==[310] and report["build"]==revision, "unexpected result")
            print(condition, report["events"])
        fake = Path(temp)/reports["Fake"]["trial_id"]
        for filename, key, new in [
            ("events.jsonl","seq",1), ("events.jsonl","t_us",0), ("events.jsonl","trial_id","mix"),
            ("feedback.jsonl","source_seq",-1), ("feedback.jsonl","measurement",2),
            ("feedback.jsonl","event","driver_ack"), ("feedback.jsonl","amplitude",2)
        ]:
            path = fake/filename
            original = path.read_text()
            data = list(map(json.loads,original.splitlines()))
            data[-1 if filename=="events.jsonl" else 2][key] = new
            path.write_text("\n".join(map(json.dumps,data)))
            try:
                audit(fake)
            except ValueError:
                pass
            else:
                raise AssertionError("accepted "+key)
            path.write_text(original)
        print("PASS 4 fixture trials, 7 corrupted streams rejected")
    kitchen()
    print("PASS offline checks (no Unity, hardware or physical outcomes)")


if __name__ == "__main__":
    main()
