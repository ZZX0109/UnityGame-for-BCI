import argparse
import json
from pathlib import Path

from threadpoolctl import threadpool_limits

from .decoder import train_sim, train
from .protocol import decode, encode, external
from .sources import recorded, simulation


def main():
    parser = argparse.ArgumentParser(description="Local EEG → right-hand simulation JSONL")
    parser.add_argument("origin", choices=("synthetic", "recorded", "external"))
    parser.add_argument("output", type=Path)
    parser.add_argument("--input", type=Path)
    parser.add_argument("--train", type=Path, help="Ofner MI R01–06 directory")
    parser.add_argument("--subject", type=int, default=2)
    parser.add_argument("--method", choices=("tangent", "M1"), default="tangent")
    parser.add_argument("--scope", action="store_true", help="include local C3/C4/Cz samples")
    parser.add_argument("--hz", type=int, help="required for CSV")
    parser.add_argument("--seconds", type=int, default=20)
    args = parser.parse_args()
    if args.origin != "synthetic" and not args.input:
        parser.error("recorded/external requires --input")
    if args.origin == "recorded" and not args.train:
        parser.error("recorded requires --train")
    if args.origin == "external":
        rows = external(map(json.loads, args.input.read_text(encoding="utf-8-sig").splitlines()))
    else:
        blocks = (recorded(args.input, hz=args.hz, origin=args.origin)
                  if args.input else simulation(args.seconds))
        model = (train_sim() if args.origin == "synthetic" else
                 train(args.train, args.subject, args.method, args.input))
        rows = decode(blocks, args.origin, model, show_scope=args.scope)
    # Validate to completion before creating an output. No overwrite of prior runs.
    text = "".join(encode(p)+"\n" for p in rows)
    with args.output.open("x", encoding="utf-8") as f:
        f.write(text)


if __name__ == "__main__":
    with threadpool_limits(1):
        main()
