"""Physically shaded portrait skin, eye optics and lip colour on the original UDIM layout."""
import bpy,numpy as np
from forms import stock
from sculpt import get
from pathlib import Path
def node(nt,name,x,y,label=''):
    n=nt.nodes.new('ShaderNode'+name);n.location=(x,y)
    if label:n.label=label
    return n
def solid(name,col,r=.49):
    m=bpy.data.materials.new(name)
    m.diffuse_color=(*col,1);m.use_nodes=True
    nt=m.node_tree;p=nt.nodes.get('Principled BSDF')
    p.inputs['Base Color'].default_value=(*col,1)
    p.inputs['Roughness'].default_value=r
    p.location=(220,300);nt.nodes.get('Material Output').location=(590,300)
    return m,nt,p
def mathnode(nt,op,a,b,x,y):
    q=node(nt,'Math',x,y);q.operation=op
    for i,src in enumerate([a,b]):
        if isinstance(src,(float,int)):q.inputs[i].default_value=src
        else:nt.links.new(src,q.inputs[i])
    return q.outputs[0]
def mult(nt,q,r,x,y,power=1.):
    n=node(nt,'MixRGB',x,y);n.blend_type='MULTIPLY';n.inputs[0].default_value=power
    nt.links.new(q,n.inputs[1])
    if isinstance(r,tuple):n.inputs[2].default_value=(*r,1)
    else:nt.links.new(r,n.inputs[2])
    return n.outputs[0]
def attr(nt,name,x,y,color=True):
    a=node(nt,'Attribute',x,y);a.attribute_name=name
    return a.outputs['Color' if color else 'Fac']
def tex(nt,token,number,x,y):
    p=stock/'textures/4K'/(token+'.'+str(number)+'.exr')
    im=bpy.data.images.load(str(p),check_existing=True);im.colorspace_settings.name='Non-Color'
    nd=node(nt,'TexImage',x,y,token);nd.image=im;nd.interpolation='Linear';nd.extension='REPEAT'
    return nd.outputs[0]
def bump(nt,height,bs,strength,dist,x,y):
    bm=node(nt,'Bump',x,y);bm.inputs['Distance'].default_value=dist;bm.inputs['Strength'].default_value=strength
    nt.links.new(height,bm.inputs['Height'])
    nt.links.new(bm.outputs['Normal'],bs.inputs['Normal'])
    return bm
def skin(code,t):
    f=code[1]=='F'
    m,nt,p=solid(code+' | Dermis '+str(t),(.48,.25,.16))
    key='Dark_Skin_Color' if code[0]=='C' else 'Light_Skin_Color'
    tone={'AF':(.847,.842,.845),'AM':(.62,.627,.604),'BF':(.94,.875,.84),'BM':(.741,.672,.66),'CF':(1.94,1.82,1.76),'CM':(1.53,1.46,1.46)}[code]
    pigment=tex(nt,key,t,-1400,800)
    pigment=mult(nt,pigment,tone,-1020,800)
    pigment=mult(nt,pigment,attr(nt,'Pigment',-1000,570),-720,770)
    coords=node(nt,'TexCoord',-1560,-230)
    breakup=node(nt,'TexNoise',-1270,-200,'Submillimetre pores')
    nt.links.new(coords.outputs['Object'],breakup.inputs['Vector'])
    breakup.inputs['Scale'].default_value=1530
    breakup.inputs['Detail'].default_value=2.95;breakup.inputs['Roughness'].default_value=.69
    spots=node(nt,'TexNoise',-1270,100,'Pigmentation')
    nt.links.new(coords.outputs['Object'],spots.inputs['Vector']);spots.inputs['Scale'].default_value=144;spots.inputs['Detail'].default_value=5.1
    shades=node(nt,'ValToRGB',-710,520)
    shades.color_ramp.elements[0].position=.24;shades.color_ramp.elements[0].color=(.81,.685,.615,1.)
    shades.color_ramp.elements[1].position=.69
    nt.links.new(spots.outputs[0],shades.inputs[0])
    pigment=mult(nt,pigment,shades.outputs[0],-385,692,.32)
    pigment=mult(nt,pigment,breakup.outputs['Fac'],-132,645,.076)
    nt.links.new(pigment,p.inputs['Base Color'])
    p.inputs['IOR'].default_value=1.413;p.inputs['Specular IOR Level'].default_value=.34 if code[0]!='C' else .30
    p.inputs['Subsurface Weight'].default_value=.44 if f else .378
    p.inputs['Subsurface Radius'].default_value=(1.,.455,.265)
    p.inputs['Subsurface Scale'].default_value=.00112 if code[0]!='C' else .00088
    p.inputs['Coat Weight'].default_value=.018;p.inputs['Coat Roughness'].default_value=.365
    r=tex(nt,'Skin_Roughness',t,-820,236)
    r=mathnode(nt,'ADD',r,.054 if f else .066,-520,212)
    nt.links.new(mathnode(nt,'ADD',r,attr(nt,'Oil',-514,9,False),-274,185),p.inputs['Roughness'])
    pores=tex(nt,'Skin_Height',t,-822,-395)
    height=mathnode(nt,'ADD',pores,mathnode(nt,'MULTIPLY',breakup.outputs['Fac'],.017,-722,-164),-434,-232)
    if code=='BM':
        age=tex(nt,'Skin_Age_Height',t,-855,-761)
        height=mathnode(nt,'ADD',height,mathnode(nt,'MULTIPLY',age,.28,-500,-729),-240,-475)
    bump(nt,height,p,.71 if f else .76,.00158,-50,-180)
    return m
