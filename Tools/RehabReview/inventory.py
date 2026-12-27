"""Describe the Git revision, including scenes outside the sparse checkout. No player is assumed."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys

SCHEMAS = {"GripReview": ["tracked-training/1", "grip-transfer/1"],
           "RehabReview": ["locked-plan/1", "rehab-checks/1"],
           "GooseCove": ["goose-cup-comparison/1"],
           "BiomechanicsLab": ["arm7/1","engineering-study/1"],
           "MotorReview": ["motor-eval/1"]}


def git(root, *args):
    return subprocess.check_output(["git", "-C", str(root), *args], text=True, encoding="utf-8").strip()


def inventory(root):
    commit = git(root, "rev-parse", "HEAD")
    paths = git(root, "ls-tree", "--name-only", "-r", commit).splitlines()
    def contents(path):
        return git(root, "show", commit+":"+path) if path in paths else None
    version = contents("ProjectSettings/ProjectVersion.txt")
    manifest = contents("Packages/manifest.json")
    deps = json.loads(manifest)["dependencies"] if manifest else {}
    # Do not reproduce URL credentials or absolute local dependency paths.
    return dict(commit=commit, dirty=bool(git(root,"status","--porcelain")),
                unity=version.splitlines()[0].partition(":")[2].strip() if version else None,
                packageVersions={k:v if all(c.isalnum() or c in ".-+" for c in v)
                                 else "external" for k,v in deps.items()},
                scenes=[p for p in paths if p.endswith(".unity")],
                schemas={k:v for k,v in SCHEMAS.items() if any(p.startswith("Tools/"+k+"/") for p in paths)},
                entryPoints=[p for p in paths if p.startswith("Tools/") and
                             (p.endswith(("/run_checks.py","/regression.py","/run_csharp.py","/check-core.sh",
                                          "/check-workshop.sh")) or Path(p).name.startswith("test_") and p.endswith(".py"))],
                python=sys.version.split()[0], commands={k:bool(shutil.which(k)) for k in
                ("node","dotnet","g++","bash","Unity")}, playerBuild=None, headsetVersion=None)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("roots",nargs="+",type=Path)
    args=parser.parse_args()
    print(json.dumps([inventory(p) for p in args.roots],ensure_ascii=False,indent=2))
