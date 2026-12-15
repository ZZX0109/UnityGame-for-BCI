"""Verify the next random-cue cohort of OpenNeuro ds008446 v1.0.1 (CC0).

Use --data ../EEG-Data/FingerMI. Default to run 01 only. --test selects
run 02 of sub-05..08 unless a different cohort is explicitly supplied.
A first-round audit never opens a second-round file.
No classification, model selection or split changes here.
"""
import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
import csv
import hashlib
from urllib.request import Request, urlopen
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from finger_mi_fetch import BASE, SHA256 as FIRST, fetch

SUBJECTS = tuple(f"sub-{i:02}" for i in range(5, 21))
DEFAULT_TEST = ("sub-05", "sub-06", "sub-07", "sub-08")
COMMON = {name: FIRST[name] for name in ("dataset_description.json", "participants.tsv", "README.md")}
CHANNEL_HASH = FIRST["sub-01/eeg/sub-01_task-random_run-01_channels.tsv"]
SUFFIXES = ("eeg.edf", "events.tsv", "eeg.json", "channels.tsv")
# OpenNeuroDatasets/ds008446 Git annex pointers and sidecars, cross-checked on S3.
# Each tuple holds EDF, event table, and sidecar SHA-256. Channel tables are identical.
R01 = {
    "sub-05": (
        "3f1e6e30fec2c22fd33932dc10ce329c556bf3a3686a8cf7e8da20b91202b4a3",
        "beac123ed35d71455bd2170132c9a9a8d57662fab355ff1399dcabde4d11da0b",
        "367fcd2858fe5ca2db3c3a55bf042ab3443ce1159e212416c8220f8fa5c37bf1",
    ),
    "sub-06": (
        "6ecdcb4396060acd0980ea3822f33bf2c2daa1c7f1ce1cbfb6b9bb500d3f2ffc",
        "693f049007e072e42f74b27430f4eb4bac9587c4db8ff3754792596f5099888f",
        "b8dccd28c5dd52070f02c44b0c04ac9e906e1ff958ad470a103b4b0fa2e176be",
    ),
    "sub-07": (
        "ceaf60147e1647beefb282b3832848613f2b7ed3e789f21c08a9d9ced09fd091",
        "c021e214e656cb333b7e9f3ddb346a04c466de39f085288c2a22f09e1aa96008",
        "e9826ec1e4683ea10cf1fab83fbab988c73f9028ffa126b04f36bdfbee197381",
    ),
    "sub-08": (
        "040542def52bdd38141b19b036e51203f77e4bb91cffdb2d242aff2b3526a4f3",
        "fc10f1cadffb7087c1450c9e9ebb64181fd3b1a2b49e0812295fedfc7859c265",
        "6082187e97e95f6b3bf924d0c53bc29e343f1b3b6b55581c19675a151b3cb832",
    ),
    "sub-09": (
        "118e9aad388ca9783d7fef62f63200af2fa8254b1f8ed6aacb536ff2befee313",
        "e050a1f480064e808861808cbbe1b49e8293cccd29d07c1234849952a289f4c9",
        "36ce489c751b77d12608a9d37c778f682134b4359401bbc781478245cfebed64",
    ),
    "sub-10": (
        "71f801e7e94a1c580ee291a0228508b098ce3045a9ac4352db8f69842bb3fac7",
        "a8d7fdb7c30a76a05efa416aa16ce442c73b45f53f3f3ff3d01e6d9fcce2647b",
        "7e1dd68993162ac796a443dc2037021451fe3ea7ccdd8cf241fcddb148e5607c",
    ),
    "sub-11": (
        "591e4ce5eba43ff48428db9968b6fbd6fbbc3f914eb3b7ff759bb195a1c10557",
        "8a82890893b4d4fdc4d262530e6b3520c36c3352ae06ecdfed066587bd9c0988",
        "29f0d4aa0dff593bbe72cb1fa5951caa1b527281faff0a78ad2a97fe5a19c5df",
    ),
    "sub-12": (
        "ad258acec56dbe2bdfe6a6a7ebd56f184e263b67e6dd924c0a70925e73200d9c",
        "8ef92aa3bffb921b07b6c151a40f7851bc4b56bb29ab7f06592bfc5de69d41c4",
        "960be714a655ef7a22d9a701f4c9565de10e2b62d2deb461597afe039ecdc8ed",
    ),
    "sub-13": (
        "24075a2102c1775e53eeb2611d3f2fbd3edaaf678a28d999ab24b37be2d208ce",
        "de538441260352022f5f9b96eada318a1c98b3963cf6766a22489145ebf6eaf9",
        "9dea08bf259f8c2c629019deadc4b829499d79aa6113b269034ba6baacf22c21",
    ),
    "sub-14": (
        "0c6c7ba60334ab9795acae117718d8974f47cde21166d61eaf7c61df4addd353",
        "6d3377642fa4551aa1aa09fee83b2f7c7c24224fda2f4bfe89fce1d9d066a690",
        "bfe87b4203b047397111c86020f7f4a3e3c5988537c066072e2b98d5e112a148",
    ),
    "sub-15": (
        "e4411641bcfa573e213884a9ec0f3c73fb1a640b92892a95498be568225e7c54",
        "8cb9dde664ceb72626cec23a7caf3427a7a228b01b0c18ae731ff8c888aa5343",
        "6eb20ef2fb13d72cf9aa39579ba052760e4ec9d48c59c67b25218b5635efbf4c",
    ),
    "sub-16": (
        "2629abe37733e2593cd45bea6b70595a02dad03d0105a2091e696a6594fa7f76",
        "d2a5a8a5e3271d67cb84b93239abc145bbcefa7e3fd21a28837236dd1cd1aab2",
        "86128ee688ead408f1b5836292ecd354bde0dde9ef8c02efa167b7299357c748",
    ),
    "sub-17": (
        "a1f8aeb7b011d2dec4dec53b622871a0765544548fb36b18e9473cea12abf65c",
        "80c1e35003a8cf0394897f7af311482d8d37da4aa00adca05c5ac560e441f4bb",
        "6a8673e3392d3f527a7c35d21025b2aaddee18a6bc21372450d9b19f54186fc6",
    ),
    "sub-18": (
        "70f6fee7770ce5d713872861398dfc7ddd838a912808ec9546f3c91e650da470",
        "75f9a4bee4e2aa55555b9ac8cd2f2d875cad983a171cfc4233c540029c624978",
        "fe0df4bcd1d715f5aa8fe3c6af8f0a6216196fb8d0bda84253f51332c8110b5a",
    ),
    "sub-19": (
        "05ff6bed794c5f6010b9afcf6bf424a15f16e8c1a382ce4e0cc2837df452445e",
        "91fc9cfdfdbb3599f56e3a1d9f305e12061a85040e21de011d1a63ca3adc828c",
        "47c93713df01d1084fd721207d612119c74f82baa55c660f91b89254e1ab4f45",
    ),
    "sub-20": (
        "7f144716e4c9e136c7a2e1546e52a591ee867e8294ab5574611f94589c1df9cf",
        "b68e318fafed227aa77bb054f2c3f2b7c892981105a504dbab88c50ecf225bbe",
        "4742cda1663efa129b3e13f1ad2997a288f776324a05810441a77d5695508656",
    ),
}
R02 = {
    "sub-05": (
        "9c5c04ba3fbd04b91e3cef98239f4f682501b7de3fa6cd15a9dda49f6d12809b",
        "4c6c7a5db99e579c3bc1779a9c884e6a9686c5730f22fa8daaa66414174203fb",
        "ab98c455000a997951c3f3a90be2ae692a164cc74142e1bc319bc6736ae2c975",
    ),
    "sub-06": (
        "9bef79c48b705e83535464e787e7921a6247161007353b44c0069d10cb47ebb2",
        "d175f32b898378e334fbb870ca6097e83fd7d95e0279d9b4d5b8abb7b840f0cc",
        "15f13406bd2f7f42c43f92fbeb81d16003dc34310ccefbe8f23a424e435f46dd",
    ),
    "sub-07": (
        "2144b72f318d029628ade3cf1d7912be8210fe339df6449dd0d99ad0edf86e4c",
        "b935ae0225fe3faf5c0468da5a58e962d79bf994f9009ec3fbe0c964de84d8c6",
        "81218c71b4629577c3a5099ad31f4fea3b83e1cb04d57c614dfedb6d094eca1a",
    ),
    "sub-08": (
        "7dc0eafa36bf0653264c2ed18c0d4413cd05f2cd4346acf8b076801f0af072dc",
        "4e2b9a169c9240d4e7bd3dab5e05255cbd02e987de3eed041aac41a8349440a1",
        "8868896a5581fbbf68805bd9d6493539f9be6ccc0cf06ff2b7a097bfe3da8bab",
    ),
    "sub-09": (
        "c6ef022219fc38532e163abf22584e6c5f6661530570dbb97ae60e5978d2ad00",
        "4d01197a0d6cb20c890197a02213a489e2e10562647dc79c68ef66b5aa51c037",
        "62b630ad177d06621dfcfcdb3b8843c2013af13ed52fe27a1d3c1c14f09ed0e3",
    ),
    "sub-10": (
        "a4fc63dff99c0835ad57de468a971ef468293fef111632a39f3ba08249ae016d",
        "1727c3797a617672a56cf754a70110f01b373509b12ce581f58aaf848624c77e",
        "e6ca430357ba7c8d5ce9701c946ed404dcee7fb65ae108661103e7dcc2e38fe2",
    ),
    "sub-11": (
        "12128cc99757c7d3a01aa12352ee5a8955f3a83088a22064443fedd6c873bcdc",
        "9663f2c97a201a7d569ad07db6acee27889f4f94d929b19438baa2a8ffd927ab",
        "8366aeb043ca63fe5a633ca65c4581928602d8220fabda61a8e0970042d8b80f",
    ),
    "sub-12": (
        "0f6a1a691180e1ba6bddf8ca6b2422f1e7aa173f81d9f7efd8180d3fe8220889",
        "34d50b766e2f29897a32fd6ed764cea28a0200de83a9776802be789ce9c66f67",
        "229e83de883d6de78e1480338ac235be502057ff90f43b1ab17e49a69a4c2c68",
    ),
    "sub-13": (
        "dd39fcb245a1f72484829148cf2beb3b2b0e7fbaabc3cb61112f85854996dbb2",
        "da49ceaeba7a0097aa0b1aeb75f1dee450b4dbc0a1e693df46c201a6fb0af8e9",
        "3ce432dc33937412e2e5e4a800830396d60c8ed2347cae7ab721b38d0df7ee1d",
    ),
    "sub-14": (
        "9ea2a322d46cba3bef001e0b65dc505aaa178181aab23a2e0364f35d7a11631b",
        "9b9cb2c57e896b7402d66c1801125d176dfd9d9268fba58e04be6a35697a03fd",
        "0acdd79a3f43ff504e3372ec0e6ceedd04b61bdcdb53bb30e4a50fa973599690",
    ),
    "sub-15": (
        "3cd2c08d839fd006541c04975f92430d28dcfbbe51d894a2cbc588e858eaad59",
        "5ef3e7ce497404dc4e41ed84f5d3aa69ba23cb69f0bf70dd337c86ecbda5f19d",
        "084398c4bc0cbca6876d1084f20d84c9ae458d00d397f2cb91bd2b53538a940c",
    ),
    "sub-16": (
        "e2d04ac2fcb868dbcbdd1ecdc531a6996c26ddcd74d76c19b809a5842592d4ea",
        "ec5ce379c64fc540ea0bc44b515e165bd43f009788126bac19765b78388efc25",
        "b73c7feba30d2f8bb49cefa651afca702b504b1926e5330ff26f52ebaf52b3bd",
    ),
    "sub-17": (
        "fb8d29e926fb56b23cb915764203796274460b57c4138fac0fdca6f9a4098f83",
        "fcd5d6e534880abede541a795fb31632bab62293ab8f3ff2a9bf0e1af4682146",
        "3aa4bb5a1e1d1e61f14d7403f3093dbfcf95139b55c8288aff352ab9c31daa44",
    ),
    "sub-19": (
        "92a4e834f2dbd869ee9b3e9be6cbbab6a44e95115e589c0d2b46acc8c724ead8",
        "3e6b7e973a6b7dfb07598db1ed1ee95b55a7924b988be059205eafb546cf62c9",
        "7c29e0b7d72337ffd2ed6397f19cb3040a061fb9fc16b26eaa164128bbae6fd4",
    ),
    "sub-20": (
        "43590bf0c9db6c0608ad137cfa68a399b8dc2cfa63e8cc1b978c94c6d84c6b1b",
        "055f0992f718faf2ace7ba508afbb5d6bd9576dcb6527468bd96f5b9cde70c50",
        "998fb07fffeda0be22deba3fe293f3ffbbb428a0ffed837c8edc04057c542367",
    ),
}


