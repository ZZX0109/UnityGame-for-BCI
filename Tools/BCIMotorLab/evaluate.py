"""Post-decision analysis of neuralife.motor/1. Never publishes or controls a hand."""
import argparse
from bisect import bisect_right
import csv
import json
from pathlib import Path

from threadpoolctl import threadpool_limits

from .decoder import CLASSES, THRESHOLD, train_sim
from .protocol import VERSION, decode
from .sources import WIRE_LIMIT, arrays, decode_step, json_row
from .synthetic import CHANNELS_32, synthesize


def require(condition, message):
    if not condition:
        raise ValueError(message)


def termination(packet, last):
    """Validate STOP against the decoder's sample clock, including partial final blocks."""
    clock = packet["tMs"]
    delta = clock-last
    hz = packet["hz"]
    block = decode_step(hz)
    period = 100 if hz==250 else 125
    reason = packet["reason"]
    require(packet["decision"] is False and packet["score"] is None and packet["prediction"] is None
            and all(packet.get(k) is None for k in ("c3","cz","c4","power")), "STOP carried a decision or scope")
    # decode() rounds the absolute sample time to even. At 512 Hz,
    # sample 32 is at 62 ms but sample 96 is at 188 ms, not 125+62.
    absolute = round(clock*hz/1000)
    samples = absolute - last*hz//1000
    on_sample = 1<=samples<=block and round(absolute*1000/hz)==clock
    normal = packet["quality"]=="ok" and (
        (reason=="end" and (last>0 and delta==1 or on_sample and samples<block)) or
        (reason=="duration" and delta==period and clock==600000))
    fault = packet["quality"]=="lost" and (
        (reason=="invalid_signal" and on_sample) or
        (reason=="flat_channel" and on_sample and 1000<=clock<=600000))
    require(normal or fault,"inconsistent STOP reason, quality or time")


def check_scope(packet):
    """Optional display data must be usable by the receiving MotorGate."""
    if all(packet.get(k) is None for k in ("c3","cz","c4","power")):
        return
    size = decode_step(packet["hz"])
    for key in ("c3","cz","c4","power"):
        values = packet.get(key)
        if key=="power" and values is None:
            continue
        require(isinstance(values,list) and len(values)==(40 if key=="power" else size)
                and all(type(x) in (int,float) and abs(x)<WIRE_LIMIT and
                        (key!="power" or x>=0) for x in values), "invalid scope")


def decisions(packets):
    """Validate the raw decoder contract and remove repeats and STOP-preempted actions."""
    require(packets and len(packets)<=24002, "packet count")
    head = packets[0]
    identity = ("session","model","origin","hz","channels","unit")
    required = set(identity) | {"command","prediction","score","reason","quality","seq","tMs","decision","side","v"}
    require(all(isinstance(p,dict) and required<=p.keys() for p in packets), "missing raw packet fields")
    sim = head["origin"]=="synthetic"
    require(isinstance(head["session"],str) and head["session"] and
            head["session"]==head["session"].strip(), "session")
    require((head["hz"],head["channels"])==((250,32) if sim else (512,61)), "montage")
    require((sim and head["model"]=="sim32" and head["unit"]=="uV") or
            (head["origin"]=="recorded" and head["model"] in ("M1","tangent") and
             head["unit"] in ("uV","GDF:0","GDF:512")), "unsupported input")
    result, last, held = [], -1, "REST"
    pred, score, reason = None, None, "warmup"
    for i,p in enumerate(packets):
        require(all(p[k]==head[k] for k in identity) and p["v"]==VERSION and p["side"]=="right", "stream change")
        require(not set(p).intersection({"truth","label","actual","joints","target"}), "keep labels separate")
        t = p["tMs"]
        require(type(p["seq"]) is int and p["seq"]==i and type(t) is int and last<t<=min(600000,last+250),
                "sequence or time")
        require(type(p["decision"]) is bool, "decision flag")
        if p["command"]=="STOP":
            require(i>0 and i==len(packets)-1 and not p["decision"], "invalid STOP")
            termination(p,last)
            if result and (result[-1][0]+24)//25==(t+24)//25:
                result.pop()
            return result
        check_scope(p)
        require(p["quality"]=="ok" and t<600000 and t==i*(100 if sim else 125) and
                p["decision"]==(i%2==0 and t>=(1000 if sim else 2000)), "sample clock")
        if p["decision"]:
            pred, score = p["prediction"],p["score"]
            require(pred in CLASSES and type(score) in (float,int) and 0<=score<=1, "prediction or score")
            held = pred if score>=THRESHOLD else "REJECT"
            reason = "low_score" if held=="REJECT" else ""
            result.append((t,pred,score))
        require(p["prediction"]==pred and p["score"]==score and
                (score is None or type(p["score"]) in (int,float)) and p["reason"]==reason,
                "inconsistent prediction, score or reason")
        require(p["command"]==held, "heartbeat or baseline mismatch")
        last = t
    raise ValueError("missing STOP")


