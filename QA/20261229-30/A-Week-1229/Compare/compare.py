"""Compare two NUnit3 Unity test runs without carrying over results between batches."""
from collections import Counter, defaultdict
from pathlib import Path
import argparse
import csv
import hashlib
import json
import re
import xml.etree.ElementTree as ET

HERE = Path(__file__).resolve().parent
STATES = ("Passed", "Failed", "Skipped", "Inconclusive")
CASE_FIELDS = ("原状态", "标签", "用例种子", "用例顺序", "耗时秒", "失败或跳过原因", "开始UTC", "结束UTC")
BATCH_FIELDS = ("基准SHA", "跟踪补丁字节", "工作树清单", "批次范围", "模式", "目标", "Unity", "进程退出码", "日志", "XML", "XML_SHA256")


def read(file):
    if not file.is_file():
        return ""
    data = file.read_bytes()
    return data.decode("utf-16" if data.startswith((b"\xff\xfe", b"\xfe\xff")) else "utf-8-sig", "replace").strip()


def arguments(xml, log):
    path = xml.parent / "args.txt"
    lines = read(path).splitlines() if xml.name == "tests.xml" else []
    if not lines and log.is_file():
        with log.open(encoding="utf-8-sig",errors="replace") as stream:
            for line in stream:
                if line.strip() == "COMMAND LINE ARGUMENTS:":
                    for arg in stream:
                        if len(lines) > 100 or arg.startswith("Successfully changed project path"):
                            break
                        lines.append(arg.strip())
                    break
    return {line.lower(): lines[i+1].strip('"') for i,line in enumerate(lines[:-1]) if line.startswith("-")}


def load(name):
    path = Path(name).resolve()
    if path.is_dir():
        path /= "tests.xml"
    data = path.read_bytes()
    root = ET.fromstring(data)
    if root.tag != "test-run":
        raise ValueError(f"需要 Unity NUnit3 test-run 文件，实际为 {path}")
    tests = list(root.iter("test-case"))
    states = Counter(t.get("result") for t in tests)
    if not tests or len(tests) != int(root.get("total", "-1")) or set(states)-set(STATES):
        raise ValueError(f"用例为空、数量或状态不合法，需人工核对 {path} {states}")
    for state in STATES:
        if int(root.get(state.lower(), "0")) != states[state]:
            raise ValueError(f"根节点和用例明细不符 {state} {path}")
    cases = defaultdict(list)
    for number,t in enumerate(tests,1):
        key=t.get("fullname")
        if not key:
            raise ValueError(f"缺少用例全名，第 {number} 项 {path}")
        cases[key].append((t.get("result"),t.get("label",""),t.get("seed",""),number,t.get("duration",""),
                           (t.findtext("failure/message") or t.findtext("reason/message") or "").strip(),
                           t.get("start-time",""),t.get("end-time","")))
    new = path.name == "tests.xml"
    def side(local, ext):
        return path.parent / local if new else path.with_suffix(ext)
    base=read(side("base.txt",".base"))
    if not re.fullmatch(r"[0-9a-fA-F]{40}",base):
        base="未记录"
    log = side("unity.log",".log")
    patch = side("tracked.patch",".patch")
    status = side("status.txt",".status")
    code = read(side("exit.txt",".exit"))
    version = ""
    if log.exists():
        with log.open(encoding="utf-8-sig",errors="replace") as f:
            header=f.read(8192)
        match = re.search(r"Version is '([^ '\n]+)",header)
        if match:
            version=match.group(1)
    args = arguments(path,log)
    filters = {k:v for k,v in args.items() if k in ("-testfilter","-assemblynames","-testcategory","-testnames","-testlist")}
    scope = "定向" if filters else "无筛选" if "-testplatform" in args else "未知"
    fields = [base,patch.stat().st_size if patch.exists() else "未记录",str(status) if status.exists() else "未记录",
              scope,args.get("-testplatform",""),args.get("-buildtarget",""),version,code or "未记录",
              str(log) if log.exists() else "未记录",str(path),hashlib.sha256(data).hexdigest()]
    meta=dict(zip(BATCH_FIELDS,fields))
    meta.update({"用例状态":states,"总数":len(tests),"XML原状态":root.get("result"),"用例选择":filters,
                 "开始UTC":root.get("start-time"),"结束UTC":root.get("end-time"),"耗时秒":root.get("duration"),
                 "跟踪补丁":str(patch) if patch.exists() else "未记录",
                 "分支":read(status).splitlines()[0] if read(status) else "未记录",
                 "重复全名数":sum(len(v)>1 for v in cases.values())})
    return cases, meta


