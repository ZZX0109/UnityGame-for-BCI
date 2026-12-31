"""Rest bodies in Vitruvian design space. No rig, animation, evaluation or retargeting here."""
from pathlib import Path
import numpy as np,json,hashlib
here=Path(__file__).resolve().parent
shared=here.parents[2]
stock=shared/'LL01-H02-Sources/raw'
review=shared/'LL01-Sculpt-Preview'
work=review/'work'
base=np.load(stock/'morphs/L1/Default.npy').astype('f')
heights=dict(AF=1.67,AM=1.78,BF=1.715,BM=1.817,CF=1.685,CM=1.79)
recipes={
'AF':dict(BodyType_EctoMorph=.47,BodyType_Lean=.23,Waist_Hips_Width=.05,Waist_Width=-.06,Neck_Length=.23,Jaw_Width=-.38,Cheeks_BuccalFat=.27,Cheeks_UpperCheek_Bone=.20,Chin_Width=-.42,Chin_PosZ=-.23,Race_EastAsian=.94,Face_FrontalBone_BrowRidge=-.14,Eyes_Size=.078,Eyes_Eyelid_Monolid=.26,Eyes_EyelidsAngle=.18,Eyes_UpperLidOpenness=.12,Nose_NasalBone=-.14,Nose_Potrusion=-.5,Mouth_Lips_UpperLipArch=.26,Mouth_Lips_Height=.04,Legs_Thigh_Gap=.16),
'AM':dict(BodyType_MesoMorph=.52,BodyType_Muscular=.20,Shoulders_ShoulderWidth=.36,Arms_BicepSize=.32,Arms_TricepSize=.32,Neck_Girth=.27,Jaw_Width=.33,Jaw_Definition=.36,Chin_Height=-.23,Chin_Portrusion=.28,Race_EastAsian=.89,Cheeks_BoneDefinition=.36,Cheeks_BuccalFat=-.08,Face_Zygomatic_Bone=.28,Eyes_Eyelid_hooded=.16,Eyes_EyelidsAngle=.15,Eyes_Size=-.022,Nose_NasalBone=.12,Nose_NoseHeight=.26,Mouth_Lips_Length=.08,Mouth_Lips_Height=-.07),
'BF':dict(BodyType_Lean=.34,BodyType_LongProportions=.32,Shoulders_ShoulderWidth=.14,Arms_Forearm_Girth=.16,Legs_Thigh_Gap=.13,Race_White=.85,Chin_Portrusion=.36,Chin_Width=-.13,Chin_Height=-.21,Cheeks_BoneDefinition=.46,Cheeks_UpperCheek_Bone=.18,Cheeks_BuccalFat=-.07,Jaw_Definition=.39,Jaw_Width=-.16,Nose_Potrusion=.54,Nose_Tip_Potrusion=.34,Nose_BridgeProminence=.48,Nose_NostrilSize=-.06,Eyes_EyelidsCrease=.24,Eyes_Distance=-.05,Eyes_Size=.035,Mouth_Lips_UpperLipDepth=.22,Mouth_Lips_Height=.12,Mouth_Lips_Length=.19),
'BM':dict(BodyType_MesoMorph=.70,BodyType_Muscular=.15,Shoulders_ShoulderWidth=.27,Shoulders_ShoulderTrapeziusSize=.34,Arms_Forearm_Girth=.3,Neck_Girth=.25,Jaw_Width=.60,Jaw_Mandible=.31,Chin_ChinCleft=.27,Chin_Portrusion=.47,Race_White=.68,Race_MiddleEastern=.34,Cheeks_BuccalFat=-.24,Cheeks_BoneDefinition=.28,Face_FrontalBone_BrowRidge=.34,Eyes_EyeBagsProminence=.16,Eyes_Eyelid_hooded=.23,Nose_BridgeProminence=.57,Nose_Potrusion=.69,Nose_TipCrease=.18,Mouth_PhiltrumDepth=.17,Mouth_Lips_Height=-.13,Age_Old=.095),
'CF':dict(BodyType_EctoMorph=.10,BodyType_MesoMorph=.32,Legs_Quad_Size=.38,Legs_Calves_Size=.28,Waist_Hips_Width=.24,Arms_TricepSize=.25,Legs_Thigh_Gap=.20,Race_African=.97,Cheeks_UpperCheek_Bone=.46,Cheeks_BuccalFat=.05,Jaw_Width=-.11,Chin_Height=.11,Chin_Width=.03,Eyes_EyelidsAngle2=.23,Face_Zygomatic_Bone=.34,Nose_NostrilSize=.61,Nose_BridgeProminence=-.33,Nose_Potrusion=-.36,Mouth_Lips_Height=.43,Mouth_Lips_BottomLipDepth=.27,Mouth_Lips_UpperLipDepth=.46,Mouth_Lips_Length=.19),
'CM':dict(BodyType_MesoMorph=.48,BodyType_Lean=.37,BodyType_Muscular=.30,Shoulders_ShoulderWidth=.34,Arms_BicepSize=.39,Arms_TricepSize=.28,Legs_Hamstring_Size=.27,Legs_Quad_Size=.35,Race_African=.89,Jaw_Mandible=.28,Jaw_Definition=.37,Chin_SecondaryWidth=.26,Face_Zygomatic_Bone=.39,Cheeks_BoneDefinition=.33,Cheeks_BuccalFat=-.15,Nose_BridgeProminence=-.21,Nose_NostrilSize=.41,Nose_Tip_Potrusion=.27,Eyes_EyelidsAngle2=.18,Eyes_Size=-.05,Mouth_Lips_UpperLipDepth=.34,Mouth_Lips_BottomLipDepth=.42,Mouth_Lips_Height=.36,Mouth_Lips_Length=.27)}
def delta(name,layer='L2'):
    p=stock/'morphs'/layer/name
    if p.with_suffix('.npz').exists():
        a=np.load(p.with_suffix('.npz'))
        out=np.zeros_like(base);out[a['idx']]=a['delta'];return out
    return np.load(p.with_suffix('.npy')).astype('f')