def timeline(items, labels=False):
    last = -1
    for stamp,value in items:
        require(type(stamp) is int and last<stamp<=600000,"invalid reference clock")
        require(value is None or (value in CLASSES if labels else type(value) is int and value>0),
                "invalid target")
        last = stamp
    return items


def preview(samples, gaze):
    """A dwell is continuous only across valid gaze observations within 200 ms."""
    timeline(gaze)
    previous = since = first_close = target = None
    index, latched, events = 0, False, []
    for t,pred,score in samples:
        while index<len(gaze) and gaze[index][0]<=t:
            stamp, now = gaze[index]
            if now is None or now!=target or previous is None or stamp-previous>200:
                since, first_close, latched = stamp,None,False
            target, previous = now,stamp
            index += 1
        if previous is None or t-previous>200 or target is None or pred!="CLOSE" or score<THRESHOLD:
            first_close, latched = None,False
            continue
        if first_close is None:
            first_close = t
        elif not latched and previous-since>=800:
            events.append(dict(tMs=t, target_id=target, dwell_ms=previous-since,
                               first_close_ms=first_close, preview_only=True))
            latched = True
    return events


def align(samples, references, stop):
    """An empty target ends the last interval. A new cue starts an inclusive interval."""
    timeline(references,True)
    if references:
        t, value = references[-1]
        require(t<stop or t==stop and value is None, "reference outside stream")
    stamps = [t for t,_ in references]
    aligned = []
    for t,pred,score in samples:
        i = bisect_right(stamps,t)-1
        if i>=0 and references[i][1] is not None:
            aligned.append((pred,score,references[i][1]))
    return aligned


def metrics(samples, aligned, threshold):
    matrix = {label:dict.fromkeys((*CLASSES,"REJECT"),0) for label in CLASSES}
    accepted = correct = 0
    for prediction,score,truth in aligned:
        decision = prediction if score>=threshold else "REJECT"
        matrix[truth][decision] += 1
        accepted += decision!="REJECT"
        correct += decision==truth
    total = len(aligned)
    passed = sum(score>=threshold for _,_,score in samples)
    return dict(threshold=threshold,decisions=len(samples),accepted=passed,rejected=len(samples)-passed,
                coverage=passed/len(samples) if samples else None, labelled_accepted=accepted,
                accuracy_accepted=correct/accepted if accepted else None,
                correct_fraction=correct/total if total else None,confusion=matrix if total else None)


def reliability(aligned, transform=None):
    # Only the winning class score is available. This is binary correctness calibration.
    bins = [[] for _ in range(10)]
    squared = 0
    for prediction,score,truth in aligned:
        confidence = float(transform(score)) if transform else score
        correct = int(prediction==truth)
        bins[min(9,int(confidence*10))].append((confidence,correct))
        squared += (confidence-correct)**2
    rows, error = [], 0
    for i,values in enumerate(bins):
        n = len(values)
        if not n:
            continue
        avg = sum(v[0] for v in values)/n
        rate = sum(v[1] for v in values)/n
        rows.append(dict(bin=i,count=n,confidence=avg,correct_fraction=rate))
        error += n*abs(rate-avg)
    return dict(bins=rows,ece=error/len(aligned) if aligned else None,
                brier_correctness=squared/len(aligned) if aligned else None)


MIN_FIT = 20


def replay_windows(samples):
    """Look for exact reuse of a varying decision block even after re-timing.

    Ignore constant-score plateaus. This screens for accidental reuse, never
    establishes subject or signal independence.
    """
    pairs = [(pred,score) for _,pred,score in samples]
    for start in range(len(pairs)-MIN_FIT+1):
        block = pairs[start:start+MIN_FIT]
        if any(score!=block[0][1] for _,score in block):
            yield tuple(block)


