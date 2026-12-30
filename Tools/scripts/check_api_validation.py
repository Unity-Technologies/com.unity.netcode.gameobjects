"""Fails unless the "API Validation" test in an upm-ci vetting report succeeded."""
import argparse
import glob
import json
import os
import sys

API_VALIDATION = "API Validation"
SUCCEEDED = 0


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", required=True)
    parser.add_argument("--results", default="upm-ci~/test-results")
    args = parser.parse_args()

    pattern = os.path.join(args.results, "**", "ValidationSuiteResults", f"{args.package}@*.json")
    reports = glob.glob(pattern, recursive=True)
    if not reports:
        sys.exit(f"No validation report matches {pattern}")

    with open(reports[0], encoding="utf-8-sig") as report:
        tests = json.load(report).get("Tests", [])
    test = next((t for t in tests if t.get("TestName") == API_VALIDATION), None)
    if test is None:
        sys.exit(f'No "{API_VALIDATION}" result in {reports[0]}')

    for line in test.get("TestOutput", []):
        print(line.get("Output", line) if isinstance(line, dict) else line)
    if test.get("TestState") != SUCCEEDED:
        sys.exit(f'"{API_VALIDATION}" did not succeed (TestState {test.get("TestState")})')
    print(f'"{API_VALIDATION}" succeeded')


if __name__ == "__main__":
    main()
