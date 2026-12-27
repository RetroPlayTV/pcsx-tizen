"""Páginas INFO do PlayStation DataCenter → JSON por serial."""
from __future__ import annotations

import json
import re
import urllib.error
import urllib.request
from html import unescape
from pathlib import Path
from typing import Any

BASE = "https://psxdatacenter.com/"
USER_AGENT = "PcsxRomServer/1.0 (+psx-datacenter detail)"
GAMES_DIR = Path.home() / ".config" / "pcsx-datacenter" / "games"
DETAIL_INDEX = Path.home() / ".config" / "pcsx-datacenter" / "detail-progress.json"

LABEL_ALIASES: dict[str, str] = {
    "official title": "official_title",
    "common title": "common_title",
    "serial number(s)": "serial_numbers",
    "region": "region",
    "genre / style": "genre",
    "developer": "developer",
    "publisher": "publisher",
    "date released": "release_date",
    "number of tracks": "track_count",
    "number of players": "players",
    "memory blocks": "memory_blocks",
    "analog support": "analog_support",
    "multitap support": "multitap",
    "link cable support": "link_cable",
    "approx. image size": "image_size_mb",
    "serial number in disc": "serial_on_disc",
    "disc number & printed serial number": "disc_printed_serial",
    "media disc id": "media_disc_id",
}


def _cell_text(html: str) -> str:
    t = unescape(re.sub(r"<[^>]+>", " ", html)).replace("\xa0", " ")
    return re.sub(r"\s+", " ", t).strip()


def _abs_url(rel: str) -> str:
    rel = rel.strip()
    if rel.startswith("http"):
        return rel
    while rel.startswith("../"):
        rel = rel[3:]
    if rel.startswith("/"):
        return BASE.rstrip("/") + rel
    return BASE + rel.lstrip("/")


def _normalize_label(raw: str) -> str:
    lab = raw.lower().strip(":").strip()
    lab = re.sub(r"\s+", " ", lab)
    lab = lab.replace("&", "and")
    return lab


def _label_alias_key(label: str) -> str:
    base = re.sub(r"\s*\([^)]*\)\s*", "", label).strip()
    return base or label


def _field_key(label: str) -> str:
    return LABEL_ALIASES.get(_label_alias_key(label), re.sub(r"[^a-z0-9]+", "_", label).strip("_"))


_SERIAL_RE = re.compile(
    r"\b(SLUS|SCUS|SLES|SLPS|SLPM|SCES|SLKA|SLED|SCED|SCPS)-\d{5}\b",
    re.I,
)


def serial_from_fields(fields: dict[str, str]) -> str | None:
    raw = fields.get("serial_numbers") or fields.get("serial_on_disc") or ""
    raw = raw.split()[0] if raw else ""
    m = _SERIAL_RE.search(raw)
    return m.group(0).upper() if m else None


