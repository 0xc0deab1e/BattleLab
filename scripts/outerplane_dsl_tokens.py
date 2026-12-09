"""Shared lexical spans for the OUTERPLANE Python inspection/editing tools.

This keeps the historical quoted-span convention. It is not the F# parser.
"""
import re

TOKEN = re.compile(r';[^\n]*|"(?:[^"\\]|\\.)*"|[()]|[^\s();"]+')


def tokens(source):
    """Yield exact non-comment token spans; never skip an unmatched character."""
    cursor = 0
    for match in TOKEN.finditer(source):
        if source[cursor:match.start()].strip():
            raise ValueError(f"Untokenized input at offset {cursor}")
        cursor = match.end()
        if not match[0].startswith(";"):
            yield match
    if source[cursor:].strip():
        raise ValueError(f"Untokenized input at offset {cursor}")
