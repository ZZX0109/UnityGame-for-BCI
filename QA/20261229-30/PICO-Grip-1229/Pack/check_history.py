"""Read-only audit of already archived 1.0.3/4 builds and the identified Training file."""
import csv, json
from pathlib import Path
from verify import inspect, digest
pack=Path(__file__).resolve().parent
root=pack.parents[1]
entries=[json.loads(x) for x in (root/"A-Verify-1229-1008/PicoReview/manifest.ndjson").read_text(encoding="utf-8-sig").splitlines() if x]
reports=[]
for e in entries:
    if e.get("name")!="com.neuralife.dailyhands.adl5" or e.get("versionName")!="1.0.3" or e.get("versionCode")!="4": continue
    result=inspect(Path(e["path"]),"ADL5","1.0.3",4,e["sha256"])
    reports.append(result)
assert len(set(e["sha256"] for e in reports))==4
training=inspect(root/"R2-evidence/TrainingKnifeGap.apk","Training","1.0",1,"63b78160c30c061942aa7f18ef28f3b3de6d5dfd7e9ec337d9e200d9522cc742")
reports.append(training)
assert digest((Path.home()/".codex/worktrees/r2p/UnityGame-for-BCI/Builds/BareHandFreedom/PICO/Training.apk"))==training["sha256"]
assert digest(pack/"original-1.0.3-7aa0d3a96cd4.apk")==json.loads((pack/"original-adl5.json").read_text(encoding="utf8"))["sha256"]
with (pack/"历史APK检查.csv").open("x",newline="",encoding="utf-8-sig") as f:
    w=csv.writer(f)
    keys="label package version versionCode engine activity bytes sha256 certificate_sha256 apk headset".split()
    w.writerow(["应用","包名","版本","版本码","Unity","启动 Activity","字节","APK SHA256","签名证书 SHA256","原路径","验证状态","单场景","v2 验签","手追踪标志","ABI"])
    for e in reports:w.writerow([e[x] for x in keys]+[e["scenes"][0],e["signature"]["v2"],e["handtracking"],e["abi"][0]])
print("ADL5 unique=4, Training copy verified, ADL-Next rollback verified")
