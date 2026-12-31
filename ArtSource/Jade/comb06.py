"""Swept scalp groom. Parametric spherical sections between measured hairline and the ponytail tie."""
from base06 import *
import bpy,tail06
def normalise(v):return v/np.maximum(1.e-10,np.linalg.norm(v,axis=-1,keepdims=True))
C0=np.array([0.,7.,1652.])
R=np.array([80.,101.,114.])
K=np.array([0.,91.,1732.])
D=np.array([0.,.95,.312]);A=normalise((K-C0)/R)
F=np.array([0.,-A[2],A[1]])
T=np.array([1.,0.,0.]);G=np.array([0.,-.312,.95])
def trace(surface,u,wave=1.,mask=False,drop=0.):
 # Guide on actual parametric face surface. First column is the meridian angle.
 line=np.array([[0.,1720.],[.182,1722.5],[.37,1722.],[.55,1717.],[.73,1709.],[.85,1703.],[1.,1692.],[1.13,1681.],[1.242,1671.],[1.31,1668.],[1.39,1657.],[1.45,1648.],[1.57,1641.],[1.693,1640.],[1.794,1645.],[1.891,1653.],[1.965,1655.],[2.03,1652.],[2.105,1644.],[2.16,1620.],[2.24,1603.],[2.28,1589.],[2.36,1587.],[2.50,1582.],[2.69,1579.],[np.pi,1576.]])
 if mask:
  j=np.arange(surface.shape[1])
  a=np.minimum(j,surface.shape[1]-j)
  merid=np.where(a<360,a*np.pi/720.,np.pi/2+(a-360)*np.pi/400.)
  gap=surface[:,:,2]-np.interp(merid,line[:,0],line[:,1])[None,:]
  return gap
 # Use length-like coordinates even under the ear.
 a=np.r_[0.,np.cumsum(np.linalg.norm(np.diff(line,axis=0)*[77.,1.],axis=1))]
 a*=np.pi/a[-1]
 v=abs(u)%np.pi;v=np.where(abs(u)>=np.pi-1e-7,np.pi,v)
 t=np.interp(v,a,line[:,0]);h=np.interp(v,a,line[:,1])
 h+=np.exp(-((v-.208)/.20)**2)*1.35*np.sign(u)
 h+=wave*(.54*np.sin(u*29.)+.39*np.cos(47.*u)+.19*np.sin(u*103.))
 h-=drop
 t+=.005*wave*np.sin(u*68)
 xj=np.where(t<=np.pi*.5,t*720/np.pi,360+(t-np.pi*.5)*400/np.pi)
 j=np.clip(xj.round().astype(int),0,560)
 unique=np.unique(j)
 roots=np.empty((len(u),3))
 for k in unique:
  ii=j==k
  for i in (k,min(560,k+1),max(0,k-1)):
   pts=surface[220:,i]
   val=np.stack([np.interp(h[ii],pts[:,2],p) for p in pts.T],axis=1)
   if i==k:
    base=val.copy();roots[ii]=base
   else:roots[ii]+=(val-base)*np.clip((xj[ii]-k)*np.sign(i-k),0.,1.)[:,None]
 roots[:,0]*=np.sign(u)
 return roots
def tuck(q):
 x,y,z=q.T
 # Allow the helical rim to be fully exposed on profile.
 x*=1.-.164*ease(y,6.,18.)*ease(y,54.,39.)*ease(z,1664.,1649.)*ease(z,1588.,1602.)
 return q
