#!/usr/bin/env python3
"""Prepare opt-in chain-open unit definitions for a scripted C2 scenario."""

import argparse
import re
import sys
from pathlib import Path

OPENER = 'chain-open'
MARKER = 'outerplane-chain-open-normal'
MAX_COST = 2_147_483_647

TEMPLATE = Path(__file__).with_name("outerplane-chain-opener.battle.in")

# Match the C2 S-expression grammar: semicolon starts a line comment; quotation
# marks are ordinary atom characters, not escapes that hide ; or parentheses.
TOKENS = re.compile(r';[^\r\n]*|[()]|[^\s();]+')


def inspect(source):
    """Yield the top-level form name, ID, closing offset, and direct field heads."""
    stack = []
    for token in TOKENS.finditer(source):
        atom = token.group()
        if atom.startswith(';'):
            continue
        if atom == '(':
            stack.append([[], []])
        elif atom == ')':
            if not stack:
                raise ValueError('unexpected closing parenthesis')
            head, fields = stack.pop()
            if len(stack) == 1:
                stack[0][1].append(tuple(head))
            if not stack:
                yield head, token.start(), fields
        elif stack and len(stack[-1][0]) < 2:
            stack[-1][0].append(atom)
        elif not stack:
            raise ValueError('expected a top-level form')
    if stack:
        raise ValueError('unclosed form')


def prepare(sources, openers, cost):
    """Return a combined document without modifying any input strings/files."""
    if type(cost) is not int or not 1 <= cost <= MAX_COST:
        raise ValueError(f'chain cost must be an integer from 1 to {MAX_COST}')
    if not openers or len(set(openers)) != len(openers):
        raise ValueError('specify each selected opener unit ID once')
    remaining = set(openers)
    marker, fields = TEMPLATE.read_text(encoding='utf-8').split(';; @UNIT_FIELDS@\n', 1)
    additions = fields.replace('@MARKER@', MARKER).replace('@COST@', str(cost))
    result = [marker]
    for source in sources:
        positions = []
        for head, close, fields in inspect(source):
            if head == ['status', MARKER]:
                raise ValueError(f'input already declares reserved status {MARKER}')
            if len(head) != 2 or head[0] != 'unit' or head[1] not in openers:
                continue
            unit = head[1]
            if unit not in remaining:
                raise ValueError(f'duplicate opener definition: {unit}')
            if ('skill', OPENER) in fields:
                raise ValueError(f'{unit} already defines {OPENER}')
            if ('skill', 'chain-strike') not in fields:
                raise ValueError(f'{unit} lacks a chain-strike participant skill')
            remaining.remove(unit)
            positions.append(close)
        for position in reversed(positions):
            source = source[:position] + '\n' + additions + source[position:]
        result.append(source)
    if remaining:
        raise ValueError(f'opener definitions not found: {", ".join(sorted(remaining))}')
    return '\n'.join(result)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--opener', metavar='UNIT_ID', required=True, action='append')
    parser.add_argument('--cost', metavar='CP', required=True, type=int,
                        help='explicit scenario cost; no game default is assumed')
    parser.add_argument('documents', nargs='+', metavar='FILE', type=Path)
    args = parser.parse_args(argv)
    try:
        sources = [path.read_bytes().decode('utf-8-sig') for path in args.documents]
        compiled = prepare(sources, args.opener, args.cost)
    except (OSError, ValueError) as exc:
        parser.error(str(exc))
    sys.stdout.buffer.write(compiled.encode('utf-8'))


if __name__ == '__main__':
    main()
