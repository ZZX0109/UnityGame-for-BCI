#!/usr/bin/env python3
"""Independent H08 contact-trace differential and grammar gate.

The gate is deliberately adapter-only: it reads immutable Unity/DeepSeek JSON
or R19 NDJSON evidence and never imports or edits either implementation.  It
normalizes only declared fields, compares the accepted event grammar exactly,
and reports the smallest deterministic failing prefix for review.

All inputs are synthetic/replay software evidence.  This module makes no
device, force, participant, or clinical claim.
"""

from __future__ import annotations

import argparse
import dataclasses
import hashlib
import json
import math
import sys
from pathlib import Path
from typing import Any, Iterable, Mapping, Sequence


SCHEMA = "neuralife.codex-h08-contact-differential/1.0.0"
TRACE_SCHEMA = "neuralife.virtual-hand.contact-trace/1.0.0"
KINDS = {"Contact", "Down", "Held", "Up", "Cancel"}
TERMINALS = {"Up", "Cancel"}
MIRRORED = {"Down", "Held"}


class TraceInputError(ValueError):
    """Raised when evidence is malformed instead of silently normalized."""


@dataclasses.dataclass(frozen=True)
class CanonicalEvent:
    kind: str
    hand: str
    finger: str
    object_id: str
    timestamp_s: float
    sequence: int
    truth_grade: str
    reason: str | None = None
    coordinate_frame: str | None = None
    contact_position: tuple[float, float, float] | None = None
    contact_normal: tuple[float, float, float] | None = None

    def as_dict(self) -> dict[str, Any]:
        value: dict[str, Any] = {
            "kind": self.kind,
            "hand": self.hand,
            "finger": self.finger,
            "object_id": self.object_id,
            "timestamp_s": self.timestamp_s,
            "sequence": self.sequence,
            "truth_grade": self.truth_grade,
            "reason": self.reason,
        }
        if self.coordinate_frame is not None:
            value["coordinate_frame"] = self.coordinate_frame
        if self.contact_position is not None:
            value["contact_position"] = list(self.contact_position)
        if self.contact_normal is not None:
            value["contact_normal"] = list(self.contact_normal)
        return value


@dataclasses.dataclass(frozen=True)
class TraceDocument:
    schema: str
    source: str
    scenario: str
    events: tuple[CanonicalEvent, ...]
    path: str
    sha256: str


@dataclasses.dataclass(frozen=True)
class Divergence:
    index: int
    field: str
    expected: Any
    actual: Any

    def as_dict(self) -> dict[str, Any]:
        return dataclasses.asdict(self)


@dataclasses.dataclass(frozen=True)
class GrammarIssue:
    index: int
    code: str
    detail: str

    def as_dict(self) -> dict[str, Any]:
        return dataclasses.asdict(self)


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def _finite_number(value: Any, field: str) -> float:
    try:
        result = float(value)
    except (TypeError, ValueError) as exc:
        raise TraceInputError(f"{field} must be numeric") from exc
    if not math.isfinite(result) or result < 0.0:
        raise TraceInputError(f"{field} must be finite and non-negative")
    return result


def _positive_integer(value: Any, field: str) -> int:
    if isinstance(value, bool):
        raise TraceInputError(f"{field} must be a positive integer")
    try:
        result = int(value)
    except (TypeError, ValueError) as exc:
        raise TraceInputError(f"{field} must be a positive integer") from exc
    if result <= 0 or float(value) != float(result):
        raise TraceInputError(f"{field} must be a positive integer")
    return result


def _identity(value: Any, field: str) -> str:
    if value is None:
        raise TraceInputError(f"{field} is required")
    text = str(value).strip()
    if not text:
        raise TraceInputError(f"{field} is required")
    return text


def _kind(value: Any) -> str:
    text = _identity(value, "kind").lower()
    mapping = {item.lower(): item for item in KINDS}
    if text not in mapping:
        raise TraceInputError(f"unsupported contact kind: {value!r}")
    return mapping[text]


def _reason(value: Any) -> str | None:
    if value is None:
        return None
    text = str(value).strip()
    if not text or text.lower() in {"none", "null"}:
        return None
    collapsed = "".join(ch for ch in text if ch.isalnum()).upper()
    if collapsed == "OBJECTSWITCH":
        return "OBJECT_SWITCH"
    return text.upper()


