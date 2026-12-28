"""Exercise the actual inlet on an isolated synthetic source using the real LSL library."""
import argparse
import os
from pathlib import Path
import sys
import uuid
import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parents[2]))
from Tools.R3A.streams import lease,CHANNELS,choose
from Tools.R3A.live import ReadOnly
from Tools.R3A.contract import fresh,dump,write_json


def main(root,out):
    fresh(out)
    with lease(root):
        config=out/"lsl_api.cfg"
        session="test"+uuid.uuid4().hex
        config.write_text("[multicast]\nResolveScope = machine\n[lab]\nSessionID = "+session+"\n")
        os.environ["LSLAPICFG"]=str(config.resolve())
        import pylsl
        info=pylsl.StreamInfo("test-only","EEG",61,512,"double64",session)
        info.desc().append_child_value("origin","sim")
        node=info.desc().append_child("channels")
        for ch in CHANNELS:
            item=node.append_child("channel")
            item.append_child_value("label",ch)
            item.append_child_value("unit","uV")
        sender=pylsl.StreamOutlet(info)
        s=choose(pylsl.resolve_byprop("source_id",session,minimum=1,timeout=3))
        inlet=pylsl.StreamInlet(s,recover=False,processing_flags=0)
        inlet.open_stream(timeout=3)
        try:
            if not sender.wait_for_consumers(3):
                raise RuntimeError("no_consumer")
            header=inlet.info(timeout=3)
            cfg=dict(kind="EEG",mapping_verified=False,channels=list(CHANNELS),units=["uV"]*61,
                     hz=512,clock="synthetic_samples",source_id=session)
            try:
                ReadOnly(inlet,header,cfg)
                raise AssertionError("fixture must not masquerade as a live device")
            except ValueError as e:
                if str(e)!="origin_mismatch":
                    raise
            adapter=ReadOnly(inlet,header,cfg,simulation=True)
            start=pylsl.local_clock()-5
            # Transport test, not paced. Two isolated faults, then an exact clean two-second interval.
            rng=np.random.default_rng(42)
            count=0
            blocks=adapter.blocks(32)
            for i in range(36):
                pos=32*i+(1 if i>=2 else 0)
                ts=start+(pos+np.arange(32))/512
                arr=rng.normal(size=(32,61))
                if i==3:
                    arr[12,7]=np.nan
                sender.push_chunk(arr,timestamp=ts.tolist())
                received=0
                while received<32:
                    b=next(blocks)
                    n=b.data.shape[1]
                    if (b.origin!="sim" or b.nature!="preset" or b.first!=count or b.device_ns is not None
                            or not np.array_equal(b.data.T,arr[received:received+n],equal_nan=True)):
                        raise ValueError("bad_signal_block")
                    count+=n
                    received+=n
            summary=adapter.health()
            dump(out/"audit.ndjson",adapter.timestamps)
            if (count!=1152 or summary["estimated_missing_by_time"]!=1 or summary["lost"] is not None
                    or summary["reasons"]!={"nonfinite":1,"timestamp_gap":1}
                    or not adapter.timestamps[-1]["window_ready"] or adapter.timestamps[-2]["window_ready"]):
                raise ValueError(summary)
            summary.update(status="PASS",source="sim",nature="preset",hardware="NOT RUN",
                           live_mislabelling_blocked=True,clean_samples=adapter.guard.valid_run)
            write_json(out/"result.json",summary)
            print(summary)
        finally:
            inlet.close_stream()


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--root",type=Path,required=True)
    p.add_argument("--out",type=Path,required=True)
    args=p.parse_args()
    main(args.root,args.out)
