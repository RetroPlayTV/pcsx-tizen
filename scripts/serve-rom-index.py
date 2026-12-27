#!/usr/bin/env python3
"""HTTP estático + index.json + página de config (pasta de ROMs) para PCSX TV."""
from __future__ import annotations

import argparse
import json
import os
import re
import sys
import threading
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any

_SCRIPTS = Path(__file__).resolve().parent
if str(_SCRIPTS) not in sys.path:
    sys.path.insert(0, str(_SCRIPTS))
from psx_cover_hints import infer_serial_hint
from psx_datacenter import (
    api_info,
    get_game,
    list_games,
    lookup_by_serial,
    lookup_serials_by_title,
    refresh_all_details,
    refresh_cache,
    search,
)

try:
    from psx_datacenter_detail import load_game_detail
except ImportError:
    load_game_detail = None  # type: ignore


def attach_psx_catalog(entry: dict[str, Any]) -> None:
    serial = (entry.get("serial") or "").strip().upper()
    if not serial:
        return
    row = lookup_by_serial(serial)
    if row:
        entry["psx_catalog"] = {
            "serial": serial,
            "title": row.get("title"),
            "region": row.get("region"),
            "datacenter_url": row.get("info_url"),
        }
    if load_game_detail is None:
        return
    detail = load_game_detail(serial)
    if not detail:
        return
    slim_keys = (
        "official_title",
        "common_title",
        "publisher",
        "developer",
        "release_date",
        "genre",
        "region",
        "players",
        "number_of_memory_card_blocks",
        "track_count",
        "image_size_mb",
        "cover_url",
        "description",
        "features",
    )
    slim: dict[str, Any] = {k: detail[k] for k in slim_keys if detail.get(k)}
    shots = detail.get("screenshots")
    if isinstance(shots, list):
        slim["screenshots"] = [u for u in shots if u][:3]
    for long_key, cap in (("description", 900), ("features", 480)):
        if long_key in slim and isinstance(slim[long_key], str) and len(slim[long_key]) > cap:
            slim[long_key] = slim[long_key][: cap - 1].rstrip() + "…"
    if slim:
        entry.setdefault("psx_catalog", {})["detail"] = slim
from rom_cover_server import (CACHE_DIR, attach_cover_metadata, game_id, publish_cover_urls_to_media_base, read_manifest)

PCSX_MEDIA_BASE = os.environ.get("PCSX_MEDIA_BASE", "").strip()

DEFAULT_CONFIG = Path.home() / ".config" / "pcsx-rom-serve.json"
SERIAL_CACHE_PATH = Path.home() / ".config" / "pcsx-rom-serials.json"
SERIAL_RE = re.compile(
    r"^(SLUS|SCUS|SLES|SLPS|SLPM|SCES|SLKA|SLED|SCED|SCPS|PCPX|PBPX)(\d{5})$",
    re.I,
)
BOOT_NEEDLE = b"BOOT = CDROM"


def config_path() -> Path:
    return Path(os.environ.get("PCSX_SERVE_CONFIG", DEFAULT_CONFIG))


def load_persisted_root() -> Path | None:
    p = config_path()
    if not p.is_file():
        return None
    try:
        data = json.loads(p.read_text(encoding="utf-8"))
        raw = data.get("root", "")
        if raw:
            root = Path(raw).expanduser().resolve()
            if root.is_dir():
                return root
    except (OSError, json.JSONDecodeError):
        pass
    return None


def save_root(root: Path) -> None:
    p = config_path()
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(json.dumps({"root": str(root)}, indent=2) + "\n", encoding="utf-8")


def find_cover(root: Path, rom: Path, shared: dict[Path, str | None] | None = None) -> str | None:
    d = rom.parent
    stem = rom.stem
    for name in (f"{stem}.png", f"{stem}.jpg"):
        p = d / name
        if p.is_file():
            return p.relative_to(root).as_posix()
    # Only the fallback artwork is shared by all games in this directory.
    if shared is None:
        return _directory_cover(root, d)
    if d not in shared:
        shared[d] = _directory_cover(root, d)
    return shared[d]