def targets(test=False, subjects=None):
    if subjects is None:
        subjects = DEFAULT_TEST if test else SUBJECTS
    if not subjects or len(set(subjects)) != len(subjects) or not set(subjects) <= set(SUBJECTS):
        raise ValueError("Select unique subjects from sub-05 through sub-20")
    hashes = R02 if test else R01
    if not set(subjects) <= hashes.keys():
        raise ValueError("Requested run has no pinned SHA-256 manifest for these subjects")
    result = dict(COMMON)
    for subject in subjects:
        prefix = f"{subject}/eeg/{subject}_task-random_run-{2 if test else 1:02}_"
        for name, sha in zip(SUFFIXES, (*hashes[subject], CHANNEL_HASH), strict=True):
            result[prefix + name] = sha
    return result


def check_events(table, marker):
    """Count usable cue plateaus even when the run cannot enter the fixed 75-trial protocol."""
    import numpy as np
    import finger_mi as mi

    if table.ndim != 2 or table.shape[1] != 3 or not len(table):
        raise ValueError("Wrong event table")
    sample = table[:, 0] * mi.FS**2
    codes = table[:, 2]
    boundaries = np.r_[0, np.flatnonzero(np.diff(codes)) + 1, len(codes)]
    starts = boundaries[:-1]
    is_digit = np.isin(codes[starts], np.arange(3, 8))
    full = starts[is_digit & (np.diff(boundaries) == 6*mi.FS)]
    counts = Counter(codes[full].astype(int))
    issues = []
    clock_ok = np.allclose(sample, np.arange(len(sample))+10*mi.FS, rtol=0, atol=.0001)
    trace = marker[10*mi.FS:10*mi.FS+len(codes)]
    marker_ok = clock_ok and len(trace) == len(codes) and np.allclose(trace, codes, rtol=0, atol=.001)
    if not marker_ok:
        issues.append("Event clock or EDF marker mismatch")
    if len(full) != mi.N or len(marker) != 916*mi.FS:
        issues.append(f"Expected 75 complete six-second cues and 916 s, got {len(full)} and {len(marker)/mi.FS:g} s")
    try:
        _, labels = mi.events(table, marker)
        blocks = labels.reshape(-1, 5)
        if not np.all(np.sort(blocks, axis=1) == np.arange(5)):
            issues.append("Incomplete five-digit randomization block")
    except ValueError as exc:
        issues.append(str(exc))
    return dict(event_samples=len(sample), marker_matches_events=bool(marker_ok),
                event_end_exclusive_s=(round(float(sample[-1]))+1)/mi.FS,
                partial_cue_samples=np.diff(boundaries)[is_digit & (np.diff(boundaries) != 6*mi.FS)].tolist(),
                complete_cues=len(full), partial_cues=int(is_digit.sum())-len(full),
                support={name: counts[i+3] for i, name in enumerate(mi.DIGITS)},
                eligible=not issues, exclusion_reasons=issues)


