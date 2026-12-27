"""ScreenScraper tests need no network or user credentials."""
import json
import runpy
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock, patch
from urllib.error import HTTPError

scripts = Path(__file__).resolve().parents[1] / "scripts"
serve = runpy.run_path(str(scripts / "serve-rom-index.py"))
warm = runpy.run_path(str(scripts / "warm-rom-covers.py"))
import screenscraper as ss
import rom_cover_server as covers


class ScreenScraperTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.config = self.root / "test.json"
        self.config.write_text(json.dumps({"devid": "test", "devpassword": "fake-value"}))
        self.config.chmod(0o600)
        self.client = ss.Client(self.config)

    def test_system_edition_region_and_media_type(self):
        def game(title, system="57"):
            return dict(systeme={"id": system}, noms=[{"text": title}], medias=[
                dict(region=r, type=t, url="https://neoclone.screenscraper.fr/test")
                for r, t in [("us", "box-3D"), ("eu", "box-2D"), ("us", "box-2D")]])
        games = [game("Race (Arcade Mode)"), game("Race (Simulation Mode)"), game("Race", "1")]
        images = ss.select(games, "Race (USA) (Simulation Mode) (Rev 2)")
        self.assertIs(images[0], games[1]["medias"][2])
        self.assertEqual([], ss.select(games, "Race (USA)"))
        self.assertEqual([], ss.select(games * 2, "Race (USA) (Simulation Mode)"))

    def test_credential_and_media_boundaries(self):
        self.config.chmod(0o644)
        with self.assertRaises(ss.ServiceError):
            ss.Client(self.config)
        for url in ("https://screenscraper.fr.example.com/", "http://api.screenscraper.fr/",
                    "https://api.screenscraper.fr@evil.example/"):
            self.assertFalse(ss.trusted(url))

    @patch("screenscraper.time.sleep")
    def test_quota_stops_without_leaking_url(self, sleep):
        for code in (403, 430, 431):
            self.client.opener.open = Mock(side_effect=HTTPError("fake-value", code, "private", {}, None))
            with self.assertRaises(ss.ServiceError) as err:
                self.client.search("Sample")
            self.assertNotIn("fake-value", str(err.exception))
            self.client.opener.open.assert_called_once()

    @patch("screenscraper.time.sleep")
    def test_throttle_and_no_match(self, sleep):
        self.client.opener.open = Mock(side_effect=[HTTPError("", code, "", {}, None) for code in (429, 404)])
        self.assertEqual([], self.client.search("Sample"))
        sleep.assert_any_call(60)

    def test_local_cache_precedes_primary_and_primary_precedes_serial(self):
        entry = {"title": "Race", "cue": "Race.chd"}
        primary = Mock()
        primary.cover.return_value = b"image"
        with patch.object(covers, "_serial_for_entry") as serial, patch.object(covers, "ingest_bytes", return_value=True) as store:
            self.assertTrue(covers.ensure_covers_network(self.root, entry, primary=primary))
            store.assert_called_once_with(self.root, entry, b"image", "screenscraper")
            serial.assert_not_called()
        cache = covers.cache_dir(self.root, covers.game_id(entry))
        covers.write_manifest(cache, {"status": "available", "covers": {"front": "front.png"}})
        (self.root / "front.png").touch()
        self.assertTrue(covers.ensure_covers_network(self.root, entry, primary=primary))
        primary.cover.assert_called_once_with("Race")

    def test_quota_uses_fallback_for_rest_of_batch(self):
        with patch("screenscraper.Client") as client, patch.object(covers, "_serial_for_entry", return_value="SLUS-12345"), \
             patch.object(covers, "_fetch_datacenter_cover", return_value=b"image"), \
             patch.object(covers, "ingest_bytes", return_value=True) as store:
            client.return_value.cover.side_effect = ss.ServiceError("ScreenScraper HTTP 430")
            source = ss.PrimarySource()
            for title in ("First", "Second"):
                self.assertTrue(covers.ensure_covers_network(self.root, {"title": title}, primary=source))
            client.return_value.cover.assert_called_once()
            self.assertEqual([c.args[-1] for c in store.call_args_list], ["datacenter", "datacenter"])

    def test_missing_or_invalid_primary_falls_through_to_network(self):
        source = Mock()
        source.cover.side_effect = [None, b"broken"]
        with patch.object(covers, "_serial_for_entry", return_value=None), \
             patch.object(covers, "_fetch_external", return_value=b"fallback"), \
             patch.object(covers, "ingest_bytes", side_effect=lambda root, entry, data, name: data == b"fallback"):
            for title in ("First", "Second"):
                self.assertTrue(covers.ensure_covers_network(self.root, {"title": title}, primary=source))

    def test_only_queries_missing_once_and_does_not_erase_cache(self):
        game = {"id": "ps1-test", "title": "Missing", "cover_status": "unavailable"}
        index = Mock()
        index.build_index.return_value = {"games": [game, {"cover_status": "available"}, {"cover_status": "pending"}]}
        cache = covers.cache_dir(self.root, game["id"])
        covers.write_manifest(cache, {"status": "unavailable"})
        with patch("screenscraper.Client") as client:
            client.return_value.cover.return_value = None
            for _ in range(2):
                warm["fill_missing"](index, self.root, 12)
            client.return_value.cover.assert_called_once_with("Missing")
            covers.write_manifest(cache, {"status": "available"})
            warm["fill_missing"](index, self.root, 12, retry=True)
            client.return_value.cover.assert_called_once()


if __name__ == "__main__":
    unittest.main()
