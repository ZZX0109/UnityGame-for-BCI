"""Offline component timings. Rendering measures canvas/DOM submission only."""

from time import perf_counter_ns
from pathlib import Path
import sys
import shutil
import json
import numpy as np
from playwright.sync_api import sync_playwright
from emg import synthetic, fit_fixture, feature
from soft import simulate
from trial import revision, dump


def stats(ms):
    return dict(n=len(ms), median_ms=np.median(ms), p95_ms=np.percentile(ms, 95))


def run(report, out):
    page = Path(report) / "index.html"
    if revision() not in page.read_text(encoding="utf8"):
        raise ValueError("regenerate report at current SHA")
    model = fit_fixture()
    frame = synthetic(55).x[:200]
    entry = feature(frame)[None, :]
    result = dict(sha=revision())
    for key, fn in [
        ("feature_200x8", lambda: feature(frame)),
        ("infer_one", lambda: model.infer(entry)),
    ]:
        samples = []
        for i in range(1020):
            t = perf_counter_ns()
            fn()
            if i >= 20:
                samples.append((perf_counter_ns() - t) / 1e6)
        result[key] = stats(samples)
    result["solver_p95_ms_85steps"] = {
        task: simulate(task, record=False)[1]["p95_ms"]
        for task in ("sponge", "towel", "page", "rope")
    }
    with sync_playwright() as pw:
        b = pw.chromium.launch(executable_path=shutil.which("chromium"), headless=True)
        p = b.new_page()
        p.set_content(page.read_text(encoding="utf8"))
        p.wait_for_selector("nav button")
        result["browser"] = b.version
        for group in ["A", "C", "E", "F"]:
            samples = p.evaluate(
                """id=>{
                choose(id);const times=[];
                for(let i=0;i<120;i++){
                    k=i%frames.length;
                    const t=performance.now();draw();
                    if(i>=20)times.push(performance.now()-t)
                }
                return times
            }""",
                group,
            )
            result["submit_" + group] = stats(samples)
        b.close()
    dump(out, result)
    print(json.dumps(result))


if __name__ == "__main__":
    run(*sys.argv[1:])
