"""Tests of scripts/check_api.py: which release a build is compared with, and which breaks it lets through."""

import sys, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parents[1]))
from check_api import BREAKS, is_patch, moniker, problems, read_breaks, release_before

GONE = ("HultUI.Core", "CP0002", "M:HultUI.Core.Box.Old(System.Int32,System.Boolean)")
LINE = " ".join(GONE)


class CheckApi(unittest.TestCase):
    PUBLISHED = ["0.1.0-preview.9", "0.1.0-preview.10", "0.2.0", "0.2.1", "0.3.0-preview.1", "0.3.0"]

    def test_the_release_before(self):
        for version, before in (("0.0.0-ci.812", "0.3.0"), ("0.1.0-preview.10", "0.1.0-preview.9"), ("0.2.0", "0.1.0-preview.10"),
                                ("0.2.2", "0.2.1"), ("0.3.0", "0.3.0-preview.1"), ("0.4.0", "0.3.0")):
            self.assertEqual(release_before(version, self.PUBLISHED), before, version)
        self.assertIsNone(release_before("0.1.0-preview.1", self.PUBLISHED))

    def test_a_break_must_be_listed(self):
        for version in ("0.0.0-ci.812", "0.3.0"):
            self.assertIn(LINE, problems(version, "0.2.1", {GONE}, set())[0])
            self.assertEqual(problems(version, "0.2.1", {GONE}, {GONE}), [])
            self.assertEqual(problems(version, "0.2.1", set(), set()), [])

    def test_a_patch_release_breaks_nothing_listed_or_not(self):
        self.assertIn("patch", problems("0.2.2", "0.2.1", {GONE}, {GONE})[0])
        self.assertEqual([is_patch(*v) for v in (("0.2.1", "0.2.0"), ("0.3.0", "0.2.9"), ("0.2.0", "0.2.0-preview.1"), ("1.0.0", "0.9.0"))],
                         [True, False, False, False])

    def test_a_listed_break_that_is_none(self):
        self.assertIn(LINE, problems("0.3.0", "0.2.1", set(), {GONE})[0])

    def test_reading_the_list(self):
        self.assertEqual(read_breaks(f"# why\n\n[0.2.1]\n{LINE}\n[0.3.0]\n"), {"0.2.1": {GONE}, "0.3.0": set()})
        for wrong in (LINE, "[0.2.1]\nHultUI.Core CP0002"):
            self.assertRaises(ValueError, read_breaks, wrong)
        read_breaks(Path(BREAKS).read_text("utf-8"))

    def test_monikers(self):
        self.assertEqual(moniker("net11.0"), ".NETCoreApp,Version=v11.0")
        self.assertEqual(moniker("net11.0-android36.1"), ".NETCoreApp,Version=v11.0+Android,Version=36.1")


if __name__ == "__main__":
    unittest.main()
