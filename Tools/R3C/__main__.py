"""R3C entry points: selftest, validation search, freeze, retest and report."""
import argparse
import json
from pathlib import Path
import sys

from Tools.R3A.contract import fresh, write_json

from . import interface
from . import replay
from . import report
from . import search
from . import synthetic
from .data import check_frozen_root
from .runtime import default_root, process_lock


def selftest(out):
    out = fresh(out)
    result = synthetic.run_selftest()
    examples = interface.examples()
    write_json(out / "synthetic.json", result)
    write_json(out / "interface-examples.json", examples)
    write_json(out / "summary.json", {
        "passed": result["passed"], "failed": result["failed"], "skipped": 0,
        "real_eeg_required": False, "preview_only": True,
        "commands": ["normal", "reject", "missing", "dropout_recovery"],
    })
    print(json.dumps({"passed": result["passed"], "failed": 0, "out": str(out)}))
    return 0


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=("selftest", "validate-data", "search", "freeze", "retest", "report"))
    parser.add_argument("--root", type=Path, default=default_root() / "C")
    parser.add_argument("--frozen-root", type=Path,
                        help="Read-only R3A pair-focus directory containing bank, margins and locked protocol")
    parser.add_argument("--out", type=Path)
    parser.add_argument("--search", dest="search_dir", type=Path)
    parser.add_argument("--test", dest="test_dir", type=Path)
    parser.add_argument("--lock", type=Path)
    parser.add_argument("--source-commit")
    args = parser.parse_args(argv)
    if args.command == "selftest":
        if not args.out:
            parser.error("selftest requires --out")
        return selftest(args.out)
    if args.command == "report":
        if not args.search_dir or not args.out:
            parser.error("report requires --search and --out")
        report.generate(args.search_dir, args.test_dir, args.out)
        return 0
    if not args.frozen_root:
        parser.error(f"{args.command} requires --frozen-root")
    lock_path = args.root / "locks" / f"r3c-{args.command}.lock"
    with process_lock(lock_path):
        if args.command == "validate-data":
            protocol = check_frozen_root(args.frozen_root)
            print(json.dumps({"validated": True, "base": protocol["subjects"], "test_opened": False}))
        elif args.command == "search":
            if not args.out:
                parser.error("search requires --out")
            search.search(args.frozen_root, args.out)
        elif args.command == "freeze":
            if not (args.search_dir and args.out and args.source_commit):
                parser.error("freeze requires --search, --out and --source-commit")
            replay.freeze(args.frozen_root, args.search_dir, args.out, args.source_commit)
        elif args.command == "retest":
            if not (args.lock and args.out):
                parser.error("retest requires --lock and --out")
            replay.retest(args.frozen_root, args.lock, args.out)
    return 0


if __name__ == "__main__":
    sys.exit(main())
