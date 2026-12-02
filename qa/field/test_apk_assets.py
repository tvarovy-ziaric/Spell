"""Verify the allowlist embedded in the Android export."""

import unittest
from io import BytesIO
from zipfile import ZipFile

from check_apk_assets import SUPPORT_EVENTS, check_support_events


class SupportEventAssetTests(unittest.TestCase):
    def check_export(self, content):
        memory = BytesIO()
        with ZipFile(memory, "w") as archive:
            if content is not None:
                archive.writestr("assets/support-events-v1.txt", content)
        with ZipFile(memory) as archive:
            check_support_events(archive)

    def test_lf_and_crlf(self):
        content = SUPPORT_EVENTS.read_bytes().replace(b"\r\n", b"\n")
        self.check_export(content)
        self.check_export(content.replace(b"\n", b"\r\n"))

    def test_missing_contract(self):
        with self.assertRaisesRegex(ValueError, "Missing support event contract in APK"):
            self.check_export(None)

    def test_changed_contract(self):
        with self.assertRaisesRegex(ValueError, "differs from contracts/support-events-v1"):
            self.check_export(SUPPORT_EVENTS.read_bytes() + b"unexpected_event\n")