def _vector(value: Any, field: str) -> tuple[float, float, float] | None:
    if value is None:
        return None
    if isinstance(value, Mapping):
        raw = [value.get("x"), value.get("y"), value.get("z")]
    elif isinstance(value, Sequence) and not isinstance(value, (str, bytes)):
        raw = list(value)
    else:
        raise TraceInputError(f"{field} must be a three-component vector")
    if len(raw) != 3:
        raise TraceInputError(f"{field} must have exactly three components")
    try:
        values = tuple(float(component) for component in raw)
    except (TypeError, ValueError) as exc:
        raise TraceInputError(f"{field} components must be numeric") from exc
    if not all(math.isfinite(component) for component in values):
        raise TraceInputError(f"{field} must be finite")
    return values  # type: ignore[return-value]


def canonical_event(row: Mapping[str, Any]) -> CanonicalEvent:
    """Normalize one frozen canonical event or one R19 contact-event row."""

    r19 = "contact_event" in row or row.get("record_kind") == "contact_event"
    if r19:
        kind_value = row.get("contact_event")
        timestamp_value = row.get("decision_time")
        sequence_value = row.get("event_sequence")
        truth_value = row.get("contact_truth_source")
        reason_value = row.get("cancel_reason")
        position_value = row.get("contact_position")
        normal_value = row.get("contact_normal")
        frame_value = row.get("coordinate_frame")
    else:
        kind_value = row.get("kind")
        timestamp_value = row.get("timestamp_s")
        sequence_value = row.get("sequence")
        truth_value = row.get("truth_grade")
        reason_value = row.get("reason")
        position_value = row.get("contact_position")
        normal_value = row.get("contact_normal")
        frame_value = row.get("coordinate_frame")

    kind = _kind(kind_value)
    reason = _reason(reason_value)
    if kind != "Cancel" and reason is not None:
        raise TraceInputError("only Cancel may carry a terminal reason")

    object_id = _identity(row.get("object_id"), "object_id")
    try:
        if int(object_id) <= 0:
            raise TraceInputError("object_id must be positive")
    except ValueError as exc:
        raise TraceInputError("object_id must be an integer identity") from exc

    return CanonicalEvent(
        kind=kind,
        hand=_identity(row.get("hand"), "hand").lower(),
        finger=_identity(row.get("finger"), "finger").lower(),
        object_id=str(int(object_id)),
        timestamp_s=_finite_number(timestamp_value, "timestamp_s"),
        sequence=_positive_integer(sequence_value, "sequence"),
        truth_grade=_identity(truth_value, "truth_grade").upper(),
        reason=reason,
        coordinate_frame=(str(frame_value).strip() if frame_value else None),
        contact_position=_vector(position_value, "contact_position"),
        contact_normal=_vector(normal_value, "contact_normal"),
    )


def _load_json_document(path: Path, raw: str) -> TraceDocument:
    try:
        payload = json.loads(raw)
    except json.JSONDecodeError as exc:
        raise TraceInputError(f"invalid JSON: {path}: {exc}") from exc
    if not isinstance(payload, Mapping):
        raise TraceInputError("canonical trace root must be an object")
    rows = payload.get("events")
    if not isinstance(rows, list):
        raise TraceInputError("canonical trace must contain an events array")
    events = tuple(canonical_event(row) for row in rows if isinstance(row, Mapping))
    if len(events) != len(rows):
        raise TraceInputError("every events entry must be an object")
    return TraceDocument(
        schema=_identity(payload.get("schema"), "schema"),
        source=_identity(payload.get("source"), "source"),
        scenario=_identity(payload.get("scenario"), "scenario"),
        events=events,
        path=path.as_posix(),
        sha256=sha256_file(path),
    )


