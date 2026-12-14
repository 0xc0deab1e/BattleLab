"""Check committed research inputs, not the scientific validity of measurements."""
import csv
import json
from pathlib import Path


def unique_keys(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise ValueError("Duplicate JSON key")
    return result


def reject_constant(value):
    raise ValueError(f"Non-JSON numeric constant: {value}")


def verify_result(path):
    with path.open(encoding="utf-8", newline="") as stream:
        if path.suffix == ".json":
            record = json.load(stream, object_pairs_hook=unique_keys, parse_constant=reject_constant)
            if not isinstance(record, (dict, list)) or not record:
                raise ValueError("Expected a nonempty object or array")
        elif path.suffix == ".csv":
            header, *rows = csv.reader(stream, strict=True)
            if not header or any(not field for field in header) or len(set(header)) != len(header):
                raise ValueError("Missing or duplicate CSV column")
            if not rows or any(len(row) != len(header) for row in rows):
                raise ValueError("Missing or ragged CSV rows")
        else:
            raise ValueError("Unsupported result format")


def main():
    root = Path(__file__).resolve().parents[2] / "benchmarks"
    for path in sorted((root / "results").iterdir()):
        if path.suffix in (".json", ".csv"):
            try:
                verify_result(path)
            except ValueError as error:
                raise SystemExit(f"{path.name}: {error}") from error
    print("Research result JSON/CSV structure verified; measurements were not reproduced.")


if __name__ == "__main__":
    main()
