"""Compile the Eye 01 and R5 runtime dependency chain outside Unity.

Requires Linux, Python 3.12+, curl, tar and Unity 2022.3.62f3c1 with Linux
Standalone support. Uses the project's locked source packages and the editor's
own compiler, SDK and Burst sources. No Editor startup, binary stubs, project
imports, native XR plugins or testing on a device. Supply a clean scratch dir.
"""

import argparse
import hashlib
import json
import os
import subprocess
import tarfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path as P

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("project", type=P, help="repository root")
parser.add_argument("unity", type=P, help="folder containing Editor/Data")
parser.add_argument("scratch", type=P, help="external build and package cache")
args = parser.parse_args()
repo = args.project.resolve()
data = args.unity.resolve() / "Editor/Data"
output_dir = args.scratch.resolve()
if output_dir.is_relative_to(repo) or output_dir.is_relative_to(data):
    parser.error("scratch must be outside the project and SDK")
output_dir.mkdir(parents=True, exist_ok=True)
os.chdir(output_dir)
lock = json.loads((repo / "Packages/packages-lock.json").read_text())["dependencies"]
r5 = repo / "Assets/VirtualHand/Experiments/R5Rehab12"
packages = [
    "com.unity.inputsystem",
    "com.unity.xr.openxr",
    "com.unity.xr.management",
    "com.unity.xr.hands",
    "com.unity.xr.core-utils",
    "com.unity.xr.legacyinputhelpers",
    "com.unity.mathematics",
]


def download(name):
    pkg = lock[name]
    version = pkg["version"]
    cache = P(name)
    cache.mkdir(exist_ok=True)
    if (cache / "package/package.json").is_file():
        return
    if pkg["url"] != "https://packages.unity.cn":
        raise ValueError("Unexpected registry for " + name)
    curl = ["curl", "-fsSL", "--retry", "1", "--max-time", "90", "--proto", "=https"]
    meta = json.loads(subprocess.check_output(curl + [pkg["url"] + "/" + name]))
    dist = meta["versions"][version]["dist"]
    if not dist["tarball"].startswith("https://download-packages.unity.cn/" + name + "/"):
        raise ValueError("Unexpected package location for " + name)
    archive = cache / "package.tgz"
    subprocess.run(curl + ["-o", archive, dist["tarball"]], check=True)
    if hashlib.sha1(archive.read_bytes()).hexdigest() != dist["shasum"]:
        raise ValueError("UPM checksum mismatch for " + name)
    with tarfile.open(archive) as src:
        src.extractall(cache, filter="data")


with ThreadPoolExecutor(max_workers=4) as pool:
    list(pool.map(download, packages))
burst = P("com.unity.burst")
burst.mkdir(exist_ok=True)
if not (burst / "package/Unity.Burst.Unsafe.dll").is_file():
    archive = data / "Resources/PackageManager/Editor/com.unity.burst-1.8.21.tgz"
    subprocess.run(
        [
            "tar",
            "-xzf",
            archive,
            "-C",
            burst,
            "package/package.json",
            "package/Runtime",
            "package/Unity.Burst.Unsafe.dll",
        ],
        check=True,
    )

refs = [
    *data.glob("NetStandard/ref/2.1.0/*.dll"),
    *data.glob("NetStandard/compat/2.1.0/shims/*/*.dll"),
    *data.glob(
        "PlaybackEngines/LinuxStandaloneSupport/Variations/linux64_player_nondevelopment_mono/Data/Managed/Unity*.dll"
    ),
]
defines = [
    "ENABLE_INPUT_SYSTEM",
    "ENABLE_LEGACY_INPUT_MANAGER",
    "ENABLE_VR",
    "ENABLE_XR",
    "UNITY_STANDALONE",
    "UNITY_STANDALONE_LINUX",
    "UNITY_64",
    "UNITY_2022_3",
    "UNITY_2022_3_62",
    "NET_STANDARD_2_1",
    "ENABLE_MONO",
]
defines += [
    f"UNITY_{y}_{m}_OR_NEWER" for y in range(2017, 2023) for m in range(1, 5 if y <= 2019 else 4)
]


