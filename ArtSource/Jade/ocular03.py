"""Jade 03. Head-local binocular fit with a lateral lower-lid descent and continuous upper tarsal fold."""
from symmetry import *
import json
CACHE=WORK/'eye03'
OUTPUT=DEST/'Eyes03'
OUTPUT.mkdir(exist_ok=True)
C=103.96
W=46.76
HEIGHT=-.155
IRIS=102.35
GAZE_Y=-1.94
def extend03(p):
 for j in [0,1]:
  indices=np.load(CACHE/f'pairs{j}.npy')
  p=np.vstack([p,p[indices].mean(axis=1)])
 return p
def load03(name):
 if name in ('raw','clean','finish','balanced'):return extend03(raw(name))
 return np.load(CACHE/(name+'.npy'))
def lids(r):
 a=(r-C)/W
 t=np.maximum(0.,1.-a*a)
 # Ear side is a>0 on both eyes. Horizontally aligned canthi.
 top=HEIGHT-t**.825*(16.04-2.13*a+.32*np.exp(-((a+.39)/.45)**2))
 bottom=HEIGHT+t**.847*(13.28+2.89*a+2.74*np.exp(-((a-.39)/.659)**2))
 return top,bottom,a
def surf(r,v):
 u=r-C
 return 7.32-.267*u-.00847*u*u-.00557*(v+.86)**2
def sclera(r,v):
 du=r-IRIS;dv=v-GAZE_Y
 sr=(du/.98)**2+dv**2
 # Central slope cancellation aligns the two corneal axes, including catchlight direction.
 return surf(r,v)+3.45*np.exp(-sr/16.9**2)+(.238*du-.012*dv)*ss((24.8-np.sqrt(sr))/16.4)-.172*np.exp(-((np.sqrt(sr)-19.1)/1.53)**2)
def fold_distance(a):
 return 9.83+2.88*a+1.67*np.exp(-((a-.13)/.74)**2)
def surface_layers(r,v):
 top,bot,a=lids(r)
 dist0=top-v;dist1=v-bot
 e=np.maximum(0,abs(r-C)-W)
 margin=np.maximum(dist0,dist1)
 z=np.minimum(0,margin)+np.hypot(np.maximum(margin,0),e)
 up=ss(.5+(.5*(top+bot)-v)/(4.+17*ss((abs(a)-.91)/.23)))
 mid=ss((1.076-abs(a))/.36)
 brow=ss((a+.98)/.38)*ss((1.065-a)/.32)
 roll=surf(r,v)
 globe=sclera(r,v)
 # Create a rounded lip at the ocular rim, and a slim tear meniscus seat.
 baseline=roll-4.05
 base=baseline+(5.53+1.08*up)*ss((z+2.36)/3.65)
 base+=(globe-roll)*np.exp(-((z-.51)/3.6)**2)*.8
 base+=up*mid*(1.26*np.exp(-((z-3.35)/3.7)**2)+.34*np.exp(-((z-1.4)/1.11)**2))
 base+=(1-up)*mid*(1.02*np.exp(-((z-3.18)/3.74)**2)+.29*np.exp(-((z-1.16)/.94)**2)-.46*np.exp(-((z-9.4)/3.75)**2))
 # The upper lid has two actual slopes and a recessed fold, continuing into the upper orbital plane.
 s=z-fold_distance(a)
 pad=mid*up*ss((z-3.)/13.)*(1.38+.11*z)
 base+=pad
 sculpt=base+up*brow*(-3.2*np.exp(-((s+.09)/2.18)**2)+.50*np.exp(-((s-3.2)/3.5)**2)+.29*np.exp(-((s+3.82)/2.8)**2))
 edge=ss((18.8+5.6*up-z)/(16.05+2.61*up))*ss((1.22-abs(a))/.214)
 return base,sculpt,edge
