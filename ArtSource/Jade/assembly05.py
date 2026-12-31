"""Jade 05. Surveyed 04 head space to local metres of the clothing patterns."""
from ocular04 import *
BUILD=WORK/'studio05'
DEST05=DEST/'Studio05'
for directory in (BUILD,DEST05):directory.mkdir(parents=True,exist_ok=True)
EYES=np.array([0.,-67.,1642.])
REL=1.036
CUT=1505.
def space(p):return normalized(p)*scale*1.e3
def body_world(q):
 return (q[:,[0,2,1]]*np.array([1.,-1.,-1.])*REL+EYES)/1000.
def head_world(p):return body_world(space(p))
def hair_world(p):
 h=space(p)
 x,t,d=h.T.copy()
 # Draw in the floating ends near the back; keep one section routed in front of the shoulder.
 front=ss((d+114)/65)*ss((-x-3)/21)*ss((t-51)/75)
 fall=ss((t-39)/181)
 x+=fall*(ss((d*-1-42)/68)*19.+4.)
 x*=1.-.146*fall
 d+=ss((-d-115)/136)*fall*25.
 d+=front*ss((t-68)/118)*(38.+90.*ss((t-127)/123))
 x-=front*ss((t-60)/80)*15.
 d-=ss((x-20)/35)*ss((t-52)/80)*ss((-d-72)/50)*ss((201+d)/45)*34
 pworld=body_world(np.column_stack([x,t,d]))*1000.
 X,Y,Z=pworld.T.copy()
 # Shoulder line of the assembled jersey, including space for loft and a folded collar.
 f=ss((-X-8.)/39.)*ss((1565.-Z)/94.)
 yr=np.interp(Z,[1290,1310,1330,1350,1370,1390,1410,1430,1450,1470,1490,1510,1530,1560],[-121,-119,-107,-95,-79,-59,-43,-29,-18,-15,-17,-19,-21,-31])
 lift=ss((Y+23)/90.)
 forward=yr+np.clip((Y+74)*.181,-20.,18.)+6.*np.sin(X*.13+.037*Z)
 rear=170+np.clip((Y-120)*.386,-17.,29.)-ss((Z-1450)/65)*19
 middle=ss((Z-1445)/97.)
 split=ss((Y-34.)/28.)
 target=forward+(rear-forward)*split
 X-=f*ss((1545-Z)/109.)*ss((X+77)/42.)*23.
 Y+=f*(target-Y)
 # Rear drape is outside the shoulder blades instead of buried in the shirt.
 Y+=ss((Y-89.)/64.)*ss((1538.-Z)/66.)*np.maximum(0.,167.-Y)*.96
 Y+=ss((X-8)/47.)*ss((1545.-Z)/74.)*ss((Y-29.)/78.)*np.maximum(0.,169.-Y)
 return np.column_stack([X,Y,Z])/1000.