def diff(before,after):
    if after == "未列入":
        return "候选未列入"
    if after == "Skipped":
        return "候选跳过"
    if after == "Inconclusive":
        return "候选无结论"
    if before == "未列入":
        return "仅候选通过" if after=="Passed" else "仅候选失败"
    if before in ("Skipped","Inconclusive"):
        return "基线无结论·候选通过" if after=="Passed" else "基线无结论·候选失败"
    if before == "Failed":
        return "恢复" if after == "Passed" else "仍失败"
    return "保持通过" if after == "Passed" else "新增失败"


def compare(base,current):
    a,ma=load(base)
    b,mb=load(current)
    for field in ("模式","目标"):
        if ma[field] and mb[field] and ma[field].casefold()!=mb[field].casefold():
            raise ValueError(f"{field}不一致 {ma[field]} / {mb[field]}")
    summary={"基线":ma,"候选":mb,"差异":Counter(),"种子":Counter(),
             "边界":"按 Unity 完整全名和内嵌参数比较单批 XML。未列入不能判定被移除。相同种子也不证明物理轨迹相同。基准 SHA 不含未提交修改，另查引用的补丁、工作树清单与日志。"}
    output=[]
    empty=("未列入",)+("",)*(len(CASE_FIELDS)-1)
    for key in sorted(set(a)|set(b)):
        aa=a.get(key,[])
        bb=b.get(key,[])
        if len(aa)>1 or len(bb)>1:
            # A repeated full name does not determine an unambiguous pairing.
            pairs=[(row,empty,True) for row in aa]+[(empty,row,True) for row in bb]
        else:
            pairs=[((aa or [empty])[0],(bb or [empty])[0],False)]
        for old,new,ambiguous in pairs:
            grade="重复全名未配对" if ambiguous else diff(old[0],new[0])
            seed="未配对" if empty in (old,new) else "缺失" if not old[2] or not new[2] else "相同" if old[2]==new[2] else "不同"
            summary["差异"][grade]+=1
            summary["种子"][seed]+=1
            output.append([key,grade,seed,*old,*new,*[ma[f] for f in BATCH_FIELDS],*[mb[f] for f in BATCH_FIELDS]])
    return output,summary


def write(base,current,name):
    if not re.fullmatch(r"[\w.-]+", name) or name.startswith("."):
        raise ValueError("请提供新报告名称，不含目录或扩展名")
    result=HERE/(name+".csv")
    meta=HERE/(name+".json")
    if result.exists() or meta.exists():
        raise FileExistsError("请提供未使用过的报告名称")
    rows,summary=compare(base,current)
    header=["用例全名及参数","差异","种子对照"]
    for fields in (CASE_FIELDS,BATCH_FIELDS):
        header.extend(prefix+f for prefix in ("基线","候选") for f in fields)
    with result.open("x",encoding="utf-8-sig",newline="") as stream:
        writer=csv.writer(stream)
        writer.writerow(header)
        writer.writerows(rows)
    with meta.open("x",encoding="utf-8-sig") as stream:
        json.dump(summary,stream,ensure_ascii=False,indent=2)
    print(json.dumps({k:summary[k] for k in ("差异","种子")},ensure_ascii=False))


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("base",help="旧 XML 或含 tests.xml 的目录")
    p.add_argument("current",help="新 XML 或含 tests.xml 的目录")
    p.add_argument("name",help="Compare 内的新报告名称，不含 .csv")
    args=p.parse_args()
    write(args.base,args.current,args.name)
