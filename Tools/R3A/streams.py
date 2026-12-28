"""Isolated liblsl loopback with explicit sample and marker columns outside the EEG montage."""
import os
import sys
import uuid
import time
import json
import socket
from contextlib import contextmanager
from concurrent.futures import ThreadPoolExecutor
from collections import Counter
from pathlib import Path

import numpy as np
import mne
from threadpoolctl import threadpool_limits
from .contract import ROOT,write_json,dump,obj,sha

sys.path.insert(0,str(ROOT/"Tools/EEGHand"))
import ofner_gdf as gdf
import r2_stream as prior
from signal_connector import SignalBlock,Decoder,File,CHANNELS,FS,THRESHOLD

@contextmanager
def lease(root):
    lock=root/"locks/lsl.lock"
    lock.parent.mkdir(parents=True,exist_ok=True)
    owner=f"A:{os.getpid()}:{uuid.uuid4().hex}"
    with lock.open("x") as f:
        f.write(owner)
    try:
        yield
    finally:
        if lock.is_file() and lock.read_text()==owner:
            lock.unlink()


def choose(sources):
    if len(sources)!=1:
        raise ValueError("multiple_sources" if sources else "source_missing")
    return sources[0]


def layout(names,units,hz,historical=False):
    if tuple(names)!=CHANNELS:
        return "channel_order"
    if hz!=FS:
        return "sample_rate"
    if len(units)!=len(names) or any(u not in ("V","uV","µV") and
        not (historical and u=="GDF:0/unspecified") for u in units):
        return "unknown_unit"
    if len(set(units))!=1:
        return "mixed_units"
    return None


class Guard:
    """One monotone session per source. Cancel on faults; a new source requires a new session."""
    def __init__(self,uid):
        self.uid=uid
        self.session=uuid.uuid4().hex
        self.next=0
        self.time=None
        self.good=self.lost=self.backlog=0
        self.reasons=Counter()
        self.valid_run=0
        self.pending=False

    def fail(self,reason):
        self.pending=False
        self.reasons[reason]+=1
        self.valid_run=0
        return reason

    def observe(self,uid,index,stamps,data,backlog=0,capacity=4096):
        self.backlog=max(self.backlog,backlog)
        if uid!=self.uid:
            return self.fail("source_changed")
        if backlog>=capacity:
            return self.fail("overflow")
        n=len(stamps)
        if not n:
            return self.fail("disconnect")
        if data.ndim!=2 or data.shape[1]!=n:
            return self.fail("shape_mismatch")
        if index<self.next:
            return self.fail("duplicate" if index+n==self.next else "out_of_order")
        if not np.isfinite(stamps).all():
            return self.fail("invalid_timestamp")
        if (self.time is not None and stamps[0]==self.time) or np.any(np.diff(stamps)==0):
            return self.fail("duplicate_timestamp")
        if (self.time is not None and stamps[0]<self.time) or np.any(np.diff(stamps)<0):
            return self.fail("clock_backwards")
        gap=index-self.next
        self.lost+=gap
        self.time=stamps[-1]
        self.next=index+n
        if gap:
            return self.fail("sample_gap")
        if not np.isfinite(data).all():
            return self.fail("nonfinite")
        self.good+=n
        self.valid_run+=n
        return "ok"

    def report(self):
        return dict(session=self.session,lost=self.lost,valid_samples=self.good,total=self.next,
                    valid_rate=self.good/self.next if self.next else None,max_backlog_samples=self.backlog,
                    reasons=dict(self.reasons))


def percentiles(values):
    if not values:
        return None
    return dict(zip(("median","p95","max"),np.percentile(values,[50,95,100]).tolist()))


def descriptor(info):
    node=info.desc().child("channels").child("channel")
    names,units=[],[]
    for i in range(info.channel_count()):
        if node.empty():
            raise ValueError("missing_channel_metadata")
        names.append(node.child_value("label"))
        units.append(node.child_value("unit"))
        node=node.next_sibling("channel")
    return names,units


