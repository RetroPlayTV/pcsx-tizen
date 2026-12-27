"""Capas no PC: cache permanente, fontes externas, variantes PNG para a TV."""
from __future__ import annotations

import hashlib
import json
import os
import re
import urllib.error
import urllib.parse
import urllib.request
from io import BytesIO
from pathlib import Path
from typing import Any

from psx_cover_hints import infer_serial_hint

try:
    from PIL import Image, ImageDraw
except ImportError:  # pragma: no cover
    Image = None  # type: ignore

CACHE_DIR = ".pcsx-covers"
NEGATIVE_TTL_DAYS = 14
USER_AGENT = "PcsxRomCoverServer/1.0"

THUMB = 128
PREVIEW_W = 400
PREVIEW_H = 520
FRONT_MAX = 512
DISC_D = 440

XLENORE = "https://raw.githubusercontent.com/xlenore/psx-covers/main/covers/default/{serial}.jpg"
MIRROR = "https://raw.githubusercontent.com/sad25kag/psx-covers-mirror/main/covers/default/{serial}.jpg"
AC9892 = "https://raw.githubusercontent.com/AC9892/PSX-Game-Covers/main/ps1/default/{serial}.webp"
LIBRETRO_RAW = (
    "https://raw.githubusercontent.com/libretro-thumbnails/Sony_-_PlayStation/master/Named_Boxarts/{name}.png"
)
OPEN_CABINET_BACK = (
    "https://raw.githubusercontent.com/Utogu9/Sony_-_PlayStation/main/{serial}/cover_back.webp"
)

KNOWN_ALIASES: list[tuple[str, str]] = [
    ("Soul Reaver", "Legacy of Kain - Soul Reaver (USA)"),
    ("Syphon Filter", "Syphon Filter (USA)"),
    ("Peter Pan", "Peter Pan in Disney's Return to Never Land (USA)"),
    ("Sinfonia ao Luar", "Castlevania - Symphony of the Night (USA)"),
    ("Dracula X", "Castlevania - Symphony of the Night (USA)"),
    ("Di4blo", "Diablo (USA)"),
    ("Diablo", "Diablo (USA)"),
    ("Dino Crisis", "Dino Crisis (USA)"),
    ("Toy Story 2", "Disney-Pixar Toy Story 2 - Buzz Lightyear to the Rescue! (USA)"),
    ("Buzz Lightyear", "Buzz Lightyear of Star Command (USA)"),
    ("Driver - You Are the Wheelman", "Driver - You Are the Wheelman (USA)"),
    ("Driver", "Driver - You Are the Wheelman (USA)"),
    ("Hercules", "Disney's Hercules Action Game (USA)"),
    ("Lucky Luke", "Lucky Luke - Western Fever (Europe)"),
    ("Metal Slug X", "Metal Slug X (USA)"),
    ("Mickey's Wild Adventure", "Mickey's Wild Adventure (Europe)"),
    ("Mega Man X6", "Mega Man X6 (USA)"),
    ("Kaze no Notam", "Kaze no Notam - Notam of Wind (Japan)"),
]

OPEN_CABINET_FRONT = (
    "https://raw.githubusercontent.com/Utogu9/Sony_-_PlayStation/main/{serial}/cover_front.webp"
)

SERIAL_IN_TEXT = re.compile(
    r"\b(SLUS|SCUS|SLES|SLPS|SLPM|SCES|SLKA)-(\d{5})\b",
    re.I,
)

LIBRETRO_INDEX = Path.home() / ".config" / "pcsx-libretro-boxarts.json"
LIBRETRO_TREE = (
    "https://api.github.com/repos/libretro-thumbnails/Sony_-_PlayStation/git/trees/master?recursive=1"
)


def game_id(entry: dict[str, Any]) -> str:
    serial = (entry.get("serial") or "").strip().upper()
    if serial:
        stem = re.sub(r"[^A-Z0-9]", "", serial)
        return f"ps1-{stem.lower()}"
    title = entry.get("title") or entry.get("cue") or "game"
    slug = re.sub(r"[^a-z0-9]+", "-", title.lower()).strip("-")[:40]
    h = hashlib.sha256((entry.get("cue") or title).encode()).hexdigest()[:8]
    return f"ps1-{slug}-{h}"


def cache_dir(root: Path, gid: str) -> Path:
    return root / CACHE_DIR / gid


def _http_get(url: str, timeout: float = 20.0) -> bytes | None:
    req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            data = resp.read(12 * 1024 * 1024)
            return data if len(data) >= 256 else None
    except (urllib.error.URLError, TimeoutError, OSError):
        return None