def pkg(name, path="Runtime"):
    top = P("com.unity." + name) / "package"
    meta = json.loads((top / "package.json").read_text())
    if meta["name"] != top.parent.name or meta["version"] != lock[meta["name"]]["version"]:
        raise ValueError("Unexpected package in " + str(top))
    return top / path


def build(top, name, deps="", extra="", skip=()):
    src = sorted(f for f in top.rglob("*.cs") if not any(d in f.relative_to(top).parts for d in skip))
    if not src or not refs:
        raise ValueError("Missing source or SDK references: " + name)
    output = P(name + ".dll")
    args = [
        "-nologo",
        "-nostdlib+",
        "-unsafe+",
        "-target:library",
        "-langversion:9",
        "-out:" + str(output),
        "-define:" + ",".join(defines + extra.split()),
    ]
    args += ['-r:"' + str(f) + '"' for f in refs] + ["-r:" + s + ".dll" for s in deps.split()]
    args += ['"' + str(x) + '"' for x in src]
    rsp = P(name + ".rsp")
    rsp.write_text("\n".join(args) + "\n")
    print(name, len(src), flush=True)
    subprocess.run(
        [data / "NetCoreRuntime/dotnet", data / "DotNetSdkRoslyn/csc.dll", "-noconfig", "@" + str(rsp)],
        check=True,
    )


build(
    data / "Resources/PackageManager/BuiltInPackages/com.unity.ugui/Runtime",
    "UnityEngine.UI",
    extra="PACKAGE_PHYSICS PACKAGE_ANIMATION PACKAGE_UITOOLKIT PACKAGE_INPUTSYSTEM",
)
build(
    pkg("inputsystem", "InputSystem"),
    "Unity.InputSystem",
    "UnityEngine.UI",
    "UNITY_INPUT_SYSTEM_ENABLE_VR UNITY_INPUT_SYSTEM_ENABLE_XR UNITY_INPUT_SYSTEM_ENABLE_PHYSICS UNITY_INPUT_SYSTEM_ENABLE_UI HAS_SET_LOCAL_POSITION_AND_ROTATION",
    skip=["InputForUI"],
)
build(pkg("xr.management"), "Unity.XR.Management")
build(pkg("xr.legacyinputhelpers", "Runtime/TrackedPoseDriver"), "UnityEngine.SpatialTracking")
build(
    pkg("xr.core-utils"),
    "Unity.XR.CoreUtils",
    "Unity.InputSystem UnityEngine.SpatialTracking UnityEngine.UI",
    "INCLUDE_PHYSICS_MODULE INCLUDE_UGUI INCLUDE_INPUT_SYSTEM INCLUDE_LEGACY_INPUT_HELPERS HAS_SET_LOCAL_POSITION_AND_ROTATION HAS_GET_POSITION_AND_ROTATION",
)
build(
    pkg("xr.openxr"),
    "Unity.XR.OpenXR",
    "Unity.InputSystem Unity.XR.Management",
    "INPUT_SYSTEM_POSE_VALID INPUT_SYSTEM_BINDING_VALIDATOR",
)
build(pkg("mathematics", "Unity.Mathematics"), "Unity.Mathematics")
unsafe = P("com.unity.burst/package/Unity.Burst.Unsafe.dll")
build(pkg("burst"), "Unity.Burst", str(unsafe.with_suffix("")))
build(
    pkg("xr.hands"),
    "Unity.XR.Hands",
    "Unity.Burst Unity.InputSystem Unity.XR.CoreUtils Unity.XR.Management Unity.XR.OpenXR Unity.Mathematics",
    "BURST_PRESENT UNITY_OPENXR_PACKAGE UNITY_OPENXR_PACKAGE_1_2 UNITY_OPENXR_PACKAGE_1_6",
)
build(repo / "Assets/NeuralifeGazeInput", "Neuralife.GazeInput", "Unity.InputSystem Unity.XR.OpenXR")
build(
    repo / "Assets/NeuralifeEyeTracking/Runtime",
    "Neuralife.EyeTracking",
    "Unity.XR.OpenXR Unity.XR.Management Unity.XR.Hands Unity.InputSystem UnityEngine.UI Neuralife.GazeInput",
)
build(r5, "Neuralife.Rehab", skip=["Eye", "Editor", "Tests"])
build(r5 / "Eye", "Neuralife.Rehab.Eye", "Neuralife.Rehab Neuralife.EyeTracking")
