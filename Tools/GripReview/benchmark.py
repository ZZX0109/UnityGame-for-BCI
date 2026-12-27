"""D05. Compare an independent C++17 state replay to Python using the same groups."""
import argparse
from collections import Counter
import json
from pathlib import Path
import platform
import subprocess
from tempfile import TemporaryDirectory

from grip_review import parse, review

HERE=Path(__file__).resolve().parent
HEADER="grip-events/1\tgroup\tstep\tepoch\towner\tsecond\n"


def compile_cpp(binary, opt):
    subprocess.run(["g++","-std=c++17","-Wall","-Wextra","-Werror","-pedantic",opt,
                    str(HERE/"grip_events.cpp"),"-o",str(binary)],check=True)


def normalize(path, out, copies):
    if not 1<=copies<=10000:
        raise ValueError("copies out of bounds")
    groups,counts=parse(path)
    events=[]
    review(groups,"S001",1,events,[],Counter(),counts)
    index={k:n for n,k in enumerate(groups,1)}
    masks={"":0,"左":1,"右":2,"左右":3}
    expected=[]
    with out.open("x",encoding="ascii",newline="") as f:
        f.write(HEADER)
        for copy in range(copies):
            base=copy*len(groups)
            for key,series in groups.items():
                for _,row in series:
                    print(base+index[key],row["step"],row["epoch"],row["owner"],row["secondHolder"],
                          sep="\t",file=f)
            for e in events:
                expected.append((base+index[tuple(e[2:6])],e[6],masks[e[7]],masks[e[8]],int(bool(e[12]))))
    return expected,counts["gaps"]*copies,sum(map(len,groups.values()))*copies


def hardware():
    data=dict(arch=platform.machine(),system=platform.system(),
              compiler=subprocess.check_output(["g++","--version"],text=True).splitlines()[0])
    info=Path("/proc/cpuinfo")
    if info.is_file():
        data["cpu"]=next((l.split(":",1)[1].strip() for l in info.read_text().splitlines()
                          if l.startswith("model name")),None)
    for key,file in (("memoryLimitBytes","memory.max"),("cpuQuotaPeriodUs","cpu.max")):
        p=Path("/sys/fs/cgroup")/file
        if p.is_file():
            data[key]=p.read_text().strip()
    return data


def benchmark(path,copies=1000,rounds=25):
    with TemporaryDirectory() as temp:
        input_file=Path(temp)/"frames.tsv"
        expected,gaps,rows=normalize(path,input_file,copies)
        results={}
        for opt in ("-O0","-O2"):
            binary=Path(temp)/"events"
            compile_cpp(binary,opt)
            cmd=subprocess.run([binary,input_file,str(rounds)],capture_output=True,text=True,check=True)
            actual=[tuple(map(int,s.split("\t"))) for s in cmd.stdout.splitlines()]
            report=json.loads(cmd.stderr)
            if actual!=expected or report["gaps"]!=gaps or report["rows"]!=rows:
                raise ValueError("C++ differs from Python")
            if report["peakKiB"]<0:
                report["peakKiB"]=None
            results[opt]=report
        return dict(schema="grip-bench/1",hardware=hardware(),copies=copies,referenceMatch=True,
                    fullRelease=sum(e[3]==0 for e in expected),stillHeld=sum(e[3]!=0 for e in expected),
                    builds=results)


if __name__=="__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("log",type=Path,nargs="?",default=HERE/"synthetic.ndjson")
    cli.add_argument("--copies",type=int,default=1000)
    cli.add_argument("--rounds",type=int,default=25)
    opts=cli.parse_args()
    print(json.dumps(benchmark(opts.log,opts.copies,opts.rounds),indent=2))
