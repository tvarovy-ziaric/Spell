"""Read the last seven days of Spell support events from the local PostgreSQL container."""
import argparse
import json
import re
import subprocess


def read(container, device=None, room=None, limit=120):
    if container not in ("spell-postgres", "spell-admin-qa") or not 1 <= limit <= 500:
        raise ValueError("Invalid local source or row limit.")
    filters = ["received_at >= now() - interval '7 days'"]
    if device is not None:
        if not re.fullmatch(r"[a-fA-F0-9]{12}", device):
            raise ValueError("Device code must contain 12 hex digits.")
        filters.append(f"left(device_hash,12)='{device.lower()}'")
    if room is not None:
        if not re.fullmatch(r"[a-fA-F0-9]{32}", room):
            raise ValueError("Room code must contain 32 hex digits.")
        # Include pre-QR failures from the installation/run that later reported this room.
        value = room.lower()
        filters.append(f"""(room='{value}' OR (room='' AND EXISTS (
            SELECT 1 FROM spell_support_events linked WHERE linked.room='{value}'
            AND linked.device_hash=s.device_hash AND linked.run=s.run AND linked.seq >= s.seq
            AND linked.received_at >= now() - interval '7 days')))""")
    columns = """left(device_hash,12) AS device, replace(run::text,'-','') AS run, build, model, sdk,
                 seq, ms, code, room, role, received_at"""
    where = " AND ".join(filters)
    if device is None and room is None:
        rows = f"""SELECT DISTINCT ON (device_hash,run) {columns} FROM spell_support_events
                   WHERE {where} ORDER BY device_hash,run,seq DESC"""
        rows = f"SELECT * FROM ({rows}) latest ORDER BY received_at DESC LIMIT {limit}"
    else:
        rows = f"""SELECT {columns} FROM spell_support_events s WHERE {where}
                   ORDER BY received_at DESC,seq DESC LIMIT {limit}"""
        rows = f"SELECT * FROM ({rows}) recent ORDER BY min(received_at) OVER (PARTITION BY device,run),device,run,seq"
    query = "SELECT row_to_json(t) FROM (" + rows + ") t"
    # The service never exposes a support-read route. This requires local Docker operator access.
    output = subprocess.check_output(["docker", "exec", "-e", "PGOPTIONS=-c timezone=UTC", container, "psql", "-XAt", "-v", "ON_ERROR_STOP=1",
                                      "-U", "spell", "-d", "spell", "-c", query], encoding="utf-8")
    return [json.loads(row) for row in output.splitlines() if row]


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--recent", action="store_true", help="Show the last reported event of each recent run (default)")
    p.add_argument("--device", help="12-character code visible on the phone")
    p.add_argument("--room", help="Support room identifier shown in another support entry")
    p.add_argument("--limit", type=int, default=120)
    p.add_argument("--qa", action="store_true", help="Use the local QA database")
    a = p.parse_args()
    if a.recent and (a.device or a.room):
        p.error("--recent selects the overview; omit it when filtering by device or room.")
    try:
        for record in read("spell-admin-qa" if a.qa else "spell-postgres", a.device, a.room, a.limit):
            print(json.dumps(record, ensure_ascii=False))
    except ValueError as exc:
        p.error(str(exc))
