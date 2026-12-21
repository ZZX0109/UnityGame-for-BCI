"""Optional fixed-id, local-host, read-only receiver. No discovery-based auto selection."""
import socket
import math
import time
import numpy as np
from .contract import obj,write_json,dump
from .streams import layout,descriptor,choose,Guard,percentiles
from signal_connector import SignalBlock

class ReadOnly:
    def __init__(self,inlet,header,config,*,simulation=False):
        self.inlet=inlet
        declared=header.desc().child_value("origin")
        if (simulation and declared!="sim") or (not simulation and declared in ("sim","historical","replay","synthetic")):
            raise ValueError("origin_mismatch")
        self.simulation=simulation
        self.uid=header.uid()
        self.guard=Guard(self.uid)
        self.kind=config["kind"]
        self.hz=header.nominal_srate()
        self.clock=config["clock"]
        self.channels,self.units=descriptor(header)
        if header.type()!=self.kind or header.source_id()!=config["source_id"]:
            raise ValueError("source_changed")
        self.mapping=config["mapping_verified"]
        if self.channels!=config["channels"] or self.units!=config["units"] or self.hz!=config["hz"]:
            raise ValueError("hardware_configuration_mismatch")
        self.issue=layout(self.channels,self.units,self.hz) if self.kind=="EEG" else "not_raw_eeg"
        if self.kind=="EEG" and not self.issue and not self.mapping:
            self.issue="electrodes_not_verified"
        if self.kind=="Intent":
            if len(self.channels)!=1:
                raise ValueError("expected_class_only")
        elif self.hz<=0 or not math.isfinite(self.hz):
            raise ValueError("missing_sample_rate")
        self.timestamps=[]
        self.lag=[]
        self.first=0
        self.seq=0
        self.estimated_missing=0

    def close(self):
        self.inlet.close_stream()
        self.guard.pending=False

    def health(self):
        # With no acquisition counter the exact loss is not observable from LSL timestamps.
        return dict(self.guard.report(),lost=None,estimated_missing_by_time=self.estimated_missing,
                    sample_index="receiver_count",device_ns=None)

    def blocks(self,size):
        if self.kind=="Intent":
            raise ValueError("not_raw_eeg")
        while True:
            before=time.perf_counter_ns()
            rows,ts=self.inlet.pull_chunk(timeout=1.,max_samples=size,min_samples=1)
            received=time.perf_counter_ns()
            if not len(ts):
                raise TimeoutError(self.guard.fail("disconnect"))
            array=np.asarray(rows,dtype=float).T
            # Source LSL time, not necessarily the device oscillator. Never fabricate device_ns.
            previous=self.guard.time
            spacing=np.diff([previous,*ts] if previous is not None else ts)
            backlog=self.inlet.samples_available()
            header=self.inlet.info(timeout=1.)
            if header.uid()!=self.uid:
                raise ValueError(self.guard.fail("source_changed"))
            names,units=descriptor(header)
            if names!=self.channels or array.ndim!=2 or array.shape[0]!=len(names):
                raise ValueError(self.guard.fail("channel_order"))
            if units!=self.units or header.nominal_srate()!=self.hz:
                raise ValueError(self.guard.fail("units_or_rate_changed"))
            status=self.guard.observe(header.uid(),self.first,ts,array,backlog,
                                      max(1,int(self.hz*8)))
            if np.any(spacing>1.5/self.hz):
                self.estimated_missing+=sum(round(g*self.hz)-1 for g in spacing if g>1.5/self.hz and np.isfinite(g))
                if status=="ok":
                    status=self.guard.fail("timestamp_gap")
                    self.guard.good-=len(ts)
            if status in ("source_changed","overflow","clock_backwards","invalid_timestamp",
                          "duplicate_timestamp","shape_mismatch"):
                raise ValueError(status)
            self.seq+=1
            self.timestamps.append(dict(session=self.guard.session,seq=self.seq,first=self.first,
                raw_time=list(ts),raw_unit="s",raw_clock=self.clock,n=len(ts),arrived_ns=received,
                read_started_ns=before,device_ns=None,quality=status,queued=backlog,
                window_ready=bool(self.guard.valid_run>=2*self.hz)))
            self.lag.append((time.perf_counter_ns()-received)/1e6)
            yield SignalBlock(array,self.first,self.seq,self.hz,tuple(self.channels),tuple(self.units),
                              self.clock,"sim" if self.simulation else "live",
                              "preset" if self.simulation else "measured",status,status!="ok",None)
            self.first+=len(ts)


