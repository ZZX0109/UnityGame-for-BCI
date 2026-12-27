"""Left/right anatomically labelled hands, an articulated bionic hand and a parallel gripper."""

from mathutils import Matrix, Vector as V

from shapes import Asset, frame

# Four fingers, proximal to distal. Width and lengths are assumptions, not participant measurements.
DIGITS = (
    ("Index", -28, 85, -0.085, (41, 24, 18), 9.4),
    ("Middle", -8, 89, -0.010, (45, 27, 19), 9.7),
    ("Ring", 12, 86, 0.045, (42, 25, 18), 9.2),
    ("Little", 30.8, 79, 0.145, (33, 19, 16), 8.1),
)
THUMB = "Thumb"


def finger(m, stem, points, r, up, robot, mirror):
    names = [stem + "." + s for s in (("CMC", "MCP", "IP") if stem == THUMB else ("MCP", "PIP", "DIP"))]
    bends = (-23, -30, -30) if stem == THUMB else (-34, -49, -29)
    minima = (-36, -50, -70) if stem == THUMB else (-78, -96, -74)
    parent = "Wrist"
    for i, (a, b) in enumerate(zip(points, points[1:])):
        m.joint(names[i], a, b, parent, (minima[i], 10), bends[i], up)
        parent = names[i]
        clearance = r * (0.81 - i * 0.09)
        m.proxies.append((names[i], clearance))
    if robot:
        for i, (a, b) in enumerate(zip(points, points[1:])):
            m.bone = names[i]
            x, y, z = frame(b - a, up)
            radius = r * (0.84 - i * 0.05)
            m.rod(a - x * (radius + 1), a + x * (radius + 1), radius * 0.96, "ink")
            for sign in (-1, 1):
                centre = a + sign * x * radius
                m.rod(centre, centre + x * sign * 1.5, 0.66 * radius, "steel")
                m.rod(centre + x * sign * 1.55, centre + x * sign * 1.8, 0.36 * radius, "copper")
            width = 1.83 * radius
            p = a + y * (radius * 0.6)
            q = b - y * (radius * 0.57 if i < 2 else 0)
            m.link(p, q, width, 1.78 * radius, "pearl", e=0.49, taper=0.91, up=up)
            m.link(
                p + z * radius * 0.82 + y,
                q + z * radius * 0.76 - y,
                width * 0.55,
                1.9,
                "ice" if i != 2 else "jade",
                up=up,
            )
            m.link(p - z * radius * 0.79, q - z * radius * 0.75, width * 0.86, 2.6, "navy", up=up)
            if i == 0:
                m.link(
                    p + z * 0.91 * radius + y * 1.5,
                    p + z * 0.91 * radius + y * 6,
                    width * 0.38,
                    1.6,
                    "jade",
                    up=up,
                )
        return
    rows = []
    for i, (a, b) in enumerate(zip(points, points[1:])):
        x, y, z = frame(b - a, up)
        # Blend locally across creases. No negative scale on either hand.
        samples = [(0, 1), (0.14, 1.01), (0.35, 0.96), (0.66, 0.94), (0.84, 0.97)]
        if i == 0:
            samples = [(-0.15, 0.92)] + samples
        if i == 2:
            samples = [
                (0, 1),
                (0.2, 1),
                (0.55, 0.97),
                (0.77, 0.85),
                (0.91, 0.64),
                (0.98, 0.39),
                (1, 0.18),
            ]
        for t, w in samples:
            radius = r * (1 - 0.086 * (i + t)) * w
            weights = {names[i]: 1}
            if i and t <= 0.14:
                factor = 0.5 if t == 0 else 0.9
                weights = {names[i - 1]: 1 - factor, names[i]: factor}
            elif i < 2 and t > 0.8:
                weights = {names[i]: 0.9, names[i + 1]: 0.1}
            rows.append((a.lerp(b, t), x * radius, z * radius * 1.025, weights))
    m.loft(rows, "clay", 20)
    a, b = points[-2:]
    x, y, z = frame(b - a, up)
    rot = Matrix((x, y, z)).transposed()
    m.bone = names[-1]
    m.oval(a.lerp(b, 0.575) + z * 0.711 * r, (r * 0.545, (a - b).length * 0.307, 1.24), "nail", rot, n=20)
    # Small dorsal joint folds, each carried by the proximal segment.
    for i, p in enumerate(points[1:3]):
        x, y, z = frame(points[i + 1] - points[i], up)
        m.bone = names[i]
        for j in (0, 1):
            c = p - y * (1.2 + 2 * j) + z * r * (0.914 - 0.082 * i)
            m.rod(c - x * (r * 0.33), c + x * (r * 0.33), 0.24, "joint", 8)


