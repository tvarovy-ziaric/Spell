"""Regression for the two physical marker sizes and immutable A/B artwork."""
from pathlib import Path
import re
import struct
import unittest
from uuid import UUID

from PIL import Image

ASSETS = Path(__file__).resolve().parents[2] / "client-unity/Assets/Spell"


def guid_from_pair(low, high):
    return UUID(bytes_le=struct.pack("<QQ", int(low), int(high))).hex


class BoardArtworkTests(unittest.TestCase):
    def test_artwork_and_reference_size(self):
        for printed in (False, True):
            library = "SpellBoards" if printed else "SpellHandBoards"
            source = (ASSETS / f"Resources/{library}.asset").read_text(encoding="utf-8")
            images = source.split("  - m_SerializedGuid:")[1:]
            self.assertEqual(len(images), 2)
            for i, record in enumerate(images):
                with self.subTest(library=library, board=i):
                    name = ("board-" if printed else "hand-") + str(i)
                    self.assertIn(f"m_Name: {name}\n", record)
                    texture = ASSETS / f"Markers/{name}.png"
                    guid = re.search(r"guid: ([0-9a-f]{32})", texture.with_suffix(".png.meta").read_text())[1]
                    pair = re.search(r"m_SerializedTextureGuid:\s*m_GuidLow: (\d+)\s*m_GuidHigh: (\d+)", record)
                    self.assertEqual(guid_from_pair(*pair.groups()), guid)
                    with Image.open(texture) as image:
                        pixels = image.convert("L")
                    width = pixels.width
                    self.assertEqual(width, pixels.height)
                    first, last = (184, 456) if printed else (width//10, width*9//10)
                    side = float(re.search(r"m_Size: \{x: ([.\d]+)", record)[1])
                    self.assertAlmostEqual(side*(last-first)/width, .068 if printed else .16)
                    # Compare all 64 cell centres (including the black outline) with the original ID.
                    with Image.open(ASSETS / f"Markers/board-{i}.png") as reference:
                        original = reference.convert("L")
                    for y in range(8):
                        for x in range(8):
                            px = first + int((x+.5)*(last-first)/8)
                            py = first + int((y+.5)*(last-first)/8)
                            self.assertEqual(pixels.getpixel((px,py)) < 128,
                                             original.getpixel((201+x*34,201+y*34)) < 128)
                    self.assertGreater(pixels.getpixel((first-4, width//2)), 200)
                    self.assertLess(pixels.getpixel((first+4, width//2)), 55)
                    self.assertLess(pixels.getpixel((last-4, width//2)), 55)
                    self.assertGreater(pixels.getpixel((last+4, width//2)), 200)
