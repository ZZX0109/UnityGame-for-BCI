#!/usr/bin/env python3
"""GLM-H15-102 Python reference parity check.

Feeds the frozen synthetic fixtures exported by the C# EditMode test
(csharp-fixtures.json) through the ACCEPTED H15 reference decoder
(research/virtual_hand/synergy_decoder.py) and asserts channel-exact
agreement with the C# runtime output.

Reference: BCI-Game research/virtual_hand/synergy_decoder.py (frozen
contract, identical arbitration to the Unity HandSynergyDecoder).
"""
import json
import math
import sys
from pathlib import Path

REF = Path(r"C:/Users/Ait/Desktop/Neuralife-worktrees/ref-clones/BCI-Game/research/virtual_hand")
sys.path.insert(0, str(REF))

from synergy_decoder import SynergyBasis, SynergyDecoder  # noqa: E402

TOLERANCE = 1e-6


def main() -> int:
    fixture_path = Path(__file__).with_name("csharp-fixtures.json")
    fixture = json.loads(fixture_path.read_text(encoding="utf-8"))

    basis_data = fixture["basis"]
    basis = SynergyBasis(
        mean=basis_data["mean"],
        components=[list(c) for c in basis_data["components"]],
        eigenvalues=list(basis_data["eigenvalues"]),
        latent_scale=list(basis_data["latentScale"]),
        explained_variance_ratio=[0.0] * basis_data["rank"],
        sample_count=128,
        requested_rank=basis_data["rank"],
    )
    decoder = SynergyDecoder()
    decoder.basis = basis

    failures = []
    for case in fixture["cases"]:
        result = decoder.decode(
            case["userLatent"], case["assistanceLatent"], case["authority"])
        for lane in ("userOnly", "assistanceCommand", "finalOutput",
                     "counterfactualNoAssistance"):
            expected = case[lane]
            actual = {
                "userOnly": result.user_only,
                "assistanceCommand": result.assistance_command,
                "finalOutput": result.final_output,
                "counterfactualNoAssistance": result.counterfactual_no_assistance,
            }[lane]
            for i, (e, a) in enumerate(zip(expected, actual)):
                if not math.isfinite(a):
                    failures.append(f"{case['name']}.{lane}[{i}]: python value not finite")
                elif abs(e - a) > TOLERANCE:
                    failures.append(
                        f"{case['name']}.{lane}[{i}]: csharp={e!r} python={a!r} "
                        f"(|diff|={abs(e - a):.3e} > {TOLERANCE})")
        # Contract self-checks on the reference side too.
        if case["assistanceLatent"] is None or all(v == 0.0 for v in case["assistanceLatent"]):
            if result.final_output != result.user_only:
                failures.append(f"{case['name']}: zero-assistance final != user_only (reference)")

    report = {
        "fixture": "GLM-H15-102",
        "reference": "research/virtual_hand/synergy_decoder.py (BCI-Game ref-clones, ACCEPTED H15 contract)",
        "cases": len(fixture["cases"]),
        "tolerance": TOLERANCE,
        "parity": not failures,
        "failures": failures,
    }
    out = Path(__file__).with_name("python-parity.json")
    out.write_text(json.dumps(report, indent=2), encoding="utf-8")
    if failures:
        print(f"PARITY FAIL: {len(failures)} mismatch(es)")
        for f in failures[:20]:
            print("  " + f)
        return 1
    print(f"PARITY OK: {len(fixture['cases'])} cases x 4 lanes within {TOLERANCE}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
