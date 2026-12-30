# Fitted hairline with a combed field of individually tapered, cambered cards.
# All strips have real depth and normals; the cut is entirely opaque on PICO.
from math import atan2,asin,acos
rng=random.Random(203 if female else 85)
skull=BVHTree.FromPolygons(verts.tolist(),[list(q.vertices) for q in m.polygons if orig[q.index]==4 and base[q.vertices[0],2]>1.479])
center=Vector(fit(np.array([[0,.027,1.65]]))[0])
def ray(angle,elev):
    d=Vector((sin(angle)*cos(elev),-cos(angle)*cos(elev),sin(elev)))
    return d
def surface(d):
    d=d.normalized()
    p,n,i,_=skull.ray_cast(center,d,.17)
    if p is None or (p-center).length<.043:return center+d*.089*scale
    return p
def start(a):
    a=abs(atan2(sin(a),cos(a)))
    return np.interp(a,[0,.36,.69,.97,1.12,1.28,1.45,1.77,1.96,2.25,2.65,pi],
        [.46,.487,.44,.321,.125,-.22,.16,.15,-.26,-.63,-.82,-.89])-(.045 if not female else 0.)
def root_dir(a,t):
    s=start(a)
    if female:
        d=ray(a,s)
        toward=Vector((0,.97,.26)).normalized()
        theta=acos(max(-1,min(1,d.dot(toward))))
        return (d*sin((1-t)*theta)+toward*sin(t*theta)).normalized()
    return ray(a+.48*sin(t*pi)*(.62+.38*cos(a)),s+t*(pi*.5-s))
hairpts=[];hairfaces=[];hairids=[];hairuv=[]
fibres=bpy.data.curves.new(sex+' combed fibres','CURVE')
fibres.dimensions='3D'
fibres.resolution_u=2
fibres.bevel_depth=.000112;fibres.bevel_resolution=0
for j,col in enumerate([(.018,.009,.006),(.036,.018,.011),(.06,.03,.016)]):
    fibres.materials.append(material('Strand '+str(j),col,.53))
strands=bpy.data.objects.new('Detail fibres · source only',fibres)
scene.collection.objects.link(strands)
strands.parent=rig;strands.parent_type='BONE';strands.parent_bone='head'
bpy.context.view_layer.update()
strands.matrix_world=Matrix.Identity(4)
fibre_random=random.Random(397)
def grid(lines,mid):
    r=len(lines);c=len(lines[0]);idx=len(hairpts)
    for i,line in enumerate(lines):
        hairpts.extend(line)
        if c>3:
            hairuv.extend([((i%4+.07+.86*(i%2))*.25,.002+.996*j/(c-1)) for j in range(c)])
        else:
            hairuv.extend([((mid+.035+.93*j/(c-1))*.25,.002+.996*i/(r-1)) for j in range(c)])
    for i in range(r-1):
        for j in range(c-1):
            a=idx+i*c+j
            face=(a,a+1,a+1+c,a+c)
            p,u,v=[Vector(hairpts[k]) for k in face[:3]]
            if (u-p).cross(v-p).dot(p-center)<0:face=face[::-1]
            hairfaces.append(face);hairids.append(mid)
def lock(path,radii,mid,ridge=.28):
    lines=[]
    for j,c in enumerate(path):
        norm=(c-center).normalized()
        tang=(path[min(len(path)-1,j+1)]-path[max(j-1,0)]).normalized()
        side=tang.cross(norm).normalized()
        rad=radii[j]
        lines.append([c-side*rad,c+norm*rad*ridge,c+side*rad])
    grid(lines,mid)
    for n in range(14 if len(path)>=9 else 4):
        f=fibres.splines.new('NURBS')
        f.points.add(len(lines)-1)
        f.order_u=3;f.use_endpoint_u=True
        f.material_index=fibre_random.choice([0,0,1,1,1,2])
        phi=fibre_random.uniform(0,2*pi)
        width=fibre_random.uniform(-1.14,1.14)
        height_above=fibre_random.uniform(.00045,.0028)
        for k,(p,(left,tip,right)) in enumerate(zip(path,lines)):
            frac=k/(len(lines)-1)
            d=width+.11*sin(phi+frac*6.28)
            q=tip.lerp(left if d<0 else right,abs(d))
            q+=(p-center).normalized()*(.00016+height_above*sin(pi*frac)**.52)
            q+=(right-left).normalized()*.00038*sin(phi+frac*12)
            f.points[k].co=(*q,1.)
            f.points[k].radius=.14+.95*sin(pi*frac)**.54