def inspect(root, subject, test, hashes, participant):
    import mne
    import numpy as np
    import finger_mi as mi

    prefix = f"{subject}/eeg/{subject}_task-random_run-{2 if test else 1:02}_"
    paths = {key: root/(prefix+key) for key in SUFFIXES}
    sidecar = mi.load(paths["eeg.json"])
    with paths["channels.tsv"].open(encoding="utf-8-sig") as stream:
        channels = list(csv.DictReader(stream, delimiter="\t"))
    names = [r["name"] for r in channels]
    selected = mi.electrode_indices(names)
    with paths["events.tsv"].open(encoding="utf-8-sig") as stream:
        mi.check(stream.readline().split() == ["onset", "duration", "trial_type"], "Wrong events layout")
        table = np.loadtxt(stream)
    with mne.io.read_raw_edf(paths["eeg.edf"], verbose="ERROR") as raw:
        mi.check(raw.ch_names == names and raw.info["sfreq"] == mi.FS
                 and all(channels[i]["type"] == "EEG" for i in selected), "EEG montage mismatch")
        mi.check(sidecar["TaskName"] == "RandomCueOrder" and sidecar["SamplingFrequency"] == mi.FS,
                 "Wrong task or sampling frequency")
        report = check_events(table, raw.get_data(picks=["Marker"])[0] * 1e6)
        report.update(duration_s=int(raw.n_times) / mi.FS, sidecar_duration_s=sidecar["RecordingDuration"],
                      samples=int(raw.n_times), channels=len(raw.ch_names), sampling_hz=mi.FS)
    report.update(participant=participant, run=2 if test else 1,
                  files={prefix+k: dict(sha256=hashes[prefix+k], size=path.stat().st_size)
                         for k, path in paths.items()})
    return report


