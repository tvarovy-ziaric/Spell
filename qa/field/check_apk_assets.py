"""Verify field materials and the support event contract in an APK from the current checkout."""

import argparse
import hashlib
import re
from pathlib import Path
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[2]
RESOURCES = ROOT / "client-unity/Assets/Spell/Resources"
FIXTURES = ROOT / "contracts/fixtures"
SUPPORT_EVENTS = ROOT / "contracts/support-events-v1.txt"


def check_library(package, name):
    source = RESOURCES / (name + ".asset")
    metadata = source.with_suffix(".asset.meta").read_text(encoding="utf-8")
    guid = re.search(r"^guid: ([0-9a-f]{32})$", metadata, re.MULTILINE)
    database = re.search(
        r"key: com\.unity\.xr\.arcore\s+value: ([0-9a-f]+)",
        source.read_text(encoding="utf-8"),
    )
    if not guid or not database:
        raise ValueError("Missing reference ARCore database in this checkout")
    library = package.read(f"assets/bin/Data/{guid[1]}")
    if bytes.fromhex(database[1]) not in library:
        raise ValueError(f"Packaged {name} database differs from the reference")


def check_support_events(package):
    asset = "assets/support-events-v1.txt"
    try:
        events = package.read(asset)
    except KeyError:
        raise ValueError(f"Missing support event contract in APK: {asset}") from None
    if events.replace(b"\r\n", b"\n") != SUPPORT_EVENTS.read_bytes().replace(b"\r\n", b"\n"):
        raise ValueError(f"Packaged {asset} differs from contracts/support-events-v1.txt")


def check(apk):
    with ZipFile(apk) as package:
        for name in ("SpellBoards", "SpellHandBoards"):
            check_library(package, name)
        terrain = package.read("assets/fixture/hill.bytes")
        digest = package.read("assets/fixture/hill.sha256").decode("ascii").split()[0]
        if terrain != (FIXTURES / "hill.bytes").read_bytes() or hashlib.sha256(terrain).hexdigest() != digest:
            raise ValueError("Packaged terrain or its SHA-256 differs from the reference")
        check_support_events(package)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    try:
        check(parser.parse_args().apk)
    except ValueError as error:
        parser.exit(1, f"FAIL: {error}\n")
    print("PASS: both packaged ARCore marker databases, diagnostic terrain, SHA-256 and support event contract")
