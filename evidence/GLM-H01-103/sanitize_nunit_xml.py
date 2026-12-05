#!/usr/bin/env python3
"""GLM-H01-103 r16 (hour11 defect 4): sanitise NUnit XML receipts.

Unity's NUnit runner writes the test assembly's fullname attribute with
the local user profile path. The log-sanitisation pipeline replaces the
username with the literal ``<user>`` marker WITHOUT XML-escaping, which
produces attributes like ``fullname=\"C:/Users/<user>/...\"`` - malformed
XML that fails json/xml machine verification (the hour11 finding).

This tool repairs the sanitised XML in place by escaping the bare marker
inside attribute values, and re-verifies well-formedness with
ElementTree. It never touches anything else.

Usage: python -I -B sanitize_nunit_xml.py FILE [FILE ...]
Exit 0 = all files parse after repair; exit 1 = a file is still broken.
"""
import re
import sys
import xml.etree.ElementTree as ET

MARKER = re.compile(r"<user>")


def repair(path: str) -> bool:
    with open(path, encoding="utf-8", errors="replace") as fh:
        text = fh.read()
    repaired = MARKER.sub("&lt;user&gt;", text)
    if repaired != text:
        with open(path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(repaired)
    try:
        ET.parse(path)
        return True
    except ET.ParseError as exc:
        print(f"{path}: still malformed after repair: {exc}")
        return False


def main(argv):
    ok = True
    for path in argv[1:]:
        if not repair(path):
            ok = False
    return 0 if ok else 1


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
