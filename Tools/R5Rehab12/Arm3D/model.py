"""Build a single procedural URDF; no external meshes or hardware descriptions."""
from pathlib import Path
import tempfile

import numpy as np
import pybullet as pb

from arm import AXES, LOW, HIGH, VELOCITY, EFFORT, H, UPPER, FORE, TOOL, JAW_W, PAD, PALM, PALM_Z

IVORY = (.88, .92, .92, 1.)
SLATE = (.09, .17, .24, 1.)
MINT = (.10, .61, .57, 1.)
COPPER = (.96, .48, .18, 1.)


def values(seq):
    return " ".join(str(x) for x in seq)


def description():
    xml = ['<robot name="Generic6R">']

    def link(name, size, center, mass, color, round_body=False):
        x, y, z = size
        if round_body:
            r = x/2
            inertia = (mass*(3*r*r+z*z)/12, mass*(3*r*r+z*z)/12, mass*r*r/2)
            geometry = f'<cylinder radius="{r}" length="{z}"/>'
        else:
            inertia = mass/12*np.array([y*y+z*z, z*z+x*x, x*x+y*y])
            geometry = f'<box size="{values(size)}"/>'
        # Decorative sleeves bridge the sliding pads and palm. The lever and
        # housing inertia use the simple analytic primitives above.
        details = ""
        if name.startswith("pad_"):
            details = ('<visual><origin xyz="0 0 .047"/><geometry>'
                       '<box size=".010 .028 .029"/></geometry>'
                       '<material name="sleeve"><color rgba=".21 .31 .39 1"/></material></visual>')
        elif name == "forearm":
            details = ('<visual><origin xyz="0 0 0" rpy="1.57079633 0 0"/>'
                       '<geometry><cylinder radius=".037" length=".061"/></geometry>'
                       '<material name="hinge"><color rgba=".09 .17 .24 1"/></material></visual>')
        elif name == "palm":
            details = ('<visual><origin xyz="0 0 -.028"/><geometry>'
                       '<cylinder radius=".021" length=".022"/></geometry>'
                       '<material name="neck"><color rgba=".09 .17 .24 1"/></material></visual>')
        i, j, k = inertia
        origin = f'<origin xyz="{values(center)}"/>'
        xml.append(f'<link name="{name}"><inertial>{origin}<mass value="{mass}"/>'
                   f'<inertia ixx="{i}" iyy="{j}" izz="{k}" ixy="0" ixz="0" iyz="0"/>'
                   f'</inertial><visual>{origin}<geometry>{geometry}</geometry>'
                   f'<material name="mat_{name}"><color rgba="{values(color)}"/></material>'
                   f'</visual>{details}<collision>{origin}<geometry>{geometry}</geometry></collision></link>')

    def joint(parent, child, origin, axis, lower, upper, velocity, effort, kind="revolute"):
        xml.append(f'<joint name="drive_{child}" type="{kind}"><parent link="{parent}"/>'
                   f'<child link="{child}"/><origin xyz="{values(origin)}"/>'
                   f'<axis xyz="{values(axis)}"/><dynamics damping="0.045" friction="0"/>'
                   f'<limit lower="{lower}" upper="{upper}" velocity="{velocity}" effort="{effort}"/>'
                   '</joint>')

    zero = (0., 0., 0.)
    link("pedestal", (.122, .122, H-.02), (0., 0., (H-.02)/2), 2., SLATE, True)
    link("turret", (.093, .093, .070), zero, .52, MINT, True)
    link("upper", (UPPER, .054, .054), (UPPER/2, 0., 0.), .85, IVORY)
    link("forearm", (FORE, .050, .050), (FORE/2, 0., 0.), .60, MINT)
    link("pitch", (.077, .077, .044), zero, .18, SLATE, True)
    link("roll", (.056, .056, .059), zero, .10, COPPER, True)
    link("palm", PALM, (0., 0., PALM_Z), .24, IVORY)
    names = ["pedestal", "turret", "upper", "forearm", "pitch", "roll", "palm"]
    offsets = [(0., 0., H), zero, (UPPER, 0., 0.), (FORE, 0., 0.), zero, zero]
    for i, offset in enumerate(offsets):
        joint(names[i], names[i+1], offset, AXES[i], LOW[i], HIGH[i], VELOCITY[i], EFFORT[i])
    for side, name in ((-1, "pad_minus"), (1, "pad_plus")):
        link(name, PAD, zero, .065, SLATE)
        joint("palm", name, (side*JAW_W/2, 0., -TOOL), (side, 0., 0.),
              .014, .052, .1, 20., "prismatic")
    return "\n".join(xml+["</robot>"])


def load_arm(q):
    with tempfile.TemporaryDirectory(prefix="arm6r-") as temp:
        model = Path(temp)/"generic.urdf"
        model.write_text(description(), encoding="utf-8")
        robot = pb.loadURDF(str(model), useFixedBase=True, flags=(
            pb.URDF_USE_INERTIA_FROM_FILE | pb.URDF_USE_SELF_COLLISION))
    # Coaxial wrist bodies and attached housing overlap by design. Keep the remote
    # collision pairs active, including the base, upper arm and the opposing pads.
    for i, j in ((-1, 1), (0, 2), (2, 4), (2, 5), (3, 5), (3, 6), (3, 7), (4, 6), (4, 7)):
        pb.setCollisionFilterPair(robot, robot, i, j, 0)
    for i, target in enumerate([*q, .050, .050]):
        pb.resetJointState(robot, i, target)
        pb.changeDynamics(robot, i, lateralFriction=.95, restitution=0.,
                          linearDamping=.02, angularDamping=.02)
    return robot


def shape(size, center, color, mass=0., yaw=0., kind="box"):
    if kind == "sphere":
        geom = pb.GEOM_SPHERE
        parameters = dict(radius=size[0])
    elif kind == "cylinder":
        geom = pb.GEOM_CYLINDER
        parameters = dict(radius=size[0]/2, height=size[2])
    else:
        geom = pb.GEOM_BOX
        parameters = dict(halfExtents=np.array(size)/2)
    hull = pb.createCollisionShape(geom, **parameters)
    if "height" in parameters:
        parameters["length"] = parameters.pop("height")
    visual = pb.createVisualShape(geom, rgbaColor=color, **parameters)
    return pb.createMultiBody(mass, hull, visual, center, pb.getQuaternionFromEuler((0., 0., yaw)))