def make(code):
    f=code.endswith('F')
    rel={'Gender_Female' if f else 'Gender_Male':.985,'Chest_Nipple_Potrusion':-.27,'Legs_Quad_Size':.16,'Legs_Calves_Size':.2,'Generic_Assymetry':.043 if f else .067,'Legs_Thigh_Gap':.14,'Legs_FlatFoot':-.12,'Hands_FingernailLength':.10}
    rel.update(recipes[code]);v=base.copy()
    for k,w in rel.items():v+=delta(k)*w
    # Neutral but alert facial attitude, slight L/R offset.
    pose=dict(Smile_Lips_Closed=dict(AF=.19,AM=.096,BF=.12,BM=.061,CF=.24,CM=.13)[code],
              Cheeks_Raised_Left=.058,Cheeks_Raised_Right=.048,Lower_Eyelid_Squint=.047,
              Eyebrows_OuterBrow_Raised_Left=.045,Lips_Dimple_Left=.028)
    for k,w in pose.items():v+=delta(k,'L3')*w
    x,y,z=base.T*1000
    ax=np.abs(x);sg=np.sign(x)
    def pull(cx,cy,cz,sx,sy,sz,dx=0,dy=0,dz=0,mid=False):
        fall=np.exp(-(((x if mid else ax)-cx)/sx)**2-((y-cy)/sy)**2-((z-cz)/sz)**2)*.001
        v[:,0]+=dx*fall*(1 if mid else sg);v[:,1]+=dy*fall;v[:,2]+=dz*fall
    j='ABC'.index(code[0])
    # Individually modelled frontal, zygoma, tear trough, chin and profile volumes.
    pull(0,-56,1687,55,32,38,dy=(-2.7 if f else -1.2),mid=True)
    pull(33,-64,1655,27,14,8,dy=-.75 if f else -1.67,dz=.31)
    pull(45,-54,1611,20,21,18,dx=[1.5,.5,1.6][j],dy=[-2,-1.1,-2.1][j],dz=[0,1.2,.5][j])
    pull(36,-50,1580,24,26,27,dx=-1.1 if f else -.44,dy=.48 if f else 1.08)
    pull(11,-74,1597,9,15,8,dx=[.65,-.45,1.47][j],dy=-.38)
    pull(0,-78,1615,9,16,16,dy=[1.8,-1.54,1.2][j],mid=True)
    pull(0,-90,1601,8,14,7,dy=[.42,-.87,.78][j],dz=[.6,.0,1.0][j],mid=True)
    pull(0,-72,1564,24,22,12,dy=[-.46,-.9,-1.7][j],mid=True)
    pull(37,-9,1546,22,33,25,dx=[-2.9,-2,-.95][j] if f else [1.4,2,.82][j])
    pull(0,-61,1536,22,21,14,dy=-1.45 if f else -2.86,dz=-.5 if f else -1.4,mid=True)
    pull(-11,-80,1568,15,15,9,dz=.35,mid=True)
    pull(20,-66,1571,9,12,9,dy=1,dz=1.28 if f else .69)
    # Throat, clavicle, deltoid insertion, thigh teardrop and outer gastrocnemius.
    pull(21,-14,1492,19,20,46,dx=-.92 if f else .56)
    pull(79,-4,1435,56,30,12,dy=-2.1,dz=.8)
    pull(196,42,1390,45,55,43,dx=2.1 if f else 3.5,dz=1.2)
    pull(167,75,856,40,69,80,dx=-1.2 if f else -2)
    pull(128,-1,585,42,53,52,dy=-2)
    pull(166,66,378,37,56,82,dx=2.7,dy=1.25)
    pull(139,23,151,31,36,61,dx=-.9)
    work.mkdir(exist_ok=True,parents=True)
    np.save(work/(code+'.npy'),v)
    (work/(code+'.json')).write_text(json.dumps({'height':heights[code],'form':rel,'attitude':pose},indent=2))
    return v
if __name__=='__main__':
    for k in recipes:
        v=make(k);print(k,v.shape,v.min(axis=0),v.max(axis=0))
