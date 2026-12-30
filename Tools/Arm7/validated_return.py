"""Run only the B fixed-shoulder, single-hand, synthetic Unity export through the pinned lab."""
import argparse
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'BiomechanicsLab'))
from arm_chain import Profile
from arm_lab import checksum, evaluate, from_unity, save

HEADER = set('schema origin motion_sha256 clock geometry payload_kg side frames'.split())
SUPPORT = set('epoch revision t_s support_n'.split())


def distinct(items):
    obj = dict(items)
    if len(obj) != len(items):
        raise ValueError('duplicate JSON fields')
    return obj


def load(p):
    return json.loads(p.read_text(encoding='utf-8-sig'), object_pairs_hook=distinct)


def attach(doc, motion, profile):
    # An external load, extra support point, or object jointly borne by two hands
    # requires a different model. Never silently reinterpret a future schema.
    if set(doc) - HEADER or doc.get('origin') != 'synthetic':
        raise ValueError('unsupported payload or contact model')
    for f in doc['frames']:
        if set(f) - SUPPORT:
            raise ValueError('ambiguous pose or contact forces')
    for text in motion.read_text(encoding='utf-8-sig').splitlines():
        frame = json.loads(text, object_pairs_hook=distinct)
        if frame.get('sourceId') != 'B.Arm7.synthetic' or frame.get('schemaVersion') != 6:
            raise ValueError('outside B synthetic export')
        if any(k in frame for k in ('sharedLoad','supportHand','tableContact','unknownContact')):
            raise ValueError('unsupported shared load')
    from_unity(doc, motion, profile)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path)
    parser.add_argument('out', type=Path)
    opt = parser.parse_args()
    try:
        trial = opt.folder / 'aligned.json'
        raw = opt.folder / 'motion.ndjson'
        params = opt.folder / 'profile.json'
        original = [checksum(f) for f in (trial, raw, params)]
        doc = load(trial)
        profile = Profile(**load(params))
        attach(doc, raw, profile)
        result = evaluate(doc, profile)
        if original != [checksum(f) for f in (trial, raw, params)]:
            raise ValueError('input changed during evaluation')
        result['trial_sha256'], result['motion_sha256'] = original[:2]
        save(opt.out, result, None)
        print(len(result['rows']), 'frames', original)
    except (ValueError, KeyError, TypeError, OSError, AttributeError, OverflowError) as exc:
        parser.error(f'pose only: {exc}')


if __name__ == '__main__':
    main()