def _load_ndjson_document(path: Path, raw: str) -> TraceDocument:
    rows: list[Mapping[str, Any]] = []
    record_count = 0
    scenario = ""
    source = ""
    schema = ""
    for line_number, line in enumerate(raw.splitlines(), start=1):
        if not line.strip():
            continue
        try:
            value = json.loads(line)
        except json.JSONDecodeError as exc:
            raise TraceInputError(f"invalid NDJSON at {path}:{line_number}: {exc}") from exc
        if not isinstance(value, Mapping):
            raise TraceInputError(f"NDJSON row {line_number} must be an object")
        record_count += 1
        if value.get("scenario_id"):
            candidate_scenario = str(value["scenario_id"])
            if not scenario or (
                scenario == "R19_RESET" and candidate_scenario != "R19_RESET"
            ):
                scenario = candidate_scenario
        if not source and value.get("source_type"):
            source = str(value["source_type"])
        if not schema and value.get("schema_version"):
            schema = str(value["schema_version"])
        if value.get("record_kind") == "contact_event" and value.get("contact_event"):
            rows.append(value)
    if record_count == 0:
        raise TraceInputError(f"empty NDJSON trace: {path}")
    return TraceDocument(
        schema=schema or "unknown",
        source=source or "unknown",
        scenario=scenario or path.name.removesuffix(".contacts.ndjson"),
        events=tuple(canonical_event(row) for row in rows),
        path=path.as_posix(),
        sha256=sha256_file(path),
    )


def load_trace(path: str | Path) -> TraceDocument:
    candidate = Path(path)
    if not candidate.is_file():
        raise TraceInputError(f"trace does not exist: {candidate}")
    raw = candidate.read_text(encoding="utf-8-sig")
    if candidate.suffix.lower() == ".ndjson":
        return _load_ndjson_document(candidate, raw)
    return _load_json_document(candidate, raw)


def _vector_divergences(
    index: int,
    field: str,
    expected: tuple[float, float, float] | None,
    actual: tuple[float, float, float] | None,
    tolerance: float,
) -> list[Divergence]:
    if expected is None and actual is None:
        return []
    if expected is None or actual is None:
        return [
            Divergence(
                index,
                field,
                list(expected) if expected is not None else None,
                list(actual) if actual is not None else None,
            )
        ]
    if any(abs(left - right) > tolerance for left, right in zip(expected, actual)):
        return [Divergence(index, field, list(expected), list(actual))]
    return []


def compare_events(
    expected: Sequence[CanonicalEvent],
    actual: Sequence[CanonicalEvent],
    *,
    compare_timestamp: bool = True,
    compare_truth: bool = True,
    timestamp_tolerance_s: float = 1e-9,
    vector_tolerance_m: float = 1e-6,
) -> list[Divergence]:
    """Compare in source order; ordering is evidence, never re-sorted away."""

    if not math.isfinite(timestamp_tolerance_s) or timestamp_tolerance_s < 0:
        raise ValueError("timestamp_tolerance_s must be finite and non-negative")
    if not math.isfinite(vector_tolerance_m) or vector_tolerance_m < 0:
        raise ValueError("vector_tolerance_m must be finite and non-negative")

    divergences: list[Divergence] = []
    if len(expected) != len(actual):
        divergences.append(Divergence(-1, "count", len(expected), len(actual)))
    fields = ("kind", "hand", "finger", "object_id", "reason", "sequence")
    for index, (left, right) in enumerate(zip(expected, actual)):
        for field in fields:
            expected_value = getattr(left, field)
            actual_value = getattr(right, field)
            if expected_value != actual_value:
                divergences.append(
                    Divergence(index, field, expected_value, actual_value)
                )
        if compare_timestamp and abs(left.timestamp_s - right.timestamp_s) > timestamp_tolerance_s:
            divergences.append(
                Divergence(index, "timestamp_s", left.timestamp_s, right.timestamp_s)
            )
        if compare_truth and left.truth_grade != right.truth_grade:
            divergences.append(
                Divergence(index, "truth_grade", left.truth_grade, right.truth_grade)
            )
        if left.coordinate_frame is not None and right.coordinate_frame is not None:
            if left.coordinate_frame != right.coordinate_frame:
                divergences.append(
                    Divergence(
                        index,
                        "coordinate_frame",
                        left.coordinate_frame,
                        right.coordinate_frame,
                    )
                )
            else:
                divergences.extend(
                    _vector_divergences(
                        index,
                        "contact_position",
                        left.contact_position,
                        right.contact_position,
                        vector_tolerance_m,
                    )
                )
                divergences.extend(
                    _vector_divergences(
                        index,
                        "contact_normal",
                        left.contact_normal,
                        right.contact_normal,
                        vector_tolerance_m,
                    )
                )
    return divergences


