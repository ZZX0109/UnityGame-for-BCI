"""Compare the R4 NUnit XML with the current local source inventory. Never launches Unity."""
import argparse
from collections import Counter
import json
from pathlib import Path
import re
from xml.etree import ElementTree as ET

TESTS = Path(__file__).resolve().parents[2]/"Assets/VirtualHand/Experiments/R4Interaction/Tests"
SUITES = ("EditMode","PlayMode")
NS = "Neuralife.R4Interaction.Tests."


def inventory(suite):
    # The two current fixtures declare a single class each. Refuse a changed
    # declaration shape rather than silently losing tests from the checklist.
    expected = Counter()
    for path in (TESTS/suite).glob("*.cs"):
        text = path.read_text(encoding="utf-8-sig")
        names = re.findall(r"public (?:sealed )?class (\w+)",text)
        if len(names)!=1 or f"namespace {NS[:-1]}" not in text:
            raise ValueError("review fixture declaration in "+path.name)
        pending = 0
        for line in text.splitlines():
            pending += len(re.findall(r"\[(?:UnityTest|TestCase|Test)\b",line))
            method = re.search(r"public (?:void|IEnumerator) (\w+)\(",line)
            if method and pending:
                expected[NS+names[0]+"."+method.group(1)] += pending
                pending = 0
        if pending:
            raise ValueError("unmatched test attribute in "+path.name)
    if not expected:
        raise ValueError("no source tests in "+suite)
    return expected


def check_xml(suite, data):
    expected = inventory(suite)
    if b"<!DOCTYPE" in data.upper() or b"\x00" in data:
        raise ValueError("expected UTF-8 NUnit XML without DTD")
    root = ET.fromstring(data)
    if root.tag!="test-run" or root.get("result")!="Passed":
        raise ValueError("missing or unsuccessful NUnit test-run")
    actual, seen = Counter(),set()
    for case in root.iter("test-case"):
        name = case.get("fullname","")
        if not name.startswith(NS):
            continue
        method = name.split("(",1)[0]
        if name in seen or case.get("result")!="Passed" or case.get("label"):
            raise ValueError("duplicate or unsuccessful test "+name)
        seen.add(name)
        actual[method] += 1
    if actual!=expected:
        raise ValueError(f"{suite} missing {dict(expected-actual)}, unexpected {dict(actual-expected)}")
    return dict(suite=suite, cases=len(seen), status="xml_consistent")


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--edit",type=Path)
    cli.add_argument("--play",type=Path)
    args = cli.parse_args()
    result = []
    for suite,path in zip(SUITES,(args.edit,args.play)):
        if path is None:
            result.append(dict(suite=suite, cases=sum(inventory(suite).values()),status="source_only"))
        else:
            try:
                result.append(check_xml(suite,path.read_bytes()))
            except (ET.ParseError,ValueError,OSError) as exc:
                cli.error(str(exc))
    print(json.dumps(result,indent=2))
    if bool(args.edit)!=bool(args.play):
        cli.error("incomplete evidence, supply both suites")


if __name__=="__main__":
    main()
