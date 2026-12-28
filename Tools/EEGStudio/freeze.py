"""Offline build only. Fit on S02 MI R1..6; save numeric arrays only."""
from pathlib import Path
import sys,json, numpy as np
from threadpoolctl import threadpool_limits
from r2_stream import fit,File,gdf
root=Path(sys.argv[1]);dst=Path(sys.argv[2]);dst.mkdir(parents=True,exist_ok=True)
with threadpool_limits(limits=1):
    (_,pipe,w),meta=fit(root,2)
    rec=File(gdf.discover(root,2,'MI')[1],2,1)
    meta['units']=list(rec.units)
    np.savez(dst/'s02.npz',w=w,mean=pipe[0].mean_,scale=pipe[0].scale_,coef=pipe[1].coef_,intercept=pipe[1].intercept_)
    (dst/'s02.json').write_text(json.dumps(meta,indent=2))
    print(meta['weights_sha256'],set(rec.units),meta['classes'])
