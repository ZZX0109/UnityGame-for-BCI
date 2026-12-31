import bpy,math,os,time,sys,random
from pathlib import Path
import numpy as np
from mathutils import Vector, Matrix
sys.path.insert(0,str(Path(__file__).resolve().parent))
from forms import *
import sculpt, surface, outfit, groom_new
def look(o,at):
    o.rotation_euler=(Vector(at)-o.location).to_track_quat('-Z','Y').to_euler()
def lamp(name,at,aim,power,r,g,b,size,h=None):
    l=bpy.data.lights.new(name,'AREA');l.energy=power;l.shape='DISK' if h is None else 'RECTANGLE'
    l.size=size;l.color=(r,g,b)
    if h is not None:l.size_y=h
    ob=bpy.data.objects.new(name,l);sc.collection.objects.link(ob);ob.location=at;look(ob,aim)
    return ob
def studio():
    global sc
    sc=bpy.context.scene
    sc.render.engine='CYCLES'
    sc.cycles.use_denoising=True;sc.cycles.max_bounces=7;sc.cycles.transparent_max_bounces=10
    sc.cycles.transmission_bounces=5;sc.cycles.glossy_bounces=4;sc.cycles.diffuse_bounces=3
    sc.cycles.sample_clamp_indirect=4.
    sc.cycles.use_adaptive_sampling=True;sc.cycles.adaptive_threshold=.018
    sc.render.film_transparent=False
    sc.render.image_settings.file_format='PNG';sc.render.image_settings.color_mode='RGB'
    sc.render.image_settings.compression=24;sc.render.resolution_percentage=100
    sc.view_settings.view_transform='AgX';sc.view_settings.look='AgX - Medium High Contrast'
    sc.view_settings.exposure=-.84
    sc.world=bpy.data.worlds.new('North light');sc.world.use_nodes=True
    nt=sc.world.node_tree
    bg=nt.nodes.get('Background')
    bg.inputs[0].default_value=(.44,.535,.63,1);bg.inputs[1].default_value=.185
    key=lamp('01 · softbox',(-1.31,-1.8,2.76),(0,0,1.4),162,1.,.933,.846,1.42,1.9)
    lamp('02 · fill',(1.97,-1.34,1.86),(0,0,1.31),33,.785,.894,1,2.1)
    lamp('03 · hair light',(1.46,.9,2.62),(0,0,1.48),91,1,.896,.748,.64,1.52)
    lamp('04 · eye card',(.19,-1.44,1.96),(0,0,1.56),6,1.,.946,.87,.43,.135)
    lamp('05 · shoulder strip',(-1.5,1.28,1.63),(0,0,1.42),32,.76,.883,1.,.35,1.75)
    lamp('06 · floor wash',(-1.8,-1.14,.85),(0,.13,.4),56,1,.96,.9,1.6)
    sweep=[(-8,-.0004),(1.25,-.0004)]+[(1.25+1.25*math.sin(a),1.25-1.25*math.cos(a)) for a in np.linspace(.01,math.pi/2,25)]+[(2.5,8)]
    vv=[(x,y,z) for y,z in sweep for x in (-12,12)]
    f=[(j,j+1,j+3,j+2) for j in range(0,len(vv)-2,2)]
    m=bpy.data.meshes.new('Seamless studio');m.from_pydata(vv,[],f)
    o=bpy.data.objects.new('Studio sweep',m);sc.collection.objects.link(o)
    backdrop,nt,p=surface.solid('Soft slate',(.082,.104,.118),.86)
    m.materials.append(backdrop)
    for q in m.polygons:q.use_smooth=True
    lamp('07 · backdrop pool',(-.71,.36,2.85),(0,2.42,1.11),86,.83,.93,1,2.35)
    bpy.ops.object.camera_add()
    sc.camera=bpy.context.object
    sc.camera.data.clip_start=.025
def gpu(sc):
    prefs=bpy.context.preferences.addons['cycles'].preferences
    for tech in ('OPTIX','CUDA'):
        try:
            prefs.compute_device_type=tech;prefs.get_devices()
            ds=[d for d in prefs.devices if d.type==tech]
            if ds:
                for d in prefs.devices:d.use=d.type==tech
                sc.cycles.device='GPU'
                print('GPU',ds[0].name,flush=True);return
        except Exception:continue
