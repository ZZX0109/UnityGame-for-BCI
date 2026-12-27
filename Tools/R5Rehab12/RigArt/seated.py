"""Seated study. Facing -Y, anatomical left is +X. Dimensions are design assumptions."""

from math import sin, cos, pi
from mathutils import Vector as V, Matrix

from shapes import Asset


def vertical(m, c, slices, tint, e=0.88, n=24):
    x, y, z = c
    m.loft([((x, y + o, z + h), (w, 0, 0), (0, -d, 0)) for h, w, d, o in slices], tint, n, e)


def person():
    m = Asset("Seated")
    m.joint("Pelvis", (0, 0, 522), (0, 0, 650), up=(0, -1, 0))
    m.oval((0, -21, 572), (182, 133, 92), "navy", n=24)
    m.joint("Thorax", (0, 0, 650), (0, 0, 1035), "Pelvis", (-8, 20), 8, up=(0, -1, 0))
    vertical(
        m,
        (0, 0, 590),
        [
            (0, 150, 105, -8),
            (30, 173, 119, -10),
            (92, 162, 113, -4),
            (168, 156, 113, -5),
            (260, 173, 122, -10),
            (347, 198, 128, -10),
            (413, 209, 115, 0),
            (444, 197, 101, 0),
            (470, 151, 88, 0),
            (494, 82, 73, 0),
        ],
        "teal",
    )
    vertical(
        m,
        (0, 0, 590),
        [(19, 171, 118, -9), (26, 175, 120, -10), (36, 174, 121, -9), (45, 172, 120, -9)],
        "jade",
    )
    # Shoulder yoke, collar and embroidered badge.
    vertical(
        m, (0, 0, 1023), [(0, 203, 111, 0), (8, 198, 106, 0), (30, 157, 94, 0), (55, 91, 77, 0)], "jade"
    )
    m.hoop((0, 0, 1076), (0, 0, 1), 80, 11, "ice")
    m.rod((0, 0, 1025), (0, -4, 1150), 60, "clay", 24)
    m.box((82, -122, 940), (47, 8, 25), "ice", 0.4)
    m.box((72, -128, 941), (13, 2, 13), "gold")
    m.box((90, -128, 941), (12, 2, 4), "teal")
    m.joint("Head", (0, 0, 1079), (0, -5, 1330), "Thorax", (-10, 25), -3, up=(0, -1, 0))
    vertical(
        m,
        (0, 0, 1103),
        [
            (0, 42, 37, -52),
            (9, 61, 67, -31),
            (41, 89, 91, -17),
            (85, 113, 107, -8),
            (134, 117, 111, -5),
            (195, 115, 107, 1),
            (229, 93, 91, 0),
            (251, 48, 53, 5),
            (255, 18, 21, 4),
        ],
        "clay",
        0.91,
        32,
    )
    # Swooping, layered hair and temples.
    m.oval((0, 20, 1290), (129, 117, 93), "hair", n=32)
    m.oval((-30, -66, 1328), (104, 62, 54), "hair", Matrix.Rotation(-0.17, 3, "Y"), n=26)
    m.oval((72, -57, 1314), (58, 55, 48), "hair", n=22)
    for s in (-1, 1):
        m.oval((s * 112, -8, 1256), (16, 52, 63), "hair")
        m.oval((s * 116, -20, 1207), (22, 19, 32), "clay")
        m.oval((s * 124, -34, 1208), (9, 7, 17), "joint")
        m.oval((s * 48, -108, 1220), (8, 5, 13), "hair")
        m.oval((s * 50, -112, 1226), (3, 1.9, 3), "white")
        m.oval((s * 48, -104, 1256), (20, 4, 4.8), "hair", Matrix.Rotation(0.09 * s, 3, "Y"))
        m.hoop((s * 49, -116, 1221), (0, 1, 0), 35, 4, "ink", 32, 8)
        m.rod((s * 84, -115, 1221), (s * 117, -15, 1234), 3.8, "ink", 10)
    m.rod((-14, -117, 1225), (14, -117, 1225), 3.6, "ink", 10)
    m.oval((0, -114, 1198), (13, 11, 14), "clay")
    for i in range(-4, 4):

        def lip(v):
            return (v * 5, -108 + 0.27 * v * v, 1164 + 0.35 * v * v)

        m.rod(lip(i), lip(i + 1), 2.1, "crease", 8)
    for s in (-1, 1):
        side = "L" if s > 0 else "R"
        shoulder = V((s * 196, 0, 993))
        elbow = V((s * 224, -90, 773))
        wrist = V((s * 215, -329, 793))
        m.joint(
            side + ".Shoulder", shoulder, elbow, "Thorax", (-15, 55), 16 if s > 0 else 3, up=(0, -1, 0)
        )
        m.oval(shoulder, (65, 72, 64), "teal")
        m.link(shoulder, elbow, 121, 132, "clay", 0.96, 24, taper=0.74)
        m.link(shoulder, shoulder.lerp(elbow, 0.62), 140, 151, "teal", 0.88, 24, taper=0.91)
        m.link(shoulder.lerp(elbow, 0.52), shoulder.lerp(elbow, 0.59), 131, 141, "mint", 0.88)
        m.joint(side + ".Elbow", elbow, wrist, side + ".Shoulder", (-48, 55), -13 if s > 0 else -4)
        m.oval(elbow, (48, 52, 48), "clay")
        m.link(elbow, wrist, 95, 99, "clay", 0.95, 24, taper=0.66)
        m.link(
            elbow.lerp(wrist, 0.8), elbow.lerp(wrist, 0.93), 80, 78, "coral" if s > 0 else "navy", 0.81
        )
        m.joint(side + ".Wrist", wrist, wrist + V((0, -101, 0)), side + ".Elbow", (-25, 35), 3)
        m.oval(wrist + V((0, -37, 0)), (37, 60, 28), "clay", n=20)
        for i, length in enumerate((70, 80, 74, 62)):
            a = wrist + V((s * (i - 1.5) * 16, -65, -4))
            b = a + V((0, -length, -15))
            m.link(a, b, 16, 18, "clay", 0.96, 14, taper=0.82)
            m.oval(b, (6.6, 7, 7), "clay", n=14)
        m.link(wrist + V((-s * 20, -27, 0)), wrist + V((-s * 51, -84, -12)), 23, 26, "clay", 0.9)
        hip = V((s * 92, -26, 561))
        knee = V((s * 107, -382, 548))
        ankle = V((s * 108, -445, 132))
        ball = V((s * 108, -564, 105))
        tip = V((s * 108, -625, 106))
        m.joint(side + ".Hip", hip, knee, "Pelvis", (-10, 22), 0)
        m.link(hip, knee, 184, 179, "navy", 0.84, 22, taper=0.78)
        m.oval(knee, (72, 75, 73), "navy", n=20)
        m.joint(side + ".Knee", knee, ankle, side + ".Hip", (-12, 23), 3 if s > 0 else 1)
        m.link(knee, knee.lerp(ankle, 0.9), 133, 145, "navy", 0.95, 20, taper=0.7)
        m.link(knee.lerp(ankle, 0.76), ankle, 92, 82, "white", 0.9)
        m.link(knee.lerp(ankle, 0.83), knee.lerp(ankle, 0.89), 99, 103, "steel", 0.81)
        # Heel rotates with the ankle. Only the toe cap rotates with the toe phalanx.
        m.joint(side + ".Ankle", ankle, ball, side + ".Knee", (-12, 22), 8 if s > 0 else 2)
        x = s * 108
        m.box((x, -481, 77), (116, 180, 25), "ice", 0.45)
        m.link((x, -389, 121), (x, -572, 105), 117, 98, "coral", 0.65, 22, taper=0.94)
        m.box((x, -402, 153), (93, 16, 37), "gold", 0.5)
        for j in range(3):
            m.box((x, -473 - j * 20, 163 - j * 2), (82, 9, 6), "white", 0.65, 12)
        m.joint(side + ".Toe", ball, tip, side + ".Ankle", (-8, 34), 12 if s > 0 else 3)
        m.link((x, -562, 102), (x, -632, 97), 110, 65, "coral", 0.62, 20, taper=0.88)
        m.box((x, -598, 77), (110, 78, 24), "ice", 0.58)
    return m


