"""Build blank real-device sheets. Existing trial sheets are never overwritten."""
import csv, collections, json
from pathlib import Path
D=Path(__file__).resolve().parent
APPS={
"ADL5":("Neuralife ADL 5","com.neuralife.dailyhands.adl5","DailyTaskLab","ADL5 双开关对照或独立构建对照，先在批次表确认"),
"Training":("Neuralife Tracked Tasks","com.neuralife.barehandfreedomlab.training","BareHandContactCheck","仅限已核验的 Training 同应用基线与候选")
}
# Use an action-specific protocol. Screening and matched comparisons must not be pooled.
actions=[
("L1","抬起","按惯常动作合指后立刻抬高 10 cm","确认抓取建立与离桌先后。未取得物权另计","抬起成功至少 9/10"),
("L2","抬起","确认已抓稳后抬高 10 cm","记确认依据、等待时间及首帧相对漂移。无确认依据则记未知","抬起成功至少 9/10，与 L1 分列"),
("H1","静止","离桌后保持同一高度握持 10 秒","记录时长、逐指抖动、无意丢失与失追时刻","10/10 完成且无意外掉落"),
("M1","平移","同一高度水平缓慢平移 20 cm","固定方向，记录实际位移、用时和目标误差","完成至少 9/10"),
("M2","平移","同向同高度以日常速度平移 20 cm","与 M1 分列，记录实际速度、刚体滞后和碰撞","完成至少 9/10"),
("R1","转腕","尽量不平移，缓慢转腕 45° 后转回","记录旋转轴、实际角度、物心位移、指对切换和滞后","完成至少 9/10"),
("O1","主动释放","悬空时主动张手","核对主动时刻、松手延迟、误吸回及再次抓取","10/10 正常释放且不误吸回"),
("O2","主动释放","放回桌面后主动张手","区分放稳、张手和解绑，记录桌面穿入及粘手","10/10 正常释放且不误吸回"),
("F1","遮挡","持杯时短暂遮挡非支撑小指，再恢复","记录实际缺失指和遮挡时长。未发生遮挡则记未复现","恢复时无虚假新抓、旧帧计分或自动吸回"),
("F2","遮挡","持杯时短暂遮挡拇指，再恢复","记录支撑指是否真的失效、物权与恢复顺序","关键支撑失效时不得以旧数据驱动或计分"),
("F3","遮挡","持杯时模拟腕部遮挡，再恢复","核对腕位有效标志。不能人为捏造缺失帧","无有效腕时不得更新锚点或继续计分"),
("F4","失追","一手持杯移出追踪视野，再返回","记录失追与恢复时刻及物权清理","中断不计成功，重入无旧物权"),
("F5","失焦","持杯时切出应用失焦，再返回","记录焦点、输入会话及物权重建","失焦不继续计分，恢复后必须重新有效抓取"),
("D1","双手独立","双手各持独立物件，仅左手短暂异常再恢复","记录左侧首因、右侧物权和两件物体编号","右侧不应无故被连带清空，失效侧无误计分"),
("D2","双手独立","双手各持独立物件，仅右手短暂异常再恢复","记录右侧首因、左侧物权和两件物体编号","左侧不应无故被连带清空，失效侧无误计分"),
("T1","共享刚体","双手共同托盘，仅一侧支撑失效","区别独立持物，按共用刚体任务规则观察","双侧支撑不足时不可宣告成功，按任务规则中止")
]
plan=["计划试次ID","应用分组","阶段","条件编号","动作组","动作说明","核查重点","建议工程目标","配对ID","轮次","计划顺序","本对次序","计划组别"]
facts=["批次ID","设备代号","实际包名及版本码","实际APK摘要","实际模式和窗口ms","输入来源","会话代号","任务编号","试次或attempt","实测手侧","主物体ID及名称","对侧物体ID及名称","初姿与场景条件编号","实测方向或旋转轴","实测位移cm","实测角度deg","实测持续秒","实际开始时间","状态","尝试抓取","取得物权","物理绑定确认","建立时间ms","离桌时间ms","完成规定动作","意图可判断","主动张手时间ms","意外脱手","解绑时间ms","主动释放时延ms","正常主动释放","失追","失追致脱手","遮挡或失追开始ms","遮挡时长ms","实际缺失关节","失焦","任务中止","未曾取得物权","结论未知","首因分类","首异常时间ms","首次异常帧或物理步","首异常手侧","首异常物体","异常前后位姿证据","支撑指对变化","物权代次前后","候选锚点拒绝原因","实际脱落终因","位置误差峰值mm","角度误差峰值deg","跟随延迟ms","对侧意外解绑","旧物权续用","误吸附次数","最大穿透mm","误计分次数","诊断日志相对路径","执行器或attempt证据","录像相对路径及时间码","意图标注依据","配对条件一致","试次判定","备注或阻塞原因"]
info=["应用分组","预期应用名","预期包名","预期场景","计划对照","计划组别","实际批次ID","设备代号","固件及运行时","实际应用名","实际包名","实际版本名","实际版本码","实际APK文件名及SHA256","实际源提交或未知","构建清单","实际场景","真实输入源","实际模式","实际保护开关","实际练习窗口ms","诊断启用证据","任务编号","手侧","物体编号","起始姿态编号","桌高与标定","速度方向或转轴","日志和录像根目录","时间基准及同步方法","备注"]
summary=["应用分组","动作编号","动作组","目标","计划组别","批次ID","手侧","物体编号","有效配对数","实际尝试次数","建立物权次数","从未建立次数","建立物权且意图可判断次数","意外脱手次数","其中失追致脱手次数","失追试次数","未知试次数","中止试次数","规定动作完成数","抓取建立率","意外脱手率","主动张手次数","正常释放次数","已知主动释放时延样本数","主动释放中位ms","主动释放最慢ms","误吸附次数","穿透试次数","最大穿透mm","误计分次数","结论及证据"]
files={}
def add(name,headers,rows):
    assert all(len(r)==len(headers) for r in rows),name
    assert len(set(headers))==len(headers)
    files[name]=(headers,rows)