def evaluate(packets, references=(), gaze=(), *, label_source=None, calibration=None):
    samples = decisions(packets)
    if label_source:
        require(label_source in ("synthetic","annotation","plan") and
                (label_source=="plan" or (packets[0]["origin"]=="synthetic")==(label_source=="synthetic")),
                "label provenance")
    require(bool(references)==bool(label_source), "provide the source of evaluation references")
    # Neither the raw decisions nor this preview receives any truth annotations.
    fusion = preview(samples,gaze)
    aligned = align(samples,references,packets[-1]["tMs"])
    head = packets[0]
    result = dict(schema="neuralife.offline-evaluation/1", origin=head["origin"], model=head["model"],
                  hz=head["hz"], channels=head["channels"],label_source=label_source,
                  stop=packets[-1].get("reason"),decision_count=len(samples),aligned_count=len(aligned),
                  unlabelled_count=len(samples)-len(aligned),label_coverage=len(aligned)/len(samples) if samples else None,
                  baseline=metrics(samples,aligned,THRESHOLD),thresholds=[metrics(samples,aligned,t) for t in (.5,.6,.7,.8,.9)],
                  top_score=reliability(aligned),calibrated=None,preview=fusion if gaze else None)
    stop = packets[-1]
    result["termination"] = dict(status="signal_loss" if stop["quality"]=="lost" else
                                 "limit" if stop["reason"]=="duration" else "ended",
                                 time_ms=stop["tMs"],quality=stop["quality"])
    if calibration is not None:
        from sklearn.isotonic import IsotonicRegression
        other,labels = calibration
        require(aligned and other and labels, "evaluation and calibration need independent references")
        require(other[0]["session"]!=head["session"] and all(other[0][k]==head[k] for k in
                ("origin","model","channels","hz","unit")), "calibration session mismatch or reuse")
        train = decisions(other)
        require(train!=samples and set(replay_windows(samples)).isdisjoint(replay_windows(train)),
                "replayed calibration predictions")
        fitted = align(train,labels,other[-1]["tMs"])
        require(len(fitted)>=MIN_FIT and len({p==y for p,_,y in fitted})==2 and len({s for _,s,_ in fitted})>1,
                "insufficient calibration evidence")
        model = IsotonicRegression(out_of_bounds="clip").fit([s for _,s,_ in fitted],[p==y for p,_,y in fitted])
        result["calibrated"] = reliability(aligned,lambda score:model.predict([score])[0])
        result["calibrated"]["fit_decisions"] = len(fitted)
    return result


def fixture(model, seed):
    require(seed not in range(1000,1012), "classifier training seed")
    data,ok,cues,_ = synthesize(36,250,seed,2,50,5,0,2,2)
    stream = arrays(data,ok,250,CHANNELS_32,"synthetic",size=25)
    packets = list(decode(stream,"synthetic",model,session=f"offline-{seed}"))
    return packets,[(round(c.onset_s*1000),c.state) for c in cues]


def read_reference(path, labels, session):
    """Legacy time-only or session-bound rows, never mixed inside a file."""
    if path is None:
        return [],None
    items, width = [],None
    with path.open(encoding="utf-8-sig",newline="") as source:
        for line,row in enumerate(csv.reader(source),1):
            if width is None:
                width = len(row)
            require(len(row)==width and width in (2,3) and (width==2 or row[0]==session),
                    f"invalid reference columns or session at row {line}")
            stamp,value = row[-2:]
            items.append((int(stamp),None if not value else value if labels else int(value)))
    require(items,"empty reference file")
    return items,"session" if width==3 else "time_only"


def read_stream(path):
    packets = [json_row(line) for line in path.read_text(encoding="utf-8-sig").splitlines()]
    require(packets and isinstance(packets[0],dict) and "session" in packets[0], "missing stream session")
    return packets


def main():
    cli = argparse.ArgumentParser(description="Offline decisions only. No raw signals or labels are exported.")
    source = cli.add_mutually_exclusive_group(required=True)
    source.add_argument("--demo",action="store_true")
    source.add_argument("--input",type=Path)
    cli.add_argument("--targets",type=Path)
    cli.add_argument("--label-source",choices=("synthetic","annotation","plan"))
    cli.add_argument("--gaze",type=Path)
    cli.add_argument("--calibration",type=Path,nargs=2,metavar=("STREAM","TARGETS"),
                     help="independent calibration session and its reference CSV, never the evaluation data")
    cli.add_argument("--out",type=Path,required=True)
    args = cli.parse_args()
    if args.demo:
        if args.targets or args.label_source or args.gaze or args.calibration:
            cli.error("demo uses its own synthetic schedules")
        model = train_sim()
        packets,labels = fixture(model,42)
        gaze = [(t,310 if t<18000 else 311) for t in range(0,36000,100)]
        result = evaluate(packets,labels,gaze,label_source="synthetic",calibration=fixture(model,43))
    else:
        packets = read_stream(args.input)
        bindings = {}
        labels,bindings["targets"] = read_reference(args.targets,True,packets[0]["session"])
        gaze,bindings["gaze"] = read_reference(args.gaze,False,packets[0]["session"])
        calibration = None
        if args.calibration:
            stream,targets = args.calibration
            require(args.targets and targets.resolve()!=args.targets.resolve(), "separate evaluation targets required")
            other = read_stream(stream)
            other_labels,bindings["calibration"] = read_reference(targets,True,other[0]["session"])
            calibration = other,other_labels
        result = evaluate(packets,labels,gaze,label_source=args.label_source,calibration=calibration)
        result["reference_binding"] = bindings
    text = json.dumps(result,ensure_ascii=False,allow_nan=False,indent=2)
    with args.out.open("x",encoding="utf-8") as output:
        output.write(text+"\n")


if __name__=="__main__":
    with threadpool_limits(1):
        main()
