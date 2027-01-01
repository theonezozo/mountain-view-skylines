import contextlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
SKILL = ROOT / ".github/skills/city-to-skylines"
sys.path.insert(0, str(SKILL / "scripts"))
import area
import preflight


class AreaTests(unittest.TestCase):
    def test_osm_boxes_match_the_downloads_the_generator_recorded(self):
        shipped = json.loads((ROOT / "data/sources.json").read_text())
        count = len(shipped["osm_downloads"])
        split = round((count / area.GRID ** 2) ** 0.5)
        self.assertEqual(count, (area.GRID * split) ** 2, "the downloads are a 5 x 5 grid or a split of it")
        tiles = area.osm_tiles(*shipped["center"], split)
        self.assertEqual([tile["file"] for tile in tiles], [item["file"] for item in shipped["osm_downloads"]])
        self.assertEqual([tile["url"] for tile in tiles], [item["url"] for item in shipped["osm_downloads"]])
        for tile, item in zip(tiles, shipped["osm_downloads"]):
            for mine, recorded in zip(tile["bbox"], item["bbox"]):
                self.assertAlmostEqual(mine, recorded, places=9)

    def test_mountain_view_needs_the_two_elevation_tiles_the_generator_hard_codes(self):
        self.assertEqual([tile["name"] for tile in area.skadi_tiles(37.399, -122.079)], ["N37W123", "N37W122"])

    def test_elevation_tile_names_in_every_hemisphere(self):
        self.assertEqual(area.tile_name(-34, 151), "S34E151")
        self.assertEqual(area.tile_name(-1, -1), "S01W001")
        self.assertEqual(area.tile_name(0, 0), "N00E000")
        names = lambda lat, lon: [tile["name"] for tile in area.skadi_tiles(lat, lon)]
        self.assertEqual(names(-33.8688, 151.2093), ["S34E151"])
        self.assertEqual(names(-34.6037, -58.3816), ["S35W059"])
        self.assertEqual(names(51.5074, -0.1278), ["N51W001"])
        self.assertEqual(names(0.02, 0.02), ["S01W001", "S01E000", "N00W001", "N00E000"])
        self.assertTrue(area.skadi_tiles(-33.8688, 151.2093)[0]["url"].endswith("/skadi/S34/S34E151.hgt.gz"))

    def test_split_boxes_cover_the_same_ground(self):
        whole, split = area.osm_tiles(37.399, -122.079), area.osm_tiles(37.399, -122.079, 2)
        self.assertEqual(len(split), 100)
        for side in range(4):
            edge = min if side < 2 else max
            self.assertAlmostEqual(edge(t["bbox"][side] for t in whole), edge(t["bbox"][side] for t in split), places=9)

    def test_places_the_flat_projection_cannot_represent_are_refused(self):
        with self.assertRaises(ValueError):
            area.plan(90, 0)
        with self.assertRaises(ValueError):
            area.plan(-17.7, 179.95)
        self.assertTrue(any("SRTM" in warning for warning in area.plan(69.65, 18.96)["warnings"]))

    def test_lookup_reports_the_boundary_relation_and_how_much_of_the_play_area_it_fills(self):
        row = {"display_name": "Somewhere", "osm_type": "relation", "osm_id": 7, "lat": "37.0", "lon": "-122.0",
               "boundingbox": ["36.9", "37.1", "-122.1", "-121.9"]}
        [found] = area.lookup("somewhere", fetch=lambda url: [row])
        self.assertEqual((found["osm_type"], found["osm_id"]), ("relation", 7))
        self.assertEqual(found["height_km"], 22.3)


class FakeHost(preflight.Host):
    def __init__(self, home, commands, **facts):
        super().__init__(home)
        self.system, self.machine, self.version, self.python = "Darwin", "arm64", "14.5", (3, 11, 2)
        self.commands, self.free = commands, 100
        self.__dict__.update(facts)

    def run(self, *command):
        return self.commands.get(command, (1, ""))

    def free_gib(self, path):
        return self.free


class PreflightTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        root = Path(self.directory.name).resolve()
        self.home, self.repo = root / "home", root / "repo"
        managed = self.home / "Library/Application Support/Steam/steamapps/common/Cities_Skylines/Cities.app/Contents/Resources/Data/Managed"
        managed.mkdir(parents=True)
        for name in preflight.MANAGED:
            (managed / f"{name}.dll").write_bytes(b"")
        self.data = self.home / "Library/Application Support/Colossal Order/Cities_Skylines"
        (self.data / "Addons/Mods").mkdir(parents=True)
        (self.data / "userGameState.cgs").write_bytes(preflight.SETTINGS_MAGIC + b"settings")
        (self.repo / "scripts").mkdir(parents=True)
        (self.repo / "scripts/build_mod.py").write_text("")
        (self.repo / "mod").mkdir()
        compiler = self.repo / ".tools/dotnet/sdk/8.0.428/Roslyn/bincore"
        compiler.mkdir(parents=True)
        (compiler / "csc.dll").write_bytes(b"")
        (self.repo / ".tools/dotnet/dotnet").write_bytes(b"")
        (self.repo / ".venv/bin").mkdir(parents=True)
        (self.repo / ".venv/bin/python").write_bytes(b"")
        self.commands = {
            ("arch", "-x86_64", "/usr/bin/true"): (0, ""),
            ("launchctl", "managername"): (0, "Aqua"),
            ("pgrep", "-x", "steam_osx"): (0, "311"),
            (str(self.repo / ".venv/bin/python"), "-B", "-c", preflight.VENV_VERSION): (0, "python 3 11"),
            (str(self.repo / ".venv/bin/python"), "-B", "-c", preflight.VENV_IMPORTS): (0, ""),
        }

    def statuses(self, **facts):
        host = FakeHost(self.home, self.commands, **facts)
        return {item["id"]: item["status"] for item in preflight.collect(host, self.repo)}

    def test_a_ready_machine_has_no_failures_or_warnings(self):
        self.assertFalse({"FAIL", "WARN"} & set(self.statuses().values()))

    def test_a_running_game_blocks_the_installer(self):
        self.commands[("pgrep", "-x", "Cities")] = (0, "4242")
        self.assertEqual(self.statuses()["game-process"], "FAIL")

    def test_steam_must_be_running(self):
        del self.commands[("pgrep", "-x", "steam_osx")]
        self.assertEqual(self.statuses()["steam"], "FAIL")

    def test_a_missing_assembly_is_named(self):
        (self.home / "Library/Application Support/Steam/steamapps/common/Cities_Skylines/Cities.app/Contents/Resources"
         "/Data/Managed/Assembly-CSharp.dll").unlink()
        host = FakeHost(self.home, self.commands)
        found = {item["id"]: item for item in preflight.collect(host, self.repo)}
        self.assertEqual(found["assemblies"]["status"], "FAIL")
        self.assertIn("Assembly-CSharp", found["assemblies"]["detail"])

    def test_a_missing_sdk_gives_the_install_command(self):
        (self.repo / ".tools/dotnet/sdk/8.0.428/Roslyn/bincore/csc.dll").unlink()
        found = {item["id"]: item for item in preflight.collect(FakeHost(self.home, self.commands), self.repo)}
        self.assertEqual(found["dotnet"]["status"], "FAIL")
        self.assertIn("dotnet-install", found["dotnet"]["fix"])

    def test_apple_silicon_needs_rosetta_but_intel_does_not(self):
        del self.commands[("arch", "-x86_64", "/usr/bin/true")]
        self.assertEqual(self.statuses()["rosetta"], "FAIL")
        self.assertNotIn("rosetta", self.statuses(machine="x86_64"))

    def test_a_waiting_request_is_a_warning_that_names_its_mod(self):
        (self.data / "Addons/Mods/CityRecreation").mkdir()
        (self.data / "Addons/Mods/CityRecreation/request.txt").write_text("build")
        found = {item["id"]: item for item in preflight.collect(FakeHost(self.home, self.commands), self.repo)}
        self.assertEqual(found["pending-request"]["status"], "WARN")
        self.assertIn("CityRecreation", found["pending-request"]["detail"])

    def test_other_systems_stop_at_the_first_failure(self):
        found = preflight.collect(FakeHost(self.home, self.commands, system="Linux"), self.repo)
        self.assertEqual([(item["id"], item["status"]) for item in found], [("platform", "FAIL")])

    def found(self):
        return {item["id"]: item for item in preflight.collect(FakeHost(self.home, self.commands), self.repo)}

    def test_packages_must_import_with_the_repository_venv_that_every_command_uses(self):
        (self.repo / ".venv/bin/python").unlink()
        self.commands[(sys.executable, "-B", "-c", preflight.VENV_VERSION)] = (0, "python 3 11")
        self.commands[(sys.executable, "-B", "-c", preflight.VENV_IMPORTS)] = (0, "")
        item = self.found()["python-packages"]
        self.assertEqual(item["status"], "FAIL")
        self.assertIn(".venv", item["detail"])
        self.assertIn("python3 -m venv .venv", item["fix"])

    def venv_probes(self):
        python = str(self.repo / ".venv/bin/python")
        return (python, "-B", "-c", preflight.VENV_VERSION), (python, "-B", "-c", preflight.VENV_IMPORTS)

    def test_the_venv_must_run_a_python_the_generator_supports_whatever_else_is_wrong_with_it(self):
        version, imports = self.venv_probes()
        self.commands[version] = (0, "python 3 8")
        for imports_result in ((0, ""), (1, "")):  # an old interpreter is named even when its imports fail as well
            self.commands[imports] = imports_result
            item = self.found()["python-packages"]
            self.assertEqual(item["status"], "FAIL")
            self.assertIn("3.8", item["detail"])
            self.assertIn("venv --clear .venv", item["fix"])
        for output in ("", "3 11", "python x y"):  # no version line, or one that is not a version
            self.commands[version] = (0, output)
            self.assertEqual(self.found()["python-packages"]["status"], "FAIL")
        del self.commands[version]  # an interpreter that cannot be run at all
        item = self.found()["python-packages"]
        self.assertEqual(item["status"], "FAIL")
        self.assertIn("venv --clear .venv", item["fix"])

    def test_output_around_the_version_line_is_not_mistaken_for_it(self):
        version, _ = self.venv_probes()
        self.commands[version] = (0, "site banner 3 8\npython 3 11\nexit hook 2 7")
        self.assertEqual(self.found()["python-packages"]["status"], "PASS")

    def test_packages_that_do_not_import_get_the_pip_command_not_a_new_venv(self):
        _, imports = self.venv_probes()
        self.commands[imports] = (1, "")
        item = self.found()["python-packages"]
        self.assertEqual(item["status"], "FAIL")
        self.assertIn("pip install -r requirements.txt", item["fix"])
        self.assertNotIn("--clear", item["fix"])

    def write_cache(self, lat, lon, split=1, centre=(37.399, -122.079), row=0, col=0, downloader="shipped"):
        """Write one cached box of the `split` grid, and the downloader beside it: the shipped 5 x 5 loop, a declared
        OSM_SPLIT (an int), or a loop rewritten without declaring anything (None)."""
        source = f"CENTER_LAT = {centre[0]}\nCENTER_LON = {centre[1]}\n"
        if downloader == "shipped":
            source += "for row in range(5):\n    for col in range(5):\n        pass\n"
        elif downloader is not None:
            source += f"OSM_SPLIT = {downloader}\n"
        (self.repo / "scripts/fetch_geography.py").write_text(source)
        west, south, east, north = area.osm_tiles(lat, lon, split)[row * area.GRID * split + col]["bbox"]
        (self.repo / "data/cache").mkdir(parents=True, exist_ok=True)
        (self.repo / f"data/cache/osm-{row}-{col}.xml").write_text(
            f'<?xml version="1.0"?>\n<osm version="0.6">\n <bounds minlat="{south:.7f}" minlon="{west:.7f}" '
            f'maxlat="{north:.7f}" maxlon="{east:.7f}"/>\n</osm>\n')

    def test_a_cache_is_fine_when_it_is_empty_or_belongs_to_the_grid_the_downloader_iterates(self):
        self.assertEqual(self.found()["cache"]["status"], "PASS")
        self.write_cache(37.399, -122.079)
        item = self.found()["cache"]
        self.assertEqual((item["status"], "5 x 5" in item["detail"]), ("PASS", True))
        self.write_cache(37.399, -122.079, split=2, downloader=2)
        item = self.found()["cache"]
        self.assertEqual((item["status"], "10 x 10" in item["detail"]), ("PASS", True))

    def test_boxes_of_another_grid_than_the_downloaders_are_refused_even_for_the_right_city(self):
        # A split-1 download that failed half way, then a loop switched to split 2: the same file names would be
        # taken for boxes a quarter of the size.
        self.write_cache(37.399, -122.079, split=1, downloader=2)
        item = self.found()["cache"]
        self.assertEqual(item["status"], "FAIL")
        self.assertIn("split-1", item["detail"])
        self.assertIn("split 2", item["detail"])
        self.assertIn("osm-*.xml", item["fix"])
        self.write_cache(37.399, -122.079, split=2, downloader="shipped")
        self.assertEqual(self.found()["cache"]["status"], "FAIL")

    def test_two_grids_in_one_cache_are_refused(self):
        self.write_cache(37.399, -122.079)
        self.write_cache(37.399, -122.079, split=2, row=0, col=1)
        item = self.found()["cache"]
        self.assertEqual(item["status"], "FAIL")
        self.assertIn("more than one split", item["detail"])

    def test_a_downloader_whose_grid_cannot_be_told_is_a_warning_that_asks_for_a_declaration(self):
        self.write_cache(37.399, -122.079, downloader=None)
        item = self.found()["cache"]
        self.assertEqual(item["status"], "WARN")
        self.assertIn("OSM_SPLIT", item["fix"])
        for declared in (0, preflight.MAX_SPLIT + 1):  # a declaration out of range tells nothing either
            self.write_cache(37.399, -122.079, downloader=declared)
            self.assertEqual(self.found()["cache"]["status"], "WARN")
        self.write_cache(47.3769, 8.5417, centre=(37.399, -122.079), downloader=None)  # another city is still a FAIL
        self.assertEqual(self.found()["cache"]["status"], "FAIL")

    def test_tiles_cached_for_another_city_are_refused_before_the_downloader_reuses_them(self):
        self.write_cache(37.399, -122.079, centre=(47.3769, 8.5417))
        item = self.found()["cache"]
        self.assertEqual(item["status"], "FAIL")
        self.assertIn("mv data/cache", item["fix"])

    def test_no_tile_is_special_and_a_partial_download_of_the_right_area_is_fine(self):
        self.write_cache(37.399, -122.079, row=2, col=3)
        self.assertEqual(self.found()["cache"]["status"], "PASS")
        self.write_cache(37.399, -122.079, row=3, col=4)
        self.assertEqual(self.found()["cache"]["status"], "PASS")
        self.write_cache(47.3769, 8.5417, row=1, col=1)
        self.assertEqual(self.found()["cache"]["status"], "FAIL")

    def test_a_cache_that_cannot_be_read_is_a_warning(self):
        self.write_cache(37.399, -122.079)
        (self.repo / "data/cache/osm-0-0.xml").write_text("<osm/>")
        self.assertEqual(self.found()["cache"]["status"], "WARN")

    def test_unreadable_inputs_are_warnings_not_crashes(self):
        self.write_cache(37.399, -122.079)
        tile = self.repo / "data/cache/osm-0-0.xml"
        tile.write_text('<osm><bounds minlat="." minlon="1" maxlat="2" maxlon="3"/></osm>')  # not numbers
        self.assertEqual(self.found()["cache"]["status"], "WARN")
        tile.unlink()
        tile.mkdir()  # a tile that cannot be opened as a file
        self.assertEqual(self.found()["cache"]["status"], "WARN")
        self.write_cache(37.399, -122.079, row=1, col=1)  # one good tile beside the unreadable one: still a WARN
        self.assertEqual(self.found()["cache"]["status"], "WARN")
        downloader = self.repo / "scripts/fetch_geography.py"
        for unreadable in (b"\xff\xfe\x00", None):  # not text, and not a file
            downloader.unlink() if downloader.is_file() else downloader.rmdir()
            if unreadable is None:
                downloader.mkdir()
            else:
                downloader.write_bytes(unreadable)
            self.assertEqual(self.found()["cache"]["status"], "WARN")

    def test_running_the_checks_leaves_no_bytecode_beside_the_scripts(self):
        with tempfile.TemporaryDirectory() as folder:
            scripts = Path(folder) / "scripts"
            shutil.copytree(SKILL / "scripts", scripts, ignore=shutil.ignore_patterns("__pycache__"))
            environment = {key: value for key, value in os.environ.items() if key != "PYTHONDONTWRITEBYTECODE"}
            subprocess.run([sys.executable, str(scripts / "preflight.py"), "--repo", folder], env=environment,
                           capture_output=True, timeout=120)
            self.assertEqual(sorted(path.name for path in scripts.rglob("*.pyc")), [])

    def test_exit_status_and_json_follow_the_failures(self):
        def run(*arguments):
            out = io.StringIO()
            with patch.object(preflight, "Host", lambda: FakeHost(self.home, self.commands)):
                with contextlib.redirect_stdout(out):
                    return preflight.main(["--repo", str(self.repo), *arguments]), out.getvalue()
        status, text = run("--json")
        self.assertEqual(status, 0)
        self.assertEqual({item["status"] for item in json.loads(text)} - {"PASS", "INFO"}, set())
        self.commands[("pgrep", "-x", "Cities")] = (0, "4242")
        self.assertEqual(run()[0], 1)