def _load_image(data: bytes) -> Image.Image | None:
    if Image is None or not data or len(data) < 64:
        return None
    try:
        return Image.open(BytesIO(data)).convert("RGBA")
    except OSError:
        return None


def _save_png(img: Image.Image, path: Path) -> bool:
    if Image is None:
        return False
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.with_suffix(path.suffix + ".part")
    try:
        rgb = img.convert("RGBA")
        rgb.save(tmp, format="PNG", optimize=True)
        tmp.replace(path)
        return path.stat().st_size >= 256
    except OSError:
        tmp.unlink(missing_ok=True)
        return False


def _fit_cover(img: Image.Image, w: int, h: int) -> Image.Image:
    return img.copy().resize((w, h), Image.Resampling.LANCZOS)


def _fit_contain(img: Image.Image, max_side: int) -> Image.Image:
    w, h = img.size
    scale = min(max_side / w, max_side / h, 1.0)
    nw, nh = max(8, int(w * scale)), max(8, int(h * scale))
    return img.resize((nw, nh), Image.Resampling.LANCZOS)


def _write_disc(img: Image.Image, out: Path) -> bool:
    if Image is None:
        return False
    side = min(img.width, img.height)
    left = (img.width - side) // 2
    top = (img.height - side) // 2
    square = img.crop((left, top, left + side, top + side))
    label_side = int((DISC_D * 0.5 - 2 - 16) * 2)
    label = square.resize((label_side, label_side), Image.Resampling.LANCZOS)
    disc = Image.new("RGBA", (DISC_D, DISC_D), (20, 28, 40, 255))
    cx, cy = DISC_D / 2, DISC_D / 2
    outer = DISC_D / 2 - 2
    label_r = outer - 16
    ox, oy = int(cx - label_r), int(cy - label_r)
    mask = Image.new("L", (label_side, label_side), 255)
    disc.paste(label, (ox, oy), mask)
    ring = Image.new("RGBA", (DISC_D, DISC_D), (0, 0, 0, 0))
    rd = ImageDraw.Draw(ring)
    rd.ellipse((cx - outer, cy - outer, cx + outer, cy + outer), outline=(168, 184, 200, 255), width=14)
    disc = Image.alpha_composite(disc, ring)
    hole = int(label_r * 0.14)
    hd = ImageDraw.Draw(disc)
    hd.ellipse((cx - hole, cy - hole, cx + hole, cy + hole), fill=(12, 16, 22, 255))
    return _save_png(disc, out)


def write_variants(cache: Path, source: Image.Image) -> dict[str, str]:
    rel: dict[str, str] = {}
    thumb = _fit_cover(source, THUMB, THUMB)
    if _save_png(thumb, cache / "thumb.png"):
        rel["thumb"] = "thumb.png"
    front = _fit_cover(_fit_contain(source, FRONT_MAX), PREVIEW_W, PREVIEW_H)
    if _save_png(front, cache / "front.png"):
        rel["front"] = "front.png"
    if _write_disc(source, cache / "disc.png"):
        rel["disc"] = "disc.png"
    return rel


def _fetch_back_webp(stem: str) -> bytes | None:
    esc = urllib.parse.quote(stem, safe="")
    data = _http_get(OPEN_CABINET_BACK.format(serial=esc), 20.0)
    if data and len(data) >= 12 and data[8:12] == b"WEBP":
        return data
    return None


def _attach_back_tier(cache: Path, rel: dict[str, str], stem: str | None) -> None:
    """Contracapa jewel (só no servidor — a TV usa tier `back` no index)."""
    if not stem or "back" in rel:
        return
    local = cache / "back.webp"
    if local.is_file() and local.stat().st_size >= 256:
        rel["back"] = "back.webp"
        return
    data = _fetch_back_webp(stem)
    if not data:
        return
    try:
        cache.mkdir(parents=True, exist_ok=True)
        local.write_bytes(data)
        rel["back"] = "back.webp"
    except OSError:
        pass


def read_manifest(path: Path) -> dict[str, Any] | None:
    if not path.is_file():
        return None
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError):
        return None


def write_manifest(cache: Path, manifest: dict[str, Any]) -> None:
    cache.mkdir(parents=True, exist_ok=True)
    tmp = cache / f"manifest.{os.getpid()}.tmp"
    tmp.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    tmp.replace(cache / "manifest.json")


