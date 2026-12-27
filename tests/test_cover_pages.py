"""Offline checks for the LAN cover index and HD cache."""
import runpy
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

server = runpy.run_path(str(Path(__file__).resolve().parents[1] / "scripts/serve-rom-index.py"))
import rom_cover_server as covers


class CoverPages(unittest.TestCase):
    def test_compact_index_tracks_cache_without_rescanning_roms(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            for name in ("Front Mission.chd", "Another.chd"):
                (root / name).touch()
            games = server["build_index"](root, compact=True)["games"]
            self.assertEqual(len(games), 2)
            self.assertFalse(any("cover" in game for game in games))
            ids = [game["id"] for game in reversed(games)]
            page = server["cover_page"]
            self.assertEqual(page(root, ids)["games"][0]["cover_status"], "pending")
            cache = covers.cache_dir(root, ids[0])
            cache.mkdir(parents=True)
            (cache / "ignore.chd").touch()
            front = cache / "front.png"
            front.touch()
            covers.write_manifest(cache, {"status": "available", "revision": 1,
                                          "covers": {"front": front.relative_to(root).as_posix()}})
            result = page(root, ids)["games"]
            self.assertEqual([g["id"] for g in result], ids)
            self.assertEqual([g["cover_status"] for g in result], ["available", "pending"])
            self.assertEqual(len(server["build_index"](root)["games"]), 2)
            front.unlink()
            self.assertEqual(page(root, ids)["games"][0]["cover_status"], "pending")

    def test_only_cue_files_are_read_as_text(self):
        with tempfile.TemporaryDirectory() as tmp, patch.object(covers, "infer_serial_hint", return_value=None):
            (Path(tmp) / "game.chd").touch()
            with patch.object(Path, "read_text", side_effect=AssertionError):
                covers._serial_for_entry("game", None, Path(tmp), "game.chd")

    def test_invalid_page_is_rejected(self):
        for ids in ([], ["../foo"], ["ps1-a"] * 65):
            with self.assertRaises(ValueError):
                server["cover_page"](Path("."), ids)


if __name__ == "__main__":
    unittest.main()
