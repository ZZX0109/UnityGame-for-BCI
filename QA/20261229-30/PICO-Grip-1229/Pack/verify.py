"""Inspect one local APK without adb. Persist checks only in a fresh report directory."""
from __future__ import annotations
from pathlib import Path
import argparse, hashlib, json, re, subprocess, sys
from datetime import datetime
from zipfile import ZipFile

ANDROID=Path("D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Data/PlaybackEngines/AndroidPlayer")
TOOLS=ANDROID/"SDK/build-tools/34.0.0"
SCENE_ROOT="Assets/VirtualHand/Experiments/BareHandFreedom/"
PROFILES={
    "ADL5":("com.neuralife.dailyhands.adl5","Neuralife ADL 5","DailyTaskLab.unity"),
    "Training":("com.neuralife.barehandfreedomlab.training","Neuralife Tracked Tasks","BareHandContactCheck.unity")
}

def digest(path):
    h=hashlib.sha256()
    with path.open("rb") as f:
        for block in iter(lambda:f.read(1024*1024),b""):h.update(block)
    return h.hexdigest()

def require(ok,msg):
    if not ok:raise ValueError(msg)

def cmd(*args):
    result=subprocess.run([str(x) for x in args],stdout=subprocess.PIPE,stderr=subprocess.PIPE,
                          creationflags=getattr(subprocess,"CREATE_NO_WINDOW",0),timeout=150)
    if result.returncode:raise ValueError("failed "+Path(args[0]).name+" "+result.stderr.decode("utf8","replace")[:400])
    return result.stdout.decode("utf8","replace")

def inspect(apk,profile,version,code,expected_hash=None,expected_signer=None):
    start=digest(apk)
    if expected_hash:require(start==expected_hash.lower(),"file digest mismatch")
    badge=cmd(TOOLS/"aapt.exe","dump","badging",apk)
    tree=cmd(TOOLS/"aapt.exe","dump","xmltree",apk,"AndroidManifest.xml")
    signature=cmd(ANDROID/"OpenJDK/bin/java.exe","-jar",TOOLS/"lib/apksigner.jar","verify","--verbose","--print-certs",apk)
    def extract(content,expr):
        m=re.search(expr,content,re.M)
        if not m:raise ValueError("Missing manifest field "+expr)
        return m.group(1)
    info=dict(re.findall(r"(\w+)='([^']*)'",badge.splitlines()[0]))
    package=info["name"]
    name=extract(badge,r"^application-label:'([^']+)'")
    activity=extract(badge,r"^launchable-activity: name='([^']+)'")
    minapi=int(extract(badge,r"^sdkVersion:'([0-9]+)'"))
    target=int(extract(badge,r"^targetSdkVersion:'([0-9]+)'"))
    abi=re.findall(r"'([^']+)'",extract(badge,r"^native-code: (.+)$"))
    perm="uses-permission: name='com.picovr.permission.HAND_TRACKING'" in badge
    def meta(key):
        match=re.search('"'+re.escape(key)+r'"[^\n]*\n[^\n]*android:value\([^)]*\)=\(type 0x10\)0x([a-f0-9]+)',tree)
        return int(match.group(1),16) if match else None
    signer=extract(signature,r"^Signer #1 certificate SHA-256 digest: ([0-9a-fA-F]{64})").lower()
    schemes=dict(re.findall(r"^Verified using (v[0-9.]+) scheme .+: (true|false)",signature,re.M))
    with ZipFile(apk) as z:
        require(z.testzip() is None,"APK CRC error")
        entries=z.namelist()
        require(len(entries)==len(set(entries)),"Duplicated APK member")
        data=z.read("assets/bin/Data/globalgamemanagers")
        scenes=[s.decode("utf8","replace") for s in sorted(set(re.findall(rb"Assets/[\w./ \-]{1,192}\.unity",data)))]
        unity=data[48:100].split(b"\0")[0].decode("ascii","replace")
        libs=[k.split("/")[-1] for k in entries if k.startswith("lib/arm64-v8a/")]
        il2cpp="libil2cpp.so" in libs and "libunity.so" in libs
        native_sha256=hashlib.sha256(z.read("lib/arm64-v8a/libil2cpp.so")).hexdigest() if il2cpp else None
    exp_pkg,exp_label,exp_scene=PROFILES[profile]
    require((package,name)==(exp_pkg,exp_label),"wrong app: "+package+" / "+name)
    require((info["versionName"],int(info["versionCode"]))==(version,code),"wrong version "+info["versionName"]+" / "+info["versionCode"])
    require((minapi,target)==(29,34),"SDK mismatch")
    require(abi==["arm64-v8a"] and il2cpp,"expected ARM64 IL2CPP")
    require(activity=="com.unity3d.player.UnityPlayerActivity","unexpected launcher")
    require(perm and meta("handtracking")==1,"missing PICO hand-tracking capability")
    require(unity=="2022.3.62f3c1" and scenes==[SCENE_ROOT+exp_scene],"wrong Unity engine or scene "+str((unity,scenes)))
    require(schemes.get("v2")=="true","missing v2 signing")
    if expected_signer:require(signer==expected_signer.lower(),"signer differs from reference")
    require(digest(apk)==start,"APK changed during inspection")
    return dict(apk=apk.as_posix(),profile=profile,checked_at=datetime.now().astimezone().isoformat(timespec="seconds"),
                sha256=start,bytes=apk.stat().st_size,label=name,package=package,version=info["versionName"],versionCode=int(info["versionCode"]),
                minSDK=minapi,targetSDK=target,activity=activity,abi=abi,il2cpp=il2cpp,libil2cpp_sha256=native_sha256,
                engine=unity,scenes=scenes,pico_hand_permission=perm,handtracking=meta("handtracking"),
                hand_tracking_high_frequency=meta("Hand_Tracking_HighFrequency"),signature=schemes,certificate_sha256=signer,
                checked="APK file and signature only",headset="PICO 未复测")

def main():
    a=argparse.ArgumentParser(description=__doc__)
    a.add_argument("apk",type=Path)
    a.add_argument("--profile",required=True,choices=PROFILES)
    a.add_argument("--version",required=True)
    a.add_argument("--code",required=True,type=int)
    a.add_argument("--expected-hash")
    a.add_argument("--expected-signer")
    a.add_argument("--report",type=Path,help="new JSON, no existing reports are modified")
    args=a.parse_args()
    doc=inspect(args.apk.resolve(strict=True),args.profile,args.version,args.code,args.expected_hash,args.expected_signer)
    if args.report:
        with args.report.open("x",encoding="utf8") as f:json.dump(doc,f,ensure_ascii=False,indent=2)
    print(doc["package"],doc["version"],doc["versionCode"],doc["sha256"],doc["scenes"][0],doc["headset"])
if __name__=="__main__":main()