def _normalize_serial(serial: str | None) -> str | None:
    if not serial:
        return None
    s = serial.strip().upper()
    m = re.match(r"^(SLUS|SCUS|SLES|SLPS|SLPM|SCES|SLKA)(\d{5})$", s.replace("-", ""), re.I)
    if not m:
        m2 = re.match(r"^(SLUS|SCUS|SLES|SLPS|SLPM|SCES|SLKA)-(\d{5})$", s, re.I)
        if m2:
            return f"{m2.group(1).upper()}-{m2.group(2)}"
        return None
    return f"{m.group(1).upper()}-{m.group(2)}"


def _title_key(title: str) -> str:
    raw = re.sub(r"\s+", " ", title.strip())
    raw = re.sub(r"\s+\(\d+\)$", "", raw)
    return "".join(ch for ch in raw.casefold() if ch.isalnum())


def _clean_title(raw: str) -> str:
    t = re.sub(r"\s*\[NTSC-BR\]\s*", " ", raw, flags=re.I)
    t = re.sub(r"\s*\[NTSC-U\]\s*", " ", t, flags=re.I)
    t = re.sub(r"\s*\(v\d+\.\d+\)", " ", t, flags=re.I)
    t = re.sub(r"\s*\([^)]*romsportugues[^)]*\)", " ", t, flags=re.I)
    t = re.sub(r"\s*\([^)]*Dublado[^)]*\)", " ", t, flags=re.I)
    t = re.sub(r"\s*\([^)]*\bDUB\b[^)]*\)", " ", t, flags=re.I)
    t = re.sub(r"\s*\([^)]*\bBR\b[^)]*\)", " ", t, flags=re.I)
    t = re.sub(r"\s*\(\d+\)$", "", t)
    return " ".join(t.split())


def expand_title_variants(raw: str) -> list[str]:
    if not raw or not raw.strip():
        return []
    out: list[str] = []
    seen: set[str] = set()

    def add(v: str) -> None:
        v = v.strip()
        if len(v) < 2:
            return
        key = v.casefold()
        if key in seen:
            return
        seen.add(key)
        out.append(v)

    add(raw)
    clean = _clean_title(raw)
    if clean.casefold() != raw.casefold():
        add(clean)
    if "(" in clean and clean.endswith(")"):
        i = clean.rfind("(")
        if i > 0:
            stem = clean[:i].strip()
            if len(stem) >= 4:
                add(stem)
    if not re.search(r"\((USA|Europe|Japan)", clean, re.I):
        add(clean + " (USA)")
        add(clean + " (Europe)")
    if "Mega Man" in clean:
        add(clean.replace("Mega Man", "MegaMan"))
    return out


def title_candidates(title: str, cue: str | None = None) -> list[str]:
    seen: set[str] = set()
    out: list[str] = []

    def collect(raw: str) -> None:
        for v in expand_title_variants(raw):
            k = v.casefold()
            if k not in seen:
                seen.add(k)
                out.append(v)

    collect(title)
    if cue:
        collect(Path(cue).stem)
    return out


def _serial_from_text(text: str) -> str | None:
    m = SERIAL_IN_TEXT.search(text or "")
    if not m:
        return None
    return f"{m.group(1).upper()}-{m.group(2)}"


def _libretro_names() -> list[str]:
    if LIBRETRO_INDEX.is_file():
        try:
            data = json.loads(LIBRETRO_INDEX.read_text(encoding="utf-8"))
            if isinstance(data, list) and len(data) > 100:
                return [str(x) for x in data]
        except (OSError, json.JSONDecodeError):
            pass
    raw = _http_get(LIBRETRO_TREE, 25.0)
    if not raw:
        return []
    try:
        tree = json.loads(raw.decode("utf-8"))
        names: list[str] = []
        for node in tree.get("tree", []):
            path = node.get("path") or ""
            if path.startswith("Named_Boxarts/") and path.endswith(".png"):
                names.append(path[len("Named_Boxarts/") : -4])
        if len(names) > 100:
            LIBRETRO_INDEX.parent.mkdir(parents=True, exist_ok=True)
            LIBRETRO_INDEX.write_text(json.dumps(names), encoding="utf-8")
        return names
    except (json.JSONDecodeError, UnicodeDecodeError):
        return []


def _match_libretro_strict(title: str, names: list[str]) -> str | None:
    """Espelha CoverArtDownloader.Match (chave alfanumérica + região)."""
    qk = _title_key(title)
    if len(qk) < 4:
        return None
    best: str | None = None
    best_score = 0
    region_re = re.compile(r"\s*\((USA|Europe|Japan)[^)]*\)$", re.I)
    for name in names:
        nk = _title_key(name)
        score = 0
        if nk == qk:
            score = 10_000
        else:
            stripped = region_re.sub("", name)
            if _title_key(stripped) == qk:
                score = 5_000
        if score <= 0:
            continue
        if "usa" in title.lower() and "(USA)" in name:
            score += 40
        if "japan" in title.lower() and "(Japan)" in name:
            score += 40
        if "europe" in title.lower() and "(Europe)" in name:
            score += 40
        if score > best_score:
            best_score = score
            best = name
    return best


