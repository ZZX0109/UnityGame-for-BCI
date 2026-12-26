"""Faults injected only in memory. Open the generated blend file in background."""
from pathlib import Path
import sys

import bpy

sys.path.insert(0, str(Path(__file__).resolve().parent))
from face_model import validate


def rejected(obj, reason):
    try:
        validate(obj)
    except ValueError as error:
        if reason not in str(error):
            raise
        print("Expected rejection:", error)
    else:
        raise AssertionError(f"Undetected fault: {reason}")


def main():
    obj = bpy.data.objects["M10Face"]
    baseline = validate(obj)
    keys = obj.data.shape_keys.key_blocks
    jaw, left, right = keys["JawOpen"], keys["SmileLeft"], keys["SmileRight"]
    jaw.name = "Unknown"
    rejected(obj, "Missing or extra morph")
    jaw.name = "JawOpen"
    left.name, right.name = "Temporary", "SmileLeft"
    left.name = "SmileRight"
    rejected(obj, "SmileLeft wrong side")
    left.name, right.name = "Temporary", "SmileRight"
    left.name = "SmileLeft"
    jaw.slider_max = 2.
    rejected(obj, "JawOpen range")
    jaw.slider_max = 1.
    if validate(obj) != baseline:
        raise AssertionError("Did not restore the original measurements")
    print("PASS: neutral, 3 injected failures and restored geometry")


if __name__ == "__main__":
    main()