def allowed(cfg):
    if (cfg.get("approved_read_only") is not True or not cfg.get("source_id")
        or not cfg.get("operator_approval") or not cfg.get("channels") or not cfg.get("units") or
        not cfg.get("clock") or cfg.get("kind") not in ("EEG","EMG","Intent")
        or type(cfg.get("mapping_verified"))!=bool or type(cfg.get("seconds")) not in (int,float)
        or not 0<cfg["seconds"]<=60):
        raise PermissionError("local read-only authorization and fixed configuration required")


def inspect(lsl,args):
    sources=[r for r in lsl.resolve_streams(wait_time=1.5)
             if r.hostname().casefold()==socket.gethostname().casefold()]
    if args.cmd=="probe":
        result=dict(scope="machine",local_streams=len(sources),eeg=sum(s.type()=="EEG" for s in sources),
                    opened=0,device_validation="NOT RUN")
        write_json(args.out/"probe.json",result)
        return result
    cfg=obj(args.config)
    allowed(cfg)
    match=choose([s for s in sources if s.source_id()==cfg["source_id"] and s.type()==cfg["kind"]])
    inlet=lsl.StreamInlet(match,max_buflen=8,recover=False,processing_flags=0)
    logs=[]
    try:
        inlet.open_stream(timeout=3)
        adapter=ReadOnly(inlet,inlet.info(timeout=2),cfg)
        deadline=time.monotonic()+cfg["seconds"]
        if adapter.kind=="Intent":
            while time.monotonic()<deadline:
                row,ts=inlet.pull_sample(timeout=1.)
                if row is None:
                    raise TimeoutError(adapter.guard.fail("disconnect"))
                if inlet.info(timeout=1.).uid()!=adapter.uid:
                    raise ValueError(adapter.guard.fail("source_changed"))
                if (row[0] not in ("CLOSE","OPEN","REST","REJECT","STOP","HOLD") or
                        not math.isfinite(ts) or (logs and ts<=logs[-1]["raw_time"])):
                    raise ValueError(adapter.guard.fail("invalid_intent"))
                adapter.guard.good+=1
                adapter.guard.next+=1
                logs.append(dict(v="r3/1",session=adapter.guard.session,trial="probe",stream="intent",
                    kind="intent",source="live",nature="estimated",assist="none",hand="none",valid=True,
                    ref=None,command=row[0],model="external",score=None,t_us=round(ts*1e6),seq=len(logs),
                    clock=adapter.clock,raw_time=ts,raw_unit="s",raw_clock=adapter.clock,
                    arrived_ns=time.perf_counter_ns(),alignment="unsynced"))
            dump(args.out/"intent.ndjson",logs)
            if logs:
                from .fusion import run
                dump(args.out/"decisions.ndjson",run(logs,"E"))
        else:
            for block in adapter.blocks(32):
                # Only quality counters leave the adapter. No live model without site validation.
                if time.monotonic()>=deadline:
                    break
        result=dict(kind=adapter.kind,model_enabled=False,compatibility=adapter.issue or "layout_only",
                    stats=adapter.health(),intent_rows=len(logs),timing_ms=percentiles(adapter.lag),
                    clock=adapter.clock,alignment="unmapped",origin="live",raw_saved=False)
    finally:
        if "adapter" in locals():
            dump(args.out/"source-times.ndjson",adapter.timestamps)
            write_json(args.out/"health.json",adapter.health())
        inlet.close_stream()
    write_json(args.out/"read-only.json",result)
    return result
