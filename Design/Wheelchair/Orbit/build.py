"""Orbit, original six-wheel power base. Metres: X right, Y forward, Z up.
Run in Blender 4.3+ with -b --factory-startup -P Design/Wheelchair/Orbit/build.py.
"""
import bpy as b, bmesh, math
from pathlib import Path
from math import sin,cos,pi,tau
from mathutils import Vector, Matrix
out=Path(__file__).resolve().parent
assets=out.parents[2]/'Assets/Neuralife/Wheelchair/Orbit'
assets.mkdir(exist_ok=True)
b.ops.wm.read_factory_settings(use_empty=True)
scene=b.context.scene
scene.unit_settings.system='METRIC'
scene.render.engine='BLENDER_WORKBENCH'
sh=scene.display.shading
sh.light='STUDIO';sh.color_type='MATERIAL';sh.show_cavity=True;sh.cavity_type='BOTH'
mats=[]
for name,c in [('Graphite','262f3c'),('Rubber','171e26'),('Fabric','384758'),('Pearl','e2eef1'),('Ti','90a4b4'),('Lagoon','12c7bc'),('Glass','0a232f'),('Coral','ff7047'),('Pad','47596d')]:
    m=b.data.materials.new(name)
    m.diffuse_color=(*[(int(c[k:k+2],16)/255)**2.2 for k in (0,2,4)],1)
    mats.append(m)

def pivot(name,pos,parent=None):
    t=b.data.objects.new(name,None);scene.collection.objects.link(t)
    t.parent=parent;t.location=Vector(pos)-(parent.matrix_world.translation if parent else Vector())
    t.empty_display_size=.02;b.context.view_layer.update();return t
root=pivot('OrbitDatum',(0,0,0))

def start(parent):
    global bm,owner
    bm=bmesh.new();owner=parent

def finish(label):
    bmesh.ops.recalc_face_normals(bm,faces=list(bm.faces))
    bm.normal_update()
    for edge in bm.edges:
        edge.smooth=edge.calc_face_angle(0)<.88
    for f in bm.faces:f.smooth=True
    bmesh.ops.translate(bm,vec=-owner.matrix_world.translation,verts=list(bm.verts))
    mesh=b.data.meshes.new(label);bm.to_mesh(mesh);bm.free();mesh.update()
    o=b.data.objects.new(label,mesh);scene.collection.objects.link(o);o.parent=owner
    # Preserve the calibrated local origin of each hand contact, independently of tessellation.
    if label in ('Top','Grip'):
        o.location.z=.103 if label=='Top' else .083
        mesh.transform(Matrix.Translation(-o.location))
    for m in mats:mesh.materials.append(m)
    o.modifiers.new('Surface normals','WEIGHTED_NORMAL').keep_sharp=True
    return o

def box(c,size,mat,r=0,angle=0):
    tmp=bmesh.new();bmesh.ops.create_cube(tmp,size=1)
    bmesh.ops.scale(tmp,vec=size,verts=list(tmp.verts))
    tmp.normal_update()
    if r and not low:
        bmesh.ops.bevel(tmp,geom=list(tmp.verts)+list(tmp.edges),offset=min(r,min(size)*.49),segments=2 if r>=.005 else 1,profile=.5,affect='EDGES')
    if any(not e.is_manifold for e in tmp.edges):raise ValueError('open bevel '+str(c))
    tr=Matrix.Translation(c)@Matrix.Rotation(angle,4,'X')
    vs={v:bm.verts.new(tr@v.co) for v in tmp.verts}
    for f in tmp.faces:bm.faces.new([vs[v] for v in f.verts]).material_index=mat
    tmp.free()

def beam(x,a,z,w,h,mat,r=.006):
    y0,z0=a;y1,z1=z
    box((x,(y0+y1)/2,(z0+z1)/2),(w,math.hypot(y1-y0,z1-z0),h),mat,r,math.atan2(z1-z0,y1-y0))

def loft(rings,mat,loop=False):
    rows=[[bm.verts.new(v) for v in row] for row in rings]
    if not loop:
        for row in (rows[0],rows[-1]):bm.faces.new(row).material_index=mat
    for a,c in zip(rows,rows[1:]+rows[:int(loop)]):
        for j in range(len(a)):bm.faces.new([a[j-1],a[j],c[j],c[j-1]]).material_index=mat

