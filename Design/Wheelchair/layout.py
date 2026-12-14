"""Original spatial study. X right, Y forward, Z up. Dimensions in metres."""
import bpy as b, math
from pathlib import Path
from mathutils import Vector
out=Path(__file__).resolve().parent
b.ops.wm.read_factory_settings(use_empty=True)
scene=b.context.scene
scene.unit_settings.system='METRIC'
mats=[]
for name,rgb in [('Rubber',(.028,.037,.05)),('Cushion',(.08,.105,.15)),('Alloy',(.37,.46,.53)),('Enamel',(.79,.84,.86)),('Accent',(.02,.52,.58)),('Panel',(.01,.055,.085))]:
    m=b.data.materials.new(name)
    m.diffuse_color=(*rgb,1)
    mats.append(m)
def group(n,p,parent=None):
    o=b.data.objects.new(n,None)
    scene.collection.objects.link(o)
    o.location=p
    o.empty_display_size=.025
    if parent: link(o,parent)
    return o
def link(o,parent):
    b.context.view_layer.update()
    o.parent=parent
    o.matrix_parent_inverse=parent.matrix_world.inverted()
def part(n,p,d,m,parent,bevel=.01,axis=None,tilt=0):
    if axis:
        b.ops.mesh.primitive_cylinder_add(vertices=40,radius=d[0],depth=d[1],location=p)
    else:
        b.ops.mesh.primitive_cube_add(size=1,location=p)
    o=b.context.object
    o.name=n
    if not axis:
        o.dimensions=d
        b.ops.object.transform_apply(location=False,rotation=False,scale=True)
    o.rotation_euler=(tilt,math.pi/2 if axis=='x' else 0,0)
    o.data.materials.append(mats[m])
    if bevel:
        f=o.modifiers.new('Edge radius','BEVEL')
        f.width=bevel
        f.segments=3
        o.modifiers.new('Normals','WEIGHTED_NORMAL')
    link(o,parent)
    return o
root=group('WheelchairRoot',(0,0,0))
ch=part('Chassis',(0,0,.201),(.42,.536,.14),3,root,.046)
part('BatteryBox',(0,0,.13),(.39,.44,.105),0,ch,.033)
part('Trim',(0,0,.237),(.424,.531,.018),4,ch,.008)
part('Lift',(0,.01,.314),(.21,.26,.147),2,ch,.022)
seat=group('Seat',(0,0,.49),root)
part('SeatPan',(0,.041,.382),(.45,.46,.045),0,seat)
part('Cushion',(0,.04,.444),(.462,.46,.092),1,seat,.042)
part('Backrest',(0,-.202,.713),(.434,.09,.58),1,seat,.043,tilt=.105)
part('Spine',(0,-.258,.725),(.19,.045,.562),3,seat,.02,tilt=.105)
part('Post',(0,-.286,1.001),(.042,.027,.19),2,seat)
part('Headrest',(0,-.247,1.08),(.25,.093,.14),1,seat,.045)
group('SeatAnchor',(0,0,.49),seat)
for s,k in [(-1,'L'),(1,'R')]:
    x=s*.27
    wheel=group('DriveWheel_'+k,(x,0,.16),root)
    part('Motor',(s*.213,0,.16),(.072,.096),2,ch,.01,'x')
    for n,off,r,w,mat in [('Tire',.007,.16,.098,0),('Rim',.054,.119,.012,2),('Inset',.060,.096,.008,1),('Cap',.065,.044,.01,4)]:
        part(n,(x+s*off,0,.16),(r,w),mat,wheel,.012 if n=='Tire' else .002,'x')
    for j in range(5):
        a=j*math.tau/5
        part('Spoke',(s*.336,.068*math.cos(a),.16+.068*math.sin(a)),(.005,.066,.015),2,wheel,.002,tilt=a)
    for y,end in [(-.276,'R'),(.302,'F')]:
        cx=s*.192
        part('Suspension',(cx,y*.82,.208),(.056,.17,.05),2,ch)
        pivot=group('Caster_'+end+k,(cx,y,.214),root)
        part('ForkTop',(cx,y,.179),(.1,.052,.043),0,pivot)
        for dx in [-.04,.04]:
            part('Fork',(cx+dx,y,.129),(.014,.039,.112),2,pivot)
        roller=group('Roll',(cx,y,.074),pivot)
        part('Roller',(cx,y,.074),(.074,.062),0,roller,.009,'x')
        part('CasterHub',(cx,y,.074),(.025,.101),4,roller,.003,'x')
    arm=group('Armrest_'+k,(x,-.117,.685),seat)
    part('Support',(s*.24,-.117,.407),(.121,.06,.044),2,arm)
    part('Pillar',(x,-.117,.542),(.038,.052,.28),2,arm)
    part('Rail',(x,.032,.664),(.064,.383,.042),3,arm)
    part('ElbowPad',(x,.032,.7),(.092,.392,.04),1,arm,.019)
    group('HandRestAnchor_'+k,(x,.172,.72),arm)
    for sign in [1]:
        part('SideBolster',(s*.193,-.202+.044*sign,.715+sign*.157),(.066,.134,.212),1,seat,.03,tilt=.105)
    leg=group('Legrest_'+k,(s*.109,.254,.39),seat)
    part('LegRail',(s*.109,.344,.254),(.04,.045,.344),2,leg,.009,tilt=.52)
    part('CalfPad',(s*.109,.378,.255),(.156,.048,.168),1,leg,.02,tilt=.52)
    part('HeelLink',(s*.109,.43,.109),(.05,.086,.035),2,leg)
    foot=part('Footrest_'+k,(s*.11,.545,.102),(.21,.242,.03),0,leg,.012)
    for j in range(6):
        part('Tread',(s*.11,.465+j*.031,.119),(.172,.009,.005),1,foot,.002)
