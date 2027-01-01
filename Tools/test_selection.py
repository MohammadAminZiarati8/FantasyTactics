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
            runner.RULES + "Board/Movement.cs": {"Movement", "App", "ContentLoad", "BattleInput"},
            runner.APP + "MovementQuery.cs": {"App", "BattleInput"},
            runner.RULES + "Board/Battlefield.cs": {"Board", "App", "ContentLoad", "GridView", "BattleInput"},
            runner.RULES + "Board/BattleSetup.cs.meta": {"Board", "App", "ContentLoad", "GridView", "BattleInput"},
            runner.RULES + "Combat/Vitals.cs": {"Combat", "App", "ContentLoad", "GridView", "BattleInput"},
            runner.TESTS + "CombatTests.cs": {"Combat"},
            runner.TESTS + "BattleSetupTests.cs": {"Board"},
            runner.TESTS + "BattleSetupTests.cs.meta": {"Board"},
            runner.TESTS + "CampaignTests.cs": {"Campaign"},
            "Content/Campaign-Fields.json": {"Campaign", "Session", "fields", "progression", "ContentLoad", "GridView", "BattleInput"},
            "Content/Account-Progression.json": {"progression"},
            "Prototypes/Campaign/Campaign-Map-FA.html": {"fields"},
            "Docs/GDD-FA.md": set(),
            runner.APP + "Shared.cs": {"App"},
            runner.APP + "Board/Removed.cs.meta": {"App"},
            runner.APP_TESTS + "BattlefieldReaderTests.cs": {"App"},
            runner.APP_TESTS.rstrip("/") + ".meta": {"App"},
            runner.APP + "Game.App.asmdef.meta": {"App", "selector", "ContentLoad", "GridView", "BattleInput"},
            runner.APP + "BattlefieldDefinition.cs": {"App", "ContentLoad", "GridView", "BattleInput"},
            runner.APP + "BattlefieldReader.cs.meta": {"App", "ContentLoad", "GridView", "BattleInput"},
            runner.APP + "BattlefieldView.cs": {"App", "ContentLoad", "GridView", "BattleInput"},
            runner.APP_TESTS + "Game.App.Tests.asmdef": {"App", "selector"},
            runner.APP_PROJECT: {"App", "selector"},
            "DotNet/App/Game.App.csproj": {"App", "selector"},
            runner.APP + "Unknown.asmref": runner.ALL,
            runner.EDITOR + "Unknown.asmref": runner.ALL,
            runner.ADAPTERS + "New.asmdef.meta": runner.ALL,
            runner.VIEW + "Unknown.asmref": runner.ALL,
            runner.BATTLE_ASSETS + "Unknown.new": runner.ALL,
            runner.RULES + "NewSystem.cs": runner.ALL,
            "DotNet/Rules/Game.Rules.csproj": runner.ALL,
            "Tools/run_tests.py": runner.ALL,
        }.items():
            with self.subTest(path=path):
                self.assertEqual(expected, runner.select([path]))

    def test_session_sources_content_and_mixed_project_filters(self):
        for folder in (runner.SESSION, runner.SESSION_TESTS):
            for path in (folder.rstrip("/") + ".meta", folder + "Deleted.cs.meta", folder + "New.cs"):
                checks = runner.select([path])
                self.assertEqual({"Session", "ContentLoad"} if folder == runner.SESSION else {"Session"}, checks)
                self.assertEqual([runner.dotnet(runner.APP_PROJECT, ["Session"])], list(runner.commands(checks)))
        for source in ("BattleContent", "BattleJson", "ContentJson", "InMemoryBattleStore", "CampaignContent"):
            checks = runner.select([runner.ADAPTERS + source + ".cs.meta"])
            self.assertTrue({"Session", "selector", "ContentLoad"} <= checks)
        paths = ["Content/Battle-Catalog.json", "Content/Tutorial-Opening.json",
                 runner.SESSION + "BattleSession.cs", runner.ADAPTERS + "BattleJson.cs.meta",
                 runner.BOOTSTRAP + "CampaignBootstrap.cs", runner.EDITOR + "CampaignBuildProcessor.cs.meta"]
        checks = runner.select(paths)
        self.assertTrue(runner.UNITY <= checks)
        self.assertEqual([runner.dotnet(runner.PROJECT, ["Cards", "Tutorial"]),
                          runner.dotnet(runner.APP_PROJECT, ["Session"])],
                         [cmd for cmd in runner.commands(checks) if cmd[0] == "dotnet"])
        for path, group in [(paths[0], "Cards"), (paths[1], "Tutorial")]:
            self.assertEqual({group, "Session", "ContentLoad"}, runner.select([path]))
        self.assertEqual({"App", "ContentLoad"}, runner.select([paths[2], runner.APP_TESTS + "ArchitectureTests.cs"]))

    def test_save_json_and_legacy_fixture_stay_in_app_and_include_session_dependencies(self):
        source = runner.ADAPTERS + "BattleSaveJson.cs"
        fixture = "DotNet/App.Tests/Fixtures/BattleSave.v1.json"
        self.assertIn(runner.ROOT / fixture, set(runner.inputs()))
        for path in (fixture, runner.SESSION_TESTS + "PersistenceTests.cs",
                     runner.SESSION_TESTS + "PersistenceDeleted.cs.meta", source, source + ".meta"):
            checks = runner.select([path])
            expected = {"Persistence"}
            if path.startswith(runner.ADAPTERS):
                expected.update(["selector", "ContentLoad"])
            self.assertEqual(expected, checks)
            self.assertEqual([runner.dotnet(runner.APP_PROJECT, ["Persistence"])],
                             [cmd for cmd in runner.commands(checks) if cmd[0] == "dotnet"])
        cases = ((runner.SESSION + "SavedState.cs", ["Session"]),
                 (runner.BATTLE + "BattleState.Restore.cs", ["Session"]),
                 (runner.APP_TESTS + "ArchitectureTests.cs", ["App"]),
                 (runner.ADAPTERS + "LocalGameBackend.cs", ["BackendContract", "Persistence"]))
        for path, groups in cases:
            checks = runner.select([source, path, fixture])
            self.assertEqual([runner.dotnet(runner.APP_PROJECT, groups)],
                             [cmd for cmd in runner.commands(checks) if runner.APP_PROJECT in cmd])
        self.assertEqual(runner.ALL, runner.select([source, runner.APP + "Unknown.asmref"]))

    def test_backend_contract_includes_deployment_and_stays_in_app(self):
        adapter = runner.ADAPTERS + "LocalGameBackend.cs"
        sources = [runner.SESSION + name + ".cs" for name in ("DeploymentPlan", "IGameBackend")]
        tests = [runner.SESSION_TESTS + name + ".cs" for name in ("DeploymentTests", "BackendContractTests")]
        for path in [adapter, *sources, *tests]:
            # The P17 fixture also constructs its inputs through the shared request and deployment types.
            expected = {"Session"} if path in sources else {"BackendContract"}
            if path not in tests:
                expected.add("ContentLoad")
            if path == adapter:
                expected.add("selector")
            for suffix in ("", ".meta"):
                with self.subTest(path=path + suffix):
                    checks = runner.select([path + suffix])
                    self.assertEqual(expected, checks)
                    group = "Session" if path in sources else "BackendContract"
                    self.assertEqual([runner.dotnet(runner.APP_PROJECT, [group])],
                                     [cmd for cmd in runner.commands(checks) if cmd[0] == "dotnet"])
        for shared in (runner.SESSION + "ConfirmedBattle.cs", runner.SESSION + "BattleSession.cs",
                       runner.ADAPTERS + "BattleContent.cs", runner.ADAPTERS + "CampaignField.cs",
                       runner.SESSION_TESTS + "SessionFixture.cs", "Content/Tutorial-Opening.json"):
            self.assertEqual(runner.select([shared]) | {"ContentLoad"}, runner.select([shared, *sources, *tests]))
        self.assertEqual({"App"}, runner.select([*tests, runner.APP_TESTS + "ArchitectureTests.cs"]))
        self.assertEqual(runner.ALL, runner.select([adapter, runner.APP + "Unknown.asmref"]))

    def test_settlement_and_replay_are_covered_by_both_contracts_and_session(self):
        test = runner.SESSION_TESTS + "SettlementTests.cs"
        adapter = runner.ADAPTERS + "LocalSettlement.cs"
        codec = runner.ADAPTERS + "BattleResultJson.cs"
        for path in (adapter, codec, runner.ADAPTERS + "LocalBackendSnapshot.cs", test):
            self.assertIn(runner.ROOT / path, set(runner.inputs()))
            for item in (path, path + ".meta"):
                expected = {"Settlement"}
                if path != test:
                    expected.update(["selector", "ContentLoad"])
                self.assertEqual(expected, runner.select([item]))
                self.assertIn(runner.dotnet(runner.APP_PROJECT, ["Settlement"]), runner.commands(expected))
        for path, group in ((runner.ADAPTERS + "LocalGameBackend.cs", "BackendContract"),
                            (runner.ADAPTERS + "BattleSaveJson.cs", "Persistence"),
                            (runner.SESSION + "BattleReplay.cs", "Session"),
                            (runner.SESSION + "BattleSettlement.cs", "Session"),
                            (runner.ADAPTERS + "InMemoryBattleStore.cs", "Session"),
                            (runner.APP_TESTS + "ArchitectureTests.cs", "App")):
            checks = runner.select([test, adapter, codec, path])
            self.assertEqual([runner.dotnet(runner.APP_PROJECT, [group])],
                             [cmd for cmd in runner.commands(checks) if cmd[0] == "dotnet"])
        self.assertEqual(runner.ALL, runner.select([test, runner.APP + "Unknown.asmref"]))

    def test_deleted_backend_source_and_failed_discovery_keep_baseline(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            path = runner.ROOT / runner.SESSION_TESTS / "BackendContractTests.cs.meta"
            path.parent.mkdir(parents=True)
            path.touch()
            state = runner.ROOT / "last-passed.json"
            state.write_text(json.dumps(runner.snapshot()))
            before = state.read_bytes()
            path.unlink()
            with patch.object(runner, "STATE", state), patch("sys.argv", ["run_tests.py"]), \
                    patch.object(runner.subprocess, "run") as run, contextlib.redirect_stdout(io.StringIO()):
                run.return_value.returncode = 1
                self.assertEqual(1, runner.main())
                run.assert_called_once_with(runner.dotnet(runner.APP_PROJECT, ["BackendContract"]), cwd=runner.ROOT)
                self.assertEqual(before, state.read_bytes())

    def test_deleted_session_meta_and_failed_discovery_keep_baseline(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            paths = [folder.rstrip("/") + ".meta" for folder in (runner.SESSION, runner.SESSION_TESTS)]
            paths += [runner.SESSION + "Removed.cs.meta", runner.SESSION_TESTS + "Deleted.cs"]
            for name in paths:
                item = runner.ROOT / name
                item.parent.mkdir(parents=True, exist_ok=True)
                item.touch()
            self.assertCountEqual(runner.snapshot(), paths)
            state = runner.ROOT / "last-passed.json"
            state.write_text(json.dumps(runner.snapshot()))
            before = state.read_bytes()
            for name in paths:
                (runner.ROOT / name).unlink()
            with patch.object(runner, "STATE", state), patch("sys.argv", ["run_tests.py"]), \
                    patch.object(runner.subprocess, "run") as run, contextlib.redirect_stdout(io.StringIO()):
                run.return_value.returncode = 1
                self.assertEqual(1, runner.main())
                run.assert_called_once_with(runner.dotnet(runner.APP_PROJECT, ["Session"]), cwd=runner.ROOT)
                self.assertIn("RunConfiguration.TreatNoTestsAsError=true", run.call_args.args[0])
                self.assertEqual(before, state.read_bytes())

    def test_dotnet_filters_stay_in_their_own_project(self):
        app = runner.APP + "BattlefieldReader.cs"
        test = runner.APP_TESTS + "ArchitectureTests.cs"
        movement = runner.RULES + "Board/Movement.cs"
        vitals = runner.RULES + "Combat/Vitals.cs"
        board = runner.RULES + "Board/BattleSetup.cs"
        randomness = runner.RULES + "Randomness/BattleRandom.cs"
        cards = runner.RULES + "Cards/CardDefinition.cs"
        cycling = runner.TESTS + "CardCyclingTests.cs"
        turns = runner.RULES + "Turns/TurnQueue.cs"
        targeting = runner.TARGETING + "TargetingQuery.cs"
        battle = runner.BATTLE + "BattleState.cs"
        app_run = (runner.APP_PROJECT, "TestCategory=App")
        session_run = (runner.APP_PROJECT, "TestCategory=Session")
        for paths, expected in [
            ([app], [app_run]),
            ([test], [app_run]),
            ([movement], [(runner.PROJECT, "TestCategory=Movement"), app_run]),
            ([battle, runner.TESTS + "BattleTurnTests.cs.meta"], [(runner.PROJECT, "TestCategory=Battle"), session_run]),
            ([battle, movement, turns, cards, targeting, randomness, vitals, runner.TESTS + "CampaignTests.cs"],
             [(runner.PROJECT, "TestCategory=Battle|TestCategory=Campaign|TestCategory=Cards|TestCategory=Combat"
                               "|TestCategory=Movement|TestCategory=Randomness|TestCategory=Targeting|TestCategory=Turns"),
              app_run]),
            ([battle, board, movement, runner.TESTS + "CampaignTests.cs", app],
             [(runner.PROJECT, "TestCategory=Battle|TestCategory=Board"), app_run]),
            ([board], [(runner.PROJECT, "TestCategory=Board"), app_run]),
            ([randomness], [(runner.PROJECT, "TestCategory=Randomness"), session_run]),
            ([cards, "Content/Battle-Catalog.json"], [(runner.PROJECT, "TestCategory=Cards"), session_run]),
            ([cycling, cards, randomness, cycling + ".meta"],
             [(runner.PROJECT, "TestCategory=Cards|TestCategory=Randomness"), session_run]),
            ([turns, runner.TESTS + "TurnsTests.cs"], [(runner.PROJECT, "TestCategory=Turns"), session_run]),
            ([targeting, targeting + ".meta", runner.TESTS + "FacingTests.cs"], [(runner.PROJECT, "TestCategory=Targeting"), session_run]),
            ([targeting, turns, cards, runner.TESTS + "CampaignTests.cs"],
             [(runner.PROJECT, "TestCategory=Campaign|TestCategory=Cards|TestCategory=Targeting|TestCategory=Turns"), session_run]),
            ([targeting, turns, board, cards, vitals, app, runner.TESTS + "TargetingTests.cs.meta"],
             [(runner.PROJECT, "TestCategory=Board|TestCategory=Cards|TestCategory=Combat|TestCategory=Targeting|TestCategory=Turns"),
              app_run]),
            ([turns, cards, randomness, board, vitals, runner.TESTS + "CampaignTests.cs", turns + ".meta"],
             [(runner.PROJECT, "TestCategory=Board|TestCategory=Cards|TestCategory=Combat|TestCategory=Randomness|TestCategory=Turns"),
              app_run]),
            ([cards, board, movement, vitals, "Content/Battle-Catalog.json"],
             [(runner.PROJECT, "TestCategory=Board|TestCategory=Cards|TestCategory=Combat"), app_run]),
            ([randomness, board, movement, runner.TESTS + "RandomnessTests.cs"],
             [(runner.PROJECT, "TestCategory=Board|TestCategory=Randomness"), app_run]),
            ([app, test, movement, vitals], [(runner.PROJECT, "TestCategory=Combat|TestCategory=Movement"), app_run]),
            ([app, board, movement, vitals], [(runner.PROJECT, "TestCategory=Board|TestCategory=Combat"), app_run]),
        ]:
            with self.subTest(paths=paths):
                commands = list(runner.commands(runner.select(paths)))
                self.assertEqual(expected, [(c[2], c[c.index("--filter") + 1]) for c in commands])
                for cmd in commands:
                    self.assertIn("RunConfiguration.TreatNoTestsAsError=true", cmd)

    def test_randomness_sources_tests_and_removals(self):
        folder = runner.RULES + "Randomness"
        paths = [folder + "/BattleRandom.cs", folder + "/BattleRandomState.cs",
                 runner.TESTS + "RandomnessTests.cs"]
        paths += [p + ".meta" for p in paths] + [folder + ".meta"]
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            for name in paths:
                path = runner.ROOT / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.touch()
            self.assertCountEqual(runner.snapshot(), paths)
            for path in paths + [folder + "/Deleted.cs.meta"]:
                with self.subTest(path=path):
                    expected = {"Randomness"} if path.startswith(runner.TESTS) else {"Randomness", "Session", "ContentLoad"}
                    self.assertEqual(expected, runner.select([path]))
            self.assertEqual(runner.ALL, runner.select([folder + "/Unknown.asmref", *paths]))

            state = runner.ROOT / "last-passed.json"
            state.write_text(json.dumps(runner.snapshot()))
            before = state.read_bytes()
            (runner.ROOT / paths[0]).unlink()
            with patch.object(runner, "STATE", state), patch("sys.argv", ["run_tests.py"]), \
                    patch.object(runner.subprocess, "run") as run, contextlib.redirect_stdout(io.StringIO()):
                run.return_value.returncode = 1
                self.assertEqual(1, runner.main())
                run.assert_called_once_with(runner.dotnet(runner.PROJECT, ["Randomness"]), cwd=runner.ROOT)
                self.assertEqual(before, state.read_bytes())

    def test_cards_content_sources_and_deleted_catalog_use_the_rules_validator(self):
        catalog = "Content/Battle-Catalog.json"
        folder = runner.RULES + "Cards"
        sources = [folder + "/BattleCatalog.cs", folder + "/HeroCards.cs", folder + "/Removed.cs",
                   runner.TESTS + "CardsTests.cs", runner.TESTS + "CatalogFixture.cs",
                   runner.TESTS + "CardCyclingTests.cs"]
        paths = [catalog, folder + ".meta", *sources, *(name + ".meta" for name in sources)]
        for path in paths:
            with self.subTest(path=path):
                expected = {"Cards"} if path.startswith(runner.TESTS) else {"Cards", "Session", "ContentLoad"}
                self.assertEqual(expected, runner.select([path]))
        self.assertEqual(runner.ALL, runner.select([catalog, folder + "/Unknown.asmref"]))
        self.assertEqual(runner.ALL, runner.select([catalog, "Content/Unknown.json"]))
        self.assertEqual({"Cards", "Campaign", "Session", "fields", "progression"} | runner.UNITY,
                         runner.select([catalog, "Content/Campaign-Fields.json"]))
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            for name in paths:
                path = runner.ROOT / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.touch()
            self.assertCountEqual(runner.snapshot(), paths)
            state = runner.ROOT / "last-passed.json"
            state.write_text(json.dumps(runner.snapshot()))
            before = state.read_bytes()
            (runner.ROOT / catalog).unlink()
            with patch.object(runner, "STATE", state), patch.object(runner.subprocess, "run") as run, \
                    contextlib.redirect_stdout(io.StringIO()):
                with patch("sys.argv", ["run_tests.py", "--plan"]):
                    self.assertEqual(0, runner.main())
                    run.assert_not_called()
                    self.assertEqual(before, state.read_bytes())
                run.return_value.returncode = 1
                with patch("sys.argv", ["run_tests.py"]):
                    self.assertEqual(1, runner.main())
                run.assert_called_once_with(runner.dotnet(runner.PROJECT, ["Cards"]), cwd=runner.ROOT)
                self.assertEqual(before, state.read_bytes())

    def test_turns_sources_deletions_and_failed_discovery_keep_baseline(self):
        folder = runner.RULES + "Turns"
        sources = [folder + "/BattleTime.cs", folder + "/TurnQueue.cs", folder + "/TurnRules.cs",
                   runner.TESTS + "TurnsTests.cs"]
        paths = [folder + ".meta", *sources, *(name + ".meta" for name in sources)]
        for path in paths:
            with self.subTest(path=path):
                expected = {"Turns"} if path.startswith(runner.TESTS) else {"Turns", "Session", "ContentLoad"}
                self.assertEqual(expected, runner.select([path]))
        self.assertEqual(runner.ALL, runner.select([*paths, folder + "/Unknown.asmref"]))
        self.assertEqual({"Campaign", "Cards", "Turns", "Session", "fields", "progression"} | runner.UNITY,
                         runner.select([*paths, "Content/Campaign-Fields.json", "Content/Battle-Catalog.json"]))
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            for name in paths:
                path = runner.ROOT / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.touch()
            self.assertCountEqual(runner.snapshot(), paths)
            state = runner.ROOT / "last-passed.json"
            state.write_text(json.dumps(runner.snapshot()))
            before = state.read_bytes()
            (runner.ROOT / sources[0]).unlink()
            (runner.ROOT / paths[0]).unlink()
            with patch.object(runner, "STATE", state), patch.object(runner.subprocess, "run") as run, \
                    contextlib.redirect_stdout(io.StringIO()):
                with patch("sys.argv", ["run_tests.py", "--plan"]):
                    self.assertEqual(0, runner.main())
                    run.assert_not_called()
                    self.assertEqual(before, state.read_bytes())
                run.return_value.returncode = 1
                with patch("sys.argv", ["run_tests.py"]):
                    self.assertEqual(1, runner.main())
                run.assert_called_once_with(runner.dotnet(runner.PROJECT, ["Turns"]), cwd=runner.ROOT)
                self.assertEqual(before, state.read_bytes())

    def test_targeting_additions_deletions_and_failed_discovery_keep_baseline(self):
        sources = [runner.TARGETING + name + ".cs" for name in
                   ("TargetingRules", "TargetingQuery", "FacingRules", "NewSource")]
        sources += [runner.TESTS + "TargetingTests.cs", runner.TESTS + "FacingTests.cs"]
        paths = [runner.TARGETING.rstrip("/") + ".meta", *sources, *(path + ".meta" for path in sources)]
        for path in paths:
            with self.subTest(path=path):
                expected = {"Targeting"} if path.startswith(runner.TESTS) else {"Targeting", "Session", "ContentLoad"}
            self.assertEqual(expected, runner.select([path]))
        self.assertEqual(runner.ALL, runner.select([*paths, runner.TARGETING + "Unknown.asmref"]))
        self.assertEqual({"Targeting", "Campaign", "Cards", "Session", "fields", "progression"} | runner.UNITY,
                         runner.select([*paths, "Content/Campaign-Fields.json", "Content/Battle-Catalog.json"]))
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            for name in paths:
                path = runner.ROOT / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.touch()
            self.assertCountEqual(runner.snapshot(), paths)
            state = runner.ROOT / "last-passed.json"
            state.write_text(json.dumps(runner.snapshot()))
            before = state.read_bytes()
            for name in (paths[0], sources[0], sources[-1], sources[-1] + ".meta"):
                (runner.ROOT / name).unlink()
            with patch.object(runner, "STATE", state), patch.object(runner.subprocess, "run") as run, \
                    contextlib.redirect_stdout(io.StringIO()):
                with patch("sys.argv", ["run_tests.py", "--plan"]):
                    self.assertEqual(0, runner.main())
                    run.assert_not_called()
                    self.assertEqual(before, state.read_bytes())
                run.return_value.returncode = 1
                with patch("sys.argv", ["run_tests.py"]):
                    self.assertEqual(1, runner.main())
                run.assert_called_once_with(runner.dotnet(runner.PROJECT, ["Targeting"]), cwd=runner.ROOT)
                self.assertIn("RunConfiguration.TreatNoTestsAsError=true", run.call_args.args[0])
                self.assertEqual(before, state.read_bytes())

    def test_enemy_actions_select_rules_and_session_while_test_changes_stay_local(self):
        source = runner.BATTLE + "BattleState.EnemyActions.cs"
        tests = [runner.TESTS + name + ".cs" for name in
                 ("EnemyActionTests", "EnemyCooldownTests", "EnemyFixture", "EnemyScoringTests", "EnemyThreatTests",
                  "EnemyMovementTests", "EnemyBehaviorTests", "EnemySelectionTests")]
        for path in [source, *tests]:
            expected = {"AI", "Session", "ContentLoad"} if path == source else {"AI"}
            with self.subTest(path=path):
                self.assertEqual(expected, runner.select([path]))
                self.assertEqual(expected, runner.select([path + ".meta"]))
        self.assertEqual([runner.dotnet(runner.PROJECT, ["AI"])], list(runner.commands(runner.select(tests))))
        mixed = runner.select([source, source + ".meta", *tests, runner.TURNS + "TurnQueue.cs",
                               runner.SESSION + "BattleSession.cs", "Content/Battle-Catalog.json"])
        self.assertEqual([runner.dotnet(runner.PROJECT, ["AI", "Cards", "Turns"]),
                          runner.dotnet(runner.APP_PROJECT, ["Session"])], list(runner.commands(mixed)))
        self.assertEqual(runner.ALL, runner.select([source, runner.RULES + "Unknown.cs"]))

    def test_scoring_profiles_and_shared_ratios_include_their_consumers(self):
        ai = {"AI", "Session", "ContentLoad"}
        profiles = ai | {"Cards"}
        impacts = {
            runner.AI + "EnemyActionScore.cs": ai,
            runner.AI + "EnemyEvaluation.cs": ai,
            runner.AI + "EnemySelection.cs": ai,
            runner.AI + "EnemySelectionRules.cs": ai,
            runner.AI + "EnemySelectionReport.cs": ai,
            runner.AI + "EnemyMoveScore.cs": ai,
            runner.AI + "EnemyPositioning.cs": ai,
            runner.AI + "ThreatEstimator.cs": ai,
            runner.AI + "Removed.cs": ai,
            runner.AI + "PublicAttackProfile.cs": profiles,
            runner.AI + "EnemyScoringRules.cs": profiles,
            runner.RULES + "Ratio.cs": ai | {"Turns"},
        }
        for path, expected in impacts.items():
            with self.subTest(path=path):
                self.assertEqual(expected, runner.select([path]))
                self.assertEqual(expected, runner.select([path + ".meta"]))
        folder = runner.AI.rstrip("/") + ".meta"
        self.assertEqual(profiles, runner.select([folder]))
        self.assertIn(runner.ROOT / folder, runner.inputs())
        mixed = runner.select([*impacts, runner.TARGETING + "TargetingRules.cs", runner.TESTS + "EnemyThreatTests.cs"])
        self.assertEqual([runner.dotnet(runner.PROJECT, ["AI", "Cards", "Targeting", "Turns"]),
                          runner.dotnet(runner.APP_PROJECT, ["Session"])], list(runner.commands(mixed)))

    def test_enemy_selection_and_rng_changes_share_one_rules_run(self):
        changes = [runner.AI + "EnemySelection.cs", runner.RANDOMNESS + "BattleRandom.cs",
                   runner.TESTS + "EnemySelectionTests.cs.meta", runner.TESTS + "RandomnessTests.cs"]
        checks = runner.select(changes)
        self.assertEqual({"AI", "Randomness", "Session", "ContentLoad"}, checks)
        self.assertEqual([runner.dotnet(runner.PROJECT, ["AI", "Randomness"]),
                          runner.dotnet(runner.APP_PROJECT, ["Session"])], list(runner.commands(checks)))

    def test_deleted_enemy_actions_and_failed_discovery_keep_baseline(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            path = runner.ROOT / runner.BATTLE / "BattleState.EnemyActions.cs.meta"
            path.parent.mkdir(parents=True)
            path.touch()
            state = runner.ROOT / "last-passed.json"
            state.write_text(json.dumps(runner.snapshot()))
            before = state.read_bytes()
            path.unlink()
            with patch.object(runner, "STATE", state), patch("sys.argv", ["run_tests.py"]), \
                    patch.object(runner.subprocess, "run") as run, contextlib.redirect_stdout(io.StringIO()):
                run.return_value.returncode = 1
                self.assertEqual(1, runner.main())
                run.assert_called_once_with(runner.dotnet(runner.PROJECT, ["AI"]), cwd=runner.ROOT)
                self.assertEqual(before, state.read_bytes())

    def test_battle_commands_metadata_and_removals_require_nonempty_discovery(self):
        sources = [runner.BATTLE + name + ".cs" for name in
                   ("Battle", "BattleState", "BattleCommand", "MovementRules", "Removed", "BattleOutcome")]
        sources += [runner.TESTS + name + ".cs" for name in
                    ("BattleFixture", "BattleTests", "BattleTurnTests", "BattleCardTests", "BattleOutcomeTests")]
        paths = [runner.BATTLE.rstrip("/") + ".meta", *sources, *(path + ".meta" for path in sources)]
        for path in paths:
            with self.subTest(path=path):
                expected = {"Battle"} if path.startswith(runner.TESTS) else {"Battle", "Session", "ContentLoad"}
                self.assertEqual(expected, runner.select([path]))
        self.assertEqual(runner.ALL, runner.select([*paths, runner.BATTLE + "Unknown.asmdef.meta"]))
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            for name in paths:
                path = runner.ROOT / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.touch()
            self.assertCountEqual(runner.snapshot(), paths)
            state = runner.ROOT / "last-passed.json"
            state.write_text(json.dumps(runner.snapshot()))
            before = state.read_bytes()
            for name in (paths[0], sources[4], sources[-1], sources[4] + ".meta", sources[-1] + ".meta"):
                (runner.ROOT / name).unlink()
            with patch.object(runner, "STATE", state), patch.object(runner.subprocess, "run") as run, \
                    patch("sys.argv", ["run_tests.py"]), contextlib.redirect_stdout(io.StringIO()):
                run.return_value.returncode = 1
                self.assertEqual(1, runner.main())
                run.assert_called_once_with(runner.dotnet(runner.PROJECT, ["Battle"]), cwd=runner.ROOT)
                self.assertIn("RunConfiguration.TreatNoTestsAsError=true", run.call_args.args[0])
                self.assertEqual(state.read_bytes(), before)

    def test_tutorial_content_metadata_and_deleted_inputs_keep_failed_baseline(self):
        content = "Content/Tutorial-Opening.json"
        sources = [runner.TUTORIAL + name + ".cs" for name in ("TutorialStart", "TutorialOpening", "Removed")]
        sources += [runner.TESTS + name + ".cs" for name in
                    ("TutorialFixture", "TutorialTests", "TutorialSelectionTests", "TutorialConfigTests")]
        paths = [content, runner.TUTORIAL.rstrip("/") + ".meta", *sources, *(p + ".meta" for p in sources)]
        for path in paths:
            with self.subTest(path=path):
                expected = {"Tutorial"} if path.startswith(runner.TESTS) else {"Tutorial", "Session", "ContentLoad"}
                self.assertEqual(expected, runner.select([path]))
        self.assertEqual(runner.ALL, runner.select([*paths, runner.TUTORIAL + "Unknown.asmdef.meta"]))
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            for name in paths:
                file = runner.ROOT / name
                file.parent.mkdir(parents=True, exist_ok=True)
                file.touch()
            self.assertCountEqual(runner.snapshot(), paths)
            state = runner.ROOT / "last-passed.json"
            state.write_text(json.dumps(runner.snapshot()))
            before = state.read_bytes()
            for name in (content, paths[1], sources[2], sources[-1], sources[2] + ".meta", sources[-1] + ".meta"):
                (runner.ROOT / name).unlink()
            with patch.object(runner, "STATE", state), patch.object(runner.subprocess, "run") as run, \
                    contextlib.redirect_stdout(io.StringIO()):
                with patch("sys.argv", ["run_tests.py", "--plan"]):
                    self.assertEqual(0, runner.main())
                    run.assert_not_called()
                    self.assertEqual(before, state.read_bytes())
                run.return_value.returncode = 1
                with patch("sys.argv", ["run_tests.py"]):
                    self.assertEqual(1, runner.main())
                run.assert_called_once_with(runner.dotnet(runner.PROJECT, ["Tutorial"]), cwd=runner.ROOT)
                self.assertIn("RunConfiguration.TreatNoTestsAsError=true", run.call_args.args[0])
                self.assertEqual(before, state.read_bytes())

    def test_tutorial_mixed_dependencies_run_once_per_project(self):
        paths = [runner.TUTORIAL + "TutorialOpening.cs.meta", runner.TESTS + "TutorialTests.cs",
                 "Content/Tutorial-Opening.json", "Content/Campaign-Fields.json", "Content/Battle-Catalog.json",
                 runner.BATTLE + "BattleState.cs", runner.COMBAT + "ResolvedEffect.cs", runner.TURNS + "TurnQueue.cs",
                 runner.RULES + "Board/Movement.cs", runner.TARGETING + "TargetingQuery.cs",
                 runner.RANDOMNESS + "BattleRandomState.cs"]
        categories = {"Tutorial", "Battle", "Campaign", "Cards", "Combat", "Movement", "Randomness", "Targeting", "Turns"}
        for extra in ([], [runner.RULES + "Board/BattleSetup.cs"]):
            rules = (categories - {"Campaign", "Movement"}) | {"Board"} if extra else categories
            checks = runner.select(paths + extra)
            self.assertEqual(rules | runner.UNITY | {"App", "fields", "progression"}, checks)
            self.assertEqual([runner.dotnet(runner.PROJECT, rules), runner.dotnet(runner.APP_PROJECT, ["App"])],
                             [cmd for cmd in runner.commands(checks) if cmd[0] == "dotnet"])

    def test_combat_effects_metadata_and_mixed_deletions_keep_failed_baseline(self):
        sources = [runner.COMBAT + "ResolvedEffect.cs", runner.TESTS + "CombatFixture.cs",
                   runner.TESTS + "CombatPreviewTests.cs", runner.TESTS + "CombatResolutionTests.cs"]
        paths = [*sources, *(path + ".meta" for path in sources)]
        for path in paths:
            with self.subTest(path=path):
                expected = {"Combat"} if path.startswith(runner.TESTS) else {"Combat", "Session", "ContentLoad"}
                self.assertEqual(expected, runner.select([path]))
        for path in (runner.COMBAT.rstrip("/") + ".meta", runner.COMBAT + "Removed.cs.meta"):
            self.assertEqual({"Combat", "App"} | runner.UNITY, runner.select([path]))
        self.assertEqual(runner.ALL, runner.select([*paths, runner.COMBAT + "Unknown.asmdef"]))
        mixed = [runner.BATTLE + "BattleOutcome.cs.meta", runner.TURNS + "TurnQueue.cs",
                 runner.TARGETING + "TargetingQuery.cs", runner.RULES + "Board/BattleSetup.cs.meta",
                 runner.RULES + "Board/Movement.cs", runner.RANDOMNESS + "BattleRandom.cs",
                 "Content/Campaign-Fields.json", "Content/Battle-Catalog.json"]
        categories = {"Battle", "Board", "Combat", "Cards", "Randomness", "Targeting", "Turns"}
        checks = runner.select(paths + mixed)
        self.assertEqual(categories | runner.UNITY | {"App", "fields", "progression"}, checks)
        self.assertEqual([runner.dotnet(runner.PROJECT, categories), runner.dotnet(runner.APP_PROJECT, ["App"])],
                         [cmd for cmd in runner.commands(checks) if cmd[0] == "dotnet"])
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            paths += [runner.COMBAT.rstrip("/") + ".meta", mixed[0]]
            for name in paths:
                file = runner.ROOT / name
                file.parent.mkdir(parents=True, exist_ok=True)
                file.touch()
            self.assertCountEqual(runner.snapshot(), paths)
            state = runner.ROOT / "last-passed.json"
            state.write_text(json.dumps(runner.snapshot()))
            before = state.read_bytes()
            for name in (sources[0], sources[-1] + ".meta", mixed[0]):
                (runner.ROOT / name).unlink()
            with patch.object(runner, "STATE", state), patch.object(runner.subprocess, "run") as run, \
                    patch("sys.argv", ["run_tests.py"]), contextlib.redirect_stdout(io.StringIO()):
                run.return_value.returncode = 1
                self.assertEqual(1, runner.main())
                run.assert_called_once_with(runner.dotnet(runner.PROJECT, ["Battle", "Combat"]), cwd=runner.ROOT)
                self.assertIn("RunConfiguration.TreatNoTestsAsError=true", run.call_args.args[0])
                self.assertEqual(before, state.read_bytes())

    def test_movement_preview_consumers_and_deleted_metadata(self):
        rules = runner.RULES + "Board/Movement.cs.meta"
        app = runner.APP + "MovementQuery.cs.meta"
        self.assertEqual({"App", "BattleInput"}, runner.select([app]))
        paths = [rules, app, runner.VIEW + "Input/MovementOverlay.cs", runner.INPUT_TESTS + "BattleCameraTests.cs"]
        checks = runner.select(paths)
        self.assertEqual({"Movement", "App", "ContentLoad", "BattleInput", "selector"}, checks)
        self.assertEqual([runner.PROJECT, runner.APP_PROJECT],
                         [cmd[2] for cmd in runner.commands(checks) if cmd[0] == "dotnet"])

    def test_board_includes_movement_and_campaign(self):
        self.assertEqual({"Board", "App", "fields", "progression", "ContentLoad", "GridView", "BattleInput"}, runner.select([
            runner.RULES + "Board/Battlefield.cs", "Content/Campaign-Fields.json"]))
        self.assertEqual({"Board", "Combat", "App", "ContentLoad", "GridView", "BattleInput"}, runner.select([
            runner.TESTS + "BattleSetupTests.cs", runner.RULES + "Board/Movement.cs",
            runner.RULES + "Combat/Vitals.cs", runner.TESTS + "CampaignTests.cs"]))

    def test_content_modules_and_metadata_report_unity_without_a_dotnet_filter(self):
        for folder, source, assembly in [
            (runner.ADAPTERS, "CampaignFiles", "Game.Adapters"),
            (runner.BOOTSTRAP, "CampaignBootstrap", "Game.Bootstrap"),
            (runner.BOOTSTRAP, "BattleScene", "Game.Bootstrap"),
            (runner.EDITOR, "CampaignBuildProcessor", "Game.Editor"),
            (runner.CONTENT_TESTS, "PackagingTests", "Game.ContentLoad.Tests"),
        ]:
            paths = [folder + source + ".cs", folder + assembly + ".asmdef"]
            for path in paths + [p + ".meta" for p in paths] + [folder.rstrip("/") + ".meta"]:
                with self.subTest(path=path):
                    checks = runner.select([path])
                    expected = {"selector", "ContentLoad"}
                    if folder in (runner.ADAPTERS, runner.BOOTSTRAP):
                        expected.update({"GridView", "BattleInput"})
                    self.assertEqual(expected, checks)
                    self.assertEqual(["Tools/test_selection.py"], [c[-1] for c in runner.commands(checks)])
        self.assertEqual([], list(runner.commands({"ContentLoad", "GridView", "BattleInput"})))

    def test_grid_assets_sources_and_metadata_select_only_view_and_dependency_checks(self):
        paths = [runner.VIEW + "BattlefieldGrid.cs", runner.VIEW + "BattlefieldPresenter.cs",
                 runner.VIEW + "CombatantPresentation.cs", runner.GRID_TESTS + "CombatantTests.cs",
                 runner.COMBATANTS + "Aldric.asset", runner.COMBATANTS + "Models/Archer.prefab",
                 runner.COMBATANTS + "Markers/Ring.mat", runner.COMBATANTS + "Silhouette.shader",
                 runner.COMBATANTS + "ObstacleMask.shader", runner.COMBATANTS + "Common.hlsl",
                 runner.VIEW + "Game.View.asmdef", runner.GRID_TESTS + "Game.GridView.Tests.asmdef",
                 runner.GRID_TESTS + "BattleSceneTests.cs", runner.BATTLE_SCENE,
                 runner.BATTLE_ASSETS + "Woodland.mat", runner.BATTLE_ASSETS + "oak.asset",
                 runner.BATTLE_ASSETS + "Models/Oak.prefab", "Client/Assets/Settings/Mobile_RPAsset.asset",
                 "Client/Assets/Settings/Build Profiles/WindowsDev.asset"]
        paths += [p + ".meta" for p in paths]
        paths += [m.rstrip("/") + ".meta" for m in runner.GRID_MODULES] + [
            runner.BUILD_SCENES, runner.COMBATANTS + "Markers.meta", "Client/Assets/Settings/PC_Renderer.asset.meta"]
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            for name in paths + ["Art/Reference.png", "Client/Assets/Art/Large.fbx", "Client/Assets/Art/Unused.mat"]:
                path = runner.ROOT / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.touch()
            self.assertCountEqual(runner.snapshot(), paths)
        for path in paths:
            with self.subTest(path=path):
                checks = runner.select([path])
                expected = {"selector", "GridView"}
                if not path.startswith(runner.GRID_TESTS.rstrip("/")):
                    expected.add("BattleInput")
                self.assertEqual(expected, checks)
                self.assertEqual(["Tools/test_selection.py"], [c[-1] for c in runner.commands(checks)])

    def test_battle_input_assets_bindings_and_deleted_sources(self):
        paths = [runner.INPUT_ACTIONS, runner.VIEW + "Input/BattleInput.cs", runner.VIEW + "Input/CameraButton.cs",
                 runner.INPUT_TESTS + "Game.BattleInput.Tests.asmdef", runner.INPUT_TESTS + "GestureTests.cs"]
        paths += [p + ".meta" for p in paths] + [folder.rstrip("/") + ".meta" for folder in runner.INPUT_MODULES]
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            for name in paths:
                path = runner.ROOT / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.touch()
            self.assertCountEqual(runner.snapshot(), paths)
            for path in paths:
                with self.subTest(path=path):
                    self.assertEqual({"selector", "BattleInput"}, runner.select([path]))
            camera = runner.VIEW + "Input/BattleCamera.cs"
            self.assertEqual({"selector", "BattleInput", "GridView"}, runner.select([camera]))
            self.assertEqual(runner.ALL, runner.select(["Client/Assets/Unknown.inputactions"]))
            state = Path(temp) / "baseline.json"
            state.write_text(json.dumps(runner.snapshot()))
            (runner.ROOT / runner.INPUT_ACTIONS).unlink()
            before = state.read_bytes()
            output = io.StringIO()
            with patch.object(runner, "STATE", state), patch("sys.argv", ["run_tests.py"]), \
                    patch.object(runner.subprocess, "run") as run, contextlib.redirect_stdout(output):
                run.return_value.returncode = 1
                self.assertEqual(1, runner.main())
                self.assertEqual(before, state.read_bytes())
                run.assert_called_once()
            self.assertEqual(1, output.getvalue().count("--filter BattleInput"))
            self.assertIn("Unity Play Mode", output.getvalue())
            self.assertNotIn("dotnet", output.getvalue())

    def test_deleted_material_and_scene_still_require_play_mode_and_do_not_advance_preview(self):
        with tempfile.TemporaryDirectory() as temp:
            state = Path(temp) / "baseline.json"
            state.write_text(json.dumps({runner.BATTLE_SCENE: "old", runner.BATTLE_ASSETS + "Old.mat.meta": "old",
                                         runner.COMBATANTS + "Old.shader.meta": "old",
                                         runner.COMBATANTS + "Old.prefab": "old"}))
            before = state.read_bytes()
            output = io.StringIO()
            with patch.object(runner, "ROOT", Path(temp)), patch.object(runner, "STATE", state), \
                    patch("sys.argv", ["run_tests.py", "--plan"]), patch.object(runner.subprocess, "run") as run, \
                    contextlib.redirect_stdout(output):
                self.assertEqual(0, runner.main())
                run.assert_not_called()
            self.assertEqual(before, state.read_bytes())
            self.assertEqual(1, output.getvalue().count("--filter GridView"))
            self.assertIn("Unity Play Mode", output.getvalue())
            self.assertNotIn("dotnet", output.getvalue())

    def test_mixed_content_app_rules_plan_separates_unity_and_deduplicates(self):
        paths = [runner.EDITOR + "CampaignBuildProcessor.cs", runner.ADAPTERS + "CampaignSource.cs",
                 runner.APP + "BattlefieldDefinition.cs", runner.RULES + "Board/BattleSetup.cs",
                 "Content/Campaign-Fields.json", runner.BATTLE_SCENE, runner.VIEW + "BattlefieldGrid.cs",
                 runner.COMBATANTS + "Silhouette.shader", runner.BOOTSTRAP + "BattleScene.cs"]
        output = io.StringIO()
        with patch("sys.argv", ["run_tests.py", "--plan", "--changed", *paths]), \
                patch.object(runner.subprocess, "run") as run, contextlib.redirect_stdout(output):
            self.assertEqual(0, runner.main())
            run.assert_not_called()
        plan = output.getvalue()
        self.assertEqual(1, plan.count("--filter-type category --filter ContentLoad"))
        self.assertEqual(1, plan.count("--filter-type category --filter GridView"))
        self.assertEqual(1, plan.count("--filter-type category --filter BattleInput"))
        self.assertNotIn("TestCategory=BattleInput", plan)
        self.assertNotIn("TestCategory=GridView", plan)
        self.assertNotIn("TestCategory=ContentLoad", plan)
        self.assertEqual(1, plan.count(runner.PROJECT))
        self.assertEqual(1, plan.count(runner.APP_PROJECT))
        self.assertIn("TestCategory=Board", plan)
        self.assertIn("TestCategory=App", plan)
        self.assertNotIn("TestCategory=Campaign", plan)

    def test_deleted_content_input_still_requires_unity_and_failure_keeps_baseline(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            state = root / "last-passed.json"
            state.write_text(json.dumps({runner.ADAPTERS + "Deleted.cs.meta": "old"}))
            before = state.read_bytes()
            output = io.StringIO()
            with patch.object(runner, "ROOT", root), patch.object(runner, "STATE", state), \
                    patch.object(runner.subprocess, "run") as run, contextlib.redirect_stdout(output):
                with patch("sys.argv", ["run_tests.py", "--plan"]):
                    self.assertEqual(0, runner.main())
                    run.assert_not_called()
                    self.assertEqual(before, state.read_bytes())
                run.return_value.returncode = 1
                with patch("sys.argv", ["run_tests.py"]):
                    self.assertEqual(1, runner.main())
                    self.assertEqual(before, state.read_bytes())
            self.assertEqual(2, output.getvalue().count("--filter ContentLoad"))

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
            "Rules": [], "App": ["Game.Rules"], "Adapters": ["Game.App", "Game.Rules"],
            "View": ["Game.App", "Unity.InputSystem", "UnityEngine.UI"],
            "Bootstrap": ["Game.View", "Game.Adapters", "Game.App", "Game.Rules"],
            "Editor": ["Game.Adapters"],
            "ContentLoad.Tests": ["Game.App", "Game.Adapters", "Game.Bootstrap", "Game.Editor"],
            "GridView.Tests": ["Game.App", "Game.View", "Game.Bootstrap"],
            "BattleInput.Tests": ["Game.App", "Game.View", "Game.Bootstrap", "Unity.InputSystem"],
            "Rules.Tests": ["Game.Rules", "Game.Adapters"], "App.Tests": ["Game.App", "Game.Adapters", "Game.Rules"],
        }.items():
            folder = "Tests/EditMode" if module.endswith(".Tests") else "Runtime"
            if module == "Editor":
                folder = ""
            path = runner.ROOT / "Client/Assets/Game" / folder / module.split(".")[0] / f"Game.{module}.asmdef"
            assembly = json.loads(path.read_text(encoding="utf-8-sig"))
            references = assembly.get("references", [])
            self.assertEqual("Game." + module, assembly["name"])
            self.assertTrue(assembly["overrideReferences"])
            self.assertFalse(assembly["autoReferenced"])
            editor_only = module == "Editor" or module.endswith(".Tests")
            self.assertEqual(["Editor"] if editor_only else [], assembly.get("includePlatforms", []))
            runners = ["UnityEngine.TestRunner", "UnityEditor.TestRunner"] if module.endswith(".Tests") else []
            self.assertCountEqual(dependencies + runners, references, module)
            libraries = ["nunit.framework.dll"] if module.endswith(".Tests") else []
            if module in {"Adapters", "ContentLoad.Tests", "Rules.Tests", "App.Tests"}:
                libraries.append("Newtonsoft.Json.dll")
            self.assertCountEqual(libraries, assembly.get("precompiledReferences", []), module)
            if module.endswith(".Tests"):
                self.assertIn("UNITY_INCLUDE_TESTS", assembly["defineConstraints"])
            if module in {"Rules", "App"}:
                self.assertTrue(assembly["noEngineReferences"])
            if module in {"Rules", "App", "Adapters", "Rules.Tests", "App.Tests"}:
                project = runner.ROOT / "DotNet" / module / f"Game.{module}.csproj"
                refs = ElementTree.parse(project).iter("ProjectReference")
                self.assertCountEqual(dependencies, [Path(r.get("Include")).stem for r in refs])

    def test_snapshot_tracks_app_content_sources_definitions_projects_and_metadata(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(runner, "ROOT", Path(temp)):
            paths = [runner.APP + "Board/Field.cs", runner.APP_TESTS + "Example.cs",
                     runner.APP + "Game.App.asmdef", runner.APP_TESTS + "Game.App.Tests.asmdef"]
            for module in runner.CONTENT_MODULES:
                paths += [module + "File.cs", module + "Assembly.asmdef"]
            paths += [p + ".meta" for p in paths]
            paths += [module.rstrip("/") + ".meta" for module in runner.CONTENT_MODULES]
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