def hand(side=1, robot=False):
    m = Asset(("Bionic" if robot else "Human") + ("Right" if side == 1 else "Left"))
    m.joint("Forearm", (0, -83, 0), (0, 0, 0))
    m.joint("Wrist", (0, 0, 0), (0, 72, 0), "Forearm", (-58, 55), -8)
    m.bone = "Forearm"
    if robot:
        m.sweep(
            (0, -77, 0),
            (0, -9, 0),
            [(0, 29, 22), (0.11, 30, 23), (0.6, 26, 20), (1, 21, 16)],
            "ink",
            32,
            0.72,
        )
        for i in range(6):
            y = -72 + i * 5
            m.sweep(
                (0, y, 0),
                (0, y + 2, 0),
                [(0, 29 - i * 0.5, 23 - i * 0.23), (1, 29 - i * 0.5, 23 - i * 0.23)],
                "steel",
                28,
                0.72,
            )
        m.link((0, -75, 0), (0, -26, 0), 61, 48, "pearl", e=0.68, taper=0.94, n=28)
        m.link((0, -40, 0), (0, -34, 0), 60, 47, "jade", e=0.68, taper=0.99, n=28)
        m.box((0, -56, 23), (25, 18, 4), "ink")
        for j in (-1, 0, 1):
            m.box((j * 6, -56, 25.3), (2.8, 7, 1), "mint")
        m.rod((-26, 0, 0), (26, 0, 0), 16, "steel", 24)
        m.rod((-27, 0, 0), (27, 0, 0), 10, "copper", 24)
        m.bone = "Wrist"
        m.sweep(
            (0, 2, 0),
            (0, 87, 0),
            [(0, 24, 14), (0.19, 31, 18), (0.72, 39, 14), (1, 35, 9)],
            "navy",
            24,
            0.52,
        )
        m.sweep(
            (0, 11, 9),
            (0, 73, 8),
            [(0, 24, 8), (0.25, 31, 10), (0.82, 35, 7), (1, 32, 4)],
            "pearl",
            28,
            0.45,
        )
        for name, u, y, s, l, r in DIGITS:
            m.link((u * 0.62 * side, 43, 17), (u * side, y - 7, 9), 10, 5, "silver", taper=0.8)
            m.link((u * 0.62 * side, 43.5, 19.4), (u * side, y - 10, 12), 3, 1.5, "navy")
        m.disk((0, 30, 19), 11, 4, "ink")
        m.disk((0, 30, 21.5), 7.7, 1, "jade")
        m.disk((0, 30, 22.2), 4.2, 0.6, "mint")
        for s in (-1, 1):
            m.disk((s * 22, 30, 18.2), 2.65, 1.5, "steel")
        for yy in (28, 44, 60):
            m.box((0, yy, -14), (56, 10, 5), "rubber", 0.59)
    else:
        m.sweep(
            (0, -82, 0), (0, 5, 0), [(0, 36, 28), (0.12, 35, 27), (0.7, 30, 21), (1, 28, 19)], "clay", 32
        )
        m.link((0, -84, 0), (0, -32, 0), 79, 63, "teal", e=0.86, taper=0.93, n=28)
        for i in (0, 1, 2):
            m.link(
                (0, -44 + i * 5, 0),
                (0, -40 + i * 5, 0),
                75.4,
                60.4,
                "jade" if i == 1 else "teal",
                e=0.9,
                n=32,
            )
        m.bone = "Wrist"
        m.sweep(
            (0, -10, 0),
            (0, 94, 0),
            [
                (0, 25, 18),
                (0.09, 28, 20),
                (0.2, 30, 20),
                (0.36, 36, 20),
                (0.53, 39, 19),
                (0.72, 40, 17),
                (0.85, 40, 14),
                (0.93, 36, 11.5),
                (0.974, 28, 9),
                (1, 17, 6),
            ],
            "clay",
            36,
            0.78,
        )
        m.oval((-25 * side, 37, -7), (18, 34, 16), "clay", n=26)
        m.oval((22 * side, 46, -7), (15, 31, 12), "clay")
        for name, u, y, s, l, r in DIGITS:
            m.oval((u * side, y - 6, 5), (r * 0.96, 12, 7), "clay", n=20)
    for name, u, y, s, lens, r in DIGITS:
        a = V((u * side, y, 0))
        points = [a]
        for length in lens:
            points.append(points[-1] + V((s * side, 1, -0.023)).normalized() * length)
        finger(m, name, points, r, (0, 0, 1), robot, side)
    # A distinct opposition plane: outward from CMC, then towards the palm and down.
    points = [
        V((x * side, y, z)) for x, y, z in ((-23, 18, -5), (-48, 45, -12), (-61, 66, -17), (-68, 84, -24))
    ]
    finger(m, THUMB, points, 11, (-0.62 * side, -0.2, 0.79), robot, side)
    return m


