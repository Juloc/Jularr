#!/usr/bin/env python3
"""The people and library side of the local preview, and its check, over the one address as a browser would (standard library only).
  web-preview-client.py setup <address> <home>   first administrator and owner account, second person, storage, book library, scan
  web-preview-client.py check <address> <home>   the real way through the audiobooks, every point with its result (exit code 1 when one fails)
Passwords are read from <home>/secrets.env and never printed."""
import http.client
import json
import re
import sys
import time
import urllib.parse
from pathlib import Path

ADDRESS, HOME = sys.argv[2], Path(sys.argv[3])
HOST = urllib.parse.urlsplit(ADDRESS).netloc
SECRETS = dict(line.split("=", 1) for line in (HOME / "secrets.env").read_text().splitlines() if "=" in line)
LIBRARY = HOME / "storage" / "books"


class Browser:
    def __init__(self):
        self.cookies, self.token = {}, None

    def send(self, method, path, body=None, headers=None):
        headers = dict(headers or {})
        if self.cookies:
            headers["Cookie"] = "; ".join(f"{name}={value}" for name, value in self.cookies.items())
        connection = http.client.HTTPConnection(HOST, timeout=60)
        try:
            connection.request(method, path, body, headers)
            response = connection.getresponse()
            data = response.read()
        finally:
            connection.close()
        for name, value in response.getheaders():
            if name.lower() == "set-cookie":
                cookie, _, content = value.split(";", 1)[0].partition("=")
                if content:
                    self.cookies[cookie] = content
                else:
                    self.cookies.pop(cookie, None)
            if name.lower() == "requestverificationtoken":
                self.token = value
        return response.status, {name.lower(): value for name, value in response.getheaders()}, data

    def form(self, path, **fields):
        """A post of one of the new host's forms; a signed-in script names itself with X-Base instead of the form's token."""
        status, headers, data = self.send("POST", path, urllib.parse.urlencode(fields),
                                          {"Content-Type": "application/x-www-form-urlencoded", "Origin": ADDRESS, "X-Base": "1"})
        return status, headers, data.decode("utf-8", "replace")

    def api(self, method, path, body=None, expect=200, token=True):
        headers = {}
        if method != "GET":
            headers["Origin"] = ADDRESS
            if body is not None:
                headers["Content-Type"] = "application/json"
            if token:
                if self.token is None:
                    self.api("GET", "/api/v1/auth")
                headers["RequestVerificationToken"] = self.token
        status, _, data = self.send(method, path, None if body is None else json.dumps(body), headers)
        if expect is not None and status != expect:
            raise SystemExit(f"{method} {path} answered {status}: {data[:600]!r}")
        value = json.loads(data) if data[:1] in (b"{", b"[") else None
        return value if expect is not None else (status, value)

    def sign_in(self, user, password):
        # While the first setup is open the sign-in leads there instead, without a session.
        status, headers, _ = self.form("/sign-in", user=user, password=password)
        return status == 303 and not headers.get("location", "").startswith("/setup") and bool(self.cookies)


def items(value):
    return value if isinstance(value, list) else value.get("items", [])


def scan(owner):
    root = items(owner.api("GET", "/api/v1/admin/library/roots"))[0]
    owner.api("POST", f"/api/v1/admin/library/roots/{root['id']}/scans")


def files(owner):
    return items(owner.api("GET", "/api/v1/admin/library/files?onlyUnmatched=false&pageSize=100"))