# Close foundation follows the skull, preserving the exposed temples.
lines=[]
for i in range(83):
    a=i*pi/41
    row=[]
    for j in range(14):
        t=j/13
        # Fill between the locks while preserving hairline variation.
        d=root_dir(a,t-(.004+.003*sin(a*17)+.002*sin(a*9))*(1-t)**6)
        lift=.00155+.007*sin(t*pi/2)+(.0035 if female else .013)*max(0,cos(a))*sin(t*pi)
        row.append(surface(d)+d*lift)
    lines.append(row)
grid(lines,0)
for i in range(234 if female else 264):
    a=(i+rng.random())*2*pi/(234 if female else 264)
    bias=rng.uniform(-.048,.048)
    width=rng.uniform(.00145,.0038)
    thick=rng.uniform(.003,.008) if female else rng.uniform(.005,.014)
    stop=rng.uniform(.88,1.) if female else rng.uniform(.72,1.1)
    offset=rng.uniform(-.009,.004)
    line=[];radii=[]
    for j in range(12):
        u=j/11;t=u*stop
        d=root_dir(a+bias*sin(t*6.28),t+offset*(1-u))
        p=surface(d)
        n=sin(pi*u)**.71
        lift=.00134+t*.007+thick*n*(.69+.31*cos(a))
        if not female:
            lift+=.014*max(0,cos(a))*sin(pi*u)
        line.append(p+d*lift*scale)
        radii.append(width*(.14+.86*sin(pi*u**.68)**.6))
    lock(line,radii,rng.choices([0,1,2,3],[1,6,3,1])[0],.14)
if female:
    # Gathered sports knot, wound in offset loops around the tie.
    baseknot=center+Vector((0,.119,.032))*scale
    for i in range(64):
        a=2*pi*i/64
        path=[];rr=[]
        for j in range(14):
            u=j/13;p=u*pi
            rad=(.048+.002*sin(19*a))*sin(p)
            path.append(baseknot+Vector((rad*cos(a+.93*u),.049*(-cos(p)),.91*rad*sin(a+.93*u)+.019*u))*scale)
            rr.append(.0004+.0071*sin(p)**.4)
        lock(path,rr,1+(i%7==0)+(i%13==0))
else:
    for i in range(74):
        a=rng.uniform(-1.12,.59)
        line=[];radii=[]
        for j in range(12):
            u=j/11
            d=root_dir(a-.38*u,u*.76)
            line.append(surface(d)+d*(.0007+.008*u+.022*sin(pi*u)*max(.3,cos(a))))
            radii.append(.00022+.0043*sin(pi*u)**.54)
        lock(line,radii,rng.choice([1,1,2,3]))
# Short face-framing strands end at the temple. The brows are in the animated skin map.
def facepos(x,z):
    p,n,_,_=skull.ray_cast(Vector((x,-.19,z)),Vector((0,1,0)),.21)
    return p
for sign in (-1,1):
    for i in range(14):
        path=[];rr=[]
        a=sign*rng.uniform(1.09,1.225)
        end=rng.uniform(.32,.555) if female else rng.uniform(.14,.34)
        for j in range(9):
            u=j/8;d=ray(a+sign*.124*u,.345-end*u)
            path.append(surface(d)+d*(.0011+.002*sin(pi*u)))
            rr.append(.00008+.00082*sin(pi*u)**.66)
        lock(path,rr,rng.choice([0,1,2]))
# A few loose edge strands soften the transition without transparent overdraw.
for i in range(43):
    a=rng.uniform(-1.28,1.28)
    path=[];rr=[]
    for j in range(6):
        u=j/5;d=ray(a+u*.11,start(a)-.024+.29*u)
        path.append(surface(d)+d*(.00086+.005*u))
        rr.append(.00004+.00036*sin(u*pi))
    lock(path,rr,1)
hair=geometry('Hair_LOD0',hairpts,hairfaces,[material(sex+'Hair',(.026,.014,.011),.59)],[0]*len(hairids))
bm=bmesh.new();bm.from_mesh(hair.data)
bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
bm.to_mesh(hair.data);bm.free()
huv=hair.data.uv_layers.new(name='Cards')
for face in hair.data.polygons:
    for li in face.loop_indices:
        huv.data[li].uv=hairuv[hair.data.loops[li].vertex_index]
rigid(hair)