def path(roots,u,n,sh=0.,extra=0.,variation=0.,curl=0.,phase=0.):
 f=np.linspace(0.,1.,n)[None,:]
 v=(roots-C0)/R
 r=np.linalg.norm(v,axis=1)[:,None];v=v/r
 angle=np.arccos(np.clip(v@A,-1,1))[:,None]
 az=np.arctan2(v@T,v@F)[:,None]
 # Lift gently out of the hairline, carry broad natural waves into the tie.
 beta=az+.043*np.sin(u[:,None]*15+2.1*f+1.)*np.sin(f*np.pi)+.028*np.sin(f*np.pi*1.6)
 beta+=.20*np.sin(1.85*u[:,None]-.42)*np.sin(f*np.pi)*np.exp(-2.2*f)
 beta+=.305*np.tanh((u[:,None]-.14)*9.)*g(u[:,None],1.)*np.sin(f*np.pi)*np.exp(-2.*f)
 beta+=variation*np.sin(f*np.pi)+.006*np.sin(phase+14*f)+.16*f**3
 tang=np.sin(beta)[...,None]*T+np.cos(beta)[...,None]*F
 theta=lerp(angle,.135,f)
 theta+=sh*(1.-f)**2
 outer=np.sin(theta)[...,None]*tang+np.cos(theta)[...,None]*A
 amount=1.+.011*np.sin(15*u[:,None]+f*3)+ .009*np.sin(28*u[:,None]-.51+f*3.6)+.004*np.sin(83*u[:,None]+.36)
 amount+=.035*g(outer[:,:,1]+.26,.35)*ease(outer[:,:,2],.25,.86)
 amount-=.029*g(outer[:,:,1]+.64,.51)
 amount+=.038*g(outer[:,:,2]-.64,.30)*g(outer[:,:,1]-.1,.89)
 amount-=.056*g(outer[:,:,2]-.032,.24)*g(outer[:,:,1]-.1,.65)
 t=ease(f,0.,.221)
 power=lerp(r-.009,amount,ease(f,0.,.235))
 power+=(extra+.65*np.sin(f*11.+phase)+curl*np.sin(f*17.+phase))*.01*ease(f,0.,.125)*ease(f,1.,.8)
 q=C0+outer*R*power[...,None]
 # Keep the narrow occipital wedge close to the nape. Widen at the sides, above the ear.
 q[:,:,1]+=np.minimum(0.,outer[:,:,2])*.123*R[1]*t
 q[:,:,0]*=1.+.034*ease(outer[:,:,2],.09,.31)*ease(outer[:,:,2],.94,.7)
 q[:,:,1]-=4.2*ease(outer[:,:,1],.60,.96)*g(outer[:,:,2],.3)
 q[:,:,0]*=1.-.047*ease(outer[:,:,2],-.02,-.65)*t
 # the part tucked behind the ears
 q[:,:,1]+=ease(q[:,:,1],30.,57.)*ease(q[:,:,1],86.,71.)*ease(q[:,:,2],1660.,1635.)*9.*ease(f,0.,.17)
 q+=(roots-C0-v*R*r)[...,None,:]*(1.-t)[...,None]
 # Last 13 mm travel directly through opening of the double band.
 ra=13.+2.2*ease(f,1.,.89)
 target=K+D*(f-1.)[...,None]*83.+(T*np.sin(beta)[...,None]+G*np.cos(beta)[...,None])*ra[...,None]
 q=lerp(q,target,ease(f,.762,1.)[...,None])
 return tuck(q)
