"""Regression checks for the test selector. Run with python Tools/test_selection.py."""
import contextlib
import io
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch
from xml.etree import ElementTree

import run_tests as runner


class SelectionTests(unittest.TestCase):
    def test_routes(self):
        for path, expected in {
            runner.RULES + "Board/Movement.cs": {"Movement"},
            runner.RULES + "Board/Battlefield.cs": {"Board", "App"},
            runner.RULES + "Board/BattleSetup.cs.meta": {"Board", "App"},
            runner.RULES + "Combat/Vitals.cs": {"Combat", "App"},
            runner.TESTS + "CombatTests.cs": {"Combat"},
            runner.TESTS + "BattleSetupTests.cs": {"Board"},
            runner.TESTS + "BattleSetupTests.cs.meta": {"Board"},
            runner.TESTS + "CampaignTests.cs": {"Campaign"},
            "Content/Campaign-Fields.json": {"Campaign", "fields", "progression"},
            "Content/Account-Progression.json": {"progression"},
            "Prototypes/Campaign/Campaign-Map-FA.html": {"fields"},
            "Docs/GDD-FA.md": set(),
            runner.APP + "Shared.cs": {"App"},
            runner.APP + "Board/Removed.cs.meta": {"App"},
            runner.APP_TESTS + "BattlefieldReaderTests.cs": {"App"},
            runner.APP_TESTS.rstrip("/") + ".meta": {"App"},
            runner.APP + "Game.App.asmdef.meta": {"App", "selector"},
            runner.APP_TESTS + "Game.App.Tests.asmdef": {"App", "selector"},
            runner.APP_PROJECT: {"App", "selector"},
            "DotNet/App/Game.App.csproj": {"App", "selector"},
            runner.APP + "Unknown.asmref": runner.ALL,
            runner.RULES + "NewSystem.cs": runner.ALL,
            "DotNet/Rules/Game.Rules.csproj": runner.ALL,
            "Tools/run_tests.py": runner.ALL,
        }.items():
            with self.subTest(path=path):
                self.assertEqual(expected, runner.select([path]))

    def test_dotnet_filters_stay_in_their_own_project(self):
        app = runner.APP + "BattlefieldReader.cs"
        test = runner.APP_TESTS + "ArchitectureTests.cs"
        movement = runner.RULES + "Board/Movement.cs"
        vitals = runner.RULES + "Combat/Vitals.cs"
        board = runner.RULES + "Board/BattleSetup.cs"
        app_run = (runner.APP_PROJECT, "TestCategory=App")
        for paths, expected in [
            ([app], [app_run]),
            ([test], [app_run]),
            ([movement], [(runner.PROJECT, "TestCategory=Movement")]),
            ([board], [(runner.PROJECT, "TestCategory=Board"), app_run]),
            ([app, test, movement, vitals], [(runner.PROJECT, "TestCategory=Combat|TestCategory=Movement"), app_run]),
            ([app, board, movement, vitals], [(runner.PROJECT, "TestCategory=Board|TestCategory=Combat"), app_run]),
        ]:
            with self.subTest(paths=paths):
                commands = list(runner.commands(runner.select(paths)))
                self.assertEqual(expected, [(c[2], c[c.index("--filter") + 1]) for c in commands])
                for cmd in commands:
                    self.assertIn("RunConfiguration.TreatNoTestsAsError=true", cmd)

    def test_board_includes_movement_and_campaign(self):
        self.assertEqual({"Board", "App", "fields", "progression"}, runner.select([
            runner.RULES + "Board/Battlefield.cs", "Content/Campaign-Fields.json"]))
        self.assertEqual({"Board", "Combat", "App"}, runner.select([
            runner.TESTS + "BattleSetupTests.cs", runner.RULES + "Board/Movement.cs",
            runner.RULES + "Combat/Vitals.cs", runner.TESTS + "CampaignTests.cs"]))

    def test_unknown_impact_runs_whole_solution_once(self):
        checks = runner.select([runner.APP + "Removed.cs", "Tools/unknown.py"])
        self.assertEqual(runner.ALL, checks)
        cmd, = [c for c in runner.commands(checks) if c[0] == "dotnet"]
        self.assertEqual("FantasyTactics.slnx", cmd[2])
        self.assertNotIn("--filter", cmd)
        self.assertIn("RunConfiguration.TreatNoTestsAsError=true", cmd)
        projects = {p.get("Path") for p in ElementTree.parse(runner.ROOT / cmd[2]).iter("Project")}
        self.assertTrue({runner.PROJECT, runner.APP_PROJECT} <= projects)

    def test_project_references_match_selective_dependencies(self):
        # Unused assembly references do not appear in the compiled DLLs.
        for module, dependencies in {
            "Rules": [], "App": ["Game.Rules"], "View": ["Game.App"], "Adapters": ["Game.App"],
            "Rules.Tests": ["Game.Rules"], "App.Tests": ["Game.App"],
        }.items():
            folder = "Tests/EditMode" if module.endswith(".Tests") else "Runtime"
            path = runner.ROOT / "Client/Assets/Game" / folder / module.split(".")[0] / f"Game.{module}.asmdef"
            assembly = json.loads(path.read_text(encoding="utf-8-sig"))
            references = assembly.get("references", [])
            self.assertCountEqual(dependencies, [r for r in references if r.startswith("Game.")], module)
            if module in {"Rules", "App"}:
                self.assertCountEqual(dependencies, references)
                self.assertTrue(assembly["noEngineReferences"])
                self.assertTrue(assembly["overrideReferences"])
                self.assertFalse(assembly.get("precompiledReferences"))
            if module in {"Rules", "App", "Rules.Tests", "App.Tests"}:
                project = runner.ROOT / "DotNet" / module / f"Game.{module}.csproj"
                refs = ElementTree.parse(project).iter("ProjectReference")
                self.assertCountEqual(dependencies, [Path(r.get("Include")).stem for r in refs])

    def test_snapshot_tracks_app_sources_definitions_projects_and_metadata(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            paths = [runner.APP + "Board/Field.cs", runner.APP_TESTS + "Example.cs",
                     runner.APP + "Game.App.asmdef", runner.APP_TESTS + "Game.App.Tests.asmdef"]
            paths += [p + ".meta" for p in paths]
            paths += [runner.APP.rstrip("/") + ".meta", runner.APP_TESTS.rstrip("/") + ".meta",
                      "DotNet/App/Game.App.csproj", runner.APP_PROJECT]
            for name in paths + ["DotNet/App/obj/generated.cs"]:
                path = runner.ROOT / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.touch()
            self.assertCountEqual(paths, runner.snapshot())

    def test_failure_preview_and_partial_run_do_not_hide_changes(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            state = root / "last-passed.json"
            source = root / runner.RULES / "Combat/Vitals.cs"
            source.parent.mkdir(parents=True)
            source.write_text("before")
            with patch.object(runner, "ROOT", root), patch.object(runner, "STATE", state), \
                    patch.object(runner.subprocess, "run") as run, contextlib.redirect_stdout(io.StringIO()):
                def invoke(*args):
                    with patch("sys.argv", ["run_tests.py", *args]):
                        return runner.main()

                run.return_value.returncode = 0
                state.write_text("{bad json")
                self.assertEqual(0, invoke())
                self.assertIn("FantasyTactics.slnx", run.call_args.args[0])
                baseline = state.read_bytes()
                run.reset_mock()
                self.assertEqual(0, invoke())
                source.write_text("after")
                self.assertEqual(0, invoke("--plan"))
                run.assert_not_called()
                self.assertEqual(baseline, state.read_bytes())
                self.assertEqual(0, invoke("--changed", str(source)))
                self.assertEqual(baseline, state.read_bytes())
                run.side_effect = [subprocess.CompletedProcess([], 0), subprocess.CompletedProcess([], 1)]
                self.assertEqual(1, invoke())
                self.assertIn(runner.APP_PROJECT, run.call_args.args[0])
                self.assertEqual(baseline, state.read_bytes())
                run.side_effect = None
                self.assertEqual(0, invoke())
                self.assertNotEqual(baseline, state.read_bytes())
                source.unlink()
                run.reset_mock()
                self.assertEqual(0, invoke())
                self.assertEqual([runner.PROJECT, runner.APP_PROJECT], [c.args[0][2] for c in run.call_args_list])

    def test_deleted_app_test_still_selects_app(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            state = root / "last-passed.json"
            state.write_text(json.dumps({runner.APP_TESTS + "Deleted.cs": "old"}))
            with patch.object(runner, "ROOT", root), patch.object(runner, "STATE", state), \
                    patch.object(runner.subprocess, "run") as run, patch("sys.argv", ["run_tests.py"]), \
                    contextlib.redirect_stdout(io.StringIO()):
                run.return_value.returncode = 0
                self.assertEqual(0, runner.main())
                run.assert_called_once()
                self.assertIn(runner.APP_PROJECT, run.call_args.args[0])


if __name__ == "__main__":
    unittest.main()
