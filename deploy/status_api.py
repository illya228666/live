"""Read-only HTTP origin and authenticated release wake-up for Cloudflare Tunnel."""
import hashlib
import hmac
import json
import os
import re
import threading
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

from release_lib import REPOSITORY, TAG

OBSERVATION = Path(os.getenv("LIVE_OBSERVATION", "/var/lib/live-observation/world.json"))
SCENE = Path(os.getenv("LIVE_SCENE_DIRECTORY", "/run/live-scene"))
EVOLUTION = Path(os.getenv("LIVE_EVOLUTION_DIRECTORY", str(OBSERVATION.parent / "evolution")))
WEB = Path(os.getenv("LIVE_WEB_DIRECTORY", "/opt/live/host/current/web"))
WAKE = Path(os.getenv("LIVE_WAKE", "/run/live-inbox/reconcile"))
ALLOWED = {"127.0.0.1", os.getenv("LIVE_TUNNEL_IP", "192.168.178.71")}
MAX_BODY = 128 * 1024
WEB_FILES = {
    "/": ("index.html", "text/html; charset=utf-8"),
    "/viewer/viewer.css": ("viewer.css", "text/css; charset=utf-8"),
    "/viewer/viewer.mjs": ("viewer.mjs", "text/javascript; charset=utf-8"),
    "/viewer/scene.mjs": ("scene.mjs", "text/javascript; charset=utf-8"),
}
SPRITE_ROUTE = re.compile(r"/api/scene/sprites/([0-9a-f]{64}\.(png|webp))")
EVOLUTION_ROUTE = re.compile(r"/api/evolution/([0-9a-f]{32})/(branches|[0-9]+)")
EVOLUTION_QUERY = re.compile(r"/api/evolution/([0-9a-f]{32})/events")


def evolution_events(directory, params):
    def value(key, default=""):
        return params.get(key, [default])[0]
    after = max(0, int(value("after", "0")))
    through = max(after, int(value("through", str(2**63 - 1))))
    limit = min(256, max(1, int(value("limit", "100"))))
    branch = value("branch")
    kind = value("kind")
    start = int(value("from", "0"))
    end = int(value("to", str(2**63 - 1)))
    property_filter = value("property").casefold()
    files = sorted((p for p in directory.glob("*.json") if p.stem.isdigit()),
                   key=lambda p: int(p.stem))
    events = []
    cursor = after
    for path in files:
        if int(path.stem) + 256 <= after:
            continue
        for event in json.loads(path.read_text(encoding="utf-8")):
            number = event["number"]
            if number <= after or number > through:
                continue
            cursor = number
            if branch and int(branch) not in event["branches"]:
                continue
            if kind and event["kind"] != kind and not (kind == "mutation" and event["kind"] == "branch-mutation"):
                continue
            if not start <= event["age"] <= end or property_filter not in (event.get("property") or "").casefold():
                continue
            events.append(event)
            if len(events) == limit:
                return {"events": events, "next": cursor, "through": through}
    return {"events": events, "next": None, "through": through}