def _directory_cover(root: Path, d: Path) -> str | None:
    for name in (
        "front.png",
        "front.jpg",
        "cover.png",
        "cover.jpg",
    ):
        p = d / name
        if p.is_file():
            return p.relative_to(root).as_posix()
    patterns = (
        "*-front.jpg",
        "*-front.jpeg",
        "*-front.png",
        "*-front.webp",
        "*front*.jpg",
        "*front*.jpeg",
        "*front*.png",
        "*[Ff]ront*",
    )
    for pat in patterns:
        for p in sorted(d.glob(pat)):
            if p.suffix.lower() in {".jpg", ".jpeg", ".png", ".webp"} and "back" not in p.name.lower() and p.is_file():
                return p.relative_to(root).as_posix()
    return None


def _title_key(stem: str) -> str:
    """Uma entrada por jogo: pastas '(1)' / '(2)' repetem o mesmo stem do .cue."""
    s = re.sub(r"\s+", " ", stem.strip()).casefold()
    s = re.sub(r"\s+\(\d+\)$", "", s)
    return s


def _ext_rank(path: Path) -> int:
    ext = path.suffix.lower()
    return {".cue": 0, ".chd": 1, ".img": 2}.get(ext, 9)


def _load_serial_cache() -> dict[str, Any]:
    if not SERIAL_CACHE_PATH.is_file():
        return {}
    try:
        return json.loads(SERIAL_CACHE_PATH.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError):
        return {}


def _save_serial_cache(data: dict[str, Any]) -> None:
    SERIAL_CACHE_PATH.parent.mkdir(parents=True, exist_ok=True)
    SERIAL_CACHE_PATH.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")


def _first_data_bin(cue_text: str) -> str | None:
    current: str | None = None
    for raw in cue_text.splitlines():
        line = raw.strip()
        if line.upper().startswith("FILE "):
            q1, q2 = line.find('"'), line.rfind('"')
            if q1 >= 0 and q2 > q1:
                current = line[q1 + 1 : q2]
            continue
        if not current or not line.upper().startswith("TRACK "):
            continue
        if " AUDIO" in line.upper():
            continue
        if any(x in line.upper() for x in ("MODE1", "MODE2", "CDG", " CDROM")):
            return current
    for raw in cue_text.splitlines():
        line = raw.strip()
        if line.upper().startswith("FILE "):
            q1, q2 = line.find('"'), line.rfind('"')
            if q1 >= 0 and q2 > q1:
                return line[q1 + 1 : q2]
    return None


def _serial_from_pattern(blob: bytes) -> str | None:
    text = blob[:4 * 1024 * 1024].decode("ascii", errors="ignore")
    m = re.search(
        r"\b(SLUS|SCUS|SLES|SLPS|SLPM|SCES|SLKA|SLED|SCED|SCPS)[-_](\d{3})[.\-_](\d{2})\b",
        text,
        re.I,
    )
    if not m:
        return None
    core = (m.group(1) + m.group(2) + m.group(3)).upper()
    if len(core) != 9:
        return None
    return f"{core[:4]}-{core[4:]}"


def _serial_from_boot(blob: bytes) -> str | None:
    upper = blob.upper()
    idx = upper.find(BOOT_NEEDLE)
    if idx < 0:
        return None
    line = blob[idx : idx + 220].decode("ascii", errors="ignore")
    colon = line.upper().find(":")
    if colon < 0:
        return None
    tail = line[colon + 1 :].lstrip("\\/")
    boot = ""
    for ch in tail:
        if ch in ";\r\n\t ":
            break
        if ch.isalnum():
            boot += ch.upper()
    if len(boot) < 9:
        return None
    core = boot[:9]
    m = SERIAL_RE.match(core)
    if m:
        return f"{m.group(1).upper()}-{m.group(2)}"
    return None


def _serial_from_name(text: str) -> str | None:
    m = re.search(
        r"\[((?:SLUS|SCUS|SLES|SLPS|SLPM|SCES|SLKA|SLED|SCED|SCPS)[-_]?\d{3}[.\-_]?\d{2})\]",
        text,
        re.I,
    )
    if not m:
        return None
    raw = m.group(1).upper().replace("_", "-").replace(".", "")
    m2 = re.match(r"^([A-Z]{4})-?(\d{5})$", raw)
    if not m2:
        return None
    return f"{m2.group(1)}-{m2.group(2)}"