def setup():
    owner = Browser()
    if not owner.sign_in(SECRETS["OWNER_USER"], SECRETS["OWNER_PASSWORD"]):
        status, _, page = owner.form("/setup", step="account", way="password", code=SECRETS["BASE_SETUP_CODE"], user=SECRETS["OWNER_USER"],
                                     password=SECRETS["OWNER_PASSWORD"], lang="en")
        if status != 200 or not owner.cookies:
            raise SystemExit(f"The first account was not made ({status}).")
        print("First administrator made (base setup).")
    if owner.api("GET", "/api/v1/auth").get("accountId") is None:
        status, _, page = owner.form("/admin/setup/start", start="new")
        if status != 303:
            raise SystemExit(f"Jularr's setup start was refused ({status}).")
        print("Jularr owner account made and linked (setup start).")

    if not items(owner.api("GET", "/api/v1/admin/storage/mounts")):
        owner.api("POST", "/api/v1/admin/storage/mounts", {"name": "Preview", "storageProtocolTypeId": 3, "host": None, "sharePath": str(HOME / "storage"),
                  "protocolVersion": None, "username": None, "domain": None, "isReadOnly": False, "password": None})
    mount = items(owner.api("GET", "/api/v1/admin/storage/mounts"))[0]
    if not items(owner.api("GET", "/api/v1/admin/library/roots")):
        owner.api("POST", "/api/v1/admin/library/roots", {"name": "Books", "mediaTypeId": 3,
                  "storageMountId": mount["id"], "relativePath": "books"})

    state = owner.api("GET", "/api/v1/admin/setup")
    if not state.get("isCompleted"):
        status, _, _ = owner.form("/admin/setup/finish", version=state["version"], accept="1")
        if status != 303:
            raise SystemExit(f"The setup could not be finished ({status}).")

    second = Browser()
    if not second.sign_in(SECRETS["SECOND_USER"], SECRETS["SECOND_PASSWORD"]):
        status, _, page = owner.form("/people/new", name=SECRETS["SECOND_USER"], role="member")
        link = re.search(r"/invite/([A-Za-z0-9_\-]+)", page)
        if not link:
            raise SystemExit(f"No invitation for the second person ({status}).")
        invite = "/invite/" + link.group(1)
        second.form(invite, password=SECRETS["SECOND_PASSWORD"])
        status, _, _ = second.form(invite, step="2", later="1")
        if status != 303:
            raise SystemExit(f"The second person could not finish the invitation ({status}).")
        print("Second person made (invitation).")

    scan(owner)
    print("Library scan started; waiting for the audiobooks...")
    deadline = time.time() + 180
    while time.time() < deadline:
        found = recordings(owner)
        if len(found) == 3:
            print("Three audiobooks recognised.")
            return
        time.sleep(2)
    print(f"Only {len(recordings(owner))} of 3 audiobooks are there; see the old host's log and run the check.")


def recordings(browser):
    """Every recording of every book of the library, by book."""
    found = []
    for work in sorted({file["workId"] for file in files(browser) if file.get("workId")}):
        status, value = browser.api("GET", f"/api/v1/works/{work}/audiobooks", expect=None)
        if status == 200:
            found += [dict(recording, workId=work) for recording in items(value)]
    return found


failed = []


def point(name, ok, detail=""):
    print(f"{'ok  ' if ok else 'FAIL'} {name}{': ' + detail if detail else ''}")
    if not ok:
        failed.append(name)


