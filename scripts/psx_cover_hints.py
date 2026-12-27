"""Serial inferido quando o .bin falta ou o boot não é legível (cues BR flat)."""
from __future__ import annotations

import re
import sys
from pathlib import Path
from typing import Callable

_SCRIPTS = Path(__file__).resolve().parent
if str(_SCRIPTS) not in sys.path:
    sys.path.insert(0, str(_SCRIPTS))

# Título / FILE do .cue / stem → serial USA/EU mais comum (só capa).
TITLE_SERIAL_HINTS: list[tuple[Callable[[str], bool], str]] = [
    (lambda t: "di4blo" in t or "diablo" in t, "SLUS-00619"),
]


def _norm_blob(*parts: str) -> str:
    return " ".join(p for p in parts if p).casefold()


def infer_serial_hint(title: str = "", cue_text: str = "", cue_rel: str = "") -> str | None:
    blob = _norm_blob(title, cue_text, cue_rel)
    if "file " in cue_text.casefold():
        for line in cue_text.splitlines():
            if not line.strip().upper().startswith("FILE "):
                continue
            q1, q2 = line.find('"'), line.rfind('"')
            if q1 >= 0 and q2 > q1:
                blob += " " + line[q1 + 1 : q2].casefold()
    for pred, serial in TITLE_SERIAL_HINTS:
        if pred(blob):
            return serial
    try:
        from psx_datacenter import best_serial_for_title

        return best_serial_for_title(title, cue_text)
    except Exception:
        return None