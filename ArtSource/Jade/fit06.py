"""Resample the protected Jade face on a new symmetric ring topology and fit exposed jaw and cranium.
External Python with numpy, scipy and Pillow. No screen-space texture card or photo plane.
"""
from base06 import *
from scipy.interpolate import PchipInterpolator as P
from scipy.spatial import cKDTree
from scipy.ndimage import gaussian_filter,gaussian_filter1d,map_coordinates
from PIL import Image
N=1120
F=360
def guide(t,ab):
 return P(*np.array(ab,float).T)(t)
# z at front, lateral radius, front Y, side Y, indentation at ear root, rear Y, side lift, rear Z
# Lower rows travel around the chin and back to the submandibular surface.
rows=np.array([
 [1508,51.5,-.4,46.,0,102,0,1508],
 [1516,49.,-3.,42.,0,99,1,1515],
 [1527,47.,-8.,37.,0,96,2,1524],
 [1534,46.7,-14.,33.,0,93,4,1532],
 [1539,46.4,-23.,28.,0,90,6,1539],
 [1540,46.3,-36.,20.,0,89,10,1546],
 [1538,46.6,-48.,12.,0,88,16,1552],
 [1536.4,47.6,-57.,5.,0,88,21,1557],
 [1538,48.5,-64.,1.,0,88,22,1560],
 [1542,50.3,-70.,-3.,0,89,21,1563],
 [1550,53.6,-74.,-5.,0,89,18,1569],
 [1560,56.6,-73.,-5.,0,90,14,1576],
 [1570,59.1,-71.,-5.,.5,91,10,1583],
 [1580,61.3,-72.,-4.,1.6,93,7,1590],
 [1590,64.,-72.,-4.,3.6,94,4,1597],
 [1600,66.2,-72.,-3.,5.8,96,2,1605],
 [1610,68.,-72.,-2.,6.2,98,1,1613],
 [1620,69.,-72.,-2.,5.0,99,0,1621],
 [1630,69.,-71.,-1.,3.8,99,0,1630],
 [1642,68.2,-71.,0.,1.2,98,0,1642],
 [1654,68.8,-76.,1.,0.,96.,0,1654],
 [1664,70.,-79.,1.,0.,94.,0,1664],
 [1680,71.8,-81.,2.,0.,91.,0,1680],
 [1696,71.6,-78.,4.,0.,88.,0,1696],
 [1712,69.8,-72.,6.,0.,83.,0,1712],
 [1725,65.,-63.,8.,0.,78.,0,1725],
 [1738,57.,-50.,11.,0.,70.,0,1738],
 [1748,46.,-36.,14.,0.,59.,0,1748],
 [1756,30.,-17.,16.,0.,44.,0,1756],
 [1760,15.,1.,17.,0.,31.,0,1760],
 [1761,1.,15.9,17.,0.,18.,0,1761]],float)
