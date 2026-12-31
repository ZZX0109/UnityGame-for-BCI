"""Jade 04: round almond opening with a softly descending lateral canthus.
Reference is visual only. All surfaces and iris attributes are model-space data.
"""
from ocular03 import *
import ocular03 as prev
CACHE=WORK/'eye04'
OUTPUT=DEST/'Eyes04'
for folder in (CACHE,OUTPUT):folder.mkdir(exist_ok=True)
TAIL=1.85
GAZE_Y=-3.26
def load04(name):
 if name in ('opening','sculpted'):return np.load(CACHE/(name+'.npy'))
 return load03(name)
def corner(a):
 return HEIGHT+TAIL*ss((a+1.)*.5)
def lids(r):
 a=(r-C)/W
 b=np.maximum(0.,1.-a*a)
 # Rise earlier on the nasal side. Taper gently to a lower temporal corner.
 top=corner(a)-b**.665*(19.55-2.04*a+1.45*a*a+.21*np.exp(-((a+.31)/.41)**2))-1.12*np.exp(-((a-.52)/.26)**2)*b**.5+2.24*np.exp(-((a+.904)/.072)**2)*b**.4
 # Softer, broad plateau under the iris. Carry it out through the lateral third.
 bot=corner(a)+b**.787*(15.12+1.5*a+2.38*np.exp(-((a-.36)/.63)**2)+2.78*a*a)+1.84*b**.38*np.exp(-((a+.936)/.074)**2)
 return top,bot,a
def sclera(r,v):
 x=r-IRIS;y=v-GAZE_Y
 rho=np.hypot(x/.986,y)
 # Shared binocular axis, gradual iris-to-sclera transition and a wet limbus.
 tear=r-(C-W)
 pad=.69*np.exp(-((tear-3.6)/3.34)**2-((v-.86)/2.27)**2)-.45*np.exp(-((tear-7.55+.085*(v-1.)**2)/1.64)**2-((v-.2)/4.4)**2)
 # Keep the anterior profile strictly convex through both specular lobes.
 zx=3.53*(np.hypot(1.,x/10.28)-1.)+.000209*np.maximum(0,x)**3
 zy=6.19*(np.hypot(1.,y/14.12)-1.)
 shape=12.22-zx-zy-.048*np.exp(-((rho-21.2)/1.79)**2)
 # Match the curved orbital opening at both commissures.
 return shape+(surf(r,v)-shape)*ss((abs(r-C)-34.6)/12.1)+pad
def fold_distance(a):
 # A short fold appears above the inner corner, opening through the outer half.
 return 8.22+2.92*a+1.61*np.exp(-((a-.02)/.69)**2)-1.12*ss((a-.64)/.35)
def surface_layers(r,v):
 t,b,a=lids(r)
 d1=t-v;d2=v-b
 ext=np.maximum(0.,abs(r-C)-W)
 d=np.maximum(d1,d2)
 z=np.minimum(0,d)+np.hypot(np.maximum(0,d),ext)
 up=ss(.5+(.5*(t+b)-v)/(5.2+19.8*ss((abs(a)-.83)/.25)))
 mid=ss((1.075-abs(a))/.38)
 arc=ss((a+1.01)/.34)*ss((1.04-a)/.25)
 roll=surf(r,v);full=sclera(r,v)-roll
 depth=roll-4.14+(5.76+1.22*up)*ss((z+2.49)/3.91)
 depth+=full*np.exp(-((z-.47)/4.4)**2)*.9
 depth+=up*mid*(1.52*np.exp(-((z-3.66)/4.45)**2)+.44*np.exp(-((z-1.47)/1.31)**2))
 # Retain a thin convex rim, a shallow groove, and the orbicularis roll beneath.
 lower=1.-up
 depth+=lower*mid*(.82*np.exp(-((z-2.89)/3.15)**2)+.38*np.exp(-((z-1.04)/1.14)**2)-.22*np.exp(-((z-5.72)/2.17)**2))
 depth+=lower*mid*(.88*np.exp(-((z-9.25)/6.27)**2)-.24*np.exp(-((z-16.)/4.25)**2))
 depth+=mid*up*ss((z-2.6)/13.)*(1.62+.119*z)
 crease=z-fold_distance(a)
 contour=up*arc*(-3.56*np.exp(-((crease+.25)/1.88)**2)+.81*np.exp(-((crease-3.61)/3.76)**2)+.35*np.exp(-((crease+3.56)/2.54)**2))
 # Blend to the unchanged high-resolution orbital surface beyond the lid fold.
 edge=ss((22.8+2.1*up-z)/(16.42+.64*up))*ss((1.23-abs(a))/.212)
 return depth,depth+contour,edge