def repair_inner_corner(q):
 # The scanned tear duct on the camera left doubles back in projection.
 # Relax just the folded patch, pin its boundary, then return the tear duct to its anchor.
 from scipy.sparse import coo_matrix,diags
 from scipy.sparse.linalg import spsolve
 n=len(raw('balanced'))
 x=q[:n].copy()
 region=(np.hypot(x[:,0]+58,x[:,1]+1.7)<18)&(x[:,2]>-12)
 f=raw('tri').reshape(-1,3)
 f=f[region[f].all(1)]
 ii,inv=np.unique(f.ravel(),return_inverse=True)
 ff=inv.reshape(-1,3)
 adj=coo_matrix((np.ones(ff.size),(ff.ravel(),ff[:,[1,2,0]].ravel())),shape=(len(ii),len(ii))).tocsr()
 lap=(diags(np.asarray(adj.sum(1)).ravel())-adj).tocsr()
 y=x[ii,:2].copy()
 solve=np.hypot(y[:,0]+58,y[:,1]+1.7)<7.
 y[solve]=spsolve(lap[solve][:,solve],-lap[solve][:,~solve]@y[~solve])
 ref=int(raw('landmarks')[1])
 pos=y[np.searchsorted(ii,ref)].copy()
 y+=ss(1.-np.linalg.norm(y-pos,axis=1)/13.)[:,None]*(x[ref,:2]-pos)
 dx=np.zeros((n,2),dtype='d')
 dx[ii]=y-x[ii,:2]
 q[:,:2]+=extend03(dx)
 return q
def prepare():
 p=load03('balanced')
 q=repair_inner_corner(normalized(frame(p)))
 I=np.flatnonzero((np.abs(np.abs(q[:,0])-C)<80)&(abs(q[:,1])<57)&(q[:,2]>-84))
 before=q[I].copy();r=np.abs(before[:,0]);v=before[:,1];z=before[:,2]
 ab=ss((abs(r-C)-19.)/26.)*ss((68-abs(r-C))/18.)*ss((39-abs(v))/24.)*ss((z+75)/31.)
 r+=np.sign(r-C)*ab*(W-45.05)
 base,sculpt,w=surface_layers(r,v)
 w*=ss((z+74)/29.)
 # Broad support surface fitted to the original sculpt outside the mobile lids.
 from scipy.spatial import cKDTree
 from scipy.ndimage import gaussian_filter,map_coordinates
 skin=q[:2499862]
 skin=skin[(abs(abs(skin[:,0])-C)<103)&(abs(skin[:,1])<88)&(skin[:,2]>-105)]
 tree=cKDTree(np.stack([abs(skin[:,0]),skin[:,1]],axis=1))
 grid=np.mgrid[3:207,-83:84].reshape(2,-1).T
 ds,idx=tree.query(grid,k=8,workers=4)
 f=1./(ds**2+1.51)
 data=((skin[idx,2]*f).sum(axis=1)/f.sum(axis=1)).reshape(204,167)
 smooth=map_coordinates(gaussian_filter(data,[7.,8.6]),[r-3,v+83],order=3)
 alpha=ss((75-abs(r-C))/19.)*ss((47.-abs(v))/18.)*ss((z+74)/35.)
 z=z+alpha*(smooth-z)
 ids=raw('landmarks')[:4]
 offsets=np.searchsorted(I,ids);assert np.array_equal(I[offsets],ids)
 out=[]
 for name,effect in [('opening',base),('sculpted',sculpt)]:
  k=np.stack([r*np.sign(before[:,0]),v,z+w*(effect-z)],axis=1)
  # Interpolated anchors on the same material points as 02, with a smooth falloff.
  for i in offsets:
   side=np.sign(k[i,0])
   target=[side*(C+W*np.sign(abs(k[i,0])-C)),HEIGHT,before[i,2]]
   radius=np.linalg.norm(k[i]-k,axis=1)
   k+=(np.array(target)-k[i])*ss(1-radius/7.25)[:,None]
  m=p.copy();m[I]=world(native(k))
  pts=normalized(frame(m))
  roi=(np.abs(abs(pts[:,0])-C)<70)&(abs(pts[:,1])<47)&(pts[:,2]>-81)
  f=load03('tri')
  f=f[roi[f].all(1)]
  a,b,c=pts[f].transpose(1,0,2)
  turn=np.cross(b-a,c-a)[:,2]
  print(name,'projected folds',int((turn>=0).sum()),'max',turn.max())
  assert turn.max() < -1.e-6
  np.save(CACHE/name,m)
  out.append(k)
 assert np.isfinite(out).all()
 print('peak fold depth',np.max(abs(out[1][:,2]-out[0][:,2]))*scale*1000, 'mm')
 r=C+W*np.linspace(-1,1,5001)
 t,b,a=lids(r)
 import symmetry
 t0,b0,_=symmetry.lids(C+45.12*np.linspace(-1,1,5001))
 print('width/height',np.array([2*W,(b-t).max(),(b0-t0).max()])*scale*1000, 'outer descent peak',np.max(b-b0)*scale*1000)
if __name__=='__main__': prepare()