panel=part('ControlPanel',(.27,.298,.689),(.111,.196,.068),0,arm,.029)
part('DisplayScreen',(.27,.35,.724),(.076,.048,.006),5,panel,.003)
for i in range(4):
    part('Charge',(.247+.015*i,.35,.728),(.01,.019,.003),4,panel,.001)
    part('Button',(.237+.022*i,.308,.726),(.008,.009),3 if i else 4,panel,.002,'z')
base=part('JoystickBase',(.27,.261,.731),(.036,.024),1,panel,.007,'z')
handle=group('JoystickHandle',(.27,.261,.742),base)
part('Stem',(.27,.261,.761),(.009,.046),2,handle,.003,'z')
part('Grip',(.27,.261,.79),(.022,.041),0,handle,.01,'z')
part('Top',(.27,.261,.81),(.016,.004),4,handle,.002,'z')
group('RoboticArmMount',(-.27,-.117,.649),seat)
b.context.view_layer.update()
deps=b.context.evaluated_depsgraph_get()
meshes=[o.evaluated_get(deps) for o in scene.objects if o.type=='MESH']
verts=[o.matrix_world@v.co for o in meshes for v in o.data.vertices]
print('SIZE', [round(max(v[i] for v in verts)-min(v[i] for v in verts),4) for i in range(3)],'TRIS',sum(len(o.data.loop_triangles) for o in meshes))
b.ops.export_scene.fbx(filepath=str(out/'SeatedStudy.fbx'),axis_forward='-Z',axis_up='Y',bake_anim=False,apply_scale_options='FBX_SCALE_UNITS')
scene.render.engine='BLENDER_WORKBENCH'
sh=scene.display.shading
sh.light='STUDIO'
sh.color_type='MATERIAL'
sh.show_cavity=True
sh.cavity_type='BOTH'
scene.world=b.data.worlds.new('Studio')
scene.world.color=(.54,.59,.66)
scene.render.resolution_x=900
scene.render.resolution_y=800
scene.render.resolution_percentage=100
b.ops.object.camera_add()
cam=scene.camera=b.context.object
for name,loc,target,lens in [('Chair',(.99,1.66,1.26),(0,.11,.55),37),('Gaze',(0,0,1.168),(0,.32,.66),17)]:
    cam.location=loc
    cam.rotation_euler=(Vector(target)-cam.location).to_track_quat('-Z','Y').to_euler()
    cam.data.lens=lens
    scene.render.filepath=str(out/(name+'.png'))
    b.ops.render.render(write_still=True)
b.ops.wm.save_as_mainfile(filepath=str(out/'SeatedStudy.blend'))

# Independent guides, excluded from FBX and the saved chair.
def guide(n,p,d):
    b.ops.mesh.primitive_uv_sphere_add(segments=32,ring_count=16,location=p)
    o=b.context.object
    o.name=n
    o.dimensions=d
    o.data.materials.append(mats[2])
for sign in [-1,1]:
    x=sign*.27
    guide('Forearm',(x,.043,.76),(.081,.31,.08))
    guide('Palm',(x,.213 if sign<0 else .193,.759 if sign<0 else .778),(.086,.128 if sign<0 else .084,.054))
scene.render.filepath=str(out/'Fit.png')
b.ops.render.render(write_still=True)

