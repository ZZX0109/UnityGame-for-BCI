from __future__ import annotations

import argparse
import csv
import hashlib
import json
import math
import socket
import time
import uuid
from dataclasses import asdict, dataclass
from pathlib import Path

import numpy as np


SCHEMA = "neuralife.synthetic-eeg/1.0.0"
CHANNELS_32 = (
    "Fp1", "Fp2", "F7", "F3", "Fz", "F4", "F8", "FC5", "FC1", "FC2",
    "FC6", "T7", "C3", "Cz", "C4", "T8", "CP5", "CP1", "CP2", "CP6",
    "P7", "P3", "Pz", "P4", "P8", "PO9", "O1", "Oz", "O2", "PO10",
    "AFz", "CPz",
)
STATES = ("REST", "OPEN", "CLOSE")


def _topography(names: tuple[str, ...], centre: str, spread: dict[str, float]) -> np.ndarray:
    values = np.full(len(names), 0.04, dtype=np.float64)
    for name, value in spread.items():
        values[names.index(name)] = value
    values[names.index(centre)] = 1.0
    return values