def prepare():
 p=load03('sculpted')
 q=normalized(frame(p))
 I=np.flatnonzero((abs(abs(q[:,0])-C)<61)&(q[:,1]>-49)&(q[:,1]<42)&(q[:,2]>-83))
 ref=q[I].copy()
 x,v0,z0=ref.T
 r=abs(x)
 a=(r-C)/W
 protection=ss((61.-abs(r-C))/7.)*ss((42.-v0)/8.)*ss((49+v0)/9.)*ss((z0+83)/29.)
 # Make the 03 upper/lower rim vertices follow the new arc without moving fixed landmarks.
 t0,b0,_=prev.lids(r);t,b,_=lids(r)
 shift=corner(a)-HEIGHT
 side=ss((a+.98)/.3)*ss((.99-a)/.25)
 v=v0+protection*(shift*ss((29.-abs(v0))/22.)+side*((t-t0-shift)*ss((26.-abs(v0-t0))/21.)*ss((3.-v0)/10.)+(b-b0-shift)*ss((22.-abs(v0-b0))/18.)*ss((4.+v0)/10.)))
 # Fit the orbital support to the same original points used for the 03 layer.
 from scipy.spatial import cKDTree
 from scipy.ndimage import gaussian_filter,map_coordinates
 u=normalized(frame(raw('balanced')))
 skin=u[(abs(abs(u[:,0])-C)<103)&(abs(u[:,1])<88)&(u[:,2]>-105)]
 tree=cKDTree(np.stack([abs(skin[:,0]),skin[:,1]],axis=1))
 grid=np.mgrid[3:207,-83:84].reshape(2,-1).T
 ds,idx=tree.query(grid,k=8,workers=4)
 wt=1./(ds**2+1.51)
 data=((skin[idx,2]*wt).sum(axis=1)/wt.sum(axis=1)).reshape(204,167)
 smooth=map_coordinates(gaussian_filter(data,[7.,8.6]),[r-3,v+83],order=3)
 opening,sculpted,w=surface_layers(r,v)
 border=ss((31.-np.maximum(t-v,v-b))/11.)*ss((1.27-abs(a))/.165)*protection
 f=load03('tri')
 roi=(abs(abs(q[:,0])-C)<70)&(abs(q[:,1])<50)&(q[:,2]>-81)
 f=f[roi[f].all(1)]
 ids=raw('landmarks')[:4];loc=np.searchsorted(I,ids)
 for name,z in [('opening',opening),('sculpted',sculpted)]:
  k=np.stack([x,v,z0+border*((smooth+w*(z-smooth))-z0)],axis=1)
  # Preserve width and the exact lateral canthus height on both sides.
  for i in loc:
   sign=np.sign(k[i,0]);lateral=abs(k[i,0])>C
   tip=C+(W if lateral else -W)
   h=HEIGHT+TAIL*int(lateral)
   target=np.array([sign*tip,h,surface_layers(tip,h)[1]])
   k+=(target-k[i])*ss(1.-np.linalg.norm(k[i]-k,axis=1)/5.3)[:,None]
  changed=np.any(k!=ref,axis=1)
  m=p.copy();m[I[changed]]=world(native(k[changed]))
  pts=normalized(frame(m))
  v1,v2,v3=pts[f].transpose(1,0,2)
  turn=np.cross(v2-v1,v3-v1)[:,2]
  print(name,'projected folds',int((turn>=0).sum()),'max',turn.max(), 'changed',np.count_nonzero((m!=p).any(1)))
  assert np.isfinite(m).all() and turn.max() < -1.e-6
  np.save(CACHE/name,m)
 print('canthi',pts[ids]*scale*1000)
 u=np.linspace(-1,1,1001)
 t,b,_=lids(C+W*u);t0,b0,_=prev.lids(C+W*u)
 print('height, max lower descent vs 03, corner descent',np.array([max(b-t),max(b-b0),TAIL])*scale*1000)
if __name__=='__main__':prepare()