def gripper():
    m = Asset("ParallelJaw")
    m.joint("Carriage", (0, -62, 0), (0, 56, 0))
    m.rod((0, -68, 0), (0, 8, 0), 21, "navy", 28)
    m.rod((0, -59, 0), (0, -50, 0), 28, "steel", 32)
    m.rod((0, -50, 0), (0, -18, 0), 25, "pearl", 32)
    m.rod((0, -28, 0), (0, -23, 0), 25.8, "jade", 32)
    m.link((0, -10, 0), (0, 46, 0), 92, 46, "navy", e=0.29, taper=1.07)
    m.box((0, 13, 18), (90, 46, 18), "pearl", 0.45)
    m.box((0, 12, 27), (52, 16, 4), "ink")
    for i in range(6):
        m.box((-16 + i * 6, 12, 29.3), (3.6, 8, 1), "mint" if i < 4 else "steel")
    m.box((0, 43, 0), (120, 18, 33), "ink")
    for y in (48, 58):
        m.rod((-59, y, 0), (59, y, 0), 5, "silver", 20)
    for s in (-1, 1):
        m.box((s * 55, 48, 0), (11, 29, 36), "navy")
        m.disk((s * 55, 46, 19), 3.6, 2, "copper")
        m.disk((s * 33, 18, 26), 2.8, 1.7, "silver")
        x = s * 42.5
        m.joint(
            "Jaw" + ("A" if s < 0 else "B"),
            (x, 49, 0),
            (x, 123, 0),
            "Carriage",
            (-32.5, 0) if s > 0 else (0, 32.5),
            -s * 12.5,
            slide=True,
        )
        m.box((x, 56, 0), (25, 27, 38), "steel")
        m.box((x, 64, 0), (26, 8, 39), "jade")
        m.box((x, 98, 0), (14, 70, 26), "pearl", 0.29)
        m.box((x, 94, 13), (6, 36, 2), "silver")
        m.box((x - 8.5 * s, 115, 0), (3, 40, 24), "rubber", 0.26)
        for y in (101, 110, 119, 128):
            m.rod((x - 9.4 * s, y, -10), (x - 9.4 * s, y, 10), 0.58, "steel", 8)
        m.disk((x, 76, 14), 2.25, 2.2, "copper")
    return m