def eye(code):
    iris,nt,bs=solid('Iris | '+code,(.097,.039,.016),.48)
    tone={'AF':(.315,.37,.442),'AM':(.257,.31,.363),'BF':(1.04,2.55,6.33),'BM':(.64,2.1,4.4),'CF':(.373,.392,.42),'CM':(.21,.245,.30)}[code]
    rgb=mult(nt,tex(nt,'Iris_Color',1007,-882,472),tone,-390,467)
    nt.links.new(mult(nt,rgb,attr(nt,'Orbit',-535,54),-135,503),bs.inputs['Base Color'])
    bump(nt,tex(nt,'Iris_Height',1007,-680,-66),bs,.22,.00086,-224,-39)
    bs.inputs['Specular IOR Level'].default_value=.19
    pupil,_,pb=solid('Pupil',(.0012,.00068,.00047),.62)
    pb.inputs['Specular IOR Level'].default_value=.03
    scl,nt,p=solid('Sclera | Cornea',(.51,.465,.42),.24)
    rgb=tex(nt,'Sclera_Color',1005,-980,442)
    cm=node(nt,'MixRGB',-586,472)
    cm.inputs[0].default_value=.56;cm.inputs[1].default_value=(.391,.383,.359,1)
    nt.links.new(rgb,cm.inputs[2]);nt.links.new(mult(nt,cm.outputs[0],attr(nt,'Orbit',-541,66),-237,503),p.inputs['Base Color'])
    p.inputs['Subsurface Weight'].default_value=.26;p.inputs['Subsurface Scale'].default_value=.00041
    p.inputs['Roughness'].default_value=.243;p.inputs['IOR'].default_value=1.37
    tr=node(nt,'BsdfTransparent',-238,-280)
    gl=node(nt,'BsdfGlass',-239,-463)
    gl.inputs['Roughness'].default_value=.041;gl.inputs['IOR'].default_value=1.26
    mix=node(nt,'MixShader',72,-261);mix.inputs[0].default_value=.43
    nt.links.new(tr.outputs[0],mix.inputs[1]);nt.links.new(gl.outputs[0],mix.inputs[2])
    glint=node(nt,'BsdfAnisotropic',78,-498);glint.inputs['Roughness'].default_value=.042
    cornea=node(nt,'MixShader',342,-274);cornea.inputs[0].default_value=.021
    nt.links.new(mix.outputs[0],cornea.inputs[1]);nt.links.new(glint.outputs[0],cornea.inputs[2])
    mixed=node(nt,'MixShader',637,126)
    nt.links.new(attr(nt,'CorneaMask',345,-670,False),mixed.inputs[0])
    nt.links.new(p.outputs[0],mixed.inputs[1]);nt.links.new(cornea.outputs[0],mixed.inputs[2])
    out=nt.nodes.get('Material Output');out.location=(865,120)
    nt.links.new(mixed.outputs[0],out.inputs[0])
    water,nt,b=solid('Lacrimal film',(.68,.46,.40),.095)
    b.inputs['IOR'].default_value=1.336;b.inputs['Transmission Weight'].default_value=.78
    tr=node(nt,'BsdfTransparent',55,-202);mx=node(nt,'MixShader',502,80);mx.inputs[0].default_value=.34
    nt.links.new(tr.outputs[0],mx.inputs[1]);nt.links.new(b.outputs[0],mx.inputs[2])
    nt.links.new(mx.outputs[0],nt.nodes.get('Material Output').inputs[0])
    return iris,pupil,scl,water
def apply(m,mat,loops,n,rest,code):
    iris,pupil,scl,water=eye(code)
    mouth,nt,b=solid('Mouth interior',(.115,.019,.017),.37)
    nt.links.new(tex(nt,'Mouth_Color',1008,-640,315),b.inputs['Base Color'])
    r=np.hypot(np.abs(rest[:,0])-.03349,rest[:,2]-1.63458)
    cornea=np.clip((.00633-r)/.00078,0,1)*np.clip((-rest[:,1]-.051)/.004,0,1)
    ex=np.abs(rest[:,0])*1000-33.49
    dz=rest[:,2]*1000-1634.58
    # Optical occlusion from eyelid overhang. Preserve a drowned upper iris and a clean limbal transition.
    upper=np.clip((3.1-.025*ex*ex+.06*ex-dz)/4.13,0,1)
    flank=np.clip((13.2-np.abs(ex))/6.6,0,1)
    orbit=(.43+.57*upper)*(.65+.35*flank)*(.80 if code[0]!='C' else .58)
    oc=np.ones((len(rest),4),'f')
    oc[:,:3]=orbit[:,None]*np.array([.989,.963,.934])
    m.color_attributes.new(name='Orbit',type='FLOAT_COLOR',domain='POINT').data.foreach_set('color',oc.ravel())
    cornea=m.attributes.new(name='CorneaMask',type='FLOAT',domain='POINT').data.foreach_set('value',cornea.astype('f'))
    skinmats=[skin(code,t) for t in range(1001,1005)]
    uv=get(m.uv_layers.active.data,'uv',2)
    tile=np.clip(np.floor(uv[np.cumsum(n)-n,0]).astype(int),0,3)
    indices=np.select([mat==0,mat==1,mat==2,mat==3,mat==7],[0,1,2,3,4],5+tile).astype('i')
    m.materials.clear()
    for a in [iris,mouth,pupil,scl,water]+skinmats:m.materials.append(a)
    m.polygons.foreach_set('material_index',indices)
    m.update()