class SkillTests(unittest.TestCase):
    def pages(self):
        return [SKILL / "SKILL.md", *sorted((SKILL / "references").glob("*.md")), ROOT / "docs/build-your-own-city.md"]

    def test_frontmatter_follows_the_agent_skills_specification(self):
        text = (SKILL / "SKILL.md").read_text()
        header = re.match(r"---\n(.*?)\n---\n", text, re.S).group(1)
        fields = dict(re.findall(r"^([a-z-]+):\s*(.*)$", header, re.M))
        self.assertEqual(fields["name"], SKILL.name)
        self.assertRegex(fields["name"], r"^[a-z0-9]+(-[a-z0-9]+)*$")
        self.assertLessEqual(len(fields["name"]), 64)
        self.assertTrue(0 < len(fields["description"].strip('"')) <= 1024)
        self.assertLessEqual(len(fields["compatibility"].strip('"')), 500)
        self.assertEqual(fields["license"], "MIT")
        self.assertNotIn("allowed-tools", fields)
        self.assertLess(len(text.splitlines()), 500)

    @staticmethod
    def anchors(page):
        """GitHub's heading slugs: lower case, punctuation dropped, spaces turned into hyphens."""
        headings = re.findall(r"^#{1,6}\s+(.*?)\s*$", page.read_text(), re.M)
        return {re.sub(r"[^\w\s-]", "", heading.lower()).strip().replace(" ", "-") for heading in headings}

    def test_links_and_named_repository_files_exist(self):
        for page in self.pages():
            text = page.read_text()
            for target, fragment in re.findall(r"\]\(([^)#\s]*)(?:#([^)\s]*))?\)", text):
                if target.startswith(("http://", "https://", "mailto:")):
                    continue
                linked = page.parent / target if target else page
                self.assertTrue(linked.exists(), f"{page.name} links to missing {target}")
                if fragment and linked.suffix == ".md":
                    self.assertIn(fragment, self.anchors(linked), f"{page.name} links to missing anchor {target}#{fragment}")
            for named in set(re.findall(r"`((?:scripts|mod|tests|docs)/[A-Za-z0-9_./-]+\.(?:py|cs|md))`", text)):
                self.assertTrue((ROOT / named).exists(), f"{page.name} names missing {named}")

    def test_every_symbol_the_adaptation_table_names_is_still_in_its_file(self):
        text = (SKILL / "references/adapting-to-a-new-city.md").read_text()
        checked = 0
        for row in re.findall(r"^\|\s*`((?:scripts|mod)/[^`]+)`\s*\|(.*)$", text, re.M):
            source = (ROOT / row[0]).read_text()
            for symbol in re.findall(r"`([A-Za-z_][A-Za-z0-9_]*)(?:\(\))?`", row[1]):
                checked += 1
                self.assertRegex(source, rf"\b{re.escape(symbol)}\b", f"{row[0]} no longer mentions {symbol}")
        self.assertGreater(checked, 20)


if __name__ == "__main__":
    unittest.main()