def _match_libretro_soft(title: str, names: list[str]) -> str | None:
    """Último recurso: maior substring alfanumérica contida no índice."""
    qk = _title_key(title)
    if len(qk) < 8:
        return None
    best: str | None = None
    best_len = 0
    for name in names:
        nk = _title_key(name)
        if qk in nk and len(qk) > best_len:
            best_len = len(qk)
            best = name
    return best


def _alias(title: str) -> str | None:
    for needle, lib in KNOWN_ALIASES:
        if needle.lower() in title.lower():
            return lib
    return None


def _libretro_png(name: str) -> bytes | None:
    url = LIBRETRO_RAW.format(name=urllib.parse.quote(name, safe=""))
    data = _http_get(url, 25.0)
    if data and len(data) >= 256 and data[:2] == b"\x89P":
        return data
    return None


def _datacenter_cover_url(stem: str) -> str | None:
    stem = stem.strip().upper()
    if not stem:
        return None
    try:
        from psx_datacenter_detail import load_game_detail

        detail = load_game_detail(stem)
        if detail:
            url = detail.get("cover_url")
            return url if isinstance(url, str) and url.strip() else None
    except Exception:
        return None
    return None


def _fetch_datacenter_cover(stem: str) -> bytes | None:
    url = _datacenter_cover_url(stem)
    if not url:
        return None
    data = _http_get(url, 25.0)
    if not data or len(data) < 256:
        return None
    if data[:2] == b"\xff\xd8" or (len(data) >= 12 and data[8:12] == b"WEBP"):
        return data
    img = _load_image(data)
    if img is None:
        return None
    buf = BytesIO()
    try:
        img.convert("RGB").save(buf, format="JPEG", quality=90)
        out = buf.getvalue()
        return out if len(out) >= 256 else None
    except OSError:
        return None


def _fetch_by_serial(stem: str) -> bytes | None:
    # The primary DataCenter lookup already ran in ensure_covers_network.
    esc = urllib.parse.quote(stem, safe="")
    for tpl in (XLENORE, MIRROR):
        data = _http_get(tpl.format(serial=esc), 20.0)
        if data and data[:2] == b"\xff\xd8":
            return data
    data = _http_get(AC9892.format(serial=esc), 20.0)
    if data and len(data) >= 12 and data[8:12] == b"WEBP":
        return data
    data = _http_get(OPEN_CABINET_FRONT.format(serial=esc), 20.0)
    if data and len(data) >= 12 and data[8:12] == b"WEBP":
        return data
    return None


def _serial_for_entry(title: str, serial: str | None, root: Path | None, cue: str | None) -> str | None:
    stem = _normalize_serial(serial) or _serial_from_text(f"{title} {cue or ''}")
    if stem:
        return stem
    cue_text = ""
    if root and cue and cue.lower().endswith(".cue"):
        cue_path = (root / cue).resolve()
        if cue_path.is_file():
            try:
                cue_text = cue_path.read_text(encoding="utf-8", errors="ignore")
            except OSError:
                pass
    return _normalize_serial(infer_serial_hint(title, cue_text, cue or ""))


def _fetch_external(
    title: str,
    serial: str | None,
    cue: str | None = None,
    root: Path | None = None,
) -> bytes | None:
    stem = _serial_for_entry(title, serial, root, cue)
    if stem:
        data = _fetch_by_serial(stem)
        if data:
            return data

    for candidate in title_candidates(title, cue):
        alias = _alias(candidate)
        if alias:
            data = _libretro_png(alias)
            if data:
                return data

    for candidate in title_candidates(title, cue):
        data = _libretro_png(candidate)
        if data:
            return data

    names = _libretro_names()
    if names:
        for candidate in title_candidates(title, cue):
            match = _match_libretro_strict(candidate, names)
            if match:
                data = _libretro_png(match)
                if data:
                    return data
        for candidate in title_candidates(title, cue):
            match = _match_libretro_soft(candidate, names)
            if match:
                data = _libretro_png(match)
                if data:
                    return data
    return None