def replay(lsl,folder,record,model,stops,marks,chunk,run):
    historical=record is not None
    origin="replay" if historical else "sim"
    label=f"R{run:02}-{chunk}" if historical else f"pulse-{chunk}"
    units=record.units if historical else ("uV",)*61
    data=record.data if historical else np.zeros((61,1024))
    if not historical:
        data[0,[7,511,999]]=1
    total=data.shape[1]
    uid="R3A-"+uuid.uuid4().hex
    info=lsl.StreamInfo("R3A-"+label,"R3AReplay",63,FS,"double64",uid)
    desc=info.desc()
    desc.append_child_value("origin",origin)
    desc.append_child_value("clock","gdf_samples" if historical else "synthetic_samples")
    meta=desc.append_child("channels")
    for ch,unit in zip((*CHANNELS,"index","marker"),(*units,"samples","ordinal"),strict=True):
        node=meta.append_child("channel")
        node.append_child_value("label",ch)
        node.append_child_value("unit",unit)
    outlet=lsl.StreamOutlet(info,chunk_size=0,max_buffered=8)
    match=choose(lsl.resolve_byprop("source_id",uid,minimum=1,timeout=4))
    inlet=lsl.StreamInlet(match,max_buflen=8,max_chunklen=chunk,recover=False,processing_flags=0)
    inlet.open_stream(timeout=5)
    if not outlet.wait_for_consumers(4):
        raise RuntimeError("no_lsl_client")
    header=inlet.info(timeout=3)
    names,received_units=descriptor(header)
    if (header.source_id()!=uid or header.desc().child_value("origin")!=origin or
            layout(names[:61],received_units[:61],header.nominal_srate(),historical)
            or names[61:]!=["index","marker"] or tuple(received_units[:61])!=units):
        raise ValueError("metadata_mismatch")
    guard=Guard(uid)
    decoder=Decoder(model,stops) if historical else None
    predictions, pulses,markers=[],[],{}
    sent=0
    lag=[]
    clock=lsl.local_clock()+.15
    trace=folder/(label+"-timing.ndjson")
    counts=Counter()
    with trace.open("x") as log:
        for block_no,i in enumerate(range(0,total,chunk),1):
            j=min(i+chunk,total)
            idx=np.arange(i,j,dtype=np.float64)
            packet=np.empty((j-i,63),dtype=np.float64)
            packet[:,:61]=data[:,i:j].T
            packet[:,61]=idx
            packet[:,62]=[marks.get(k,0) for k in range(i,j)]
            source=clock+(idx+1)/FS
            while (wait:=source[-1]-lsl.local_clock())>0:
                time.sleep(wait)
            outlet.push_chunk(packet,timestamp=source.tolist(),pushthrough=True)
            sent+=len(packet)
            pieces=[]
            times=[]
            while len(times)<len(packet):
                samples,ts=inlet.pull_chunk(timeout=1.0,max_samples=len(packet)-len(times))
                if not len(ts):
                    raise TimeoutError(guard.fail("disconnect"))
                pieces.extend(samples)
                times.extend(ts)
            arrived=lsl.local_clock()
            received=np.asarray(pieces,dtype=float)
            if not np.array_equal(received[:,61],idx):
                raise ValueError("index_corruption")
            if not np.allclose(times,source,atol=1e-6,rtol=0):
                raise ValueError("sample_time_corruption")
            if not np.array_equal(received,packet,equal_nan=True):
                raise ValueError("signal_mismatch")
            if arrived<source[-1]:
                raise ValueError("early_release")
            lag.append((arrived-source[-1])*1000)
            eeg=received[:,:61].T
            for n in np.flatnonzero(received[:,62]):
                markers[i+int(n)]=int(received[n,62])
            if not historical:
                pulses.extend((i+np.flatnonzero(eeg[0])).tolist())
            finite=np.isfinite(eeg).all(axis=0)
            edges=[0,*(np.flatnonzero(finite[1:]!=finite[:-1])+1).tolist(),len(times)]
            for a,b in zip(edges,edges[1:]):
                x=eeg[:,a:b]
                quality=guard.observe(header.source_id(),i+a,times[a:b],x,inlet.samples_available())
                if quality not in ("ok","nonfinite"):
                    raise ValueError(quality)
                counts[quality]+=b-a
                if decoder:
                    block=SignalBlock(x,i+a,decoder.seq+1,FS,CHANNELS,units,"gdf_samples",
                                      "historical","measured",quality,quality!="ok",None)
                    for stop,pred,score,status in decoder.feed(block):
                        computed=lsl.local_clock()
                        command=pred if status=="ok" and score>=THRESHOLD else "REJECT"
                        predictions.append(dict(trial=stops[stop],sample=stop,score=score,prediction=pred,
                            command=command,quality=status,computed_s=computed,arrived_s=arrived,
                            sent_to_analysis_s=lsl.local_clock(),source_s=stop/FS,
                            replay_due_s=clock+stop/FS,model="tangent",origin=origin,
                            nature="estimated",assist="none",mode="cued",session=guard.session))
            print(json.dumps(dict(seq=block_no,first=i,stop=j,sample0_s=times[0],sampleN_s=times[-1],
                                  received_s=arrived,processed_s=lsl.local_clock(),
                                  valid=int(finite.sum()),queued=inlet.samples_available())),file=log)
            if block_no%128==0:
                log.flush()
    elapsed=lsl.local_clock()-clock
    inlet.close_stream()
    if sent!=total or markers!=marks or not historical and pulses!=[7,511,999]:
        raise ValueError("pulse_or_marker_loss")
    stats=dict(**guard.report(),status="PASS",origin=origin,kind=label,chunk=chunk,
               sampling_hz=FS,channels=list(CHANNELS),units=units,sample_clock=desc.child_value("clock"),
               lsl_clock="local_clock",source_start=0,device_ns=None,elapsed_s=elapsed,
               duration_s=total/FS,release_lag_ms=percentiles(lag),pulses=pulses,
               quality=dict(counts),markers=markers,packet_samples=sent)
    if historical:
        ref=list(prior.decisions(record,model,stops,chunk,False,{}))
        mismatches=0
        for actual,target in zip(predictions,ref,strict=True):
            if any(actual[k]!=target[k] for k in ("sample","prediction","command","quality")):
                mismatches+=1
        delta=max(abs(a["score"]-b["score"]) for a,b in zip(predictions,ref))
        stats.update(sha256=record.sha256,decisions=len(predictions),
                     rejected=sum(x["command"]=="REJECT" for x in predictions),mismatches=mismatches,
                     score_max_delta=delta,compute_ms=percentiles([(r["computed_s"]-r["arrived_s"])*1000 for r in predictions]),
                     sample_to_analysis_ms=percentiles([(r["sent_to_analysis_s"]-r["replay_due_s"])*1000 for r in predictions]))
        dump(folder/(label+"-pred.ndjson"),predictions)
        if mismatches or delta>1e-9 or len(predictions)!=18 or stats["rejected"]!={9:0,10:4}[run]:
            stats["status"]="FAIL"
    write_json(folder/(label+".json"),stats)
    print(label,stats["status"],sent,len(predictions),round(elapsed,4),flush=True)
    return stats


