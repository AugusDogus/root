#!/usr/bin/env python3
"""Compare the private host's choices with Root's own selection controls."""
from collections import Counter
import json
import os
from pathlib import Path
import subprocess
import sys

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PROJECT / 'launcher'))
from test_budget import require_test_budget


def main():
    require_test_budget()
    directory = Path(os.environ['ROOT_TEST_RUN_DIR']) / 'selection'
    directory.mkdir(mode=0o700)
    process = subprocess.run(['bash', 'scripts/run-lab.sh', 'selection-tests', '6'], cwd=PROJECT)
    report = json.loads((directory / 'test-results.json').read_text())
    assert report['status'] == 'passed' and not report['failures'], report
    process.check_returncode()
    results = json.loads((directory / 'native-results.json').read_text())
    kinds = Counter(row.get('kind') or row.get('mode') or 'custom' for row in results)
    required = {'entities': 440, 'groups': 144, 'numeric': 42, 'native-action-response': 8, 'custom': 3, 'button-availability': 3,
                'AsMuchAsPossibleButNoMoreThan': 16, 'AsLittleAsPossibleButNoLessThan': 16, 'movement-cancel': 1}
    assert not Counter(required) - kinds, ('Missing native cases', Counter(required) - kinds)
    print(f'PASS: {len(results)} native selection cases, {dict(kinds)}')


if __name__ == '__main__':
    main()
