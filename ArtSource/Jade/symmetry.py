from geom import *
center=np.array([518.5,533.,308.])
unit=lambda a: a/np.linalg.norm(a)
X=unit(np.array([1.,.1065,.044]))
Y=unit(np.array([-X[1],X[0],0.]))
Z=np.cross(X,Y)
M=np.stack([X,Y,Z])
def normalized(q):return (q-center)@M.T
def native(p):return p@M+center
def lids(r):
 a=(r-103.96)/45.12
 b=np.maximum(0.,1.-a*a)**.84
 line=0.*a-.155
 return line-b*(14.9-.82*a),line+b*(12.88-.7*a),a
def surf(r,y):
 u=r-103.96
 return 7.13-.281*u-.00875*u*u-.00534*(y+.92)**2
def eye_relief(r,v):
 top,bot,a=lids(r);sep=np.maximum(top-v,v-bot)
 edge=np.maximum(0,np.abs(r-103.96)-45.12)
 z=np.hypot(edge,np.maximum(0,sep))+np.minimum(sep,0)
 upper=ss((top+bot-2*v+2)*.25);b=ss((1.12-abs(a))/.33)
 h=surf(r,v)-3.7+(5.33+1.23*upper)*ss((z+3.35)/5.14)
 h+=upper*b*(1.29*np.exp(-((z-4.8)/4.)**2)-1.14*np.exp(-((z-11)/3.05)**2))
 h+=b*(1.-upper)*1.1*np.exp(-((z-3)/2.8)**2)
 return h,ss((22.+4*upper-z)/(17.+3*upper))
