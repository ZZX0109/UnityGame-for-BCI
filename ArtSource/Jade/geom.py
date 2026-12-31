from pathlib import Path
import numpy as np
ROOT=Path(__file__).resolve().parents[3]/'LL01-Sculpt-Preview'
WORK=ROOT/'work/jade'
DEST=ROOT/'Jade'
FILE=ROOT/'work/newfemale'
scale=.348/1180
al,bt=np.deg2rad([37,14])
ca,sa,cb,sb=np.cos(al),np.sin(al),np.cos(bt),np.sin(bt)
basis=np.array([[ca,-sa,0],[-sa*sb,-ca*sb,-cb],[-sa*cb,-ca*cb,sb]])
flip=np.array([-1.,-1.,1.])
basis=basis*flip
origin=np.array([.034,-.020,1.497])*flip
shift=np.array([519,590,0])
def frame(v):return (v-origin)@basis.T/scale+shift
def world(u):return ((u-shift)*scale)@basis+origin
def raw(s):return np.load(WORK/(s+'.npy'))
def ss(x):
 v=np.clip(x,0.,1.);return v*v*(3-2*v)
def mask(x,a,b,c,d):return ss((x-a)/(b-a))*ss((d-x)/(d-c))
def cache():
 from scipy.spatial import cKDTree
 p=FILE/'HSR0028-Body-062_LOD0.obj'
 c=np.loadtxt(p,skiprows=8,max_rows=499914,usecols=range(1,7),dtype=np.float32)
 v=raw('raw')
 tree=cKDTree(c[:,:3]);ds,idx=tree.query(v,k=1,workers=6)
 print('Mapped reference color samples; distance mm',np.quantile(ds,[.5,.95,.999])*1000,flush=True)
 np.save(WORK/'rgb.npy',c[idx,3:])
if __name__=='__main__':cache()