def validate_grammar(events: Sequence[CanonicalEvent]) -> list[GrammarIssue]:
    """Validate the accepted DS-H08 event grammar without simulating contacts."""

    issues: list[GrammarIssue] = []
    active: dict[tuple[str, str], str] = {}
    last_time: dict[tuple[str, str], float] = {}
    previous_sequence = 0

    for index, event in enumerate(events):
        key = (event.hand, event.finger)
        if event.sequence <= previous_sequence:
            issues.append(
                GrammarIssue(index, "sequence_not_strictly_increasing", str(event.sequence))
            )
        previous_sequence = max(previous_sequence, event.sequence)
        if key in last_time and event.timestamp_s < last_time[key]:
            issues.append(
                GrammarIssue(index, "per_finger_time_rewind", str(event.timestamp_s))
            )
        last_time[key] = max(last_time.get(key, event.timestamp_s), event.timestamp_s)

        if event.kind == "Down":
            if key in active:
                issues.append(
                    GrammarIssue(index, "duplicate_down", f"active object {active[key]}")
                )
            else:
                active[key] = event.object_id
        elif event.kind == "Held":
            if active.get(key) != event.object_id:
                issues.append(
                    GrammarIssue(index, "held_without_matching_down", event.object_id)
                )
        elif event.kind == "Contact":
            if active.get(key) != event.object_id:
                issues.append(
                    GrammarIssue(index, "contact_outside_confirmed_state", event.object_id)
                )
            if index == 0:
                issues.append(GrammarIssue(index, "orphan_contact_mirror", "first event"))
            else:
                prior = events[index - 1]
                mirrored = (
                    prior.kind in MIRRORED
                    and prior.hand == event.hand
                    and prior.finger == event.finger
                    and prior.object_id == event.object_id
                    and prior.timestamp_s == event.timestamp_s
                )
                if not mirrored:
                    issues.append(
                        GrammarIssue(
                            index,
                            "orphan_contact_mirror",
                            "must immediately follow matching Down/Held",
                        )
                    )
                elif prior.truth_grade != event.truth_grade:
                    issues.append(
                        GrammarIssue(
                            index,
                            "contact_truth_mismatch",
                            f"{prior.truth_grade} != {event.truth_grade}",
                        )
                    )
        elif event.kind in TERMINALS:
            if active.get(key) != event.object_id:
                issues.append(
                    GrammarIssue(index, "terminal_without_matching_down", event.object_id)
                )
            else:
                del active[key]

        if event.kind in MIRRORED:
            if index + 1 >= len(events):
                issues.append(
                    GrammarIssue(index, "missing_contact_mirror", "end of trace")
                )
            else:
                following = events[index + 1]
                mirrored = (
                    following.kind == "Contact"
                    and following.hand == event.hand
                    and following.finger == event.finger
                    and following.object_id == event.object_id
                    and following.timestamp_s == event.timestamp_s
                )
                if not mirrored:
                    issues.append(
                        GrammarIssue(
                            index,
                            "missing_contact_mirror",
                            "Down/Held must be followed by Contact",
                        )
                    )

        if event.kind != "Cancel" and event.reason is not None:
            issues.append(
                GrammarIssue(index, "reason_on_non_cancel", str(event.reason))
            )
        if event.kind == "Cancel" and event.reason not in {None, "OBJECT_SWITCH"}:
            issues.append(
                GrammarIssue(index, "unknown_cancel_reason", str(event.reason))
            )

    for key, object_id in sorted(active.items()):
        issues.append(
            GrammarIssue(
                len(events),
                "unterminated_contact",
                f"{key[0]}/{key[1]} remains active on object {object_id}",
            )
        )

    return issues


def minimal_failing_prefix(
    expected: Sequence[CanonicalEvent],
    actual: Sequence[CanonicalEvent],
    **compare_options: Any,
) -> dict[str, Any] | None:
    """Return the shortest prefixes that still expose the first mismatch."""

    full = compare_events(expected, actual, **compare_options)
    if not full:
        return None
    maximum = max(len(expected), len(actual))
    for prefix_length in range(1, maximum + 1):
        left = expected[: min(prefix_length, len(expected))]
        right = actual[: min(prefix_length, len(actual))]
        divergences = compare_events(left, right, **compare_options)
        if divergences:
            return {
                "prefix_length": prefix_length,
                "expected": [event.as_dict() for event in left],
                "actual": [event.as_dict() for event in right],
                "divergences": [item.as_dict() for item in divergences],
            }
    raise AssertionError("a failing full comparison must have a failing prefix")