def frame(code,view,out,quality):
    sc=bpy.context.scene
    cam=sc.camera
    h=heights[code]
    k=h/(np.load(work/(code+'.npy'))[:,2].ptp() if int(np.__version__.split('.')[0])<2 else np.ptp(np.load(work/(code+'.npy'))[:,2]))
    face=(np.load(work/(code+'.npy'))[np.linalg.norm(base-np.array([.0335,-.061,1.63458]),axis=1).argmin(),2]-.002)*k
    if view in ('face','oblique','profile','straight','bust','eye'):
        turn={'face':.014,'straight':0.,'oblique':-.751,'profile':1.53,'bust':-.24,'eye':.15}[view]
        x=.002;y=-.011;z=face-.032 if view!='bust' else face-.089
        dz=.016
        width=.385 if view in ('face','straight') else .405
        if view=='bust':width=.598
        if view=='eye':width=.148;y=-.049;z=face-.016
        dist=1.345
        if view=='profile':y=.02
    else:
        turn={'front':0.,'back':math.pi,'three':-.64,'left':-math.pi/2,'right':math.pi/2}[view]
        x=0;y=.018;z=.938;dz=.10;width=2.123;dist=4.95
    cam.location=Vector((x,y,z))+Vector((math.sin(turn)*dist,-math.cos(turn)*dist,dz))
    cam.data.lens=36*dist/width;cam.data.sensor_fit='VERTICAL';cam.data.sensor_height=36
    look(cam,(x,y,z))
    cam.data.dof.use_dof=bool(view in ('bust',))
    cam.data.dof.focus_distance=dist-.043*k if view!='profile' else dist-.062
    cam.data.dof.aperture_fstop=33 if view!='bust' else 7.1
    cam.data.dof.aperture_blades=9
    sc.cycles.samples={'quick':8,'test':16,'proof':36,'hero':64}[quality]
    sc.render.resolution_x={'quick':528,'test':704,'proof':1024,'hero':1280}[quality]
    sc.render.resolution_y=int(sc.render.resolution_x*1.25)
    if view in ('front','left','right','back','three'):sc.render.resolution_y=int(sc.render.resolution_x*1.52)
    sc.render.filepath=str(out/(code+'-'+view+'.png'))
def build(code,flags):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    body,mat,v=sculpt.source(code)
    print('import modifiers',[m.name for m in body.modifiers],flush=True)
    body.modifiers.clear()
    kit=outfit.make(body,base,v,mat,code)
    assert all(kit) and len(kit)>=2, 'Outfit required'
    mask=next(m for m in body.modifiers if m.type=='MASK')
    group=mask.vertex_group
    body.modifiers.remove(mask)
    if 'nohair' not in flags:groom_new.make(body,base,v,mat,code)
    m,mat,loops,counts,final,rest=sculpt.sculpt(body,code,False)
    mask=body.modifiers.new('Lining | covered body','MASK')
    mask.vertex_group=group;mask.invert_vertex_group=True
    surface.apply(m,mat,loops,counts,rest,code)
    if (here/'lashes.py').is_file() and 'bare' not in flags:
        import lashes
        lashes.apply(body,mat,loops,counts,final,rest,code)
    # Set height for the display only. The unposed design stays in the same local basis.
    holder=bpy.data.objects.new('Proportion · '+code,None);bpy.context.scene.collection.objects.link(holder)
    for ob in list(bpy.context.scene.objects):
        if ob!=holder and not ob.parent:ob.parent=holder
    k=heights[code]/np.ptp(v[:,2]);holder.scale=(k,k,k);holder.location.z=-k*final[:,2].min()
    body['studio_variant']=code
    studio()
    bpy.context.view_layer.update()
    return body
if __name__=='__main__':
    args=sys.argv[sys.argv.index('--')+1:]
    code,folder,quality=args[:3]
    views=[v for v in args[3:] if v not in ('save','read','bare','nohair','store')]
    out=review/folder;out.mkdir(exist_ok=True,parents=True)
    bp=review/'Blender'/(code+'.blend')
    if 'read' in args:bpy.ops.wm.open_mainfile(filepath=str(bp))
    else:build(code,args)
    gpu(bpy.context.scene)
    if 'save' in args:
        bp.parent.mkdir(parents=True,exist_ok=True)
        frame(code,'face',out,'proof')
        bpy.context.preferences.filepaths.save_version=0
        bpy.ops.wm.save_as_mainfile(filepath=str(bp),compress=True,relative_remap=True)
    for name in views:
        frame(code,name,out,quality)
        bpy.ops.render.render(write_still=True)
