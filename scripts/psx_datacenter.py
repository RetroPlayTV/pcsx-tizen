"""Catálogo PlayStation DataCenter → cache local + consultas (serial ↔ título)."""
from __future__ import annotations

import json
import re
import time
import urllib.error
import urllib.request
from html import unescape
from pathlib import Path
from typing import Any

USER_AGENT = "PcsxRomServer/1.0 (+psx-datacenter mirror cache)"
CACHE_PATH = Path.home() / ".config" / "pcsx-datacenter-cache.json"
CACHE_MAX_AGE_SEC = 30 * 24 * 60 * 60

REGION_LISTS = {
    "NTSC-U": "https://psxdatacenter.com/ulist.html",
    "PAL": "https://psxdatacenter.com/plist.html",
    "NTSC-J": "https://psxdatacenter.com/jlist.html",
}

SERIAL_RE = re.compile(
    r"\b(SLUS|SCUS|SLES|SLPS|SLPM|SCES|SLKA|SLED|SCED|SCPS|PCPX|PBPX)-(\d{5})\b",
    re.I,
)


def _title_key(title: str) -> str:
    t = re.sub(r"\s+", " ", unescape(title).strip()).casefold()
    t = re.sub(r"[^\w\s]", "", t)
    return "".join(t.split())


def _title_keys(title: str) -> set[str]:
    base = _title_key(title)
    keys = {base}
    if any(ch.isdigit() for ch in base):
        keys.add(base.replace("4", "a").replace("0", "o").replace("1", "l").replace("3", "e"))
    return keys


def _clean_title(title: str) -> str:
    t = unescape(title).replace("\xa0", " ")
    t = re.sub(r"\s+", " ", t).strip()
    return t


def decode_psx_html(raw: bytes) -> str:
    """Páginas INFO às vezes vêm UTF-16 LE (BOM fffe)."""
    if raw.startswith(b"\xff\xfe") or raw.startswith(b"\xfe\xff"):
        return raw.decode("utf-16", errors="replace")
    if len(raw) > 4 and raw[1:2] == b"\x00" and raw[3:4] == b"\x00":
        return raw.decode("utf-16-le", errors="replace")
    return raw.decode("latin-1", errors="replace")


def _read_html_bytes(raw: bytes) -> str:
    return decode_psx_html(raw)


def _fetch_html(url: str) -> str:
    req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
    with urllib.request.urlopen(req, timeout=120) as resp:
        raw = resp.read()
    return _read_html_bytes(raw)


def _fetch_html_file(path: Path) -> str:
    raw = path.read_bytes()
    text = _read_html_bytes(raw)
    if "<frameset" in text.lower() and "jlist.html" in text:
        raise ValueError(
            f"{path.name} é só o frameset; salve jlist.html / ulist.html / plist.html (conteúdo da lista)."
        )
    return text


def _parse_list(html: str, region: str) -> list[dict[str, Any]]:
    out: list[dict[str, Any]] = []
    for row in re.findall(r"<tr[^>]*>(.*?)</tr>", html, re.S | re.I):
        cells = re.findall(r"<td[^>]*>(.*?)</td>", row, re.S | re.I)
        if len(cells) < 3:
            continue
        plain = [_clean_title(re.sub(r"<[^>]+>", " ", c)) for c in cells]
        serial_blob = plain[1]
        serials = [f"{a.upper()}-{b}" for a, b in SERIAL_RE.findall(serial_blob)]
        if not serials:
            continue
        title = plain[2]
        if not title or title.upper() == "INFO":
            continue
        langs = plain[3] if len(plain) > 3 else ""
        info_m = re.search(r"""href=['"](games/[^'"]+\.html)['"]""", row, re.I)
        info_url = f"https://psxdatacenter.com/{info_m.group(1)}" if info_m else None
        out.append(
            {
                "serials": serials,
                "title": title,
                "region": region,
                "languages": langs,
                "info_url": info_url,
            }
        )
    return out