def _locate_data_bin(root: Path, cue: Path, cue_text: str) -> Path | None:
    """Acha o .bin do FILE do .cue; nunca um .bin aleatório na raiz flat."""
    bin_name = _first_data_bin(cue_text)
    if bin_name:
        p = (cue.parent / bin_name).resolve()
        if p.is_file():
            return p
        hits = sorted(root.rglob(bin_name), key=lambda x: (len(x.parts), x.name.lower()))
        for hit in hits:
            if hit.is_file():
                return hit.resolve()
    for ext in (".bin", ".BIN", ".img", ".IMG"):
        alt = cue.with_suffix(ext)
        if alt.is_file():
            return alt.resolve()
    if cue.parent != root.resolve():
        bins = sorted(cue.parent.glob("*.bin"), key=lambda x: (-x.stat().st_size, x.name.lower()))
        imgs = sorted(cue.parent.glob("*.img"), key=lambda x: (-x.stat().st_size, x.name.lower()))
        for group in (bins, imgs):
            if not group:
                continue
            for cand in group:
                if "track" not in cand.name.lower():
                    return cand.resolve()
            return group[0].resolve()
    return None


def _resolve_data_bin(root: Path, cue: Path, cue_text: str) -> str | None:
    found = _locate_data_bin(root, cue, cue_text)
    if not found:
        return None
    try:
        return found.relative_to(root).as_posix()
    except ValueError:
        return None


def _detect_serial(root: Path, cue_rel: str, cache: dict[str, Any]) -> str | None:
    cue = (root / cue_rel).resolve()
    if not cue.is_file():
        return None
    try:
        cue_mt = cue.stat().st_mtime
        hit = cache.get(cue_rel)
        if isinstance(hit, dict) and hit.get("mtime") == cue_mt:
            return hit.get("serial")
        if cue.suffix.lower() != ".cue":
            return None
        cue_text = cue.read_text(encoding="utf-8", errors="ignore")
        bin_path = _locate_data_bin(root, cue, cue_text)
        if not bin_path or not bin_path.is_file():
            serial = (
                _serial_from_name(cue_rel)
                or infer_serial_hint(cue.stem, cue_text, cue_rel)
            )
            cache[cue_rel] = {"mtime": cue_mt, "serial": serial}
            return serial
        with bin_path.open("rb") as fh:
            blob = fh.read(4 * 1024 * 1024)
        serial = _serial_from_boot(blob)
        if not serial:
            serial = _serial_from_pattern(blob)
        if not serial:
            serial = _serial_from_name(cue_rel)
        if not serial:
            serial = infer_serial_hint(cue.stem, cue_text, cue_rel)
        cache[cue_rel] = {"mtime": cue_mt, "serial": serial}
        return serial
    except OSError:
        return None


def cover_page(root: Path, ids: list[str]) -> dict:
    if not 1 <= len(ids) <= 64 or any(not re.fullmatch(r"ps1-[a-z0-9-]{1,96}", gid) for gid in ids):
        raise ValueError("IDs de capas inválidos")
    games = []
    for gid in dict.fromkeys(ids):
        manifest = read_manifest(root / CACHE_DIR / gid / "manifest.json") or {}
        entry = {"id": gid, "cover_status": manifest.get("status", "pending"),
                 "cover_revision": manifest.get("revision", 0)}
        if entry["cover_status"] == "available":
            covers = manifest.get("covers", {})
            if covers and all((root / rel).is_file() for rel in covers.values()):
                entry["covers"] = covers
                if PCSX_MEDIA_BASE:
                    publish_cover_urls_to_media_base(entry, PCSX_MEDIA_BASE)
            else:
                entry["cover_status"] = "pending"
        games.append(entry)
    return {"games": games}


