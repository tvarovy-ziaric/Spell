"""Check the real preflight support API and private operator query against a local test DB."""
import argparse
import concurrent.futures
import hashlib
import json
import secrets
import subprocess
import sys
import urllib.error
import urllib.request
import uuid
from pathlib import Path

from test_admin import call, server

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from support_events import read

PATH = "diagnostics/support"


def event(seq, code, room="", role=""):
    return dict(seq=seq, ms=seq * 120, code=code, room=room, role=role)


def check(base, db, public=False):
    a, b = secrets.token_hex(32), secrets.token_hex(32)
    da, db_code = [hashlib.sha256(v.encode("ascii")).hexdigest()[:12] for v in (a, b)]
    first = dict(version=1, build=7, model="Spell QA A", sdk=35, run=uuid.uuid4().hex,
                 events=[event(0, "app_start"), event(1, "camera_begin")])
    second = dict(first, model="Spell QA B", run=uuid.uuid4().hex, events=[event(0, "app_start")])
    del second["sdk"]  # Clients with an unknown OS can omit the SDK.
    def submit(secret, body, status=204):
        call(base, "POST", PATH, headers={"X-Spell-Device": secret}, body=body, code=status)
    call(base, "GET", PATH, code=405)
    call(base, "GET", PATH + "/" + da, code=404)
    submit(a, first)
    submit(b, second)
    # The first party can fail before creating or joining any room.
    assert [r["code"] for r in read(db, device=da.upper())] == ["app_start", "camera_begin"]
    before_join = read(db, device=db_code)[0]
    assert before_join["room"] == "" and before_join["sdk"] == 0
    assert read(db, device=da)[0]["sdk"] == 35
    attempt = uuid.uuid4().hex
    made = call(base, "POST", "session", headers={"Idempotency-Key": attempt})
    host = made["player"]
    try:
        invite = made["invitation"]["payload"].split("/")[-1]
        guest = call(base, "POST", "join", body=dict(code=invite, attempt=uuid.uuid4().hex))
        room = host["supportRoom"]
        assert room == uuid.UUID(hex=room).hex == guest["supportRoom"] and room not in (invite.lower(), attempt)
        again = call(base, "POST", "session", headers={"Idempotency-Key": attempt})
        assert again["player"]["supportRoom"] == room
        submit(a, dict(first, events=[event(2, "seat_received", room, "founder")]))
        submit(b, dict(second, events=[event(1, "arena_ready", room, "guest")]))
        report = read(db, room=room)
        assert {(r["device"],r["role"]) for r in report if r["room"]} == {(da,"founder"),(db_code,"guest")}
        assert {(r["device"],r["code"]) for r in report if not r["room"]} == {(da,"app_start"),(da,"camera_begin"),(db_code,"app_start")}
        assert all(r["received_at"].endswith("+00:00") for r in report)
        assert room not in json.dumps(host["seat"]) and room != host["diagnosticPermit"]
        call(base, "GET", "session", token=room, code=401)
    finally:
        call(base, "DELETE", "session", token=host["seat"]["token"], code=204)
    submit(a, dict(first, events=[event(3,"room_ended",room,"founder")]))
    if public:
        print("PASS public pre-QR intake, two device codes and roles, private room query; no public read")
        return
    with concurrent.futures.ThreadPoolExecutor(2) as pool:
        list(pool.map(lambda _: submit(a,first), range(2)))
    submit(a, dict(first, events=[event(1,"socket_down"), event(4,"app_resume")]),409)
    assert [r["seq"] for r in read(db, device=da)] == [0,1,2,3]
    assert all("device_hash" not in r and a not in json.dumps(r) for r in read(db, device=da))
    submit("not-a-device", first,401)
    submit(a, dict(first, version=2),400)
    submit(a, dict(first, sdk=101),400)
    submit(a, dict(first, longitude=12),400)
    submit(a, dict(first, events=[dict(event(4,"camera_begin"),error="arbitrary")]),400)
    submit(a, dict(first, events=[event(4,"arbitrary text")]),400)
    submit(a, dict(first, events=[event(4,"socket_up",room,"admin")]),400)
    submit(a, dict(first, events=[event(i,"socket_up") for i in range(13)]),400)
    submit(a, dict(first, events=[event(5,"socket_up"),event(4,"socket_up")]),400)
    submit(a, dict(first, model="<untrusted>"),400)
    submit(a, dict(first, events=[dict(event(4,"app_start"), seq=None)]),400)
    # Rate limit remains bounded when callers rotate identities.
    response = None
    for _ in range(30):
        req = urllib.request.Request(base + "/v1/" + PATH, method="POST", data=json.dumps(first).encode(),
                                    headers={"Content-Type":"application/json","X-Spell-Device":secrets.token_hex(32)})
        try:
            with urllib.request.urlopen(req,timeout=5) as r:
                response = r.status
        except urllib.error.HTTPError as e:
            response = e.code
        if response == 429:
            break
    assert response == 429
    print("PASS strict support schema, bounded rate, concurrent retry, atomic conflict and role correlation")
    return first["run"]


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("config", type=Path)
    args = p.parse_args()
    with server(args.config.resolve()) as origin:
        run = check(origin, "spell-admin-qa")
    # Age only our own QA run. Timestamps on actual phone records are untouched.
    assert uuid.UUID(hex=run).hex == run
    subprocess.run(["docker","exec","spell-admin-qa","psql","-U","spell","-d","spell","-c",
        f"UPDATE spell_support_events SET received_at=now()-interval '8 days' WHERE run='{run}'"],check=True)
    with server(args.config.resolve()):
        n = subprocess.check_output(["docker","exec","spell-admin-qa","psql","-U","spell","-d","spell","-Atqc",
              f"SELECT count(*) FROM spell_support_events WHERE run='{run}'"],text=True)
        assert n.strip()=="0"
    print("PASS support retention cleanup after restart")
