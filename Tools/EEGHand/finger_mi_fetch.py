"""Fetch only sub-01/02 random-cue files from OpenNeuro ds008446 v1.0.1.

python Tools/EEGHand/finger_mi_fetch.py --data ../EEG-Data/FingerMI
After freezing the R01 models, repeat with --test to fetch R02.
Offline verification: add --verify-only. Never replaces an existing file.
"""

import argparse
import hashlib
from pathlib import Path
from urllib.request import urlopen


BASE = "https://s3.amazonaws.com/openneuro.org/ds008446/"
# The public bucket's current snapshots may change. Use only the verified bytes.
SHA256 = {
    "dataset_description.json": "81f0b938d4297375b269824f2137b9d1753b4407886e54c5fdbf44c5fa6288ef",
    "participants.tsv": "fcc66373fb37c9d3f79215278b4b1635d709566aa41ccfb990175fbb6b7c8d04",
    "README.md": "2621d510b6c57b3e55941d1c6b7839c0c2bae3826a60827d7f6a0b30867a1a74",
    "sub-01/eeg/sub-01_task-random_run-01_channels.tsv": "f17ffcafe491bbccfaa0bc0477797f21abdaa39d918d41040da912a45376c03f",
    "sub-01/eeg/sub-01_task-random_run-01_eeg.edf": "81a47a3c61ecba5d7efa4ed993b4c3aa31375cb329f89d6bac732fb846e8b295",
    "sub-01/eeg/sub-01_task-random_run-01_eeg.json": "266cbc61847cf95fc6107a4fb4d9107a43056150824d185a0bd9472865b52939",
    "sub-01/eeg/sub-01_task-random_run-01_events.tsv": "336c6c7963d975667765d3cbc87077f89ea7471a585aa46f70d99bbc3649e2ce",
    "sub-01/eeg/sub-01_task-random_run-02_channels.tsv": "f17ffcafe491bbccfaa0bc0477797f21abdaa39d918d41040da912a45376c03f",
    "sub-01/eeg/sub-01_task-random_run-02_eeg.edf": "f7381d49a6fb12eb3e517efeb814a7566900fb451c6e5c2f27780093e4fc8754",
    "sub-01/eeg/sub-01_task-random_run-02_eeg.json": "443bde7fcb8900515c787140e19d4dbf5cf06223b7f9b26350b30466b3bf449e",
    "sub-01/eeg/sub-01_task-random_run-02_events.tsv": "e03c194190c22c322a40c7b4ee1cf2d7c94ac52b584dc28474355fa6408d1959",
    "sub-02/eeg/sub-02_task-random_run-01_channels.tsv": "f17ffcafe491bbccfaa0bc0477797f21abdaa39d918d41040da912a45376c03f",
    "sub-02/eeg/sub-02_task-random_run-01_eeg.edf": "8f51d5b250e3ef7bda618203c59317daff877a4c73e91513c979f1d90e90e706",
    "sub-02/eeg/sub-02_task-random_run-01_eeg.json": "488b584ff8de4e74f239ca77a16f2ffac68f98095ea297753c63e239adade92c",
    "sub-02/eeg/sub-02_task-random_run-01_events.tsv": "66003bf96e0dc422cc655c2fac2d3f5f753370000bfd2bbf8b86541733424282",
    "sub-02/eeg/sub-02_task-random_run-02_channels.tsv": "f17ffcafe491bbccfaa0bc0477797f21abdaa39d918d41040da912a45376c03f",
    "sub-02/eeg/sub-02_task-random_run-02_eeg.edf": "e4a7b33c3d5ef746c853636084ce5a40c8ada3332b3edd3a13c0c6af2b077149",
    "sub-02/eeg/sub-02_task-random_run-02_eeg.json": "795ffbe1010838e79697a13d249df4a85fb8c0baa7797417f2281b05788bc877",
    "sub-02/eeg/sub-02_task-random_run-02_events.tsv": "8db590448b5e73f1a1f36f8d927b452fba72fe80d3aaa2a3cd0cddadf3ba56c7",
}


def targets(test):
    run = "02" if test else "01"
    return {name: value for name, value in SHA256.items()
            if "/" not in name or f"_task-random_run-{run}_" in name}


def fetch(root, name, expected, verify_only=False):
    path = root / name
    if path.exists() or verify_only:
        with path.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != expected:
                raise ValueError(f"Unexpected bytes in {path}")
        return
    path.parent.mkdir(parents=True, exist_ok=True)
    # The largest selected file is 60,985,856 bytes. Verify before creating the file.
    with urlopen(BASE + name, timeout=120) as response:
        payload = response.read(61_000_001)
    if expected != hashlib.sha256(payload).hexdigest():
        raise ValueError(f"Unexpected SHA-256 for {name}")
    with path.open("xb") as stream:
        stream.write(payload)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--test", action="store_true", help="R02 instead of R01")
    parser.add_argument("--verify-only", action="store_true")
    args = parser.parse_args()
    for file, digest in targets(args.test).items():
        fetch(args.data/"ds008446", file, digest, args.verify_only)
        print("Verified", file)