def evolution_branches(directory, after=None):
    index = json.loads((directory / "branches.json").read_text(encoding="utf-8"))
    if isinstance(index, list):  # Historical epochs remain readable.
        if after is None:
            return index
        return {"branchCount": len(index), "branches": index[after:],
                "living": [b.get("living", 0) for b in index],
                "extinctAt": [b.get("extinctAt") for b in index]}
    count, size = index["branchCount"], index["pageSize"]
    start = min(count, max(0, after or 0))
    branches = []
    for offset in range(start // size * size, count, size):
        if start == count:
            break
        page = json.loads((directory / f"branches-{offset}.json").read_text(encoding="utf-8"))
        for branch in page[max(0, start - offset):count - offset]:
            i = branch["id"] - 1
            branches.append({**branch, "living": index["living"][i], "extinctAt": index["extinctAt"][i]})
    if after is None:
        return branches
    return {"branchCount": count, "branches": branches, "living": index["living"], "extinctAt": index["extinctAt"]}


def world_status(path):
    try:
        snapshot = json.loads(path.read_text(encoding="utf-8"))
        observed = datetime.fromisoformat(snapshot["observedAt"])
        if (datetime.now(timezone.utc) - observed).total_seconds() > 15:
            return 503, {"schemaVersion": 1, "status": "stale", "observedAt": snapshot["observedAt"]}
        return (200 if snapshot["status"] == "running" else 503), snapshot
    except (OSError, ValueError, KeyError, TypeError):
        return 503, {"schemaVersion": 1, "status": "unavailable", "observedAt": None}


def github_event(kind, signature, data, secret, repository_id):
    expected = "sha256=" + hmac.new(secret, data, hashlib.sha256).hexdigest()
    if not isinstance(signature, str) or not re.fullmatch(r"sha256=[0-9a-f]{64}", signature):
        return 403
    if not hmac.compare_digest(signature, expected):
        return 403
    payload = json.loads(data)
    repository = payload["repository"]
    if repository["id"] != repository_id or repository["full_name"] != REPOSITORY:
        return 403
    if kind != "release" or payload.get("action") != "published":
        return 204
    release = payload["release"]
    if release["draft"] or release["prerelease"] or not TAG.fullmatch(release["tag_name"]):
        return 204
    return 202


class Origin(ThreadingHTTPServer):
    daemon_threads = True
    request_queue_size = 32
    slots = threading.BoundedSemaphore(12)

    def verify_request(self, request, address):
        return address[0] in ALLOWED

    def process_request(self, request, address):
        if not self.slots.acquire(blocking=False):
            self.shutdown_request(request)
            return
        request.settimeout(5)
        try:
            super().process_request(request, address)
        except Exception:
            self.slots.release()
            raise

    def process_request_thread(self, request, address):
        try:
            super().process_request_thread(request, address)
        finally:
            self.slots.release()


class RequestHandler(BaseHTTPRequestHandler):
    def reply_bytes(self, status, body, media_type, cache="no-store"):
        self.send_response(status)
        self.send_header("Cache-Control", cache)
        self.send_header("Content-Type", media_type)
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Content-Security-Policy", "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        if self.command != "HEAD" and body:
            self.wfile.write(body)

    def reply(self, status, payload=None):
        body = json.dumps(payload, allow_nan=False).encode() if payload is not None else b""
        self.reply_bytes(status, body, "application/json")

    def file_response(self, file, media_type, cache="no-store"):
        try:
            body = file.read_bytes()
        except OSError:
            self.reply(404)
            return
        self.reply_bytes(200, body, media_type, cache)

    def log_request(self, code="-", size="-"):
        # Frequent public frame reads should not fill the service journal.
        if self.command not in ("GET", "HEAD"):
            super().log_request(code, size)

    def do_GET(self):
        parsed = urlsplit(self.path)
        if query := EVOLUTION_QUERY.fullmatch(parsed.path):
            try:
                self.reply(200, evolution_events(EVOLUTION / query[1], parse_qs(parsed.query)))
            except (OSError, ValueError, TypeError):
                self.reply(400)
        elif self.path in WEB_FILES and (self.path != "/" or (WEB / "index.html").is_file()):
            file, kind = WEB_FILES[self.path]
            self.file_response(WEB / file, kind)
        elif self.path in ("/", "/api/world"):
            self.reply(*world_status(OBSERVATION))
        elif self.path == "/api/scene":
            self.reply(*world_status(SCENE / "scene.json"))
        elif (sprite := SPRITE_ROUTE.fullmatch(self.path)):
            self.file_response(SCENE / "sprites" / sprite[1], "image/" + sprite[2],
                               "public, max-age=31536000, immutable")
        elif (history := EVOLUTION_ROUTE.fullmatch(parsed.path)):
            directory = EVOLUTION / history[1]
            if history[2] == "branches":
                try:
                    after = parse_qs(parsed.query).get("after", [None])[0]
                    self.reply(200, evolution_branches(directory, None if after is None else max(0, int(after))))
                except (OSError, ValueError, TypeError, KeyError, IndexError):
                    self.reply(404)
            else:
                self.file_response(directory / (history[2] + ".json"), "application/json")
        else:
            self.reply(404)

    do_HEAD = do_GET

    def do_POST(self):
        if self.path != "/hooks/github":
            self.reply(404)
            return
        try:
            size = int(self.headers.get("Content-Length", "0"))
            if not 0 < size <= MAX_BODY:
                self.reply(413)
                return
            data = self.rfile.read(size)
            status = github_event(self.headers.get("X-GitHub-Event"),
                                  self.headers.get("X-Hub-Signature-256"), data,
                                  self.server.secret, self.server.repository_id)
            if status == 202:
                WAKE.touch(mode=0o660)
            self.reply(status)
        except (ValueError, TypeError, KeyError):
            self.reply(400)
        except OSError:
            self.reply(503)


if __name__ == "__main__":
    secret = Path(os.environ["CREDENTIALS_DIRECTORY"], "webhook").read_bytes().strip()
    if len(secret) < 32:
        raise ValueError("GitHub webhook secret is missing")
    with Origin((os.getenv("LIVE_BIND", "0.0.0.0"), int(os.getenv("LIVE_PORT", "8080"))),
                RequestHandler) as server:
        server.secret = secret
        server.repository_id = int(os.environ["LIVE_REPOSITORY_ID"])
        server.serve_forever()