if __name__=='__main__':
 print(normalized(frame(raw('finish')[raw('landmarks')])).round(2))
 from scipy.spatial import cKDTree
 from scipy.interpolate import RBFInterpolator
 from scipy.ndimage import gaussian_filter1d
 orig=raw('finish');id0=raw('landmarks')
 before=normalized(frame(orig[id0]))
 def target_pairs(b):
  t=b.copy()
  for i,j in [(0,3),(1,2),(5,6),(7,8),(9,10)]:
   mean=(b[i]*[-1,1,1]+b[j])*.5
   t[i]=mean*[-1,1,1];t[j]=mean
  for i in [4,11,12]:t[i,0]=0
  return t
 t=target_pairs(before)
 # Remove canthal tilt in head-local coordinates. Keep the measured aperture width and depth.
 t[:4,1]=-.155
 x,y,d=normalized(frame(orig)).T
 sel=np.flatnonzero((abs(x)<253)&(y>-311)&(y<377)&(d>-218))
 Q=np.asarray([x[sel],y[sel],d[sel]]).T.copy()
 unwarped=Q.copy()
 # Interpolate measured offset pairs on the facial surface. The background anchors leave the hair and ears alone.
 outer=np.array([(x,y) for x in (-213,210) for y in [-190,-100,20,120,218,310]]+[(x,y) for y in [-238,353] for x in [-150,-60,0,60,150]]+[(0,12),(-48,94),(47,94),(0,166),(-143,145),(139,146),(-136,-87),(129,-80)])
 ctl=np.vstack([before[:,:2],outer])
 dst=np.vstack([t[:,:2]-before[:,:2],np.zeros_like(outer)])
 off=RBFInterpolator(ctl,dst,kernel='thin_plate_spline')(Q[:,:2])
 edge=ss((Q[:,2]+147)/100)*ss((228-abs(Q[:,0]))/55)*mask(Q[:,1],-283,-148,320,365)
 Q[:,:2]+=off*edge[:,None]
 # Equalize the two depth fields in a head-local frame. No 2D retouching.
 def fit(xy,pts):
  tree=cKDTree(pts[:,:2]);dd,ind=tree.query(xy,k=14,workers=4)
  samp=pts[ind];B=np.concatenate([samp[:,:,:2]-xy[:,None],np.ones((*ind.shape,1))],axis=-1)
  W=1./(1.95+dd**2);Bt=B.transpose(0,2,1)*W[:,None]
  return (np.linalg.solve(Bt@B+np.eye(3)*1.e-5,Bt@samp[:,:,2:3]))[:,2,0],dd[:,0]
 s=Q[(Q[:,2]>-102)&(abs(Q[:,0])<204)&(Q[:,1]>-227)&(Q[:,1]<349)]
 i=np.flatnonzero((Q[:,2]>-97)&(abs(Q[:,0])<198)&(Q[:,1]>-210)&(Q[:,1]<337))
 uv=Q[i,:2];z=Q[i,2]
 da,dist=fit(uv,s);db,dist2=fit(uv*[-1.,1.],s)
 fac=ss((199-abs(uv[:,0]))/39)*mask(uv[:,1],-210,-155,282,337)*ss((z+97)/57)*ss((10.-dist2)/6.)
 dz=.5*(da+db)-z
 Q[i,2]+=np.clip(dz,-10.,10.)*fac
 # Continuous identical landmark loops on both eyes. Preserve per-side fold transition outside the aperture.
 X0,Y0,Z0=Q.T
 for side in [-1,1]:
  I=np.flatnonzero((abs(X0-side*104)<74)&(abs(Y0)<62)&(Z0>-92))
  h,w=eye_relief(abs(X0[I]),Y0[I])
  Q[I,2]+=w*(h-Q[I,2])
 # Preserve the changing slope of the closed lip line sampled on the scan.
 area=(abs(X0)<76)&(Y0>188)&(Y0<242)&(Z0>-11)
 r=abs(X0[area]);a=Y0[area]-(214.9+3.25*np.exp(-(r/13.)**2)-1.7*np.exp(-((r-23)/12.)**2))
 Q[area,2]+=ss((75.-r)/18.)*(-3.5*np.exp(-(a/2.4)**2)+1.15*np.exp(-((a+6.)/5)**2)+.8*np.exp(-((a-6.)/4.4)**2))
 # Tie the chosen anatomical points to the symmetric target. All adjustments have a soft radial blend.
 corr=np.searchsorted(sel,id0);assert np.all(sel[corr]==id0)
 for j,k in enumerate(corr):
  h=np.linalg.norm(Q-Q[k],axis=1)
  Q+=(t[j]-Q[k])*ss(1-h/(9 if j<4 else 18))[:,None]
 # Brow paths are derived from a shared measured arch. Root depth is fitted on both sides.
 rng=np.random.default_rng(7243)
 from scipy.interpolate import CubicSpline
 arc=CubicSpline([0,.22,.47,.72,.88,1],[-55,-61,-65,-65.,-62,-56],bc_type='natural')
 u=rng.uniform(0,.99,(235,1));ts=np.linspace(0.,1.,13)[None,:];delta=rng.uniform(-1,1,(len(u),1))
 p=u+(ts-.47)*rng.uniform(.069,.203,(len(u),1))*(.41+.59*ss(u/.31))
 h=38.+143*p
 v=arc(p)+delta*(6.+3*np.sin(u*3))*ss((1.11-u)/.38)+rng.uniform(7,15,(len(u),1))*(.57-ts)*(1.-u)+1.2*np.cos(5*ts)
 skin=Q[(Q[:,2]>-91)&(Q[:,1]>-117)&(Q[:,1]<-29)]
 def depth(sign):
  return fit(np.stack([h*sign,v],axis=-1).reshape((-1,2)),skin)[0].reshape(h.shape)
 b=.5*(depth(1)+depth(-1))+np.sin(ts*np.pi)*rng.uniform(1.2,2.25,(len(u),1))-.5
 widths=(.08+.311*(1-ts**1.65))*ss((1.-u)/.27)+.031
 np.save(WORK/'arches.npy',np.stack([h,v,b,widths],axis=-1).astype('f'))
 after=orig.copy();after[sel]=world(native(Q))
 np.save(WORK/'balanced.npy',after)
 print('max landmark error in mm',np.abs(normalized(frame(after[id0]))-t).max()*scale*1000)
 print('adjustments (mm)',np.round(np.linalg.norm(t-before,axis=1)*scale*1000,3))
 print('face all changes mm',np.percentile(np.linalg.norm(Q-unwarped,axis=1)*scale*1000,[50,95,99,100]))