def build_index(root: Path, *, compact: bool = False) -> dict:
    shared_covers: dict[Path, str | None] = {}
    seen_path: set[str] = set()
    best: dict[str, tuple[int, int, str, dict[str, Any]]] = {}
    serial_cache = _load_serial_cache()
    cache_dirty = False

    def consider(rom: Path) -> None:
        rel = rom.relative_to(root).as_posix()
        path_key = rel.lower()
        if path_key in seen_path:
            return
        seen_path.add(path_key)
        title = rom.stem
        tkey = _title_key(title)
        entry: dict[str, Any] = {"title": title, "cue": rel}
        cover = find_cover(root, rom, shared_covers)
        if cover:
            entry["cover"] = cover
        if rel.lower().endswith(".cue"):
            nonlocal cache_dirty
            cue_path = (root / rel).resolve()
            try:
                cue_text = cue_path.read_text(encoding="utf-8", errors="ignore")
                data_bin = _resolve_data_bin(root, cue_path, cue_text)
                if data_bin:
                    entry["bin"] = data_bin
                else:
                    entry["missing_bin"] = True
            except OSError:
                pass
            serial = _detect_serial(root, rel, serial_cache)
            if serial:
                entry["serial"] = serial
            cache_dirty = True
        attach_psx_catalog(entry)
        if compact and not cover:
            entry["id"] = game_id(entry)
        else:
            attach_cover_metadata(root, entry)
            if PCSX_MEDIA_BASE:
                publish_cover_urls_to_media_base(entry, PCSX_MEDIA_BASE)
        depth = rel.count("/")
        rank = _ext_rank(rom)
        prev = best.get(tkey)
        if prev is None or (rank, depth, len(rel)) < (prev[0], prev[1], len(prev[2])):
            best[tkey] = (rank, depth, rel, entry)

    for directory, dirs, files in os.walk(root):
        dirs[:] = sorted(d for d in dirs if d != CACHE_DIR)
        for name in sorted(files):
            if name.lower().endswith((".cue", ".img", ".chd")):
                consider(Path(directory) / name)

    games = [item[3] for item in sorted(best.values(), key=lambda x: x[3]["title"].lower())]
    if cache_dirty:
        _save_serial_cache(serial_cache)
    return {"version": 1, "games": games}


class ServeState:
    def __init__(self, root: Path) -> None:
        self._lock = threading.Lock()
        self._root = root

    def get_root(self) -> Path:
        with self._lock:
            return self._root

    def set_root(self, root: Path) -> None:
        root = root.resolve()
        if not root.is_dir():
            raise ValueError(f"não é pasta: {root}")
        with self._lock:
            self._root = root
        save_root(root)

    def status(self) -> dict[str, Any]:
        root = self.get_root()
        index = build_index(root, compact=True)
        return {
            "version": 1,
            "service": "pcsx-rom-serve",
            "cover_media_base": PCSX_MEDIA_BASE or None,
            "psx_api_remote": PCSX_MEDIA_BASE or None,
            "root": str(root),
            "games": len(index["games"]),
            "config": str(config_path()),
        }


ADMIN_HTML = """<!DOCTYPE html>
<html lang="pt"><head>
<meta charset="utf-8"/><meta name="viewport" content="width=device-width, initial-scale=1"/>
<title>PCSX ROM Server</title>
<style>
  body{font-family:system-ui,sans-serif;max-width:42rem;margin:2rem auto;padding:0 1rem;
    background:#0f1419;color:#e8eaed}
  h1{font-size:1.35rem}
  code,pre{background:#1a2332;padding:.2rem .45rem;border-radius:4px}
  input[type=text]{width:100%;padding:.55rem;font-size:1rem;box-sizing:border-box}
  button{margin-top:.6rem;padding:.5rem 1rem;font-size:1rem;cursor:pointer}
  .card{background:#1a2332;border-radius:8px;padding:1rem 1.2rem;margin:1rem 0}
  .ok{color:#7dffb3}.err{color:#ff8a8a}
  a{color:#7db3ff}
</style></head>
<body>
<h1>PCSX ROM Server</h1>
<p>Pasta servida via HTTP para a Samsung TV (não é FTP/SMB). Na TV: <strong>REDE</strong> → IP deste PC + porta.</p>
<div class="card">
  <p><strong>Pasta actual:</strong> <code id="root">…</code></p>
  <p><strong>Jogos no índice:</strong> <span id="games">…</span></p>
  <p><strong>API:</strong> <a href="/index.json">/index.json</a> · <a href="/api/status">/api/status</a></p>
</div>
<div class="card">
  <label for="path">Nova pasta (caminho absoluto no PC)</label>
  <input id="path" type="text" placeholder="/home/user/Downloads/ps1/_serve"/>
  <button type="button" id="save">Guardar pasta</button>
  <p id="msg"></p>
</div>
<script>
async function refresh(){
  const r=await fetch('/api/status');const j=await r.json();
  document.getElementById('root').textContent=j.root||'?';
  document.getElementById('games').textContent=j.games??'?';
  document.getElementById('path').value=j.root||'';
}
document.getElementById('save').onclick=async()=>{
  const path=document.getElementById('path').value.trim();
  const msg=document.getElementById('msg');
  msg.className='';msg.textContent='A guardar…';
  try{
    const r=await fetch('/api/config',{method:'POST',headers:{'Content-Type':'application/json'},
      body:JSON.stringify({root:path})});
    const j=await r.json();
    if(!r.ok)throw new Error(j.error||r.statusText);
    msg.className='ok';msg.textContent='Guardado. '+j.games+' jogos.';
    refresh();
  }catch(e){msg.className='err';msg.textContent=e.message||String(e);}
};
refresh();
</script>
</body></html>
"""


