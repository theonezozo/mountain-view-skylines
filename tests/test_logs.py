import csv
import gzip
import io
import os
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "scripts"))
from logs import INDEX, archive, compact_file, compact_lines

TRAILER = "(Filename: /Users/builduser/buildslave/unity/build/artifacts/generated/common/runtime/DebugBindings.gen.cpp Line: 51)\n"


def record(message):
    return f"{message}\n \n{TRAILER}\n"


def exception(name):
    return (f"{name}: boom\n  at Mod.Run () [0x00000] in <filename unknown>:0 \n"
            "UnityEngine.Debug:LogException(Exception)\n \n(Filename:  Line: -1)\n\n")


def compact(text, **options):
    out = []
    stats = compact_lines(io.BytesIO(text.encode()), out.append, **options)
    return b"".join(out).decode(), stats


def kept(text):
    return [line for line in text.splitlines() if not line.startswith("[logs.py]")]


class CompactionTests(unittest.TestCase):
    def test_repeated_records_keep_the_first_copies_and_count_the_rest(self):
        text, stats = compact("start\n" + record("The image effect has been disabled") * 10 + record("done"))
        messages = [line for line in kept(text) if line.strip() and not line.startswith("(Filename")]
        self.assertEqual(messages, ["start"] + ["The image effect has been disabled"] * 3 + ["done"])
        self.assertEqual((stats.records, stats.omitted, stats.omitted_lines), (12, 7, 28))
        self.assertIn("7 x The image effect has been disabled (first omitted at original line 14)", text)

    def test_plain_lines_between_records_neither_hide_repeats_nor_get_lost(self):
        shader = record("The shader is not supported")
        log = "".join(shader + (f"GfxDevice: creating device {n}\n" if n % 2 else "") for n in range(8))
        text, _ = compact(log + "no newline at the end")
        lines = kept(text)
        self.assertEqual(lines.count("The shader is not supported"), 3)
        self.assertEqual([line for line in lines if line.startswith("GfxDevice")],
                         [f"GfxDevice: creating device {n}" for n in (1, 3, 5, 7)])
        self.assertEqual(lines[-1], "no newline at the end")

    def test_exceptions_stay_whole(self):
        crash = exception("NullReferenceException")
        text, stats = compact("GfxDevice: creating device client\n" + crash * 5 + exception("IOException"))
        self.assertEqual(text.count(crash), 3)
        self.assertEqual(text.count(exception("IOException")), 1)
        self.assertEqual((stats.omitted, stats.omitted_lines), (2, 2 * len(crash.splitlines())))

    def test_records_beyond_the_table_limit_are_always_kept(self):
        text, stats = compact(record("tracked") * 5 + record("untracked") * 5, max_keys=1)
        self.assertEqual(kept(text).count("tracked"), 3)
        self.assertEqual(kept(text).count("untracked"), 5)
        self.assertEqual(stats.untracked, 5)

    def test_compact_file_rewrites_a_file_once_and_keeps_its_time(self):
        with tempfile.TemporaryDirectory() as folder:
            for name, opener in (("a.log", open), ("b.log.gz", gzip.open)):
                path = Path(folder) / name
                with opener(path, "wb") as stream:
                    stream.write((record("noise") * 6).encode())
                os.utime(path, (1_000_000_000, 1_000_000_000))
                self.assertEqual(compact_file(path).omitted, 3)
                with opener(path, "rb") as stream:
                    self.assertTrue(stream.readline().startswith(b"[logs.py] compacted log:"))
                self.assertEqual(path.stat().st_mtime, 1_000_000_000)
                self.assertIsNone(compact_file(path))
            self.assertEqual(sorted(p.name for p in Path(folder).iterdir()), ["a.log", "b.log.gz"])


class ArchiveTests(unittest.TestCase):
    def build(self, folder, files):
        build = Path(folder)
        for age, (name, data) in enumerate(files.items()):
            path = build / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(data)
            os.utime(path, (1_000_000_000 - age * 100, 1_000_000_000 - age * 100))
        return build

    def test_recent_logs_are_compacted_and_each_old_log_is_stored_once(self):
        noise = record("noise").encode() * 40
        with tempfile.TemporaryDirectory() as folder:
            build = self.build(folder, {"new.log": noise + b"new\n", "old.log": noise + b"old\n",
                                        "sub/same.log": noise + b"old\n", "dump.txt": b"samples\n" * 20})
            archive(build, recent=1, min_size=1, say=lambda _: None)
            self.assertTrue((build / "new.log").read_bytes().startswith(b"[logs.py] compacted log:"))
            for name in ("old.log", "sub/same.log", "dump.txt"):
                self.assertFalse((build / name).exists(), name)
            with open(build / "archive" / INDEX, newline="") as stream:
                rows = {row["source"]: row for row in csv.DictReader(stream, delimiter="\t")}
            self.assertEqual(sorted(rows), ["dump.txt", "old.log", "sub/same.log"])
            self.assertEqual(rows["old.log"]["omitted_records"], "37")
            self.assertEqual(rows["sub/same.log"]["duplicate_of"], rows["old.log"]["archive"])
            self.assertEqual(rows["sub/same.log"]["archive"], "")
            with gzip.open(build / rows["old.log"]["archive"], "rb") as stream:
                self.assertTrue(stream.read().startswith(b"[logs.py] compacted log:"))
            with gzip.open(build / rows["dump.txt"]["archive"], "rb") as stream:
                self.assertEqual(stream.read(), b"samples\n" * 20)

            archive(build, recent=1, min_size=1, say=lambda _: None)
            with open(build / "archive" / INDEX, newline="") as stream:
                self.assertEqual(len(list(csv.DictReader(stream, delimiter="\t"))), 3)

    def test_the_original_survives_a_failed_verification(self):
        original = record("noise").encode() * 10
        with tempfile.TemporaryDirectory() as folder:
            build = self.build(folder, {"old.log": original})
            with patch("logs.verify", side_effect=RuntimeError("corrupt")):
                with self.assertRaises(RuntimeError):
                    archive(build, recent=0, min_size=1, say=lambda _: None)
            self.assertEqual((build / "old.log").read_bytes(), original)
            self.assertEqual([path for path in (build / "archive").rglob("*") if path.is_file()], [])


if __name__ == "__main__":
    unittest.main()