def check():
    owner, second = Browser(), Browser()
    point("one sign-in for both people", owner.sign_in(SECRETS["OWNER_USER"], SECRETS["OWNER_PASSWORD"])
          and second.sign_in(SECRETS["SECOND_USER"], SECRETS["SECOND_PASSWORD"]))
    status, _, _ = owner.send("GET", "/calendar")
    point("the same cookie opens a page of the new host and the API of the old one",
          status == 200 and owner.api("GET", "/api/v1/auth").get("accountId") is not None, f"page {status}")

    scan(owner)
    wanted = sorted(str(path.relative_to(LIBRARY)) for path in LIBRARY.rglob("*") if path.suffix in (".m4b", ".mp3", ".epub"))
    listed = {}
    for _ in range(30):
        listed = {file["relativePath"]: file for file in files(owner)}
        if all(listed.get(path, {}).get("workId") for path in wanted):
            break
        time.sleep(1)
    point("scan finds every file and gives it to a book", all(listed.get(path, {}).get("workId") for path in wanted),
          f"{sum(1 for path in wanted if listed.get(path, {}).get('workId'))}/{len(wanted)} files")

    found = recordings(owner)
    lantern = [r for r in found if r["title"] == "The Vellmar Lantern"]
    salt = [r for r in found if r["title"] == "Salt Signals of Orrin"]
    point("two editions of one book, one of the other, none of the plain book",
          len(found) == 3 and len(lantern) == 2 and len(salt) == 1 and len({r["workId"] for r in lantern}) == 1,
          ", ".join(f"{r['title']} ({r.get('editionName')})" for r in found))
    if len(lantern) != 2 or len(salt) != 1:
        return
    first = next(r for r in lantern if r["editionName"] == "Nela Torvin")
    parts = salt[0]
    for recording, chapters, part_count, seconds, narrator in ((first, 8, 1, 2400, "Nela Torvin"),
                                                               (next(r for r in lantern if r is not first), 8, 1, 2400, "Pim Arroway"),
                                                               (parts, 5, 5, 1200, "Sanne Obrecht")):
        asset = recording["mediaAssetId"]
        detail = owner.api("GET", f"/api/v1/audiobooks/{asset}")
        length = (detail["audiobook"]["totalDurationMs"] or 0) / 1000
        names = [n["name"] for n in detail["audiobook"]["narrators"]]
        point(f"{recording['title']} ({narrator}): chapters, parts, length, narrator",
              len(detail["chapters"]) == chapters and len(detail["parts"]) == part_count and abs(length - seconds) < 3 and names == [narrator],
              f"{len(detail['chapters'])} chapters, {len(detail['parts'])} parts, {length:.0f} s, {names}")

        status, headers, data = owner.send("GET", detail["audiobook"]["coverUrl"])
        if part_count > 1:
            # The cover is the picture inside the first part, else the book's poster (docs/plans/audiobooks.md): a cover.jpg beside the parts is not read.
            point(f"{recording['title']} ({narrator}): no cover, since nothing is embedded and a cover.jpg is not read", status == 404, str(status))
            continue
        picture = status == 200 and headers.get("content-type", "").startswith("image/")
        point(f"{recording['title']} ({narrator}): cover", picture, f"{status} {headers.get('content-type', '')} {len(data)} bytes")
        if picture and headers.get("etag"):
            status, _, _ = owner.send("GET", detail["audiobook"]["coverUrl"], headers={"If-None-Match": headers["etag"]})
            point(f"{recording['title']} ({narrator}): If-None-Match", status == 304, str(status))
    point("list of the book names both editions", len(items(owner.api("GET", f"/api/v1/works/{first['workId']}/audiobooks"))) == 2)

    asset = parts["mediaAssetId"]
    # Starts clean, so the check can run again and again.
    for browser in (owner, second):
        for recording in found:
            browser.api("PUT", f"/api/v1/audiobooks/{recording['mediaAssetId']}/progress", {"isCompleted": False})

    def session(browser, part=None):
        body = {"containers": ["mp3", "mp4"], "videoCodecs": [], "audioCodecs": ["mp3", "aac"]}
        if part is not None:
            body["partNumber"] = part
        return browser.api("POST", f"/api/v1/playback/assets/{asset}/sessions", body)

    started = session(owner)
    path = started["streamUrl"]
    content = (LIBRARY / "Salt Signals of Orrin" / "01 Part 1.mp3").read_bytes()
    status, headers, data = owner.send("GET", path, headers={"Range": "bytes=1000-1999"})
    point("session starts part 1 and streams a range (206, right bytes)",
          started.get("partNumber") == 1 and status == 206 and data == content[1000:2000],
          f"{status} {headers.get('content-range', '')}")
    status, headers, data = owner.send("GET", path, headers={"Range": f"bytes={len(content) - 500}-"})
    point("streams to the end", status == 206 and data == content[-500:], f"{status} {headers.get('content-range', '')}")
    status, _, data = owner.send("GET", path)
    point("streams the whole part", status == 200 and data == content, f"{status} {len(data)} of {len(content)} bytes")

    third = session(owner, 3)
    place = {"positionMs": 90000, "durationMs": third.get("durationMs"), "isEnded": True, "isCompleted": False, "isStarted": True}
    owner.api("PUT", f"/api/v1/playback/sessions/{third['playbackSessionId']}", place)
    again = session(owner)
    position = again["resumePositionMs"]
    point("a new session resumes in part 3 at the place", again.get("partNumber") == 3 and position == 90000,
          f"part {again.get('partNumber')} at {position} ms")

    continuing = items(owner.api("GET", "/api/v1/listening/continue"))
    mine = [item for item in continuing if item["mediaAssetId"] == asset]
    point("continue listening shows it", len(mine) == 1 and abs(mine[0]["positionMs"] - 570000) < 2000 and mine[0]["chapterNumber"] == 3,
          f"{mine[0]['positionMs']} ms, chapter {mine[0]['chapterNumber']}" if mine else "not listed")

    theirs = second.api("GET", f"/api/v1/audiobooks/{asset}")
    point("a second account sees none of that place", theirs["audiobook"]["positionMs"] is None and theirs["resume"]["partNumber"] == 1
          and not items(second.api("GET", "/api/v1/listening/continue")))

    status, _ = owner.api("DELETE", f"/api/v1/listening/continue/{asset}", expect=None, token=False)
    still = [item for item in items(owner.api("GET", "/api/v1/listening/continue")) if item["mediaAssetId"] == asset]
    point("a write without the antiforgery token is refused", status == 400 and len(still) == 1, str(status))
    owner.api("DELETE", f"/api/v1/listening/continue/{asset}")
    point("removing it from continue listening works",
          not [item for item in items(owner.api("GET", "/api/v1/listening/continue")) if item["mediaAssetId"] == asset])

    print(f"{len(failed)} failed" if failed else "all points passed")


if sys.argv[1] == "setup":
    setup()
else:
    check()
    sys.exit(1 if failed else 0)