def wheelchair():
    m = Asset("Wheelchair")
    m.box((0, -137, 456), (468, 465, 54), "ink", 0.45)
    m.box((0, -137, 486), (460, 456, 38), "steel", 0.5)
    m.box((0, 115, 685), (443, 55, 447), "navy", 0.46)
    m.box((0, 84, 730), (428, 32, 294), "steel", 0.42)
    for s in (-1, 1):
        x = 285 * s
        axle = V((x, -15, 311))
        m.hoop(axle, (1, 0, 0), 293, 18, "rubber", 72, 12)
        m.hoop(axle, (1, 0, 0), 272, 14, "silver", 60)
        m.hoop(axle + V((s * 39, 0, 0)), (1, 0, 0), 248, 9, "teal", 60)
        for i in range(24):
            a = 2 * pi * i / 24
            p = V((0, cos(a), sin(a)))
            m.rod(axle + V((s * (11 if i % 2 else -9), 0, 0)), axle + p * 272, 2.5, "silver", 8)
            if i % 4 == 0:
                m.rod(axle + p * 272, axle + p * 248 + V((s * 39, 0, 0)), 4, "steel", 8)
        m.rod(axle - V((s * 47, 0, 0)), axle + V((s * 30, 0, 0)), 33, "navy", 24)
        m.rod(axle + V((s * 29, 0, 0)), axle + V((s * 39, 0, 0)), 21, "gold", 22)
        x = s * 231
        for a, b in [
            ((x, -340, 423), (x, -340, 707)),
            ((x, -340, 441), (x, 129, 441)),
            ((x, 125, 185), (x, 125, 981)),
            ((x, -315, 436), (x, -387, 70)),
            ((x, -377, 148), (-x, 86, 424)),
            ((x, -333, 689), (x, 125, 693)),
            ((x, 125, 965), (x, 298, 965)),
            ((x, -381, 60), (x, -519, 60)),
        ]:
            m.rod(a, b, 14, "silver")
        m.rod((x, 198, 966), (x, 315, 966), 22, "rubber")
        m.box((x, -118, 711), (58, 412, 30), "ink", 0.5)
        m.box((s * 113, -513, 44), (194, 212, 18), "navy", 0.29)
        m.box((s * 113, -514, 55), (174, 184, 6), "jade")
        c = V((s * 220, -326, 77))
        m.hoop(c, (1, 0, 0), 60, 17, "rubber", 32)
        m.rod(c - V((31, 0, 0)), c + V((31, 0, 0)), 44, "steel")
        m.rod(c - V((32, 0, 0)), c + V((32, 0, 0)), 15, "gold")
        m.rod((s * 240, -330, 77), (s * 240, -381, 166), 12, "silver")
    return m
