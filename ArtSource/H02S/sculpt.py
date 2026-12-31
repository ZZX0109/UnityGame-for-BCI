"""High resolution portrait and anatomy relief. Blender Python, all spatial brush units in mm."""
import sys, bpy, numpy as np
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
from forms import base,here,stock,work,heights
import json
def get(coll,prop,n,dtype='f'):
    z=np.empty(len(coll)*n,dtype=dtype)
    coll.foreach_get(prop,z)
    return z.reshape(-1,n) if n>1 else z

def source(code):
    with bpy.data.libraries.load(str(stock/'char.blend')) as (_,to):to.objects=['cm_vitruvian']
    o=to.objects[0]
    bpy.context.scene.collection.objects.link(o)
    m=o.data
    orig=get(m.polygons,'material_index',1,'i')
    uvname=m.uv_layers.active.name
    for uv in list(m.uv_layers):
        if uv.name!=uvname:m.uv_layers.remove(uv)
    for attr in list(m.attributes):
        if attr.name not in (uvname,'position','material_index','sharp_face','sharp_edge') and not attr.is_required:
            m.attributes.remove(attr)
    o.vertex_groups.clear()
    o.name=code+' | Sculpt'
    v=np.load(work/(code+'.npy'))
    m.vertices.foreach_set('co',v.ravel())
    attr=m.attributes.new(name='RestPos',type='FLOAT_VECTOR',domain='POINT')
    attr.data.foreach_set('vector',base.ravel())
    m.update()
    return o,orig,v
def refine(o):
    bpy.context.view_layer.objects.active=o
    o.select_set(True)
    md=o.modifiers.new('Subdivide for sculpt','SUBSURF')
    md.levels=2;md.render_levels=2
    md.uv_smooth='PRESERVE_BOUNDARIES'
    bpy.ops.object.modifier_apply(modifier=md.name)
    m=o.data
    m.update()
    return m
def brushes(rest,n,skin,code):
    # Evaluate smooth falloffs in unposed metric coordinates and displace on the fitted normals.
    v=rest*1000
    eye=code[0];female=code[1]=='F'
    family='ABC'.index(eye)
    hp=np.zeros(len(v),'f');body=np.zeros_like(hp)
    tint=np.ones((len(v),4),'f')
    rough=np.zeros(len(v),'f')
    def g(t,w):return np.exp(-(t/w)**2)
    def sat(t):return np.clip(t,0,1)
    mask=(v[:,2]>1482)&(v[:,1]<16)&skin
    x,y,z=v[mask].T
    a=np.abs(x);front=sat((-y-21)/22)
    # Orbital groove, upper lid shelf and infraorbital pad. Avoid the waterline.
    distance=(a-33)/13
    lid=1642.65-3*distance**2+distance*.92
    trough=1623.7+3.05*distance**2
    lift=.1 if eye=='A' else .17
    brow=1651.1+3.7*g(a-34,14)-.103*(a-33)
    o=g(a-32,13)
    d=.69*g(z-brow,4.5)*g(a-32,18)*(.86 if female else 1.25)
    d+=o*(-lift*g(z-lid,.67)+.19*g(z-lid-1.45,1.23))
    d+=o*(.26*g(z-trough-1.55,2.0)-(.165 if female else .24)*g(z-trough,1.1))
    # Cheekbone, masseter, nose wing notch, philtral ridges and lip rolls.
    d+=.94*g(a-41,11)*g(z-1608,12)-.46*g(a-42,13)*g(z-1588,13)
    d+=.38*g(a-54,7)*g(z-1561,14)
    d+=.48*g(a-12.4,3.25)*g(z-1594.2,3.3)
    d-=.28*g(a-16.2-(1594-z)*.20,1.23)*g(z-1595,4.4)
    d+=.39*g(a-3.06-(1582-z)*.13,1.2)*g(z-1580,4.65)
    d-=.15*g(x,1.65)*g(z-1580,4.1)
    d+=.24*g(a-6.3,4.2)*g(z-1571,2.05)+.32*g(x,13)*g(z-1559.5,2.8)
    d-=.43*g(a-23.4,2.1)*g(z-1565.6-0.32*(a-21),2.1)
    d-=.48*g(x,12.6)*g(z-1550.9,.96)
    d+=.79*g(x-1.5,12.9)*g(z-1539.4,6.6)
    # Curved nasolabial grooves, soft folds and small asymmetries.
    crease=15.7+.49*(1591-z)-.0054*(1591-z)**2
    d+=(.38*g(a-crease-3.3,3.2)-.29*g(a-crease,1.34))*g(z-1580,12)*(.6 if female else 1)
    d+=.29*g(x+28,10)*g(z-1579,8)-.2*g(x-30,6)*g(z-1572,9)
    d+=.033*np.sin(2.2*x+.27*z)*g(x,15)*g(z-1563,6)
    for i in range(3):
        d-=g(z-1672-5.2*i-.4*np.sin(.17*x)-.0007*x*x,.67)*g(x,27)*(.054 if code=='BM' else .015)
    hp[mask]=d*front
    # Blood colour, lip vermilion, orbital shadow and melanin variation.
    colour=np.ones((len(x),3),'f')
    def glaze(val,t):
        nonlocal colour
        colour*=1+np.outer(t*front,np.array(val)-1)
    glaze((1.06,.84,.85),g(a-39,17)*g(z-1601,14))
    glaze((.82,.70,.71),g(a-32,18)*g(z-1634,9))
    glaze((1.04,.84,.84),g(a,16)*g(z-1595,9))
    glaze((.80,.75,.68),g(a-31,18)*g(z-brow,2.84))
    # Stubble tint transitions below cheek rather than colouring the mouth.
    lip=g(a,19)*g(z-1564.8,8)
    if not female:
        glaze((.74,.79,.82),sat((1596-z-.3*(58-a))/10)*sat((z-1513)/13)*(1-lip)*sat((y+91)/17))
    glaze((1.02,.67,.72) if female else (.99,.83,.86),lip)
    tint[mask,:3]=colour
    rough[mask]=front*(.052*g(a-42,18)*g(z-1600,23)-.059*g(x,14)*g(z-1602,25)-.105*lip)
    # Landmarks on the neck, shoulder, arm, knee, shin and foot.
    mask=(v[:,2]<=1508)&skin
    x,y,z=v[mask].T
    a=np.abs(x);back=sat((y-20)/40);front=sat((45-y)/45)
    d=1.33*g(a-16-(z-1433)*.34,5.3)*g(z-1472,43)*front
    d+=1.54*g(z-1430-.018*a-.0015*(a-60)**2,5.4)*g(a-75,55)*front
    d+=1.42*g(a-212,28)*g(z-1375,47)
    # Deltoid insertion, triceps heads, ulna and wrist extensor tendons.
    d+=1.93*g(z+a-1591,25)*g(a-271,54)*back
    d-=.95*g(z+a-1571,8)*g(a-281,53)*back
    d+=.82*g(z+a-1578,19)*g(a-382,51)*front
    d+=.43*g(z+a-1526,5)*g(a-482,39)
    # The base is abducted; profile coordinates follow the axes of each leg.
    cx=177-(z-150)*.117
    t=a-cx
    d+=1.54*g(t-18,14)*g(z-623,73)*front
    d+=2.27*g(t+19,16)*g(z-570,34)*front
    d+=2.21*g(t+4,18.4)*g(z-522,22)*front
    d-=1.13*g(g(t,20)*4+z-504,4.7)*g(t,21)*front
    d-=1.24*g(t-23,6)*g(z-519,23)*front
    d+=.96*g(t+10,7)*g(z-427,69)*front
    d+=1.86*g(t+12,18)*g(z-365,63)*back
    d+=1.23*g(t-15,16)*g(z-385,47)*back
    d-=.69*g(t-1,5)*g(z-371,53)*back
    d+=.91*g(t+2,6)*g(z-160,73)*back
    d+=.91*g(t-22,8.6)*g(z-77,9.1)
    d+=.72*g(t+17,8.7)*g(z-91,10.4)
    d+=.56*g(a-170,12)*g(y-6,36)*g(z-33,20)
    d-=.31*g(a-189,22)*g(y+73,25)*g(z-48,12)
    body[mask]=d*(1 if female else 1.13)*sat((z-9)/14)
    return hp,body,tint,rough