def make(c,h,surface,mesh,mount,strands):
 rng=np.random.default_rng(20261230)
 mats=tail06.silk()
 n=780;k=84
 u=np.linspace(-np.pi,np.pi,n,endpoint=False)
 roots=trace(surface,u)
 hair=path(roots,u,k,extra=-.89)
 # Inner combed cushion has a continuous strand flow and a tucked root edge.
 a=np.arange(hair.shape[0]*k).reshape(n,k)
 b=np.roll(a,-1,axis=0)
 quads=np.stack([a[:,:-1],b[:,:-1],b[:,1:],a[:,1:]],axis=-1).reshape(-1,4)
 m,ls=mesh('A · Hairflow surface',hair.reshape(-1,3)*.001,quads,np.empty((0,3),int))
 o=mount(c,'A · Undercoat',m)
 for mat in mats:m.materials.append(mat)
 m.polygons.foreach_set('material_index',np.repeat(rng.choice(3,size=n,p=[.54,.39,.07]),k-1).astype('i'))
 uv=m.uv_layers.new(name='Root to tie',do_init=False)
 uv.data.foreach_set('uv',np.stack([ls//k/n,(ls%k)/(k-1)],-1).astype('f').ravel())
 for label,count,thick,span in [('Silk',1130,.308,1.),('Filaments',2450,.112,2.),('Taper',880,.068,3.05),('Halo',162,.046,5.)]:
  u=np.linspace(-np.pi,np.pi,count,endpoint=False)+rng.uniform(-.002,.002,count)
  root=trace(surface,u)
  wispy=label=='Halo';fine=label in ('Taper','Halo')
  ph=rng.uniform(0,np.pi*2,(count,1))
  sh=rng.uniform(-.011,.011,(count,1)) if not fine else rng.uniform(-.019,.052,(count,1))
  extra=rng.uniform(.33,span,(count,1))
  q=path(root,u,k,sh,extra,rng.normal(0,.01 if not fine else .024,(count,1)),.4 if not fine else .81,ph)
  rr=thick*10*rng.uniform(.58,1.31,(count,1))
  f=np.linspace(0.,1.,k)[None,:]
  rr=rr*ease(f,0.,.116 if not fine else .063)*ease(f,1.,.79)
  if fine:
   rr*=ease(f,rng.uniform(.42,1.,(count,1)),.22)
  ink=rng.choice(6,size=count,p=[.33,.39,.139,.088,.043,.01] if not fine else [.23,.26,.17,.18,.119,.041])
  strands(c,'A · Swept '+label,q,rr,mats,ink)
 # Thin temple veils with tapered flyaway ends.
 for s in (-1.,1.):
  count=57;k=58
  a=rng.uniform(0.,1.,(count,1))
  t=np.linspace(0.,1.,k)[None,:]
  ph=rng.uniform(0.,6.28,(count,1))
  strand=ph/(2*np.pi)
  length=rng.uniform(.64,1.31,(count,1))
  z=1689.-a*19.-t*(64.+68.*length)
  x=70.+a*3.+10.1*np.sin(t*np.pi*.96)+rng.uniform(-2.,2.,(count,1))+2.15*np.sin(t*7.+ph)-t**2*24+2.4*np.cos(t*9.+ph*.51)
  y=-19.+a*9.-4.*np.sin(7.2*t)+t*24.+t**2*(-11.+10.*strand)+5.*np.cos(t*12.+ph*.46)
  y+=rng.normal(0,1.7,(count,1))+.86*np.cos(14.*t+ph)
  x-=5.*ease(t,.14,0.)
  q=np.stack([s*x,y,z],-1)
  r=rng.uniform( .48,.94,(count,1))*ease(t,.0,.198)*ease(t,rng.uniform(.78,1.,(count,1)),.61)
  strands(c,'A · Temple '+str(s),tuck(q),r,mats,rng.choice(6,size=count,p=[.34,.31,.16,.09,.07,.03]))
# Baby hairs trace diagonally over the temples and fan out from a small, off-centre part.
 for layer in range(3):
  n=[1270,875,393][layer];k=39;t=np.linspace(0,1,k)[None,:]
  u=rng.uniform(-1.87,1.87,n)
  side=np.sign(u-.143+rng.normal(0.,.04,n))[:,None]
  root=trace(surface,u)
  r=rng.uniform(0.,1.,(n,1));phase=rng.uniform(0.,6.28,(n,1))
  variance=side*(rng.uniform(.06,.31,(n,1))+.28*g(u[:,None],.92))
  end=path(root,u,k,0.,.76+1.65*r,variance,1.1+1.4*layer,phase)[:,12]
  radial=normalise(root-C0)
  guide=(end-root)
  length=np.linalg.norm(guide,axis=1,keepdims=True)
  unit=guide/length
  across=normalise(np.cross(unit,radial))
  w=normalise(unit+1.77*side*across)
  spread=(.04+r)*[5.,9.,13.][layer]
  start=trace(surface,u,drop=(4.1+3.75*layer+4.*np.exp(-((abs(u)-.85)/.36)**2))*(.16+.84*r[:,0]))
  along=normalise(trace(surface,u+.012,wave=.2)-trace(surface,u-.012,wave=.2))*side
  radial=normalise((start-C0)/R**2)
  uphill=normalise(np.cross(radial,along))*side
  p0=start-radial*.34
  p1=start+along*(4.8+5.8*r)+uphill*(r*3.+.67)+radial*(2.2+1.8*layer)
  p2=root+along*(9.+7.2*r)+uphill*13.+radial*(8.9+2.1*layer)
  a=t[...,None]
  q=p0[:,None,:]*(1-a)**3+3*p1[:,None,:]*(1-a)**2*a+3*p2[:,None,:]*a*a*(1-a)+end[:,None,:]*a**3
  q+=across[:,None,:]*((.36+.22*layer)*np.sin(t*10.+phase)+.13*np.sin(t*22.+phase))[...,None]
  rr=rng.uniform(.58,1.22,(n,1))*[.96,.67,.46][layer]*ease(t,0.,.11)*ease(t,.95,.58)
  ink=rng.choice(6,n,p=[.21,.37,.18,.138,.067,.035])
  strands(c,'A · Hairline wisp '+str(layer),tuck(q),rr,mats,ink)
 # Soft temple wisps directed downward and backwards, above and in front of the ears.
 for sign in (-1.,1.):
  n=101;k=44
  t=np.linspace(0.,1.,k)[None,:];phi=rng.uniform(0,6.28,(n,1))
  m=rng.uniform(0,1,(n,1))
  z=1676.-8.*m-(50.+rng.uniform(4.,42.,(n,1)))*t
  x=sign*(68.+2.*m+2.5*np.sin(4.3*t)+1.1*np.sin(t*9.+phi)-2.*t**2)
  y=-17.+13*m+(17.+19.*m)*t+1.92*np.sin(t*9.+phi)-t**2*9.9+2.*np.cos(t*11.+.64*phi)
  q=np.stack((x,y,z),-1)
  rr=rng.uniform(.43,.89,(n,1))*ease(t,0.,.11)*ease(t,1.,.38)
  ink=rng.integers(0,4,n)
  strands(c,'A · Sideburn '+str(sign),tuck(q),rr,mats,ink)
# Fine strands turning down at the nape.
 for sign in (-1.,1.):
  n=86;k=48;t=np.linspace(0,1,k)[None,:]
  u=rng.uniform(2.33,3.11,n)*sign
  origin=trace(surface,u)
  r=rng.uniform(0.,1.,(n,1))
  phi=rng.uniform(0.,np.pi*2,(n,1))
  z=origin[:,2:]+9.-(19.+r*38.)*t
  y=origin[:,1:2]+(.31+np.sin(np.pi*t)*.71)*(12.+6.*r)+r*9.*t+1.4*np.sin(12.*t+phi)-5.2*t**2
  x=origin[:,:1]+sign*(6.*np.sin(t*4.4+phi*.73)+7.*t)
  p=np.stack([x,y,z],-1)
  rr=rng.uniform(.31,.77,(n,1))*ease(t,0.,.12)*ease(t,.99,.46)
  strands(c,'A · Nape '+str(sign),p,rr,mats,rng.integers(0,5,n))
# Long, fine surface hairs that lift from the part and fold back into the main groom.
 n=323;k=63
 u=rng.uniform(-1.61,1.61,n)
 u[:164]=rng.normal(.119,.152,164)
 sign=np.sign(u-.144+rng.normal(0.,.056,n))[:,None]
 r=rng.uniform(0.,1.,(n,1));ph=rng.uniform(0.,np.pi*2.,(n,1))
 root=trace(surface,u,drop=(1.+5.7*r[:,0]))
 t=np.linspace(0.,1.,k)[None,:]
 q=path(root,u,k,.0,2.23+r*3.25,sign*(.046+.113*r),1.22,ph)
 d=normalise(q-C0)
 along=normalise(trace(surface,u+.012,wave=.14)-trace(surface,u-.012,wave=.14))*sign
 f=1.37*np.sin(t*13.+ph)*np.sin(np.pi*t)*ease(t,.53,.061)
 q+=d*(1.46*np.sin(12.*t)*ease(t,.38,.16)+f)[...,None]
 q+=along[:,None,:]*((3.9+4.*r)*np.sin(7.1*t)*ease(t,.51,.192))[...,None]
 q[:,0]=root-d[:,0]*.61
 rr=rng.uniform(.36,.81,(n,1))*ease(t,.0,.064)*ease(t,.66,.34)
 strands(c,'A · Parting',tuck(q),rr,mats,rng.choice(6,n,p=[.26,.28,.23,.11,.07,.05]))
