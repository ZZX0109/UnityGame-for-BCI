"""Plan a separate within-build ADL5 vessel screen. Do not combine with the matched main study."""
from make_device import D,actions,facts
import csv
p=D/"ADL5-练习窗口筛查.csv"
fields=["计划试次ID","应用分组","条件编号","动作组","动作说明","核查重点","筛查轮次","本轮次序","计划dailyGripGuard","计划dailyPracticeMs"]+facts
rows=[]
for key,kind,act,focus,_ in actions:
    if key not in {"H1","M2","R1","O1","F1","F2"}:continue
    for idx,order in enumerate(((0,30,50,65),(65,50,30,0),(30,65,0,50)),1):
        for rank,duration in enumerate(order,1):
            rows.append([f"ADL5-W-{key}-{idx}-{duration}","ADL5",key,kind,act,focus,idx,rank,"true",duration]+[""]*len(facts))
with p.open("x",encoding="utf-8-sig",newline="") as f:
    out=csv.writer(f);out.writerow(fields);out.writerows(rows)
with p.open(encoding="utf-8-sig",newline="") as f:
    data=list(csv.DictReader(f))
    assert len(data)==len(set(r["计划试次ID"] for r in data))==72
    assert all(not r[k] for r in data for k in facts)
    for k in {r["条件编号"] for r in data}:
        for v in ("0","30","50","65"):
            assert sum(1 for r in data if r["条件编号"]==k and r["计划dailyPracticeMs"]==v)==3
print(p.name,len(rows),"模板行，实测字段均空")