def sculpt(o,code,cache=True):
    m=refine(o)
    v=get(m.vertices,'co',3)
    rest=get(m.attributes['RestPos'].data,'vector',3)
    normals=get(m.vertices,'normal',3)
    mat=get(m.polygons,'material_index',1,'i')
    loops=get(m.loops,'vertex_index',1,'i')
    counts=get(m.polygons,'loop_total',1,'i')
    skin=np.zeros(len(v),bool)
    skin[loops[np.repeat((mat==4)|(mat==5),counts)]]=True
    hd,an,al,ro=brushes(rest,normals,skin,code)
    final=v+normals*((hd+an)*.001)[:,None]
    if cache:
        out=work/'sculpt';out.mkdir(exist_ok=True)
        np.savez(out/(code+'.npz'),v=final,rest=rest,loops=loops,counts=counts,mats=mat)
    report={'vertices':len(final),'faces':len(mat),'headDelta_mm':float(np.abs(hd).max()),'bodyDelta_mm':float(np.abs(an).max()),'moved50um':int((np.abs(hd+an)>.05).sum())}
    print('SCULPT',code,report,flush=True)
    (work/(code+'-sculpt.json')).write_text(json.dumps(report,indent=2))
    if not cache:
        m.vertices.foreach_set('co',final.ravel())
        m.update()
        # Store editable, reversible sculpt layers. Keys at 0 remove the selected layer at runtime.
        m.vertices.foreach_set('co',v.ravel())
        basis=o.shape_key_add(name='Base • fitted')
        for name,off in [('Portrait relief',hd),('Anatomical landmarks',an)]:
            key=o.shape_key_add(name=name,from_mix=False)
            key.data.foreach_set('co',(v+normals*(off*.001)[:,None]).ravel())
            key.value=1.
        o.active_shape_key_index=0
        tint=m.color_attributes.new(name='Pigment',type='FLOAT_COLOR',domain='POINT')
        tint.data.foreach_set('color',al.ravel())
        rr=m.attributes.new(name='Oil',type='FLOAT',domain='POINT')
        rr.data.foreach_set('value',ro.ravel())
        m.polygons.foreach_set('use_smooth',np.ones(len(m.polygons),bool))
        m.update()
    return m,mat,loops,counts,final,rest
if __name__=='__main__':
    for code in sys.argv[sys.argv.index('--')+1:]:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        o,_,_=source(code)
        sculpt(o,code)