def execute(args):
    with lease(args.root),threadpool_limits(1),mne.use_log_level("ERROR"):
        cfg=args.out/"lsl_api.cfg"
        cfg.write_text("[ports]\nIPv6 = disable\n[multicast]\nResolveScope = machine\n"+
            ("[lab]\nSessionID = r3a"+uuid.uuid4().hex+"\n" if args.cmd=="lsl" else ""),encoding="ascii")
        os.environ["LSLAPICFG"]=str(cfg.resolve())
        import pylsl
        if args.cmd!="lsl":
            from .live import inspect
            return inspect(pylsl,args)
        reports=[replay(pylsl,args.out,None,None,None,{511:1},n,0) for n in (32,157)]
        if args.s2:
            model,fingerprint=prior.fit(args.s2,2)
            files=gdf.discover(args.s2,2,"MI")
            write_json(args.out/"model.json",fingerprint)
            with ThreadPoolExecutor(max_workers=4) as pool:
                runs=[]
                for k in (9,10):
                    record=File(files[k],2,k)
                    stops=prior.schedule(files[k],k)
                    marks={s:n for n,(s,_) in enumerate(prior.events(files[k]),1)}
                    for n in (32,157):
                        runs.append(pool.submit(replay,pylsl,args.out,record,model,stops,marks,n,k))
                reports.extend(f.result() for f in runs)
        write_json(args.out/"summary.json",reports)
        if any(r["status"]!="PASS" for r in reports):
            raise ValueError("file_regression")
        return {"liblsl":pylsl.library_version(),"runs":len(reports),"status":"PASS"}
