#!/usr/bin/env python3
"""Pré-aquece capas no PC (fontes externas → .pcsx-covers/)."""
from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
import importlib.util
import sys
import time
from pathlib import Path

_HERE = Path(__file__).resolve().parent


def _load_serve():
    spec = importlib.util.spec_from_file_location("pcsx_serve", _HERE / "serve-rom-index.py")
    if spec is None or spec.loader is None:
        raise SystemExit("serve-rom-index.py não encontrado")
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def fill_missing(serve, root, page_size, follow_pid=None, retry=False):
    """One ScreenScraper request at a time, after the primary sources finish a game."""
    from screenscraper import Client, ServiceError
    from rom_cover_server import cache_dir, ingest_bytes, read_manifest, write_manifest

    client = Client()
    seen = set()
    saved = 0
    while True:
        running = follow_pid and Path(f"/proc/{follow_pid}").exists()
        games = serve.build_index(root)["games"]
        missing = [g for g in games if g.get("cover_status") == "unavailable" and g["id"] not in seen]
        for first in range(0, len(missing), page_size):
            for game in missing[first:first + page_size]:
                gid = game["id"]
                cache = cache_dir(root, gid)
                manifest = read_manifest(cache / "manifest.json") or {}
                if manifest.get("status") != "unavailable" or (manifest.get("screenscraper_checked") and not retry):
                    continue
                try:
                    data = client.cover(game["title"])
                    current = read_manifest(cache / "manifest.json")
                    if current != manifest:
                        continue
                    if data:
                        if not ingest_bytes(root, game, data, "screenscraper"):
                            raise ServiceError("Falha ao gravar a imagem")
                        saved += 1
                    else:
                        manifest["screenscraper_checked"] = True
                        write_manifest(cache, manifest)
                except ServiceError as exc:
                    raise SystemExit(str(exc)) from None
                except Exception as exc:
                    raise SystemExit(f"ScreenScraper: {type(exc).__name__}") from None
                seen.add(gid)
                print(f"ScreenScraper checked={len(seen)} saved={saved}", "OK" if data else "MISS",
                      game["title"], flush=True)
        if not running:
            return saved
        time.sleep(20)


def main() -> None:
    ap = argparse.ArgumentParser(description="Resolve capas externas e grava variantes PNG no servidor")
    ap.add_argument("root", nargs="?", help="Pasta ROM (default: config persistida)")
    ap.add_argument("--all", action="store_true", help="reprocessa jogos já com capa")
    ap.add_argument(
        "--retry-unavailable",
        action="store_true",
        help="tenta de novo os marcados como unavailable",
    )
    ap.add_argument("--workers", type=int, choices=range(1, 5), default=1)
    ap.add_argument("--page-size", type=int, default=12)
    ap.add_argument("--screenscraper-only", action="store_true", help="apenas títulos sem capa após a busca principal")
    ap.add_argument("--follow-pid", type=int, help="acompanha uma busca principal já em execução")
    args = ap.parse_args()
    if args.follow_pid and not args.screenscraper_only:
        ap.error("--follow-pid requer --screenscraper-only")
    if args.page_size < 1:
        ap.error("--page-size deve ser positivo")
    serve = _load_serve()
    from rom_cover_server import ensure_covers_network

    if args.root:
        root = Path(args.root).expanduser().resolve()
    else:
        root = serve.load_persisted_root() or Path.cwd().resolve()
    if not root.is_dir():
        raise SystemExit(f"Pasta inexistente: {root}")

    from screenscraper import CONFIG, PrimarySource
    if args.screenscraper_only:
        if not CONFIG.is_file():
            ap.error("Configure o ScreenScraper primeiro")
        fill_missing(serve, root, args.page_size, args.follow_pid, args.retry_unavailable)
        return

    primary = PrimarySource() if CONFIG.is_file() else None
    index = serve.build_index(root)
    games = index["games"]
    pending = {g["id"]: g for g in games if args.all or g.get("cover_status") == "pending"
               or (args.retry_unavailable and g.get("cover_status") == "unavailable")}
    queue = list(pending.values())
    skip = len(games) - len(queue)
    ok = miss = 0

    def warm(game):
        try:
            return ensure_covers_network(root, dict(game), force=args.retry_unavailable or args.all, primary=primary)
        except Exception as exc:
            print("ERROR", game["title"], repr(exc), file=sys.stderr)
            return False

    print(f"total={len(games)} pending={len(queue)} skip={skip}", flush=True)
    with ThreadPoolExecutor(max_workers=args.workers) as pool:
        for start in range(0, len(queue), args.page_size):
            page = queue[start:start + args.page_size]
            for game, success in zip(page, pool.map(warm, page)):
                ok += int(success)
                miss += int(not success)
                print(f"{ok+miss}/{len(queue)} ok={ok} miss={miss}", game["title"], flush=True)
    print(f"done ok={ok} miss={miss} skip={skip}")
    raise SystemExit(0 if miss == 0 else 1)


if __name__ == "__main__":
    main()