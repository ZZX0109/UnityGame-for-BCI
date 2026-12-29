"""Build a separated, local engineering evidence index for controller / bare-hand testing."""
import argparse
import hashlib
import json
from pathlib import Path
import re
from report import report


def summarize(manifest, root):
    if manifest.get("schema") != "goose-device/1":
        raise ValueError("Unknown session manifest")
    if not re.fullmatch("[0-9a-f]{40}", manifest["build"]):
        raise ValueError("Require the actual test build commit")
    for field in ("model", "firmware"):
        if not isinstance(manifest[field], str) or not manifest[field].strip():
            raise ValueError("Missing device condition")
    if manifest["posture"] != "seated":
        raise ValueError("Cannot pool different seating conditions")
    result = []
    seen = set()
    for log in manifest["logs"]:
        path = (root / log["file"]).resolve()
        if not path.is_relative_to(root.resolve()):
            raise ValueError("Logs must stay inside the test directory")
        data = path.read_bytes()
        if hashlib.sha256(data).hexdigest() != log["sha256"]:
            raise ValueError("File digest does not match")
        lines = data.decode("utf-8-sig").splitlines()
        reasons = {}
        for line in lines:
            row = json.loads(line)
            if row["action"] in ("tracking_lost", "tracking_changed", "timeout", "support_lost", "unconfirmed_release",
                                 "outside", "not_lifted", "stale_or_owner_changed", "outside_limits",
                                 "unconfirmed_entry_or_stale", "invalid_pose"):
                reasons.setdefault(row["round"], []).append(row["action"])
        for trial in report(lines):
            if trial["round"] in seen:
                raise ValueError("Duplicate round evidence")
            seen.add(trial["round"])
            result.append(dict(**trial, sha256=log["sha256"], retry_reasons=reasons.get(trial["round"], [])))
    matrix = []
    # Older records cannot establish that the no-assistance mode was active.
    for source in ("ControllerRay", "PinchPractice", "W02"):
        for side in ("Left", "Right"):
            ids = [r["round"] for r in result if r["source"]==source and r["side"]==side and
                   r["outcome"] == "won" and r["purpose"] == "Legacy" and r["attempts"]>0]
            matrix.append(dict(source=source, side=side, rounds=ids, evidence="recorded" if ids else "missing"))
    modern = [r for r in result if r["purpose"] != "Legacy"]
    if modern:
        guid = manifest.get("buildGuid", "")
        if (not re.fullmatch("[0-9a-fA-F]{32}", guid) or not int(guid, 16) or
                any(r["build_guid"] != guid for r in modern)):
            raise ValueError("Device trials require one matching player build GUID")
    by_mode = []
    for purpose in ("Practice", "Assessment"):
        sources = ("ControllerRay", "PinchPractice", "W02") if purpose == "Practice" else ("ControllerRay", "W02")
        for source in sources:
            for side in ("Left", "Right"):
                ids = [r["round"] for r in modern if r["purpose"] == purpose and r["source"] == source
                       and r["side"] == side and r["attempts"] > 0 and r["end_reason"] in ("won", "tray_full")]
                by_mode.append(dict(purpose=purpose, source=source, side=side, rounds=ids,
                                    evidence="recorded" if ids else "missing"))
    return {"schema":"goose-trial-index/2", "conditions":{k: manifest[k] for k in
            ("build", "model", "firmware", "posture", "buildGuid") if k in manifest},
            "matrix":matrix, "by_mode":by_mode, "rounds":result, "device_acceptance":"NOT_TESTED"}


if __name__=="__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    args = parser.parse_args()
    doc = json.loads(args.manifest.read_text(encoding="utf-8-sig"))
    print(json.dumps(summarize(doc, args.manifest.parent), ensure_ascii=False, allow_nan=False, indent=2))
