"""Additional OpenNeuro ds008446 v1.0.1 files for sub-03/04 only, 288,690,094 bytes.

Use the same --data base as finger_mi_fetch.py. Run first for R01, then with
--test for R02 after locking. --verify-only disables network access.
"""
import argparse
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from finger_mi_fetch import fetch

SHA256 = {
    "sub-03/eeg/sub-03_task-random_run-01_channels.tsv": "f17ffcafe491bbccfaa0bc0477797f21abdaa39d918d41040da912a45376c03f",
    "sub-03/eeg/sub-03_task-random_run-01_eeg.edf": "baaff27b08789e039ddf594440a84690f40eaa2ebf89e8afaa89b91fdca015c7",
    "sub-03/eeg/sub-03_task-random_run-01_eeg.json": "801d10c4f2ad970d6435c350bfb32f296d24287e54b860c06036cb792c4f1f79",
    "sub-03/eeg/sub-03_task-random_run-01_events.tsv": "9674d8913eddf31c3a3c804ff86e778e5875f48ea5a6a5764da399f6efb1cf76",
    "sub-03/eeg/sub-03_task-random_run-02_channels.tsv": "f17ffcafe491bbccfaa0bc0477797f21abdaa39d918d41040da912a45376c03f",
    "sub-03/eeg/sub-03_task-random_run-02_eeg.edf": "32f3441154dee681d963bab2bd838b7d000802b15db9541bf1620d4da8143cb0",
    "sub-03/eeg/sub-03_task-random_run-02_eeg.json": "5e948a34ad657fda87e072c05dbdd568ac84a38a154f6e81bda0d8de6882e7ea",
    "sub-03/eeg/sub-03_task-random_run-02_events.tsv": "2ea97b0f58ba79eaa93a27fea9cacc1ac8f1ff845b6d16e4161e4fd34b7c5982",
    "sub-04/eeg/sub-04_task-random_run-01_channels.tsv": "f17ffcafe491bbccfaa0bc0477797f21abdaa39d918d41040da912a45376c03f",
    "sub-04/eeg/sub-04_task-random_run-01_eeg.edf": "b2dd9fe40bff28fc19b33f4e00414609e118155ad8f8a4914ce0733a740e07c8",
    "sub-04/eeg/sub-04_task-random_run-01_eeg.json": "2b1686f36cf20046f56e4653d6afb8111c935c74659723496aff7da0778f4e94",
    "sub-04/eeg/sub-04_task-random_run-01_events.tsv": "d3cdc063fad73fedda398d1c20d88597e8479fe4061d8b2e56449b92fcad6b41",
    "sub-04/eeg/sub-04_task-random_run-02_channels.tsv": "f17ffcafe491bbccfaa0bc0477797f21abdaa39d918d41040da912a45376c03f",
    "sub-04/eeg/sub-04_task-random_run-02_eeg.edf": "8197cf023f41440c42a706ee270e1a73cb9ccce366c20c876dc94452026d4ff6",
    "sub-04/eeg/sub-04_task-random_run-02_eeg.json": "f67b72a17cd73f1d71c890d7da4146ea6650506f4c26632233d0d145e4ed0e99",
    "sub-04/eeg/sub-04_task-random_run-02_events.tsv": "4fa84621974433866793b6b05c2d612e29a4609e8a7564533266d507272312e8",
}


def targets(test):
    run = "02" if test else "01"
    return {name: value for name, value in SHA256.items() if f"_task-random_run-{run}_" in name}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--test", action="store_true", help="R02 instead of R01")
    parser.add_argument("--verify-only", action="store_true")
    args = parser.parse_args()
    for file, digest in targets(args.test).items():
        fetch(args.data/"ds008446", file, digest, args.verify_only)
        print("Verified", file)
