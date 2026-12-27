"""Import the immutable sibling experiment without editing its implementation."""
from pathlib import Path
import sys

ARM_DIR = Path(__file__).resolve().parents[1]/"Arm3D"
sys.path.insert(0, str(ARM_DIR))
