"""Jade 06A. In local mm, +Y is posterior. A exports at paired calibrated orthographic scales."""
from assembly05 import *
SIX=WORK/'pony06';SIX.mkdir(exist_ok=True,parents=True)
OUT=DEST/'A06';OUT.mkdir(exist_ok=True)
REFERENCE=DEST/'Ponytail06/A.png'
AL=scale*1000*REL
def g(d,w):return np.exp(-(d/w)**2)
def ease(x,a,b):return ss((x-a)/(b-a))
def lerp(x,y,t):return x+(y-x)*t
def wink(x,z):
 # Localised compression of lid aperture while keeping soft canthi and the lower outer corner.
 a=abs(x)
 w=ease(a,10,17)*ease(a,54,47)*ease(abs(z-1642.),16.,8.)
 side=ease(a,17.,27.)*ease(a,47.,36.)
 return w*(-1.99+1.91*side+.075*ease(a,30.,47.)-.176*(z-1642.))
def shape(P):
 x,y,z=P.T.copy()
 r=abs(x);el=(z-1642.)
 aperture=wink(x,z)
 shade=g(el,18)*g(r-30.,23.5)
 # Fit the orbital plane to side view A. Keep exact local relationship of rims to eye shells.
 inset=5.74*shade+1.21*g(el-4,32.)*g(r-15.,24.)
 inset+=3.69*g(el,13.)*ease(r,31.,46.)*ease(r,60.,50.)
 inset+=1.51*g(el,16.)*g(r-29.,16.)
 # Bridge, cheek and ala relief.
 inset+=1.87*g(el-5.,16.)*g(r,12.)
 inset-=1.19*g(el+21.,16.)*g(r-39.,15.)
 inset-=.87*g(el+16.,14.)*g(r,8.)
 inset-=.77*g(el+31.,7.)*g(r-9.,6.)
 # Gradual symmetric oral pose in the scanned face.
 jaw=ease(-y,36.,67.)
 mouth=g(z-1577.,14.2)*jaw
 smile=(3.42*g(r-23.,10.)+.65*g(r-17.,13.)+1.56*g(r,3.8))*mouth
 smile+=.61*g(r-28.,16.)*g(z-1582.,20.)*jaw
 offset=(2.42*g(r-25.,10.)+.33*g(r-13.,7.))*mouth*ease(r,0,7)
 inset+=((3.46*g(r-24.,10.8)-2.18*g(r,12.))*mouth)
 inset-=3.36*g(z-1549.,12.)*g(r,20.)
 inset-=1.98*g(z-1573.,6.5)*g(r,11.)
 inset+=1.13*g(z-1547.,6.)*g(r,11.)
 return np.column_stack((x+np.sign(x)*offset, y+inset,z+aperture+smile))
def lids06(x):
 r=abs(x)/AL
 top,bot,axis=lids(r)
 u=1642.-top*AL;v=1642.-bot*AL
 return u+wink(x,u),v+wink(x,v),axis