def build():
    init=[]
    totals=[]
    for app,meta in APPS.items():
        for role in ("A","B"):
            init.append([app,*meta,role]+[""]*(len(info)-6))
        screens=[]
        paired=[]
        for code,kind,action,focus,goal in actions:
            for i in range(1,4):
                screens.append([f"{app}-{code}-S{i:02}",app,"基线筛查",code,kind,action,focus,goal,"",i,"A","","A"]+[""]*len(facts))
            for i in range(1,11):
                pair=f"{app}-{code}-P{i:02}"
                seq="AB" if i%2 else "BA"
                for pos,role in enumerate(seq,1):
                    paired.append([f"{pair}-{role}",app,"配对复测",code,kind,action,focus,goal,pair,i,seq,pos,role]+[""]*len(facts))
            for role in ("A","B"):totals.append([app,code,kind,goal,role]+[""]*(len(summary)-5))
        add(f"{app}-01-三次筛查.csv",plan+facts,screens)
        add(f"{app}-02-十组配对.csv",plan+facts,paired)
    add("00-批次与设备.csv",info,init)
    add("03-配对汇总.csv",summary,totals)
    for name in files:
        if (D/name).exists():raise FileExistsError(name)
    for name,(headers,rows) in files.items():
        with (D/name).open("x",encoding="utf-8-sig",newline="") as f:
            w=csv.writer(f);w.writerow(headers);w.writerows(rows)

def check():
    for app in APPS:
        for phase in ("01-三次筛查","02-十组配对"):
            f=D/f"{app}-{phase}.csv"
            assert f.read_bytes().startswith(b'\xef\xbb\xbf')
            with f.open(encoding="utf-8-sig",newline="") as fp: rows=list(csv.DictReader(fp))
            assert len(set(x["计划试次ID"] for x in rows))==len(rows)
            assert all(x["应用分组"]==app and all(x[k]=="" for k in facts) for x in rows)
            assert len(rows)==len(actions)*(3 if phase.startswith("01") else 20)
            for code,*_ in actions:
                group=[x for x in rows if x["条件编号"]==code]
                if phase.startswith("01"):
                    assert len(group)==3 and all(x["计划组别"]=="A" for x in group)
                else:
                    assert len({x["配对ID"] for x in group})==10
                    assert "".join(x["计划组别"] for x in group)=="ABBA"*5
                    for i in range(10):
                        a,b=group[2*i:2*i+2]
                        assert a["配对ID"]==b["配对ID"] and a["计划组别"]!=b["计划组别"]
            print(f.name,len(rows),"模板行，实测字段均空")
    for name,n in [("00-批次与设备.csv",4),("03-配对汇总.csv",len(APPS)*len(actions)*2)]:
        p=D/name
        assert p.read_bytes().startswith(b'\xef\xbb\xbf')
        with p.open(encoding="utf-8-sig",newline="") as f:
            rows=list(csv.reader(f))
            assert len(rows)==n+1 and all(not any(r[6 if n==4 else 5:]) for r in rows[1:])
        print(name,n,"模板行，实测字段均空")

if __name__=="__main__":
    import sys
    if "--check-only" not in sys.argv:build()
    check()
