"""Cross-check earlier decisions and report changes on each paired user and task."""
import argparse
from pathlib import Path
from .contract import sha, obj, csv_write
from .diagnose import verify
from .direction_summary import read
from .hop_eval import passes

NAMES={"previous":"上轮","aligned":"滚动训练","original":"最初基线","pooled":"首轮统一规则"}


def join(folder,old,name):
    def key(r):
        return r["subject"],r["trial"],r["model"]
    rows=read(folder,name)
    refs=[r for r in read(old,name) if r["model"] in ("previous","pooled","original")]
    index={key(r):r for r in rows}
    verify(len(index)==len(rows)==15*36*4 and len(refs)==12*36*3 and
           all(index[key(r)]==r for r in refs),"historical outputs changed")
    return rows


def changes(segments):
    before={(r["subject"],r["trial"]):r for r in segments if r["model"]=="previous"}
    out=[]
    for r in segments:
        if r["model"]!="aligned" or r["actual"]=="REST":
            continue
        prev=before[r["subject"],r["trial"]]
        verify(prev["actual"]==r["actual"],"different reference")
        hit=prev["hit"]=="True",r["hit"]=="True"
        if hit[0]==hit[1]:
            continue
        miss=r if hit[0] else prev
        out.append(dict(subject=r["subject"],trial=r["trial"],actual=r["actual"],
                        change="lost" if hit[0] else "gained",
                        missed_as="opposite" if miss["opposite"]=="True" else "no_action",
                        previous=prev["commands"],aligned=r["commands"]))
    return out


def sensitivity(data):
    """Exploratory paired bootstrap, resample people with all their trials intact."""
    import numpy as np
    rng=np.random.default_rng(20261222)
    idx=rng.integers(15,size=(10000,15))
    out=[]
    for mode,field,denom in (("cue","correct",36),("cue","direct",24),("cue","cross",24),
                             ("trace","OPEN_hit",12),("trace","CLOSE_hit",12),
                             ("trace","entries",.4),("trace","clean_hits",24)):
        pairs=[data[f"S{i:02}"] for i in range(1,16)]
        diff=np.array([(r["aligned"][mode][field]-r["previous"][mode][field])/denom for r in pairs])
        low,high=np.quantile(diff[idx].mean(axis=1),[.025,.975])
        out.append(dict(mode=mode,metric=field,unit="per_min" if field=="entries" else "fraction",
                        delta=diff.mean(),p025=low,p975=high,up=int(sum(diff>0)),
                        unchanged=int(sum(diff==0)),down=int(sum(diff<0))))
    return out


def report(folder,old):
    audit=obj(folder/"audit.json")
    verify(all(sha(folder/n)==v for n,v in audit["outputs"].items()),"corrupt outputs")
    trials=join(folder,old,"trials")
    changed=changes(join(folder,old,"segments"))
    fields="subject trial actual change missed_as previous aligned".split()
    csv_write(folder/"changes.csv",fields,changed)
    lost=[r for r in changed if r["actual"]=="OPEN" and r["change"]=="lost"]
    csv_write(folder/"lost-open.csv",fields,lost)
    data=obj(folder/"summary.json")
    paired=sensitivity(data)
    csv_write(folder/"sensitivity.csv",list(paired[0]),paired)
    stats=[]
    for group,methods in data.items():
        for model,d in methods.items():
            stats.append(dict(group=group,model=model,**d["cue"],**d["trace"]))
    csv_write(folder/"metrics.csv",list(stats[0]),stats)
    text=Path(__file__).with_name("hop_report.html").read_text(encoding="utf8")
    fragments=[]
    groups={"held":"新增三人 · S13–15","all":"全部 15 人","history":"原三人 · S01、02、04",
            "development":"开发组 · S01–12",**{f"S{i:02}":f"S{i:02}" for i in range(1,16)}}
    for key,title in groups.items():
        group=data[key]
        ok=passes(group["aligned"],group["previous"])
        verify(ok==audit["passed"][key],"guard mismatch")
        n=group["previous"]["cue"]["n"]//3
        scope=("独立复核，使用本人训练轮。" if key in ("held","S13","S14","S15") else "含已用于开发的受试者。")
        label="本组通过" if ok else "本组未通过"
        out=[f'<article id="{key}" hidden><h2>{title}</h2><p>{scope}三类各 {n} 次。{label}联合验收。</p>']
        def table(headers,rows):
            out.append('<div><table><thead><tr>'+''.join(f'<th>{v}</th>' for v in headers.split())+'</tr></thead><tbody>')
            for row in rows:
                out.append('<tr>'+''.join(f'<td>{v}</td>' for v in row)+'</tr>')
            out.append('</tbody></table></div>')
        cue,trace=[],[]
        for k,name in NAMES.items():
            c=group[k]["cue"]
            t=group[k]["trace"]
            cue.append((name,f'{c["accuracy"]:.1%}',c["open_tp"],c["close_tp"],c["cross"],
                        c["rest_active"],c["rejected"],f'{c["direct"]/(2*n):.1%}',f'{c["raw_correct"]/(3*n):.1%}'))
            ms=t["hit_latency_ms"]
            trace.append((name,t["OPEN_hit"],t["CLOSE_hit"],t["clean_hits"],t["opposite"],t["correct_start"],
                          t["entries"],f'{t["per_min"]:.2f}',t["rest_hops"]/4,round(ms) if ms is not None else "—"))
        out.append('<h3>有提示 · 2.5 秒时判一次</h3>')
        table("方案 准确率 张手 握拳 互判 静息判动作 拒判 方向二选一 不拒判准确率",cue)
        out.append(f'<h3>连续回放 · 每 250 ms 判一次，累计静息 {2*n} 秒</h3>')
        table("方案 张手 握拳 无反向命中 含反向 正确启动 误启动 次/分 静息动作秒 命中中位毫秒",trace)
        out.append('<h3>错在哪里 · 同一批试次的输出分布</h3>')
        sub=[r for r in trials if key=="all" or key==f'S{int(r["subject"]):02}' or
             (key=="held" and int(r["subject"])>12) or (key=="development" and int(r["subject"])<=12)
             or (key=="history" and int(r["subject"]) in (1,2,4))]
        matrix=[]
        for truth,title2 in (("OPEN","张手"),("CLOSE","握拳"),("REST","静息")):
            for k in ("previous","aligned"):
                pred=[r["command"] for r in sub if r["model"]==k and r["actual"]==truth]
                verify(len(pred)==n,"missing trial")
                matrix.append((title2,NAMES[k],*(pred.count(v) for v in ("OPEN","CLOSE","REST","REJECT"))))
        table("真实标签 方法 判张手 判握拳 判静息 拒判",matrix)
        fragments.append("".join(out)+"</article>")
    options=''.join(f'<option value="{k}">{v}</option>' for k,v in groups.items())
    (folder/"index.html").write_text(text.replace("<!--options-->",options).replace("<!--groups-->","".join(fragments)),encoding="utf8")


if __name__=="__main__":
    a=argparse.ArgumentParser(description=__doc__)
    a.add_argument("--folder",required=True,type=Path)
    a.add_argument("--old",required=True,type=Path)
    args=a.parse_args()
    report(args.folder,args.old)
