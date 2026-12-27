"""Static placement study for a virtual tabletop and seated navigation."""

from math import sin, cos, pi
from mathutils import Vector as V

from shapes import Asset
from studio import position, camera, area


def plant(m, c, size, shade="white"):
    p = V(c)
    h = size * 0.34
    up = V((0, 0, 1))
    m.sweep(
        p,
        p + up * h,
        [
            (0, h * 0.36, h * 0.36),
            (0.1, h * 0.45, h * 0.45),
            (0.95, h * 0.55, h * 0.55),
            (1, h * 0.53, h * 0.53),
        ],
        shade,
        n=26,
    )
    m.hoop(p + up * h, up, h * 0.52, h * 0.036, "gold", 24, 8)
    m.disk(p + up * h, h * 0.48, 3, "soil", 24)
    for i in range(11):
        a = i * 2.39996
        r = size * (0.06 + 0.072 * (i % 5))
        base = p + up * h
        tip = base + V((r * cos(a), r * sin(a), (0.29 + (i % 6) * 0.073) * size))
        m.rod(base, tip.lerp(base, 0.15), size * 0.007, "fern", 8)
        perp = V((-sin(a), cos(a), 0))
        rows = []
        for t, k in ((0.19, 0.06), (0.35, 0.57), (0.56, 1), (0.74, 0.84), (0.95, 0.25), (1, 0.035)):
            centre = base.lerp(tip, t) + up * size * 0.073 * sin(pi * t)
            rows.append(
                (centre, perp * k * size * 0.10, perp.cross((tip - base).normalized()) * k * size * 0.017)
            )
        m.loft(rows, "leaf" if i % 3 == 1 else "fern", 10)


def interior():
    m = Asset("StudioRoom")
    m.box((0, 0, -66), (3600, 2800, 114), "teal", 0.115, 32)
    m.box((0, 0, -14), (3584, 2784, 22), "sand", 0.13, 28)
    for i in range(16):
        x = -1665 + 222 * i
        m.box((x, 0, -5), (219, 2760, 10), "floor" if i % 4 else "sand", 0.11)
    m.box((0, 1370, 1070), (3600, 84, 2140), "wall", 0.095)
    m.box((-1760, 0, 1070), (80, 2790, 2140), "white", 0.085)
    m.box((-1708, 0, 49), (23, 2750, 98), "wood")
    m.box((0, 1310, 49), (3480, 27, 98), "wood")
    m.box((-1758, 0, 2140), (100, 2800, 26), "teal")
    m.box((0, 1370, 2140), (3600, 93, 26), "teal")
    # Recessed window, divided into four panes with a shallow relief landscape.
    m.box((-770, 1305, 1397), (1430, 61, 1060), "white", 0.18)
    m.box((-770, 1268, 1397), (1320, 18, 952), "glass", 0.1)
    m.rod((-520, 1247, 1680), (-520, 1260, 1680), 115, "gold", 42)
    for x, z, w, h, tint, layer in [
        (-1080, 1060, 332, 203, "sky", 1251),
        (-420, 1100, 283, 288, "ice", 1248),
        (-874, 1001, 468, 147, "jade", 1240),
        (-290, 984, 155, 106, "mint", 1234),
    ]:
        m.oval((x, layer, z), (w, 7, h), tint, n=28)
    for x in (-1450, -770, -90):
        m.box((x, 1220, 1397), (41, 54, 982), "white")
    m.box((-770, 1221, 1435), (1360, 53, 37), "white")
    m.box((-770, 1204, 877), (1510, 233, 65), "wood")
    plant(m, (-1250, 1195, 910), 352)
    for x in (-995, -882):
        m.disk((x, 1199, 956), 48, 92, "jade" if x < -900 else "coral")
    # A ridged wall panel and two pieces of original geometric wall art.
    for y in (-640, 67):
        m.box((-1691, y, 1490), (60, 570, 674), "wood", 0.16)
        m.box((-1653, y, 1490), (18, 509, 610), "ice" if y < 0 else "sand", 0.15)
        tint = "coral" if y < 0 else "teal"
        m.rod((-1641, y + 42, 1560), (-1634, y + 42, 1560), 141, tint, 36)
        m.box((-1624, y - 32, 1369), (17, 302, 135), "white" if y < 0 else "gold", 0.42)
        m.rod((-1609, y - 128, 1690), (-1603, y - 128, 1690), 42, "gold" if y < 0 else "white", 24)
    plant(m, (-1348, 688, 0), 1000, "peach")
    m.oval((-1432, -1090, 220), (220, 220, 220), "gold", n=32)
    for z in (65, 100, 135, 170, 205, 240, 275, 310, 345, 380):
        r = (220**2 - (z - 220) ** 2) ** 0.5
        m.hoop((-1432, -1090, z), (0, 0, 1), r, 3, "peach", 34, 6)
    return m