def build_cache(
    *,
    force: bool = False,
    local_lists: dict[str, Path] | None = None,
) -> dict[str, Any]:
    entries: list[dict[str, Any]] = []
    local_lists = local_lists or {}
    for region, url in REGION_LISTS.items():
        if region in local_lists and local_lists[region].is_file():
            html = _fetch_html_file(local_lists[region])
        else:
            html = _fetch_html(url)
        entries.extend(_parse_list(html, region))

    by_serial: dict[str, dict[str, Any]] = {}
    by_title: dict[str, list[dict[str, Any]]] = {}

    for entry in entries:
        for serial in entry["serials"]:
            prev = by_serial.get(serial)
            if prev is None or len(entry["title"]) < len(prev.get("title", "")):
                by_serial[serial] = {
                    "serial": serial,
                    "title": entry["title"],
                    "region": entry["region"],
                    "all_serials": entry["serials"],
                    "languages": entry.get("languages", ""),
                    "info_url": entry.get("info_url"),
                    "datacenter_url": entry.get("info_url"),
                }
        tk = _title_key(entry["title"])
        by_title.setdefault(tk, []).append(
            {
                "title": entry["title"],
                "serials": entry["serials"],
                "region": entry["region"],
            }
        )

    payload = {
        "version": 2,
        "source": "https://psxdatacenter.com/",
        "built_at": int(time.time()),
        "regions": list(REGION_LISTS.keys()),
        "entry_count": len(entries),
        "serial_count": len(by_serial),
        "by_serial": by_serial,
        "by_title": by_title,
    }
    CACHE_PATH.parent.mkdir(parents=True, exist_ok=True)
    CACHE_PATH.write_text(json.dumps(payload, indent=2) + "\n", encoding="utf-8")
    return payload


def _cache_fresh(data: dict[str, Any]) -> bool:
    built = int(data.get("built_at", 0))
    return built > 0 and (time.time() - built) < CACHE_MAX_AGE_SEC


def load_cache(*, auto_fetch: bool = True) -> dict[str, Any]:
    data: dict[str, Any] | None = None
    if CACHE_PATH.is_file():
        try:
            data = json.loads(CACHE_PATH.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError):
            data = None
    if data and _cache_fresh(data):
        return data
    if auto_fetch:
        try:
            return build_cache()
        except (urllib.error.URLError, TimeoutError, OSError):
            if data:
                return data
            raise
    if data:
        return data
    raise FileNotFoundError(f"Cache ausente: {CACHE_PATH}")


def refresh_cache() -> dict[str, Any]:
    return build_cache(force=True)


def lookup_by_serial(serial: str, *, cache: dict[str, Any] | None = None) -> dict[str, Any] | None:
    cache = cache or load_cache()
    serial = serial.strip().upper()
    m = re.match(r"^([A-Z]{4})-?(\d{5})$", serial)
    if m:
        serial = f"{m.group(1)}-{m.group(2)}"
    hit = cache.get("by_serial", {}).get(serial)
    return dict(hit) if hit else None


def lookup_serials_by_title(
    title: str,
    *,
    prefer_region: str | None = "NTSC-U",
    cache: dict[str, Any] | None = None,
) -> list[dict[str, Any]]:
    cache = cache or load_cache()
    raw = _clean_title(title)
    keys: set[str] = set()
    for part in (raw,):
        keys |= _title_keys(part)
    if "(" in raw and raw.endswith(")"):
        keys |= _title_keys(raw[: raw.rfind("(")].strip())
    no_paren = re.sub(r"\s*\([^)]*\)", "", raw).strip()
    keys |= _title_keys(no_paren)

    matches: list[dict[str, Any]] = []
    by_title: dict[str, list[dict[str, Any]]] = cache.get("by_title", {})
    for k in keys:
        for hit in by_title.get(k, []):
            if hit not in matches:
                matches.append(hit)

    if not matches:
        qk = _title_key(no_paren)
        if len(qk) >= 5:
            for tk, hits in by_title.items():
                if qk in tk or tk in qk:
                    for hit in hits:
                        if len(hit.get("title", "")) < 80 and hit not in matches:
                            matches.append(hit)

    if prefer_region:
        pref = [h for h in matches if h.get("region") == prefer_region]
        other = [h for h in matches if h.get("region") != prefer_region]
        matches = pref + other

    return matches[:12]


def best_serial_for_title(title: str, cue_text: str = "", *, prefer_region: str = "NTSC-U") -> str | None:
    """Um serial para capa / metadata."""
    blob = f"{title} {cue_text}"
    if "file " in cue_text.casefold():
        for line in cue_text.splitlines():
            if line.strip().upper().startswith("FILE "):
                q1, q2 = line.find('"'), line.rfind('"')
                if q1 >= 0 and q2 > q1:
                    blob += " " + line[q1 + 1 : q2]
    try:
        cache = load_cache(auto_fetch=False)
    except (FileNotFoundError, OSError):
        try:
            cache = load_cache(auto_fetch=True)
        except (urllib.error.URLError, TimeoutError, OSError):
            return None

    for variant in (blob, title, _clean_title(title)):
        hits = lookup_serials_by_title(variant, prefer_region=prefer_region, cache=cache)
        if hits:
            serials = hits[0].get("serials") or []
            if serials:
                return serials[0]
    return None