def compare_documents(
    expected: TraceDocument,
    actual: TraceDocument,
    *,
    edge_only: bool = False,
) -> dict[str, Any]:
    options = {
        "compare_timestamp": not edge_only,
        "compare_truth": not edge_only,
    }
    divergences = compare_events(expected.events, actual.events, **options)
    return {
        "schema_version": SCHEMA,
        "gate": "edge" if edge_only else "full",
        "passed": not divergences,
        "expected": {
            "path": expected.path,
            "sha256": expected.sha256,
            "scenario": expected.scenario,
            "source": expected.source,
            "event_count": len(expected.events),
        },
        "actual": {
            "path": actual.path,
            "sha256": actual.sha256,
            "scenario": actual.scenario,
            "source": actual.source,
            "event_count": len(actual.events),
        },
        "divergences": [item.as_dict() for item in divergences],
        "minimal_counterexample": minimal_failing_prefix(
            expected.events, actual.events, **options
        ),
    }


def audit_r19(directory: str | Path) -> dict[str, Any]:
    trace_directory = Path(directory)
    files = sorted(trace_directory.glob("*.contacts.ndjson"))
    if not files:
        raise TraceInputError(f"no *.contacts.ndjson files in {trace_directory}")
    entries: list[dict[str, Any]] = []
    total_events = 0
    total_issues = 0
    for path in files:
        trace = load_trace(path)
        issues = validate_grammar(trace.events)
        total_events += len(trace.events)
        total_issues += len(issues)
        entries.append(
            {
                "path": trace.path,
                "sha256": trace.sha256,
                "scenario": trace.scenario,
                "event_count": len(trace.events),
                "grammar_issue_count": len(issues),
                "grammar_issues": [issue.as_dict() for issue in issues],
            }
        )
    return {
        "schema_version": SCHEMA,
        "gate": "r19_contact_grammar",
        "passed": total_issues == 0,
        "trace_count": len(entries),
        "event_count": total_events,
        "grammar_issue_count": total_issues,
        "traces": entries,
    }


def write_result(result: Mapping[str, Any], output: str | Path | None) -> None:
    encoded = json.dumps(result, ensure_ascii=False, indent=2, sort_keys=True) + "\n"
    if output is None:
        sys.stdout.write(encoded)
        return
    path = Path(output)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(encoded, encoding="utf-8", newline="\n")


def _parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)

    compare = sub.add_parser("compare", help="compare canonical expected/actual traces")
    compare.add_argument("--expected", required=True)
    compare.add_argument("--actual", required=True)
    compare.add_argument("--edge-only", action="store_true")
    compare.add_argument("--output")

    validate = sub.add_parser("validate", help="validate one trace's event grammar")
    validate.add_argument("--trace", required=True)
    validate.add_argument("--output")

    audit = sub.add_parser("audit-r19", help="validate every R19 contact stream")
    audit.add_argument("--trace-dir", required=True)
    audit.add_argument("--output")
    return parser


def main(argv: Iterable[str] | None = None) -> int:
    args = _parser().parse_args(list(argv) if argv is not None else None)
    try:
        if args.command == "compare":
            result = compare_documents(
                load_trace(args.expected), load_trace(args.actual), edge_only=args.edge_only
            )
        elif args.command == "validate":
            trace = load_trace(args.trace)
            issues = validate_grammar(trace.events)
            result = {
                "schema_version": SCHEMA,
                "gate": "contact_grammar",
                "passed": not issues,
                "trace": {
                    "path": trace.path,
                    "sha256": trace.sha256,
                    "scenario": trace.scenario,
                    "event_count": len(trace.events),
                },
                "grammar_issue_count": len(issues),
                "grammar_issues": [issue.as_dict() for issue in issues],
            }
        else:
            result = audit_r19(args.trace_dir)
        write_result(result, args.output)
        return 0 if result["passed"] else 1
    except (OSError, TraceInputError, ValueError) as exc:
        error = {
            "schema_version": SCHEMA,
            "passed": False,
            "input_error": str(exc),
        }
        write_result(error, getattr(args, "output", None))
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