def lathe(c,profile,mat,n=32,upright=False,loop=False):
    x,y,z=c;n=max(8,n//2) if low else n
    loft([[(x+r*cos(tau*i/n),y+r*sin(tau*i/n),z+d) if upright else (x+d,y+r*cos(tau*i/n),z+r*sin(tau*i/n)) for i in range(n)] for d,r in profile],mat,loop)

def disc(c,rad,width,mat,n=20,up=False):
    lathe(c,[(-width/2,rad),(width/2,rad)],mat,n,up)

def belt(c,inner,outer,width,mat,n=40):
    w=width/2;lathe(c,[(-w,inner),(-w,outer),(w,outer),(w,inner)],mat,n,False,True)

def shell(rows,mat,power=.42):
    # Horizontal superellipse stations (height, centre, half-width, half-depth, lateral sweep).
    N=16 if low else 36
    def sp(x):return math.copysign(abs(x)**power,x)
    def point(t,z,y,w,l,sweep):
        a=sp(cos(t));return (w*a,y+l*sp(sin(t))+sweep*a*a,z)
    loft([[point(i*tau/N,*row) for i in range(N)] for row in rows],mat)

def static():
    start(root)
    shell([(.082,0,.13,.17,0),(.108,0,.175,.225,0),(.189,0,.189,.25,0),(.215,0,.184,.25,0)],0)
    shell([(.166,0,.181,.24,0),(.188,0,.20,.268,0),(.244,.012,.207,.277,0),(.264,.016,.198,.261,0),(.28,.017,.163,.214,0)],3)
    shell([(.224,.01,.206,.277,0),(.233,.011,.208,.278,0)],5)
    disc((0,.02,.31),.109,.13,0,24,True);disc((0,.02,.325),.111,.018,4,24,True)
    shell([(.35,.084,.169,.171,0),(.371,.084,.222,.228,0),(.4,.084,.235,.242,0)],0)
    shell([(.383,.083,.227,.234,0),(.394,.083,.236,.243,0),(.425,.083,.233,.24,0)],3)
    shell([(.409,.084,.219,.225,0),(.424,.084,.235,.244,0),(.472,.084,.232,.246,0),(.486,.085,.222,.235,0),(.49,.085,.205,.222,0)],2)
    # Continuous curved dorsal shield, contrasting seam and segmented upholstery.
    shell([(.415,-.186,.148,.049,.021),(.498,-.217,.216,.052,.042),(.65,-.232,.201,.043,.043),(.851,-.25,.239,.042,.069),(.935,-.258,.217,.041,.047),(.968,-.258,.155,.032,.02)],3)
    shell([(.465,-.159,.16,.041,.01),(.53,-.16,.216,.05,.043),(.613,-.163,.197,.06,.045),(.704,-.186,.196,.054,.047),(.711,-.189,.174,.042,.031)],2)
    shell([(.707,-.19,.174,.036,.03),(.718,-.19,.207,.05,.046),(.846,-.207,.234,.052,.067),(.923,-.215,.206,.05,.048),(.949,-.222,.167,.04,.032)],2)
    shell([(.519,-.114,.118,.009,.003),(.585,-.104,.125,.014,.006),(.684,-.138,.121,.014,.006)],8)
    shell([(.729,-.141,.125,.011,.008),(.823,-.155,.134,.014,.009),(.918,-.165,.119,.011,.008)],8)
    beam(0,(-.252,.485),(-.29,.945),.077,.036,0,.01)
    for s in (-1,1):
        box((s*.048,-.264,.99),(.015,.02,.148),4,.005)
    shell([(1.012,-.245,.092,.025,.021),(1.018,-.245,.119,.038,.033),(1.032,-.246,.135,.045,.037),(1.054,-.248,.141,.048,.04),(1.109,-.249,.141,.048,.041),(1.129,-.25,.134,.044,.037),(1.143,-.25,.118,.036,.03),(1.148,-.25,.094,.025,.022)],2)
    box((0,-.293,1.077),(.14,.022,.066),3,.009)
    for side in (-1,1):
        disc((side*.048,-.264,.985),.012,.034,0,16,True)
    # Split lower apron and heel stop.
    for side in (-1,1):
        beam(.108*side,(.298,.331),(.409,.132),.057,.049,0,.012)
        box((side*.108,.424,.126),(.169,.019,.036),0,.008)
    for s in (-1,1):
        x=.27*s
        disc((s*.20,0,.16),.075,.08,4)
        # Cantilever arm support, inset channel and pad.
        beam(.245*s,(-.097,.397),(-.024,.663),.047,.069,0,.014)
        beam(.263*s,(-.099,.427),(-.03,.654),.023,.05,3,.01)
        disc((.28*s,-.084,.462),.019,.012,4)
        box((x,.107,.665),(.082,.464,.047),3,.022)
        box((x,.082,.683),(.087,.399,.01),5,.004)
        end=.21 if s==1 else .331
        box((x,(end-.127)/2,.7),(.091,end+.127,.04),2,.019)
        box((.213*s,.108,.482),(.045,.389,.055),8,.021)
        # Front and rear outrigger bridges; prevent unconnected kingpins.
        for y,cx in ((.39,.24*s),(-.276,.192*s)):
            beam(cx,(y*.51,.232),(y,.193),.05,.041,0,.009)
            box((cx*.82,y*.60,.229),(.114,.051,.038),4,.008)
            disc((cx,y,.19),.03,.052,3,16,True)
        beam(.108*s,(.249,.389),(.427,.105),.038,.043,4)
        beam(.108*s,(.351,.329),(.399,.184),.153,.042,2,.013)
        disc((.11*s,.43,.107),.019,.164,4,16)
        if not low:
            for i in range(5):
                box((s*.18,-.11+i*.029,.148),(.009,.012,.038),1,.002,.27)
            for z in (.56,.61,.66,.77,.82,.87):
                y=-.096-(z-.56)*.18 if z<.7 else -.13-(z-.73)*.14
                box((s*.065,y+.007,z),(.092,.007,.004),2,.001)
            box((s*.132,-.276,.843),(.073,.012,.014),5,.005)
    # Contoured dorsal service panel and paired slotted vents.
    shell([(.51,-.269,.051,.011,.003),(.57,-.273,.086,.018,.007),(.873,-.291,.113,.018,.012),(.915,-.291,.084,.012,.006)],0)
    if not low:
        for j in range(5):
            for side in (-1,1):
                box((side*.045,-.298-j*.0017,.686+j*.026),(.058,.009,.009),4,.0035)
        box((0,-.31,.858),(.079,.005,.009),5,.002)
    # Compact control pod, asymmetric rocker keys and recessed instrument glass.
    box((.27,.298,.677),(.114,.195,.061),0,.025)
    box((.27,.298,.703),(.111,.184,.014),3,.006)
    box((.27,.339,.713),(.094,.086,.009),6,.004)
    if not low:
        for i in range(5):
            box((.243+i*.013,.364,.718),(.009,.014,.002),5 if i<4 else 2)
        for i in range(3):disc((.241+i*.029,.319,.72),.01,.007,[7,4,5][i],12,True)
        for j in range(3):disc((.27,.261,.716+j*.006),.034-j*.004,.006,1,20,True)
    disc((.27,.261,.714),.037,.008,5,24,True)
    finish('Base')

def running(s,k):
    x=.27*s;c=(x,0,.16)
    drive=pivot('DriveWheel_'+k,c,root);start(drive)
    lathe(c,[(-.046,.112),(-.046,.138),(-.034,.156),(-.024,.16),(.024,.16),(.034,.156),(.046,.138),(.046,.112)],1,56,False,True)
    disc(c,.119,.083,0,44)
    belt((x+s*.046,0,.16),.106,.119,.012,4)
    belt((x+s*.051,0,.16),.102,.106,.007,5)
    disc((x+s*.05,0,.16),.044,.02,4,32)
    disc((x+s*.062,0,.16),.032,.014,0,24)
    disc((x+s*.069,0,.16),.017,.002,5,20)
    for i in range(7):
        t=tau*i/7
        def spoke(r,a):return (r*cos(t+a),.16+r*sin(t+a))
        beam(x+s*.047,spoke(.035,0),spoke(.106,.31),.015,.022,3,.005)
        if not low:disc((x+s*.06,*spoke(.038,0)),.003,.004,1,8)
    if not low:
        for i in range(32):
            t=tau*i/32
            for j in (-1,1):
                box((x+j*.028,.157*cos(t),.16+.157*sin(t)),(.013,.002,.006),0,0,t)
    finish('Drive_'+k)
    for end,y,cx in [('F',.39,s*.24),('R',-.276,s*.192)]:
        name=end+k
        fork=pivot('Swivel_'+name,(cx,y,.171),root);start(fork)
        disc((cx,y,.165),.028,.033,4,16,True)
        box((cx,y,.151),(.07,.043,.024),0,.009)
        for j in (-1,1):
            beam(cx+j*.029,(y+.006,.155),(y,.067),.012,.032,3,.005)
            disc((cx+j*.034,y,.069),.012,.004,4,12)
        finish('Fork_'+name)
        roller=pivot('Roll_'+name,(cx,y,.069),fork);start(roller)
        lathe((cx,y,.069),[(-.021,.042),(-.021,.059),(-.014,.069),(.014,.069),(.021,.059),(.021,.042)],1,28,False,True)
        disc((cx,y,.069),.044,.039,4,20)
        for j in (-1,1):
            disc((cx+j*.02,y,.069),.033,.004,0,16)
            if not low:belt((cx+j*.022,y,.069),.024,.027,.002,5,20)
        finish('Roller_'+name)
    hinge=pivot('Hinge_'+k,(s*.11,.43,.107),root);start(hinge)
    box((s*.11,.545,.101),(.209,.24,.026),4,.011)
    box((s*.11,.545,.114),(.196,.227,.009),0,.004)
    if not low:
        for j in range(8):box((s*.11,.46+.024*j,.12),(.16,.009,.004),2,.001)
        box((s*.11,.649,.12),(.107,.006,.003),5,.001)
    finish('Footrest_'+k)


for low in (False,True):
    if low:
        # Far shell shares all pivots. Reuse empties and give mesh children distinct labels.
        make=pivot;endmesh=finish
        def pivot(name,pos,parent=None):return b.data.objects[name]
        def finish(label):return endmesh('Far_'+label)
    static();running(1,'R');running(-1,'L')
pivot=make
low=False
handle=pivot('JoystickHandle',(.27,.261,.716),root)
start(handle);disc((.27,.261,.752),.008,.072,4,16,True);endmesh('Stem')
start(handle);lathe((.27,.261,.799),[(-.0205,.009),(-.017,.0131),(.007,.0131),(.017,.012),(.0205,.009)],1,20,True);endmesh('Grip')
start(handle);disc((.27,.261,.819),.010,.004,5,16,True);endmesh('Top')
for n,pos in [('SeatAnchor',(0,0,.49)),('EyeAnchor',(0,0,1.168)),('PelvisAnchor',(0,.036,.586)),('RoboticArmMount',(-.27,-.117,.649)),('ControllerAnchor',(.27,.261,.716))]:pivot(n,pos,root)
for s,k in [(-1,'L'),(1,'R')]:
    pivot('Wrist_'+k,(s*.27,.17,.76),root);pivot('Sole_'+k,(s*.11,.545,.122),b.data.objects['Hinge_'+k])
b.context.view_layer.update()
for far in [False,True]:
    print('triangles',far,sum(len(o.data.loop_triangles) for o in scene.objects if o.type=='MESH' and o.name.startswith('Far_')==far))
b.ops.export_scene.fbx(filepath=str(assets/'Orbit.fbx'),axis_forward='-Z',axis_up='Y',bake_anim=False,apply_scale_options='FBX_SCALE_UNITS')
for o in scene.objects:
    if o.name.startswith('Far_'):o.hide_set(True);o.hide_render=True
scene.world=b.data.worlds.new('Studio');scene.world.color=(.68,.73,.8)
b.ops.object.camera_add(location=(1.53,2.18,1.43));cam=scene.camera=b.context.object
cam.rotation_euler=(Vector((0,.108,.56))-cam.location).to_track_quat('-Z','Y').to_euler();cam.data.lens=66
scene.render.resolution_percentage=100;scene.render.resolution_x=850;scene.render.resolution_y=920
b.context.preferences.filepaths.save_version=0
b.ops.wm.save_as_mainfile(filepath=str(out/'Orbit.blend'))
