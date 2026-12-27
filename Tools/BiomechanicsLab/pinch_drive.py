"""Canonical D04 command stream. Independent of MuJoCo and Unity."""
import hashlib
from math import cos, pi

COUNT = 1200
HEADER = "t_us,outward_nm,up_nm"
SHA256 = "dbf862e5147e1fc70b972038db565eaebea253cc4eacab8785f5e13b4f2b600d"
CSV_NAME = "pinch-drive.csv"


def command(t):
    def ramp(start, duration):
        return .5 - .5*cos(pi*min(1, max(0, (t-start)/duration)))
    return -0.004*(ramp(.05, .15) - ramp(.85, .12)), .035*ramp(.30, .30)


def drive_bytes():
    lines = [HEADER]
    for i in range(COUNT):
        x, z = command(i / 1000)
        lines.append(f"{i*1000},{round(x*1e9)},{round(z*1e9)}")
    return ("\n".join(lines) + "\n").encode("ascii")


def decode(data):
    """Only a byte-identical fixture is valid for the fixed scene and event windows."""
    if hashlib.sha256(data).hexdigest() != SHA256:
        raise ValueError("unexpected pinch drive (bytes, units, clock or profile changed)")
    return tuple((t / 1e6, x / 1e9, z / 1e9) for t, x, z in
                 (map(int, row.split(b",")) for row in data.splitlines()[1:]))


def save(folder):
    path = folder / CSV_NAME
    with path.open("xb") as f:
        f.write(drive_bytes())
    return decode(path.read_bytes())