def ingest_bytes(root: Path, entry: dict[str, Any], data: bytes, source: str) -> bool:
    gid = game_id(entry)
    cache = cache_dir(root, gid)
    img = _load_image(data)
    if img is None:
        return False
    covers = write_variants(cache, img)
    if "front" not in covers:
        return False
    title = entry.get("title") or ""
    cue = entry.get("cue")
    stem = _serial_for_entry(title, entry.get("serial"), root, cue)
    _attach_back_tier(cache, covers, stem)
    rev = int((read_manifest(cache / "manifest.json") or {}).get("revision", 0)) + 1
    manifest = {
        "id": gid,
        "revision": rev,
        "status": "available",
        "source": source,
        "covers": {k: f"{CACHE_DIR}/{gid}/{v}" for k, v in covers.items()},
    }
    write_manifest(cache, manifest)
    entry["id"] = gid
    entry["cover_revision"] = rev
    entry["cover_status"] = "available"
    entry["covers"] = {k: f"{CACHE_DIR}/{gid}/{v}" for k, v in covers.items()}
    entry["cover"] = entry["covers"]["front"]
    return True


def ingest_local_path(root: Path, entry: dict[str, Any], rel_cover: str) -> bool:
    path = (root / rel_cover).resolve()
    if not path.is_file():
        return False
    return ingest_bytes(root, entry, path.read_bytes(), f"local:{rel_cover}")


def attach_cover_metadata(root: Path, entry: dict[str, Any]) -> None:
    """Síncrono: manifest em cache, ingest local ou status pending/unavailable."""
    gid = game_id(entry)
    entry["id"] = gid
    cache = cache_dir(root, gid)
    manifest = read_manifest(cache / "manifest.json")
    if manifest and manifest.get("status") == "available":
        covers = manifest.get("covers") or {}
        if all((root / v).is_file() for v in covers.values()):
            entry["covers"] = covers
            entry["cover_revision"] = int(manifest.get("revision", 1))
            entry["cover_status"] = "available"
            if "front" in covers:
                entry["cover"] = covers["front"]
            return
    local = entry.get("cover")
    if isinstance(local, str) and local and ingest_local_path(root, entry, local):
        return
    if manifest and manifest.get("status") == "unavailable":
        entry["cover_status"] = "unavailable"
        entry["cover_revision"] = int(manifest.get("revision", 1))
        return
    entry["cover_status"] = "pending"


def publish_cover_urls_to_media_base(entry: dict[str, Any], media_base: str) -> None:
    """Anexa base cloud (API/capas). PCSX_COVER_PUBLISH=cloud reescreve URLs; lan mantém .pcsx-covers relativos à LAN."""
    base = media_base.strip().rstrip("/")
    if not base:
        return
    entry["cover_media_base"] = base
    mode = os.environ.get("PCSX_COVER_PUBLISH", "lan").strip().lower()
    if mode in ("lan", "local", "pc"):
        return
    cover = entry.get("cover")
    if isinstance(cover, str) and cover and "://" not in cover:
        entry["cover"] = f"{base}/{cover.lstrip('/')}"
    covers = entry.get("covers")
    if not isinstance(covers, dict):
        return
    for key, rel in list(covers.items()):
        if isinstance(rel, str) and rel and "://" not in rel:
            covers[key] = f"{base}/{rel.lstrip('/')}"


def ensure_covers_network(root: Path, entry: dict[str, Any], *, force: bool = False, primary=None) -> bool:
    """Baixa fontes externas (PC) e grava variantes."""
    attach_cover_metadata(root, entry)
    if entry.get("cover_status") == "available" and not force:
        return True
    gid = game_id(entry)
    cache = cache_dir(root, gid)
    manifest = read_manifest(cache / "manifest.json")
    if manifest and manifest.get("status") == "unavailable" and not force:
        return False
    title = entry.get("title") or ""
    cue = entry.get("cue")
    if primary and title:
        image = primary.cover(title)
        if image and ingest_bytes(root, entry, image, "screenscraper"):
            return True
    stem = _serial_for_entry(title, entry.get("serial"), root, cue)
    data = _fetch_datacenter_cover(stem) if stem else None
    if data and ingest_bytes(root, entry, data, "datacenter"):
        return True
    data = _fetch_external(title, entry.get("serial"), cue, root)
    if data and ingest_bytes(root, entry, data, "network"):
        return True
    if entry.get("cover_status") == "available":
        return True
    write_manifest(
        cache,
        {
            "id": gid,
            "revision": int((manifest or {}).get("revision", 0)) + 1,
            "status": "unavailable",
            "covers": {},
        },
    )
    entry["cover_status"] = "unavailable"
    entry["cover_revision"] = int((manifest or {}).get("revision", 0)) + 1
    return False