def grid():
 # Constant meridian count and adaptive vertical samples around the eyes and lips.
 density=np.array([8,12,10,11,13,15,15,13,14,28,34,45,57,45,36,37,35,39,74,76,36,40,29,25,22,19,15,14,11,7])
 u=np.concatenate([np.arange(c)/c+i for i,c in enumerate(density)]+[np.array([len(density)])])
 v=P(np.arange(len(rows)),rows)(u)
 t=np.arange(N//2+1,dtype=float)
 t=np.where(t<=F,t/F,1+(t-F)/(N//2-F))*np.pi*.5
 s=t[None,:]
 p,w,front,side,hollow,rear,lift,back=[a[:,None] for a in v.T]
 sn=np.sin(s);cs=np.cos(s)
 y=side+np.where(cs>=0,(front-side)*cs,(side-rear)*cs)
 # Use a squared occiput and a subtle plane at the helical root.
 x=w*sn
 x+=ease(p,1548.,1616.)*ease(p,1725.,1690.)*ease(y,0.,26.)*(3.8*g(y-49,34.))
 x-=hollow*g(y-33.,21.)*ease(y,-.8,16.)
 z=p+lift*sn**(2.42-.66*g(p-1540.,17.))
 z+=3.8*sn**2*ease(s,2.2,1.63)*g(u[:,None]-8.,3.4)
 z+=np.maximum(0,-cs)**2*(back-p)
 # Move the lower transition to follow the jaw and enter the neck without an edge.
 y-=ease(p,1662.,1594.)*ease(u[:,None],4.,12.)*5.2*g(s-1.04,.36)*ease(s,1.56,1.24)
 q=np.stack([x,y,z],axis=-1)
 return q,u,s[0]
def scan():
 src=np.load(BUILD/'finishJaw05.npz')['v'].astype(float)*1000.
 x,y,z=src.T
 roi=(y<-33)&(abs(x)<67)&(z>1533)&(z<1730.)
 # Resample the actual calibrated face from the two matching halves.
 ref=shape(src[roi])
 ref[:,0]=abs(ref[:,0])
 return ref
def sample(skin,x,z):
 k=cKDTree(skin[:,[0,2]])
 r,j=k.query(np.column_stack([x,z]),k=12,workers=5)
 # A local weighted planar reconstruction retains the lid fold even at steep normals.
 y=skin[j,1]
 w=1/(.009+r*r)
 w=w*w
 X=skin[j,0]-x[:,None];Z=skin[j,2]-z[:,None]
 M=np.stack([np.ones_like(X),X,Z],axis=-1)
 m=M.transpose(0,2,1)*w[:,None,:]
 a=m@M
 a[:,1,1]+=.034;a[:,2,2]+=.034
 pred=np.linalg.solve(a,m@y[...,None])[:,0,0]
 pred=np.clip(pred,y.min(1)-.07,y.max(1)+.07)
 return pred,r[:,0]
def sculpt():
 q,u,s=grid();x,y,z=q.transpose(2,0,1)
 stamp=ease(s[None,:],1.24,.87)*ease(u[:,None],8.3,11.8)*ease(z,1719.,1684.)
 stamp*=ease(x,60.,51.)
 ix=np.where(stamp>0)
 r=scan()
 val,dist=sample(r,x[ix],z[ix])
 # A uniform gradient around the central nasolabial and orbital regions.
 stamp[ix]*=ease(dist,2.5,.68)
 d=np.zeros_like(y);d[ix]=val-y[ix]
 val=d*stamp
 region=ease(z,1624.,1632.)*ease(z,1659.,1651.)*ease(x,55.,49.)*ease(x,5.,14.)
 real=gaussian_filter(val,[1.07,.69],mode='reflect')
 soft=gaussian_filter(val,[3.7,3.1],mode='reflect')
 w=np.maximum(region,np.maximum(g(z-1601.,8.)*ease(x,30.,18.),g(z-1577.,8.)*ease(x,39.,26.)))
 val=lerp(soft,real,w)
 val=lerp(val,d*stamp,region*.38)
 # Relax any trace of the scanned hairstyle outside the orbital plane.
 extra=ease(x,40,60)*ease(z,1615.,1666.)+.23*ease(z,1676.,1710.)
 val=lerp(val,gaussian_filter(val,[7.,12.]),np.clip(extra,0,1))
 # Remove residual pre-existing perimeter near forehead but retain brow shelf.
 band=ease(z,1661.,1682.)*ease(x,12.,31.)
 val=lerp(val,gaussian_filter(val,[12.,26.]),band)
 val*=1.-.78*ease(z,1668.,1696.)*ease(x,9.,38.)
 # Redistribute jaw volume diagonally from the chin to the mandibular angle.
 y+=val
 # Refine the jaw turn and cheek highlight, replacing any shallow acquisition ridge.
 y-=.88*g(x-44.,13.)*g(z-1574.,20.)*ease(-y,10.,39.)
 y-=.74*g(x-41.,20.)*g(z-1592.,19.)*ease(-y,12.,45.)
 y-=1.1*g(x-14.,8.)*g(z-1602.,6.)*ease(-y,45.,68.)
 y-=g(x,22.)*g(z-1546.,8.)*ease(u[:,None],6.,8.9)*2.25
 y+=g(x-19.,8.)*g(z-1577.,3.5)*ease(-y,33.,52.)*.34
 # The commissure sits on the convex cheek plane, without a furrow under the smile.
 y-=3.14*g(x-25.,11.)*g(z-1576.,11.8)*ease(-y,25.,50.)
 y-=1.03*g(x-24.,14.)*g(z-1588.,14.)*ease(-y,25.,50.)
 y+=1.42*g(x,12.)*g(z-1582.,8.)*ease(-y,42.,72.)
 y-=1.57*g(x,21.)*g(z-1559.,10.)*ease(-y,42.,72.)
 y+=2.6*g(x-5.,21.)*g(z-1670.,18.)*ease(-y,35.,68.)
 x-=2.6*g(z-1577.,27.)*ease(x,32.,58.)*ease(-y,-20.,5.)
 # Plane from the cheek toward the lip corners in the lateral study.
 y+=4.5*ease(x,6.,29.)*ease(x,60.,38.)*g(z-1579.,24.)*ease(-y,20.,44.)
 y+=1.85*ease(x,15.,41.)*ease(x,58.,49.)*g(z-1608.,21.)*ease(-y,21.,53.)
 y-=.72*g(x-11.,8.)*g(z-1574.,3.1)*ease(-y,43.,70.)
 # Smooth any change in slope under the chin away from the mouth and eyes.
 neck=ease(u[:,None],13.,10.)+ease(u[:,None],10.,13.)*ease(s[None,:],.8,1.52)*ease(z,1620.,1588.)
 for a in [x,y,z]:a[:]=lerp(a,gaussian_filter(a,[4.,4.5],mode='nearest'),neck*ease(u[:,None],0.,3.))
 # Fair away ripples in the transition to the underjaw, inside the unpainted side of the neck.
 shade=ease(u[:,None],2.,15.)*ease(u[:,None],16.,3.)*ease(s[None,:],.63,1.64)
 for a in (x,y,z):a[:]=lerp(a,gaussian_filter(a,[18.,11.],mode='nearest'),shade)
 x[:,0]=0.;x[:,-1]=0.
 # Relax the mandibular transition away from the mouth.
 factor=ease(x,26.,38.)*ease(z,1601.,1578.)*ease(z,1538.,1556.)*ease(-y,4.,29.)
 for a in (y,z):
  a[:]=lerp(a,gaussian_filter(a,[16.,16.],mode='nearest'),.76*factor)
 # Fair the edge below the mandibular body. Preserve submental crease and lip volume.
 soften=ease(x,10.,32.)*ease(z,1578.,1559.)*ease(z,1535.,1548.)*ease(-y,15.,44.)
 for a in [x,y,z]:a[:]=lerp(a,gaussian_filter(a,[24.,15.],mode='nearest'),soften*.92)
 # Sculpt the vermilion rolls, with a shallow central dip along the mouth.
 verm=1577.1+.0057*x*x
 w=ease(x,27.,12.)*ease(-y,35.,64.)
 y+=w*(-.75*g(z-verm+3.5,2.89)-.48*g(z-verm-3.9,2.8)+.42*g(z-verm,.93))
 y+=.86*g(z-1549.,12.)*g(x,16.)*ease(-y,28.,68.)
 # Mirror the base exactly. The hair part and natural skin colour are independent.
 p=np.concatenate([q,q[:,-2:0:-1]*[-1,1,1]],axis=1)
 np.save(SIX/'surface.npy',p)
 print('surface',p.shape,'y at midline',p[::45,0,:].round(1).tolist())
 return p
if __name__=='__main__':sculpt()
def pigment(p):
 # Material values sampled in local object space from the supplied design. Suppress broad illumination
 # and suppress eyelid specularities. Corneal shells, hair, brows and geometry remain separate surfaces.
 img=np.asarray(Image.open(REFERENCE))[:,:,:3].astype(float)/255
 x,y,z=np.moveaxis(p,-1,0);r=abs(x)
 px=377.65+x*2.55+1.6*g(z-1577.,25.)
 py=380.-(z-1642.)*2.55
 u,v,t=lids06(x)
 band=ease(abs(t),1.2,.96)*g(z-1641.,11.)
 # Replace eye-interior samples by their closest lid margin colour.
 py0=py.copy()
 top=380.-(u-1642)*2.55
 bot=380.-(v-1642)*2.55
 lid=np.where(z>(u+v)*.5,np.minimum(py0,top-1.5),np.maximum(py0,bot+2.5))
 py+=ease(abs(t),1.15,.98)*ease(abs(z-1642.),13.,7.)*(lid-py)
 occ=g(z-1601.,6.1)*g(r,18.)
 py+=.4*occ
 px+=np.sign(x)*g(z-1642,14)*ease(r,38,46)*ease(r,54,48)*1.
 col=np.stack([map_coordinates(c,[py,px],order=1,mode='nearest') for c in img.transpose(2,0,1)],axis=-1)
 # Keep high-frequency pigmentation, attenuate gradients already produced by the studio.
 skin=np.array([.81,.636,.55])
 mid=np.broadcast_to(skin,col.shape).copy()
 mid+=np.expand_dims(g(r-43,19)*g(z-1615,18),-1)*np.array([.018,-.036,-.018])
 mid-=np.expand_dims(g(r-31,18)*g(z-1643,10),-1)*np.array([.047,.084,.075])
 orbital=ease(abs(t),1.42,1.)*ease(abs(z-1642.),12.,4.)
 brow=ease(r,6,12)*ease(r,58,47)*g(z-1658.,5.5)
 lip=ease((x/28.5)**2+((z-1577.)/10.7)**2,1.11,.6)
 mouth=lip+g(r-25.,3.1)*g(z-1581.,3.8)
 w=np.maximum.reduce([np.ones(x.shape)*.62,orbital*.79,brow*.81,mouth*.95,occ*.75])
 local=gaussian_filter(col,[5.,6.,0])
 col=mid+(col-local)*1.13+(local-mid)*w[:,:,None]
 col+=np.array([.017,.014,.013])
 col+=np.outer((g(r-25.,4.)*g(z-1580.5,2.8)).ravel(),[.151,.099,.098]).reshape(col.shape)
 col+=np.outer((g(r-43.,13.)*g(z-1612.,17.)*ease(-y,28,58)).ravel(),[.011,-.015,-.014]).reshape(col.shape)
 col+=np.array([.068,.044,.034])[None,None,:]*g(r-21.,5.)[:,:,None]*g(z-1579.,2.2)[:,:,None]
 col=col.clip(.043,.965)
 # Natural fade before any incidental hair or background pixels in the reference.
 border=guide(np.clip(z,1533,1726),[(1533,0),(1538,6),(1548,26),(1560,40),(1581,51),(1602,63),(1635,63),(1650,63),(1665,59),(1680,53),(1700,41),(1714,26),(1726,0)])
 mask=ease(-y,27,53)* (1.-.88*ease(z,1664.,1679.)*ease(r,16.,32.))*ease(border-r,0.,9.)*ease(z,1538,1556)*ease(z,1717.,1701.)
 col=lerp(mid,col,mask[:,:,None])
 # Blend the two sides of the reflected brow and mouth tonal range, keeping freckles.
 paired=col[:,(-np.arange(col.shape[1]))%col.shape[1]]
 adjust=.24*ease(-y,39.,68.)*ease(z,1550.,1570.)*ease(z,1680.,1664.)
 col=lerp(col,paired,adjust[:,:,None])
 col=(np.maximum(col+.055,0)/1.055)**2.4
 tone=col*[.939,.847,.764]
 # Object-space flecks disperse over cheek and nasal bridge following the skin grid.
 rng=np.random.default_rng(9346)
 seeds=rng.random(x.shape)
 patch=ease(-y,25.,51.)*ease(r,63.,43.)*g(z-1615.,15.)*(.5+.5*ease(r,3.,25.))
 speck=gaussian_filter((seeds>.9973)*rng.uniform(.2,1.,seeds.shape),[.93,1.11],mode='wrap')
 tone*=1.-(patch*speck*1.99)[:,:,None]*[.91,1.33,1.62]
 neck=ease(z,1568.,1519.)*ease(y,-51.,-26.)
 tone=lerp(tone,np.array([.469,.251,.174]),neck[:,:,None])
 rough=.512-.092*occ-.128*lip-.063*g(r,13.)*g(z-1625.,24.)
 np.savez(SIX/'skin.npz',tone=tone.astype('f'),oil=rough.astype('f'))
if __name__=='__main__':pigment(np.load(SIX/'surface.npy'))