def make_handler(state: ServeState):
    class Handler(SimpleHTTPRequestHandler):
        _CLIENT_GONE = (BrokenPipeError, ConnectionResetError, ConnectionAbortedError)

        def handle_one_request(self) -> None:
            try:
                super().handle_one_request()
            except self._CLIENT_GONE:
                # TV/browser fechou o socket antes do fim do corpo (ex.: cancelou ROM grande).
                pass

        def log_message(self, fmt: str, *args) -> None:
            if args and str(args[0]).startswith("GET /api/"):
                return
            super().log_message(fmt, *args)

        def _cors(self) -> None:
            self.send_header("Access-Control-Allow-Origin", "*")

        def end_headers(self) -> None:
            """Range para serial/capas na TV (primeiros MB do .bin sem baixar a ROM inteira)."""
            self.send_header("Accept-Ranges", "bytes")
            super().end_headers()

        def _json(self, code: int, obj: dict) -> None:
            body = json.dumps(obj, indent=2).encode("utf-8")
            self.send_response(code)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Cache-Control", "no-store")
            self._cors()
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def do_OPTIONS(self) -> None:
            self.send_response(204)
            self._cors()
            self.send_header("Access-Control-Allow-Methods", "GET, POST, OPTIONS")
            self.send_header("Access-Control-Allow-Headers", "Content-Type")
            self.end_headers()

        def do_POST(self) -> None:
            path = self.path.split("?", 1)[0]
            if path.rstrip("/") == "/api/psx/refresh":
                length = int(self.headers.get("Content-Length", "0"))
                raw = self.rfile.read(length) if length else b"{}"
                body: dict[str, Any] = {}
                if raw:
                    try:
                        body = json.loads(raw.decode("utf-8"))
                    except json.JSONDecodeError:
                        body = {}
                try:
                    if body.get("details"):
                        lim = body.get("limit")
                        workers = int(body.get("workers", 4))
                        stats = refresh_all_details(
                            limit=int(lim) if lim is not None else None,
                            workers=workers,
                            skip_existing=not body.get("force"),
                        )
                        self._json(200, {"ok": True, **stats})
                    else:
                        data = refresh_cache()
                        self._json(200, {"ok": True, "serial_count": data.get("serial_count")})
                except Exception as e:
                    self._json(500, {"error": str(e)})
                return
            if path.rstrip("/") != "/api/config":
                self.send_error(404)
                return
            length = int(self.headers.get("Content-Length", "0"))
            raw = self.rfile.read(length) if length else b"{}"
            try:
                data = json.loads(raw.decode("utf-8"))
                root_s = (data.get("root") or "").strip()
                if not root_s:
                    self._json(400, {"error": "root vazio"})
                    return
                state.set_root(Path(root_s).expanduser())
                st = state.status()
                self._json(200, st)
            except ValueError as e:
                self._json(400, {"error": str(e)})
            except Exception as e:
                self._json(500, {"error": str(e)})

        def _query(self) -> dict[str, list[str]]:
            raw = self.path.split("?", 1)
            if len(raw) < 2:
                return {}
            from urllib.parse import parse_qs

            return parse_qs(raw[1])

        def _one(self, params: dict[str, list[str]], key: str, default: str = "") -> str:
            vals = params.get(key)
            return (vals[0] if vals else default).strip()

        def do_GET(self) -> None:
            path = self.path.split("?", 1)[0].rstrip("/") or "/"
            params = self._query()
            if path == "/api/psx":
                self._json(200, api_info())
                return
            if path == "/api/psx/search":
                q = self._one(params, "q")
                if len(q) < 2:
                    self._json(400, {"error": "param q (min 2 chars)"})
                    return
                try:
                    lim = min(100, max(1, int(self._one(params, "limit", "25"))))
                except ValueError:
                    lim = 25
                self._json(200, {"query": q, "results": search(q, limit=lim)})
                return
            if path == "/api/psx/serial":
                title = self._one(params, "title") or self._one(params, "q")
                if len(title) < 2:
                    self._json(400, {"error": "param title or q"})
                    return
                region = self._one(params, "region", "NTSC-U") or None
                hits = lookup_serials_by_title(title, prefer_region=region)
                self._json(200, {"title": title, "matches": hits})
                return
            if path == "/api/psx/title":
                serial = self._one(params, "serial")
                if not serial:
                    self._json(400, {"error": "param serial"})
                    return
                hit = lookup_by_serial(serial)
                if not hit:
                    self._json(404, {"error": "serial não encontrado", "serial": serial})
                    return
                self._json(200, hit)
                return
            if path == "/api/psx/games":
                try:
                    offset = max(0, int(self._one(params, "offset", "0")))
                    limit = max(1, min(500, int(self._one(params, "limit", "50"))))
                except ValueError:
                    offset, limit = 0, 50
                self._json(200, list_games(offset=offset, limit=limit))
                return
            if path == "/api/psx/game":
                serial = self._one(params, "serial")
                if not serial:
                    self._json(400, {"error": "param serial"})
                    return
                fetch = self._one(params, "fetch", "") in ("1", "true", "yes")
                game = get_game(serial, fetch_detail=fetch)
                if not game:
                    self._json(404, {"error": "serial não encontrado", "serial": serial})
                    return
                self._json(200, game)
                return
            if path == "/api/status":
                self._json(200, state.status())
                return
            if path in ("/", "/admin"):
                body = ADMIN_HTML.encode("utf-8")
                self.send_response(200)
                self.send_header("Content-Type", "text/html; charset=utf-8")
                self.send_header("Cache-Control", "no-store")
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)
                return
            if path == "/api/covers":
                try:
                    self._json(200, cover_page(state.get_root(), self._one(params, "ids").split(",")))
                except ValueError as exc:
                    self._json(400, {"error": str(exc)})
                return
            if path == "/index.json":
                root = state.get_root()
                compact = self._one(params, "view") == "library"
                index = build_index(root, compact=compact)
                if compact:
                    index["cover_pages"] = True
                if PCSX_MEDIA_BASE:
                    index["cover_media_base"] = PCSX_MEDIA_BASE
                body = json.dumps(index, indent=2).encode("utf-8")
                self.send_response(200)
                self.send_header("Content-Type", "application/json")
                self.send_header("Cache-Control", "no-store")
                self._cors()
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)
                return
            root = state.get_root()
            self.directory = str(root)
            super().do_GET()

    return lambda *a, **kw: Handler(*a, directory=str(state.get_root()), **kw)


def resolve_startup_root(arg: str | None) -> Path:
    if arg:
        root = Path(arg).expanduser().resolve()
    else:
        root = load_persisted_root() or Path.cwd().resolve()
    if not root.is_dir():
        raise SystemExit(f"Pasta inexistente: {root}")
    save_root(root)
    return root


def main() -> None:
    ap = argparse.ArgumentParser(description="Servidor HTTP de ROMs PS1 para PCSX TV")
    ap.add_argument("root", nargs="?", default=None, help="Pasta com ROMs (grava em serve-config)")
    ap.add_argument("--port", type=int, default=9090)
    ap.add_argument("--bind", default="0.0.0.0")
    args = ap.parse_args()
    root = resolve_startup_root(args.root)
    state = ServeState(root)
    st = state.status()
    print(f"Serving {st['root']} on http://{args.bind}:{args.port}/")
    print(f"Config UI: http://127.0.0.1:{args.port}/")
    print(f"Games now: {st['games']} (index.json repostado em cada pedido)")
    print(f"Config file: {config_path()}")

    httpd = ThreadingHTTPServer((args.bind, args.port), make_handler(state))
    httpd.serve_forever()


if __name__ == "__main__":
    main()