def published_size(name):
    short = name.startswith("sub-18/") and "_run-01_" in name
    if name.endswith("events.tsv"):
        return 8446452 if short else 11179696
    return 46209536 if short else 60985856


def resume_data(path, name, expected):
    """Resume an interrupted binary or event table only after verifying every byte."""
    size = published_size(name)
    before = path.read_bytes()
    offset = len(before)
    if offset >= size:
        return
    request = Request(BASE + name, headers={"Range": f"bytes={offset}-"})
    with urlopen(request, timeout=120) as response:
        if response.status != 206 or response.headers.get("Content-Range") != f"bytes {offset}-{size-1}/{size}":
            raise ValueError(f"Invalid S3 range for {name}")
        tail = response.read(size-offset+1)
    digest = hashlib.sha256(before)
    digest.update(tail)
    if len(tail) + offset != size or digest.hexdigest() != expected:
        raise ValueError(f"Invalid resumed SHA-256 for {name}")
    with path.open("r+b") as stream:
        if stream.read() != before:
            raise ValueError(f"File changed during download: {name}")
        stream.write(tail)


def collect(data, subjects, test, verify_only, audit, resume=False):
    root = data / "ds008446"
    if subjects is None:
        subjects = DEFAULT_TEST if test else SUBJECTS
    files = targets(test, subjects)

    def obtain(name):
        path = root / name
        if resume and not verify_only and name.endswith(("eeg.edf", "events.tsv")) and path.is_file():
            resume_data(path, name, files[name])
        fetch(root, name, files[name], verify_only)
        return name

    with ThreadPoolExecutor(max_workers=4) as pool:
        for name in pool.map(obtain, files):
            print("Verified", name)
    if audit is None:
        return
    from finger_mi import DOI, SOURCE, save
    with (root/"participants.tsv").open(encoding="utf-8-sig") as stream:
        metadata = {r["participant_id"]: r for r in csv.DictReader(stream, delimiter="\t")}
    records = {s: inspect(root, s, test, files, metadata[s]) for s in subjects}
    report = dict(doi=DOI, source=SOURCE, condition="random", run=2 if test else 1,
                  hand_side=None, header_sha256=COMMON, subjects=records,
                  eligible=[s for s, r in records.items() if r["eligible"]],
                  excluded={s: r["exclusion_reasons"] for s, r in records.items() if not r["eligible"]})
    if not test:
        # From the public object listing only. No R02 byte or cue is used by this audit.
        report["r02_listing_only"] = dict(edf_bytes_each=60985856, events_bytes_each=11179696,
                                          apparent_short_runs=[], verified_triggers=False)
    save(audit, report)
    print("Eligible", report["eligible"], "Excluded", report["excluded"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--subjects", nargs="+", choices=SUBJECTS,
                        help="Default R01 sub-05..20, R02 sub-05..08. Name other frozen subjects explicitly.")
    parser.add_argument("--verify-only", action="store_true")
    parser.add_argument("--resume", action="store_true", help="Verify and complete interrupted EDF/event tables")
    parser.add_argument("--test", action="store_true", help="Explicitly select R02 only after freezing")
    parser.add_argument("--audit", type=Path, help="New JSON file for a per-subject marker and timing audit")
    options = parser.parse_args()
    collect(options.data, options.subjects, options.test, options.verify_only, options.audit, options.resume)