def parse_game_html(html: str, *, page_url: str = "") -> dict[str, Any]:
    fields: dict[str, str] = {}
    for tr in re.findall(r"<tr[^>]*>(.*?)</tr>", html, re.S | re.I):
        tds = re.findall(r"<td[^>]*>(.*?)</td>", tr, re.S | re.I)
        if len(tds) >= 3 and not _cell_text(tds[0]):
            label = _normalize_label(_cell_text(tds[1]))
            value = _cell_text(tds[2])
        elif len(tds) >= 2:
            label = _normalize_label(_cell_text(tds[0]))
            value = _cell_text(tds[1])
        else:
            continue
        if not label or len(label) > 64:
            continue
        if not value or value.upper() == label.upper():
            continue
        key = _field_key(label)
        if key and key not in fields:
            fields[key] = value

    for tr in re.findall(r"<tr[^>]*>(.*?)</tr>", html, re.S | re.I):
        tds = re.findall(r"<td[^>]*class=[\"']bluecell[\"'][^>]*>(.*?)</td>", tr, re.S | re.I)
        if not tds:
            continue
        label = _normalize_label(_cell_text(tds[0]))
        if len(tds) < 2:
            continue
        value = _cell_text(tds[1])
        key = _field_key(label)
        if key and value and key not in fields:
            fields[key] = value

    cover_url = None
    for src in re.findall(r'src=["\']([^"\']+)["\']', html, re.I):
        low = src.replace("\\", "/").lower()
        if "/images/covers/" in low:
            cover_url = _abs_url(src)
            break

    if not serial_from_fields(fields):
        sm = re.search(r"\b(SLUS|SCUS|SLES|SLPS|SLPM|SCES|SLKA|SLED|SCED|SCPS)-\d{5}\b", html, re.I)
        if sm:
            fields.setdefault("serial_numbers", sm.group(0).upper())

    screenshots: list[str] = []
    for src in re.findall(r'src=["\']([^"\']+)["\']', html, re.I):
        if "/images/screens/" in src.replace("\\", "/").lower():
            url = _abs_url(src)
            if url not in screenshots:
                screenshots.append(url)

    ratings: list[str] = []
    for src in re.findall(r'src=["\']([^"\']+/rating/[^"\']+)["\']', html, re.I):
        ratings.append(_abs_url(src))

    flags: list[str] = []
    for src in re.findall(r'src=["\']([^"\']+/flags/[^"\']+)["\']', html, re.I):
        flags.append(_abs_url(src))

    desc_m = re.search(
        r"headers/gamedes\.jpg.*?</table>\s*</td>\s*</tr>\s*<tr>.*?<td[^>]*>(.*?)</td>",
        html,
        re.S | re.I,
    )
    description = _cell_text(desc_m.group(1)) if desc_m else ""

    feat_m = re.search(
        r"headers/gamefeat\.jpg.*?</table>\s*</td>\s*</tr>\s*<tr>.*?<td[^>]*>(.*?)</td>",
        html,
        re.S | re.I,
    )
    features = _cell_text(feat_m.group(1)) if feat_m else ""

    serial = serial_from_fields(fields) or ""

    return {
        "serial": serial,
        "page_url": page_url,
        **fields,
        "description": description,
        "features": features,
        "cover_url": cover_url,
        "screenshots": screenshots[:24],
        "rating_images": ratings,
        "language_flags": flags,
    }


def fetch_game_detail(info_url: str) -> dict[str, Any]:
    from psx_datacenter import _read_html_bytes

    req = urllib.request.Request(info_url, headers={"User-Agent": USER_AGENT})
    with urllib.request.urlopen(req, timeout=60) as resp:
        html = _read_html_bytes(resp.read())
    return parse_game_html(html, page_url=info_url)


def game_detail_path(serial: str) -> Path:
    safe = serial.upper().replace("/", "_")
    return GAMES_DIR / f"{safe}.json"


def load_game_detail(serial: str) -> dict[str, Any] | None:
    path = game_detail_path(serial)
    if not path.is_file():
        return None
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError):
        return None


def save_game_detail(serial: str, data: dict[str, Any]) -> Path:
    GAMES_DIR.mkdir(parents=True, exist_ok=True)
    path = game_detail_path(serial)
    path.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    return path


def get_game_detail(
    serial: str,
    *,
    info_url: str | None = None,
    fetch: bool = False,
) -> dict[str, Any] | None:
    serial = serial.strip().upper()
    cached = load_game_detail(serial)
    if cached and not fetch:
        return cached
    if not info_url and cached and cached.get("page_url"):
        info_url = cached["page_url"]
    if not info_url:
        return cached
    try:
        data = fetch_game_detail(info_url)
        if not data.get("serial"):
            data["serial"] = serial
        save_game_detail(serial, data)
        return data
    except (urllib.error.URLError, TimeoutError, OSError):
        return cached


def detail_stats() -> dict[str, int]:
    if not GAMES_DIR.is_dir():
        return {"stored": 0}
    n = sum(1 for p in GAMES_DIR.glob("*.json") if p.is_file())
    return {"stored": n}