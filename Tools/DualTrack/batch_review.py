"""P04. Keep every Unity attempt. Only an unfiltered run can be the primary."""
import argparse
import hashlib
import re
import xml.etree.ElementTree as ET
from collections import Counter
from datetime import datetime
from pathlib import Path

from .audit import csvrows
from .common import ROOT, require, save, table
from .ledger import ledger, suite


def sha(path):
    if not path.is_file():
        return None
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def inspect(base):
    entries, attempts = {}, []
    for line in (base/'checks.txt').read_text(encoding='utf-8-sig').splitlines():
        stamp, key, code, head = line.split()
        require(re.fullmatch(r'[A-Za-z0-9_-]+', key) and key not in entries, 'bad_batch_id')
        require(re.fullmatch('[0-9a-f]{40}', head), 'bad_revision')
        require(datetime.fromisoformat(stamp).tzinfo, 'missing_timezone')
        folder = base/key
        command = (folder/'command.txt').read_text(encoding='utf-8-sig').strip()
        run = re.search(r'-testPlatform\s+(PlayMode|EditMode)\b', command)
        require(run or '-executeMethod' in command, 'unknown_command')
        platform = run[1] if run else 'execute'
        filtered = bool(re.search(r'-testFilter\b|-testCategory\b|-assemblyNames\b', command, re.I))
        xml = folder/'results.xml'
        digests = {f:sha(folder/f) for f in ('command.txt','source.patch','status.txt','results.xml','unity.log')}
        state = 'not_run' if run else 'exit_only'
        records = {}
        if run and xml.is_file():
            try:
                records = suite(xml)
            except (ET.ParseError, ValueError):
                state = 'invalid_xml'
            else:
                state = 'complete' if records else 'not_run'
        elif not run:
            require(not xml.exists(), 'unexpected_test_xml')
        counts = Counter(row[0] for row in records.values())
        for name,(result,why) in records.items():
            attempts.append(dict(batch=key, platform=platform, case=name, result=result, reason=why))
        info = dict(completed=stamp, batch=key, base=head, platform=platform, filtered=filtered,
                    clean=(folder/'status.txt').is_file() and not
                    (folder/'status.txt').read_text(encoding='utf-8-sig').strip(),
                    exit_code=int(code), status=state, total=len(records), passed=counts['Passed'],
                    failed=counts['Failed'], skipped=counts['Skipped'],
                    other=len(records)-sum(counts[k] for k in ('Passed','Failed','Skipped')),
                    sha256=digests)
        entries[key] = (info, records)
    require(entries, 'empty_log')
    return entries, attempts


def compare(entries, primary, baseline, previous):
    info, current = entries[primary]
    require(info['platform']=='PlayMode' and not info['filtered'] and info['status']=='complete',
            'invalid_primary')
    require(info['exit_code']==(2 if info['failed'] else 0) and info['other']==0, 'exit_or_result')
    require(info['sha256']['source.patch']==hashlib.sha256(b'').hexdigest()
            and info['clean'] and info['sha256']['unity.log'], 'missing_or_modified_source')
    exceptions = {r['用例']:r['跨次汇总'] for r in csvrows(ROOT/'Docs/Integration/ExoOKR/REGRESSION.csv')}
    extras = {k:rows for k,(item,rows) in entries.items()
              if k!=primary and item['platform']=='PlayMode' and item['base']==info['base']
              and item['clean'] and item['sha256']['source.patch']==info['sha256']['source.patch'] and rows}
    return ledger(suite(baseline), suite(previous), current, extras, exceptions)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('evidence', type=Path)
    parser.add_argument('out', type=Path)
    parser.add_argument('--primary')
    parser.add_argument('--baseline', type=Path)
    parser.add_argument('--previous', type=Path)
    args = parser.parse_args()
    out = args.out.resolve()
    require(not out.is_relative_to(ROOT) and not out.exists(), 'external_only')
    entries, attempts = inspect(args.evidence)
    require(bool(args.primary)==bool(args.baseline)==bool(args.previous), 'incomplete_comparison')
    if args.primary:
        rows, counts = compare(entries, args.primary, args.baseline, args.previous)
        print(counts)
    out.mkdir()
    table(out/'batches.csv', [v[0] for v in entries.values()])
    if attempts:
        table(out/'attempts.csv', attempts)
    if args.primary:
        table(out/'primary.csv', rows)
        save(out/'changes.json', dict(batch=args.primary, baseline=sha(args.baseline),
                                      previous=sha(args.previous), counts=counts))
    print(len(entries), 'batches', len(attempts), 'case attempts')


if __name__=='__main__':
    main()