def shelf():
    m = Asset("Shelf")
    for x in (-505, 505):
        for y in (-130, 130):
            m.rod((x, y, 0), (x, y, 1226), 25, "teal")
    levels = (125, 474, 829, 1185)
    for z in levels:
        m.box((0, 0, z), (1145, 336, 44), "wood", 0.22)
        m.box((0, 0, z + 12), (1110, 332, 33), "sand", 0.22)
    for j in (0, 1):
        m.box((-241 + 487 * j, 0, 267), (414, 284, 235), "teal" if j else "coral", 0.37)
        m.box((-241 + 487 * j, -143, 295), (119, 9, 30), "white")
    for i, shade in enumerate(("navy", "teal", "coral", "white", "gold", "jade", "white", "berry")):
        x = -414 + i * 54
        h = 180 + (i % 3) * 32
        m.box((x, 0, 502 + h / 2), (48, 206, h), shade)
        m.box((x, -102, 545), (34, 8, 7), "white" if shade != "white" else "navy")
    for i in range(3):
        m.box((225, 0, 548 + i * 75), (285, 204, 75), ("ice", "peach", "pale")[i], 0.56)
    # Distinct reach targets on the upper shelf.
    for i, c in enumerate(("gold", "jade", "pearl")):
        x = -343 + i * 325
        m.disk((x, 0, 876), 124, 32, "navy")
        m.disk((x, 0, 933), 93, 81, c)
        m.hoop((x, 0, 973), (0, 0, 1), 73, 11, "white", 30)
    plant(m, (315, 0, 1214), 541, "teal")
    for i in range(4):
        m.box((-202, 0, 1245 + i * 62), (301, 206, 59), ("ice", "white", "peach", "pale")[i], 0.55)
    return m


def desk():
    m = Asset("Bench")
    for x in (-566, 566):
        for y in (-185, 185):
            p = V((x, y, 697))
            m.link((1.05 * x, y * 1.1, 0), p, 58, 65, "wood", 0.77, n=16, taper=1.15)
            m.disk((x * 1.05, y * 1.1, 19), 35, 32, "navy")
    m.box((0, 0, 702), (1310, 582, 58), "oak", 0.24, 32)
    m.box((0, 0, 727), (1312, 585, 33), "sand", 0.24, 32)
    m.box((-30, 20, 748), (736, 361, 9), "teal", 0.28)
    for x in (-205, 145):
        m.disk((x, 24, 755), 112, 5, "mint")
        m.disk((x, 24, 758), 98, 4, "navy")
    m.box((463, 10, 768), (149, 200, 41), "white")
    for i in range(3):
        m.box((463, -48 + 61 * i, 795), (106, 43, 18), ("gold", "coral", "jade")[i], 0.55)
    # Wooden sorting pegs with nested rings.
    m.disk((-493, 47, 757), 80, 27, "wood")
    m.disk((-493, 47, 863), 15, 190, "oak")
    for i in range(4):
        m.hoop(
            (-493, 47, 787 + i * 33), (0, 0, 1), 56 - 6 * i, 16, ("gold", "coral", "pearl", "jade")[i], 30
        )
    return m


def mug():
    m = Asset("TrainingCup")
    m.sweep(
        (0, 0, 0),
        (0, 0, 116),
        [
            (0, 38, 38),
            (0.07, 43, 43),
            (0.94, 49, 49),
            (1, 48, 48),
            (1, 43, 43),
            (0.94, 43, 43),
            (0.105, 37, 37),
        ],
        "pearl",
        32,
    )
    m.hoop((0, 0, 114), (0, 0, 1), 46, 3.8, "gold", 32)
    m.hoop((0, 0, 36), (0, 0, 1), 45, 2.15, "jade", 32)
    m.hoop((47, 0, 62), (0, 1, 0), 29, 7.8, "pearl", 32, 10)
    return m


def layout(seat, chair, room, cabinet, bench, cup):
    position(chair, (-340, 188, 0), -10)
    position(seat, (-340, 188, 0), -10)
    position(cabinet, (900, 995, 0))
    position(bench, (-290, -829, 0))
    position(cup, (-495, -805, 760), -12)
    second = cup.mesh.copy()
    second.name = "TrainingCup.B"
    cup.mesh.users_collection[0].objects.link(second)
    second.location = (-0.145, -0.805, 0.760)
    base = Asset("Exterior")
    base.box((0, 0, -208), (22000, 22000, 130), "stone")
    base.finish()
    camera("Seated corner", (4.8, -6.8, 5.43), (0, 0, 0.957), 5.49)
    area("Day", (-1.03, 0.75, 3.28), (0, 0, 0), 2.2, 98, "FFF3D5")
    area("Main", (1.03, -2.93, 3.68), (0, 0, 0.3), 2.15, 231, "FFF7E9")
    area("Rim", (3.5, 1.08, 2.6), (0, 0, 0.3), 2.24, 135, "D9EFFF")
