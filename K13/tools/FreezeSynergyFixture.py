"""Freeze the synthetic H15 Unity fixture from the pinned BCI-Game revision."""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import subprocess
import sys
import tempfile

REVISION = "c7c11610d700d016c75538e37550311d7448cb5e"
MODULE = "research/virtual_hand/synergy_decoder.py"


def write_json(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, indent=2, allow_nan=False) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("research_repo", type=Path)
    args = parser.parse_args()
    source = subprocess.check_output(["git", "-C", str(args.research_repo),
                                      "show", f"{REVISION}:{MODULE}"])
    project = Path(__file__).resolve().parents[2]
    with tempfile.TemporaryDirectory() as temp:
        local_source = Path(temp) / "synergy_decoder.py"
        local_source.write_bytes(source)
        reference = subprocess.check_output(["git", "-C", str(args.research_repo), "show",
                                             f"{REVISION}:research/virtual_hand/reference_kinematics.py"])
        (Path(temp) / "reference_kinematics.py").write_bytes(reference)
        sys.path.insert(0, temp)
        spec = importlib.util.spec_from_file_location("pinned_h15", local_source)
        module = importlib.util.module_from_spec(spec)
        sys.modules[spec.name] = module
        spec.loader.exec_module(module)
        decoder = module.SynergyDecoder()
        basis = decoder.fit(module.rank4_dataset(latent_scale=0.16), rank=4)
        asset = {
            "format": "neuralife.hand-synergy-basis/v1",
            "referenceCommit": REVISION,
            "referenceSha256": hashlib.sha256(source).hexdigest(),
            "mean": basis.mean,
            "components": [{"values": row} for row in basis.components],
            "latentScale": basis.latent_scale, "eigenvalues": basis.eigenvalues,
            "explainedVarianceRatio": basis.explained_variance_ratio,
            "sampleCount": basis.sample_count, "requestedRank": basis.requested_rank,
            "isSynthetic": True,
        }
        cases = []
        for user, assist, authority in (
            ([], [], 0), ([0.2, -0.9, 0.8, -0.3], [0.8, 0.1], 0),
            ([-1.4, 0.9], [-0.7, 0.3, -0.4], 0.35),
            ([25, -6, 5, 8], [40, -32, 12, -10], 1),
        ):
            result = decoder.decode(user, assist, authority)
            cases.append({"user": user, "assist": assist, "authority": authority,
                          "userOnly": result.user_only, "command": result.assistance_command,
                          "final": result.final_output, "counterfactual": result.counterfactual_no_assistance})
        write_json(project / "Assets/VirtualHand/Resources/Control/H15SyntheticBasis.json", asset)
        write_json(project / "Assets/VirtualHand/Tests/K13/H15PythonExpected.json", {"cases": cases})


if __name__ == "__main__":
    main()
