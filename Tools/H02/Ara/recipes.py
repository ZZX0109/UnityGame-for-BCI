"""Create the four LL01-H02 reference recipes for Ara 3D Gen 0.34.0."""
import argparse
from pathlib import Path
import json

COMMON = {
    "detail": "high", "rig": "game", "restPose": "A",
    "faceBones": True, "faceShapes": True, "speechShapes": True,
    "expression": "neutral", "teeth": "teeth_base", "tongue": True,
    "eyelashes": "eyelashes02", "facialHair": "none", "makeup": 0,
    "outfit": "none", "jacket": "none", "hat": "none", "shoes": "none",
    "underwear": True, "accessories": [], "earrings": "none", "tattoos": [],
    "animations": False, "weapon": "none", "vehicle": "none", "carry": "none",
}

CANDIDATES = [
    dict(name="Ara_F1", seed=8071, ageYears=30, gender=0, muscle=.49, weight=.48, height=.65,
         proportions=.54, attractiveness=.60, african=.06, asian=.81, caucasian=.13,
         skin="young_asian_female", eyes="darkbrown", eyebrows="eyebrow005",
         hair="ponytail01", hairTint="#312521",
         top="oversized_tee", bottom="resort_shorts",
         modifiers={"head/head-oval":.15,"eyes/eye-eyefold-angle":.04,"nose/nose-point-width":-.04,
                    "cheek/cheek-volume":.11,"mouth/mouth-angles":.06,"chin/chin-width":-.09,
                    "torso/torso-scale-depth":.03,"hip/hip-scale-horiz":.04,
                    "armslegs/lowerlegs-height":.06,"armslegs/upperleg-muscle":.06}),
    dict(name="Ara_M1", seed=6234, ageYears=35, gender=1, muscle=.58, weight=.54, height=.59,
         proportions=.49, attractiveness=.56, african=.11, asian=.67, caucasian=.22,
         skin="young_asian_male", eyes="blackbrown", eyebrows="eyebrow002",
         hair="short02", hairTint="#281f1d",
         top="oversized_tee", bottom="resort_shorts",
         modifiers={"head/head-rectangular":.17,"chin/chin-width":.14,"chin/chin-prominent":.08,
                    "nose/nose-point":.04,"eyes/eye-scale":-.03,"cheek/cheek-bones":.16,
                    "neck/neck-scale-horiz":.10,"torso/torso-vshape":.14,
                    "armslegs/upperarm-shoulder-muscle":.08,"armslegs/lowerleg-muscle":.10}),
    dict(name="Ara_F2", seed=6130, ageYears=41, gender=0, muscle=.42, weight=.57, height=.49,
         proportions=.47, attractiveness=.55, african=.16, asian=.19, caucasian=.65,
         skin="middleage_caucasian_female", eyes="brown", eyebrows="eyebrow004",
         hair="toigo_blunt_bob", hairTint="#684632",
         top="tank_top", bottom="resort_shorts",
         modifiers={"head/head-round":.16,"forehead/forehead-scale-vert":.08,"nose/nose-volume":.06,
                    "eyes/eye-bag":.04,"mouth/mouth-scale-horiz":.05,"cheek/cheek-volume":.12,
                    "ears/ear-lobe":.07,"hip/hip-scale-depth":.09,
                    "armslegs/upperlegs-height":-.04,"armslegs/lowerleg-scale-depth":.09}),
    dict(name="Ara_M2", seed=3608, ageYears=29, gender=1, muscle=.54, weight=.48, height=.50,
         proportions=.57, attractiveness=.58, african=.78, asian=.05, caucasian=.17,
         skin="young_african_male", eyes="brown", eyebrows="eyebrow003",
         hair="short04", hairTint="#221c18",
         top="tank_top", bottom="resort_shorts",
         modifiers={"head/head-oval":.08,"chin/chin-height":.06,"cheek/cheek-volume":.04,
                    "nose/nose-base":.04,"mouth/mouth-upperlip-height":.05,
                    "torso/torso-scale-horiz":.08,"torso/torso-muscle-dorsi":.05,
                    "armslegs/upperlegs-height":.06,"armslegs/lowerlegs-height":.03,
                    "armslegs/lowerleg-muscle":.08}),
]


def write_recipe(folder, card):
    params = {**COMMON, **card}
    params["garmentStyles"] = {
        params["top"]: {"pattern": "jersey" if params["top"]=="oversized_tee" else "solid",
                        "color": "#107875", "color2": "#deefec"},
        params["bottom"]: {"pattern": "solid", "color": "#24344b", "color2": "#172938"},
    }
    payload = {"$schema":"https://ara3dgen.com/schemas/character.v1.json",
               "kind":"ara-character", "version":1, "params":params}
    (folder / (params["name"] + ".json")).write_text(
        json.dumps(payload, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("folder", type=Path)
    dst = parser.parse_args().folder
    dst.mkdir(parents=True, exist_ok=True)
    for info in CANDIDATES:
        write_recipe(dst, info)