def search(query: str, *, limit: int = 25, cache: dict[str, Any] | None = None) -> list[dict[str, Any]]:
    cache = cache or load_cache()
    q = _title_key(query)
    if len(q) < 2:
        return []
    out: list[dict[str, Any]] = []
    seen: set[str] = set()
    by_serial = cache.get("by_serial", {})
    for serial, row in by_serial.items():
        if q in _title_key(row.get("title", "")) or q in serial.casefold().replace("-", ""):
            if serial in seen:
                continue
            seen.add(serial)
            out.append(row)
            if len(out) >= limit:
                return out
    for tk, hits in cache.get("by_title", {}).items():
        if q not in tk and not any(q in _title_key(h["title"]) for h in hits):
            continue
        for hit in hits:
            for serial in hit.get("serials", []):
                if serial in seen:
                    continue
                row = by_serial.get(serial)
                if row:
                    seen.add(serial)
                    out.append(row)
                    if len(out) >= limit:
                        return out
    return out


def list_games(*, offset: int = 0, limit: int = 50, cache: dict[str, Any] | None = None) -> dict[str, Any]:
    cache = cache or load_cache()
    rows = sorted(cache.get("by_serial", {}).values(), key=lambda r: (r.get("title") or "").casefold())
    offset = max(0, offset)
    limit = max(1, min(500, limit))
    slice_ = rows[offset : offset + limit]
    return {
        "offset": offset,
        "limit": limit,
        "total": len(rows),
        "games": slice_,
    }


def get_game(
    serial: str,
    *,
    fetch_detail: bool = False,
    cache: dict[str, Any] | None = None,
) -> dict[str, Any] | None:
    base = lookup_by_serial(serial, cache=cache)
    if not base:
        return None
    from psx_datacenter_detail import get_game_detail, load_game_detail

    detail = load_game_detail(base["serial"])
    if detail is None and fetch_detail and base.get("info_url"):
        detail = get_game_detail(base["serial"], info_url=base["info_url"], fetch=True)
    out = dict(base)
    if detail:
        out["detail"] = detail
        out["has_detail"] = True
    else:
        out["has_detail"] = False
    return out


def refresh_all_details(
    *,
    limit: int | None = None,
    workers: int = 4,
    skip_existing: bool = True,
) -> dict[str, int]:
    from concurrent.futures import ThreadPoolExecutor, as_completed

    from psx_datacenter_detail import fetch_game_detail, load_game_detail, save_game_detail

    cache = load_cache(auto_fetch=False)
    jobs: list[tuple[str, str]] = []
    for serial, row in cache.get("by_serial", {}).items():
        url = row.get("info_url")
        if not url:
            continue
        if skip_existing and load_game_detail(serial):
            continue
        jobs.append((serial, url))
    if limit is not None:
        jobs = jobs[: max(0, limit)]

    ok = fail = 0

    def _write_progress() -> None:
        from psx_datacenter_detail import DETAIL_INDEX

        prog = {
            "updated_at": int(time.time()),
            "total_jobs": len(jobs),
            "done": ok + fail,
            "ok": ok,
            "fail": fail,
            "workers": workers,
        }
        try:
            DETAIL_INDEX.parent.mkdir(parents=True, exist_ok=True)
            DETAIL_INDEX.write_text(json.dumps(prog, indent=2) + "\n", encoding="utf-8")
        except OSError:
            pass

    def work(item: tuple[str, str]) -> bool:
        serial, url = item
        try:
            data = fetch_game_detail(url)
            if not data.get("serial"):
                data["serial"] = serial
            save_game_detail(serial, data)
            return True
        except Exception:
            return False

    workers = max(1, min(12, workers))
    _write_progress()
    with ThreadPoolExecutor(max_workers=workers) as pool:
        futures = [pool.submit(work, j) for j in jobs]
        for fut in as_completed(futures):
            if fut.result():
                ok += 1
            else:
                fail += 1
            if (ok + fail) % 25 == 0 or ok + fail == len(jobs):
                _write_progress()
    _write_progress()
    return {"ok": ok, "fail": fail, "total": len(jobs)}


def api_info() -> dict[str, Any]:
    try:
        cache = load_cache(auto_fetch=False)
        stale = not _cache_fresh(cache)
    except (FileNotFoundError, OSError):
        cache = {}
        stale = True
    from psx_datacenter_detail import detail_stats

    return {
        "cache_path": str(CACHE_PATH),
        "built_at": cache.get("built_at"),
        "stale": stale,
        "serial_count": cache.get("serial_count", 0),
        "regions": cache.get("regions", list(REGION_LISTS.keys())),
        "source_pages": REGION_LISTS,
        "detail_games": detail_stats().get("stored", 0),
        "api": {
            "list": "GET /api/psx/games?offset=&limit=",
            "game": "GET /api/psx/game?serial=&fetch=1",
            "search": "GET /api/psx/search?q=",
            "serial_lookup": "GET /api/psx/serial?title=",
            "title_lookup": "GET /api/psx/title?serial=",
            "refresh_list": "POST /api/psx/refresh",
            "refresh_details": 'POST /api/psx/refresh {"details":true,"limit":100}',
        },
    }