"""ScreenScraper API v2. Only the LAN cover worker reads developer credentials."""
import json
import re
import time
import threading
import unicodedata
from pathlib import Path
from urllib import error, parse, request
from functools import lru_cache

CONFIG = Path.home() / ".config" / "pcsx-screenscraper.json"
API = "https://api.screenscraper.fr/api2/jeuRecherche.php"
PS1 = "57"
LIMIT = 12 * 1024 * 1024


class ServiceError(Exception):
    """Safe for journald. Never log a request URL, API body or raw exception."""


def trusted(url):
    parts = parse.urlsplit(url)
    return (parts.scheme == "https" and not parts.username and not parts.password
            and parts.port in (None, 443) and (parts.hostname or "").endswith(".screenscraper.fr"))


class Redirect(request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        if not trusted(newurl):
            raise ServiceError("Redirecionamento externo recusado")
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def key(text):
    text = unicodedata.normalize("NFKD", text.casefold())
    text = re.sub(r"^lightspan\s*[-:]\s*", "", text)
    text = re.sub(r"^(the|a|an)\s+|,\s*(the|a|an)$", "", text)
    return "".join(c for c in text if c.isalnum())


def clean(title):
    # Keep edition names such as Arcade Mode and Simulation Mode for matching.
    title = re.sub(r"\[[^]]*\]|\((?:USA(?:, Canada)?|Europe(?:, Australia)?|Japan|UK|World|Brazil|BR|Dub(?:lado)?|Rev [^)]*|Disc \d+|[a-z]{2}(?:,[a-z]{2})+)\)", " ", title, flags=re.I)
    title = " ".join(title.split())
    return {"Einhaender": "Einhander", "Disney's Monsters,Inc": "Monsters, Inc."}.get(title, title)


def select(games, title):
    wanted = key(clean(title))
    region = "jp" if "(Japan)" in title else "eu" if re.search(r"\((Europe|UK)\)", title) else "br" if re.search(r"\b(BR|Brazil|Dub)\b", title, re.I) else "us"
    regions = list(dict.fromkeys([region, "wor", "us", "eu", "br", "jp"]))
    matches = [g for g in games if str(g.get("systeme", {}).get("id")) == PS1
               and any(key(n.get("text", "")) == wanted for n in g.get("noms", []))]
    if len(matches) != 1:
        return []
    def rank(m):
        r = m.get("region")
        return (m["type"] != "box-2D", regions.index(r) if r in regions else len(regions))
    images = [m for m in matches[0].get("medias", [])
              if m.get("type") in ("box-2D", "box-3D") and trusted(m.get("url", ""))]
    return sorted(images, key=rank)


class Client:
    def __init__(self, config=CONFIG):
        if config.stat().st_mode & 0o077:
            raise ServiceError("Configuração do ScreenScraper requer chmod 600")
        cfg = json.loads(config.read_text())
        self.params = {k: cfg[k] for k in ("devid", "devpassword", "ssid", "sspassword") if cfg.get(k)}
        if not all(self.params.get(k) for k in ("devid", "devpassword")):
            raise ServiceError("Credencial de desenvolvedor incompleta")
        self.opener = request.build_opener(Redirect())
        self.next_request = 0

    def get(self, url):
        if not trusted(url):
            raise ServiceError("Host inválido")
        for attempt in range(3):
            time.sleep(max(0, self.next_request - time.monotonic()))
            self.next_request = time.monotonic() + 1
            try:
                req = request.Request(url, headers={"User-Agent": "PCSX-TV/5.0"})
                with self.opener.open(req, timeout=25) as response:
                    data = response.read(LIMIT + 1)
                    if len(data) > LIMIT:
                        raise ServiceError("Resposta muito grande")
                    return data
            except error.HTTPError as exc:
                code = exc.code
                exc.close()
                if code == 404:
                    return b""
                if code not in (429, 500, 502, 503, 504):
                    raise ServiceError(f"ScreenScraper HTTP {code}") from None
                delay = 60 if code == 429 else 5
            except OSError:
                delay = 5
            if attempt < 2:
                time.sleep(delay * (attempt + 1))
        raise ServiceError("ScreenScraper temporariamente indisponível")

    @lru_cache(maxsize=16)
    def search(self, query):
        params = dict(self.params, softname="PCSX TV", systemeid=PS1, recherche=query, output="json")
        raw = self.get(API + "?" + parse.urlencode(params))
        if not raw:
            return []
        try:
            games = json.loads(raw)["response"]["jeux"]
            if isinstance(games, list):
                return games
        except (ValueError, KeyError, TypeError):
            pass
        raise ServiceError("Resposta de pesquisa inválida")

    def cover(self, title):
        query = clean(title).split(" (")[0].split(" - ")[0].strip()
        if not query:
            return None
        images = select(self.search(query), title)
        for image in images[:3]:
            data = self.get(image["url"])
            if data.startswith((b"\x89PNG", b"\xff\xd8", b"RIFF")):
                return data
        return None


class PrimarySource:
    """Shared by all workers of one batch. A failed service never blocks other sources."""
    def __init__(self):
        self.lock = threading.Lock()
        self.client = None
        self.disabled = False
        self.retry_at = 0

    def cover(self, title):
        with self.lock:
            if self.disabled or time.monotonic() < self.retry_at:
                return None
            try:
                if self.client is None:
                    self.client = Client()
                return self.client.cover(title)
            except Exception as exc:
                # Do not print URLs or configuration values.
                reason = str(exc) if isinstance(exc, ServiceError) else type(exc).__name__
                print(f"ScreenScraper: {reason}; usando fontes alternativas", flush=True)
                if isinstance(exc, ServiceError) and reason.startswith("ScreenScraper HTTP "):
                    self.disabled = True
                elif self.client is None:
                    self.disabled = True
                else:
                    self.retry_at = time.monotonic() + 30
                return None
