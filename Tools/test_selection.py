"""Regression checks for the test selector. Run with python Tools/test_selection.py."""
import contextlib
import io
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import run_tests as runner


class SelectionTests(unittest.TestCase):
    def test_routes(self):
        for path, expected in {
            runner.RULES + "Board/Movement.cs": {"Movement"},
            runner.RULES + "Board/Battlefield.cs": {"Board"},
            runner.RULES + "Board/BattleSetup.cs": {"Board"},
            runner.RULES + "Combat/Vitals.cs": {"Combat"},
            runner.TESTS + "BattleSetupTests.cs": {"Board"},
            runner.TESTS + "BattleSetupTests.cs.meta": {"Board"},
            runner.TESTS + "CampaignTests.cs": {"Campaign"},
            "Content/Campaign-Fields.json": {"Campaign", "fields", "progression"},
            "Content/Account-Progression.json": {"progression"},
            "Prototypes/Campaign/Campaign-Map-FA.html": {"fields"},
            "Docs/GDD-FA.md": set(),
            "Client/Assets/Game/Runtime/App/Shared.cs": runner.ALL,
            "DotNet/Rules/Game.Rules.csproj": runner.ALL,
        }.items():
            with self.subTest(path=path):
                self.assertEqual(expected, runner.select([path]))

    def test_combined_changes_share_one_dotnet_run(self):
        checks = runner.select([runner.RULES + "Board/Movement.cs", runner.RULES + "Combat/Vitals.cs"])
        cmd, = runner.commands(checks)
        self.assertIn("TestCategory=Combat|TestCategory=Movement", cmd)
        self.assertIn("RunConfiguration.TreatNoTestsAsError=true", cmd)
        self.assertEqual({"Board", "fields", "progression"}, runner.select([
            runner.RULES + "Board/Battlefield.cs", "Content/Campaign-Fields.json"]))
        self.assertEqual({"Board", "Combat"}, runner.select([
            runner.TESTS + "BattleSetupTests.cs", runner.RULES + "Board/Movement.cs",
            runner.RULES + "Combat/Vitals.cs", runner.TESTS + "CampaignTests.cs"]))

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
                self.assertEqual(0, invoke("--changed", str(source)))
                run.return_value.returncode = 1
                self.assertEqual(1, invoke())
                self.assertEqual(baseline, state.read_bytes())
                run.return_value.returncode = 0
                self.assertEqual(0, invoke())
                self.assertNotEqual(baseline, state.read_bytes())
                source.unlink()
                self.assertEqual(0, invoke())
                self.assertIn("TestCategory=Combat", run.call_args.args[0])


if __name__ == "__main__":
    unittest.main()
