"""Minimal random GDF 2.x files for the parser. No Ofner recordings or results."""
import struct

import numpy as np
import pytest

from .decoder import train
from .ofner_gdf import EEG, FS
from .protocol import decode
from .sources import recorded


def write_gdf(path, seed, channels=EEG, unit=4275):
    n = len(channels)
    seconds = 54
    header = bytearray(256*(n+1))
    header[:8] = b"GDF 2.10"
    struct.pack_into("<H", header, 184, n+1)
    struct.pack_into("<qIIH", header, 236, seconds, 1, 1, n)
    for i, name in enumerate(channels):
        struct.pack_into("16s", header, 256+16*i, name.encode().ljust(16))
    for offset, fmt, value in [(102, "H", unit), (104, "d", -32768), (112, "d", 32767),
                               (120, "d", -32768), (128, "d", 32767), (216, "i", FS), (220, "i", 3)]:
        struct.pack_into(f"<{n}{fmt}", header, 256+offset*n, *([value]*n))
    raw = np.random.default_rng(seed).integers(-30, 31, (seconds, n, FS), dtype="<i2")
    with path.open("wb") as f:
        f.write(header)
        f.write(raw.tobytes())
        f.write(struct.pack("<If", 18*256+1, FS))
        f.write(struct.pack("<18I", *(1+FS*i*3 for i in range(18))))
        f.write(struct.pack("<18H", *([1540, 1541, 1542]*6)))
    return raw


def test_gdf_training_and_label_blind_inference(tmp_path):
    for i in range(1, 7):
        write_gdf(tmp_path/f"motorimagination_subject2_run{i}.gdf", i)
    path = tmp_path/"evaluation.gdf"
    data = write_gdf(path, 7)
    model = train(tmp_path, 2, "tangent", path)
    b = next(recorded(path))
    assert b.unit == "V" and b.hz == FS
    np.testing.assert_allclose(b.data.T, data[0, :, :64]*1e-6)
    def stream():
        return list(decode(recorded(path), "recorded", model, session="fixture"))
    first = stream()
    assert len(first)>100
    with path.open("r+b") as f:
        f.seek(-36, 2)
        f.write(struct.pack("<18H", *([1542]*18)))
    assert first == stream()
    with pytest.raises(ValueError, match="duplicate"):
        train(tmp_path, 2, "tangent", tmp_path/"motorimagination_subject2_run1.gdf")


def test_gdf_channel_order(tmp_path):
    path = tmp_path/"bad.gdf"
    write_gdf(path, 1, EEG[::-1])
    with pytest.raises(ValueError, match="montage"):
        next(recorded(path))
