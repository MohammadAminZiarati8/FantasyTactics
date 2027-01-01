"""Run affected local checks and report the Unity Edit Mode checks to run separately."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shlex
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
STATE = ROOT / "Artifacts/Tests/last-passed.json"
RULES = "Client/Assets/Game/Runtime/Rules/"
AI = RULES + "AI/"
BATTLE = RULES + "Battle/"
COMBAT = RULES + "Combat/"
CARDS = RULES + "Cards/"
RANDOMNESS = RULES + "Randomness/"
TURNS = RULES + "Turns/"
TARGETING = RULES + "Targeting/"
TUTORIAL = RULES + "Tutorial/"
TESTS = "Client/Assets/Game/Tests/EditMode/Rules/"
APP = "Client/Assets/Game/Runtime/App/"
APP_TESTS = "Client/Assets/Game/Tests/EditMode/App/"
SESSION = APP + "Session/"
SESSION_TESTS = APP_TESTS + "Session/"
ADAPTERS = "Client/Assets/Game/Runtime/Adapters/"
BOOTSTRAP = "Client/Assets/Game/Runtime/Bootstrap/"
EDITOR = "Client/Assets/Game/Editor/"
CONTENT_TESTS = "Client/Assets/Game/Tests/EditMode/ContentLoad/"
CONTENT_MODULES = (ADAPTERS, BOOTSTRAP, EDITOR, CONTENT_TESTS)
VIEW = "Client/Assets/Game/Runtime/View/"
GRID_TESTS = "Client/Assets/Game/Tests/EditMode/GridView/"
INPUT_TESTS = "Client/Assets/Game/Tests/EditMode/BattleInput/"
INPUT_MODULES = (VIEW + "Input/", INPUT_TESTS)
INPUT_ACTIONS = "Client/Assets/InputSystem_Actions.inputactions"
BATTLE_ASSETS = "Client/Assets/Game/Battlefield/"
COMBATANTS = "Client/Assets/Game/Combatants/"
BATTLE_SCENE = "Client/Assets/Scenes/Battle.unity"
BUILD_SCENES = "Client/ProjectSettings/EditorBuildSettings.asset"
GRID_MODULES = (VIEW, GRID_TESTS, BATTLE_ASSETS, COMBATANTS)
GRID_SETTINGS = (
    "Client/Assets/Settings/Build Profiles/", "Client/Assets/Settings/PC_",
    "Client/Assets/Settings/Mobile_", "Client/Assets/Settings/UniversalRenderPipelineGlobalSettings.asset",
)
GRID_EXTENSIONS = (".cs", ".prefab", ".mat", ".asset", ".shader", ".shadergraph", ".hlsl")
PROJECT = "DotNet/Rules.Tests/Game.Rules.Tests.csproj"
APP_PROJECT = "DotNet/App.Tests/Game.App.Tests.csproj"
PRESENTATION = {"GridView", "BattleInput"}
UNITY = {"ContentLoad"} | PRESENTATION
ALL = {"*", "fields", "progression", "selector"} | UNITY
# An input may affect several independent checks, including tests in other fixtures.
IMPACT = {
    RULES + "Ratio.cs": {"Turns", "AI"},
    AI + "EnemyScoringRules.cs": {"AI", "Cards"},
    AI + "PublicAttackProfile.cs": {"AI", "Cards"},
    RULES + "Board/Movement.cs": {"Movement", "App", "BattleInput"},
    TESTS + "BoardTests.cs": {"Board"},
    TESTS + "BattleSetupTests.cs": {"Board"},
    TESTS + "BattleFixture.cs": {"Battle"},
    TESTS + "BattleTests.cs": {"Battle"},
    TESTS + "BattleTurnTests.cs": {"Battle"},
    TESTS + "BattleCardTests.cs": {"Battle"},
    TESTS + "BattleOutcomeTests.cs": {"Battle"},
    BATTLE + "BattleState.EnemyActions.cs": {"AI"},
    TESTS + "EnemyFixture.cs": {"AI"},
    TESTS + "EnemyActionTests.cs": {"AI"},
    TESTS + "EnemyCooldownTests.cs": {"AI"},
    TESTS + "EnemyScoringTests.cs": {"AI"},
    TESTS + "EnemyThreatTests.cs": {"AI"},
    TESTS + "EnemyMovementTests.cs": {"AI"},
    TESTS + "EnemyBehaviorTests.cs": {"AI"},
    TESTS + "EnemySelectionTests.cs": {"AI"},  # Also tagged Randomness for the two provisional draws.
    TESTS + "CampaignTests.cs": {"Campaign"},
    TESTS + "CardsTests.cs": {"Cards"},
    TESTS + "CardCyclingTests.cs": {"Cards"},  # Also tagged Randomness for changes to the shuffle stream.
    TESTS + "CatalogFixture.cs": {"Cards"},
    TESTS + "CombatTests.cs": {"Combat"},
    TESTS + "CombatFixture.cs": {"Combat"},
    TESTS + "CombatResolutionTests.cs": {"Combat"},
    TESTS + "CombatPreviewTests.cs": {"Combat"},
    COMBAT + "ResolvedEffect.cs": {"Combat"},  # Only consumed by Rules. Vitals also feeds App.
    TESTS + "RandomnessTests.cs": {"Randomness"},
    TESTS + "TurnsTests.cs": {"Turns"},  # Dependent tests also carry Board, Combat, Cards or Randomness.
    TESTS + "TargetingTests.cs": {"Targeting"},
    TESTS + "FacingTests.cs": {"Targeting"},
    TESTS + "TutorialFixture.cs": {"Tutorial"},
    TESTS + "TutorialTests.cs": {"Tutorial"},
    TESTS + "TutorialSelectionTests.cs": {"Tutorial"},
    TESTS + "TutorialConfigTests.cs": {"Tutorial"},
    APP + "Game.App.asmdef": {"App", "selector"} | UNITY,
    APP + "BattlefieldDefinition.cs": {"App"} | UNITY,
    APP + "BattlefieldReader.cs": {"App"} | UNITY,
    APP + "BattlefieldView.cs": {"App"} | UNITY,
    APP + "MovementQuery.cs": {"App", "BattleInput"},
    ADAPTERS + "Game.Adapters.asmdef": {"selector"} | UNITY,
    BOOTSTRAP + "Game.Bootstrap.asmdef": {"selector"} | UNITY,
    VIEW + "Game.View.asmdef": {"selector"} | PRESENTATION,
    VIEW + "Input/BattleCamera.cs": {"selector"} | PRESENTATION,
    GRID_TESTS + "Game.GridView.Tests.asmdef": {"GridView", "selector"},
    INPUT_TESTS + "Game.BattleInput.Tests.asmdef": {"BattleInput", "selector"},
    INPUT_ACTIONS: {"BattleInput", "selector"},
    BATTLE_SCENE: {"selector"} | PRESENTATION,
    BUILD_SCENES: {"selector"} | PRESENTATION,
    EDITOR + "Game.Editor.asmdef": {"ContentLoad", "selector"},
    CONTENT_TESTS + "Game.ContentLoad.Tests.asmdef": {"ContentLoad", "selector"},
    APP_TESTS + "Game.App.Tests.asmdef": {"App", "selector"},
    "DotNet/App/Game.App.csproj": {"App", "selector"},
    APP_PROJECT: {"App", "selector"},
    "DotNet/App.Tests/Fixtures/BattleSave.v1.json": {"Persistence"},
    "DotNet/Adapters/Game.Adapters.csproj": {"Session", "Cards", "Tutorial", "ContentLoad", "selector"},
    ADAPTERS + "BattleJson.cs": {"Cards", "Tutorial", "Session", "ContentLoad", "selector"},
    ADAPTERS + "BattleContent.cs": {"Session", "ContentLoad", "selector"},
    ADAPTERS + "BattleSaveJson.cs": {"Persistence", "ContentLoad", "selector"},
    ADAPTERS + "LocalGameBackend.cs": {"BackendContract", "ContentLoad", "selector"},
    ADAPTERS + "LocalSettlement.cs": {"Settlement", "ContentLoad", "selector"},
    ADAPTERS + "LocalBackendSnapshot.cs": {"Settlement", "ContentLoad", "selector"},
    ADAPTERS + "BattleResultJson.cs": {"Settlement", "ContentLoad", "selector"},
    ADAPTERS + "InMemoryBattleStore.cs": {"Session", "ContentLoad", "selector"},
    ADAPTERS + "ContentJson.cs": {"Session", "selector"} | UNITY,
    ADAPTERS + "CampaignContent.cs": {"Session", "selector"} | UNITY,
    ADAPTERS + "CampaignField.cs": {"Session", "selector"} | UNITY,
    "Content/Campaign-Fields.json": {"Session", "Campaign", "fields", "progression"} | UNITY,
    "Content/Battle-Catalog.json": {"Cards", "Session", "ContentLoad"},
    "Content/Tutorial-Opening.json": {"Tutorial", "Session", "ContentLoad"},
    "Content/Account-Progression.json": {"progression"},
    "Tools/check_fields.py": {"fields"},
    "Tools/check_progression.py": {"progression"},
    "Tools/test_selection.py": {"selector"},
}


def affected(path):
    name = path.removesuffix(".meta")
    if name == SESSION_TESTS + "SettlementTests.cs":
        return {"Settlement"}
    if name.startswith(SESSION_TESTS + "Persistence") and name.endswith(".cs"):
        return {"Persistence"}
    if name in (SESSION_TESTS + "BackendContractTests.cs", SESSION_TESTS + "DeploymentTests.cs"):
        return {"BackendContract"}
    if name + "/" == SESSION or (name.startswith(SESSION) and name.endswith(".cs")):
        return {"Session", "ContentLoad"}
    if name + "/" == SESSION_TESTS or (name.startswith(SESSION_TESTS) and name.endswith(".cs")):
        return {"Session"}
    checks = direct_impact(path)
    if name.startswith(RULES) and checks != ALL:
        return checks | {"Session", "ContentLoad"}
    return checks


def direct_impact(path):
    if path.endswith(".meta"):
        path = path[:-5]
        if path + "/" == AI:
            return {"AI", "Cards"}
        if path + "/" == BATTLE:
            return {"Battle"}
        if path + "/" == COMBAT:
            return {"Combat", "App"} | UNITY
        if path + "/" == RANDOMNESS:
            return {"Randomness"}
        if path + "/" == CARDS:
            return {"Cards"}
        if path + "/" == TURNS:
            return {"Turns"}
        if path + "/" == TARGETING:
            return {"Targeting"}
        if path + "/" == TUTORIAL:
            return {"Tutorial"}
        if path + "/" in (APP, APP_TESTS):
            return {"App"}
        if path + "/" in INPUT_MODULES:
            return {"BattleInput", "selector"}
        if path + "/" == GRID_TESTS:
            return {"GridView", "selector"}
        if path + "/" in GRID_MODULES or (path.startswith(COMBATANTS) and not Path(path).suffix):
            return {"selector"} | PRESENTATION
        if path + "/" in (ADAPTERS, BOOTSTRAP):
            return {"selector"} | UNITY
        if path + "/" in (EDITOR, CONTENT_TESTS):
            return {"ContentLoad", "selector"}
    if path in IMPACT:
        return IMPACT[path]
    if path.startswith(INPUT_MODULES) and path.endswith(".cs"):
        return {"BattleInput", "selector"}
    if path.startswith(GRID_TESTS) and path.endswith(".cs"):
        return {"GridView", "selector"}
    if path.startswith(GRID_SETTINGS) or (path.startswith(GRID_MODULES) and path.endswith(GRID_EXTENSIONS)):
        return {"selector"} | PRESENTATION
    if path.endswith(".cs"):
        if path.startswith((ADAPTERS, BOOTSTRAP)):
            return {"selector"} | UNITY
        if path.startswith((EDITOR, CONTENT_TESTS)):
            # Check assembly boundaries locally. Only the Editor can execute these NUnit tests.
            return {"ContentLoad", "selector"}
        if path.startswith((APP, APP_TESTS)):
            return {"App"}
        if path.startswith(AI):
            return {"AI"}
        if path.startswith(BATTLE):
            return {"Battle"}
        if path.startswith(RULES + "Board/"):
            return {"Board", "App"} | UNITY
        if path.startswith(COMBAT):
            return {"Combat", "App"} | UNITY
        if path.startswith(RANDOMNESS):
            return {"Randomness"}
        if path.startswith(CARDS):
            return {"Cards"}
        if path.startswith(TURNS):
            return {"Turns"}
        if path.startswith(TARGETING):
            return {"Targeting"}
        if path.startswith(TUTORIAL):
            return {"Tutorial"}
    if path.startswith("Prototypes/Campaign/"):
        return {"fields"}
    if path.startswith(("Docs/", "Art/", "Prototypes/", "Artifacts/")) or path.endswith(".md"):
        return set()
    # New shared sources, build settings or changes to the selector need a full pass.
    return ALL


def select(paths):
    checks = set().union(*(affected(p) for p in paths))
    if "*" in checks:
        return ALL
    if "App" in checks:  # Every session test also carries App.
        checks.discard("Session")
    # Settlement exercises both the backend contract and the persistence boundary.
    if checks & {"App", "Session", "BackendContract", "Persistence"}:
        checks.discard("Settlement")
    if checks & {"App", "Session"}:
        checks -= {"BackendContract", "Persistence"}
    if "Board" in checks:  # Both smaller suites are included in Board.
        checks -= {"Movement", "Campaign"}
    return checks


def inputs():
    # Track presentation dependencies without reading unrelated art or generated Unity projects.
    for module in (RULES, AI, BATTLE, COMBAT, CARDS, RANDOMNESS, TURNS, TARGETING, TUTORIAL, TESTS, APP, APP_TESTS, SESSION, SESSION_TESTS,
                   *CONTENT_MODULES, *GRID_MODULES, *INPUT_MODULES):
        yield ROOT / (module.rstrip("/") + ".meta")
    yield ROOT / BUILD_SCENES
    for folder, suffixes in (
        ("Client/Assets", (".cs", ".cs.meta", ".asmdef", ".asmdef.meta", ".asmref", ".asmref.meta", ".rsp", ".rsp.meta")),
        ("DotNet", ("",)), ("Content", ("",)), ("Prototypes/Campaign", ("",)), ("Tools", (".py",)),
    ):
        for base, directories, names in os.walk(ROOT / folder):
            directories[:] = [d for d in directories if d not in {"bin", "obj", "TestResults", "__pycache__"}]
            for name in names:
                path = Path(base) / name
                if name.endswith(suffixes):
                    yield path
                elif folder == "Client/Assets":
                    asset = path.relative_to(ROOT).as_posix().removesuffix(".meta")
                    if (asset.startswith(GRID_MODULES + GRID_SETTINGS) or asset.endswith((".unity", ".inputactions"))
                            or (asset.startswith("Client/Assets/Game/") and asset.endswith((".mat", ".prefab")))):
                        yield path
    for pattern in ("Client/Packages/*.json", "Client/ProjectSettings/ProjectVersion.txt",
                    "Client/ProjectSettings/ProjectSettings.asset", "Client/ProjectSettings/GraphicsSettings.asset",
                    "Client/ProjectSettings/QualitySettings.asset", "*.sln*", "*.props",
                    "*.targets", "global.json", "NuGet.config", ".runsettings"):
        yield from ROOT.glob(pattern)


def snapshot():
    return {p.relative_to(ROOT).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in inputs() if p.is_file()}


def last_passed():
    try:
        data = json.loads(STATE.read_text(encoding="utf-8"))
        if isinstance(data, dict) and data and all(isinstance(v, str) for v in data.values()):
            return data
    except (FileNotFoundError, ValueError):
        pass
    return None


def dotnet(project, categories=()):
    cmd = ["dotnet", "test", project, "-c", "Release", "--nologo"]
    if categories:
        cmd += ["--filter", "|".join("TestCategory=" + c for c in sorted(categories))]
    return cmd + ["--", "RunConfiguration.TreatNoTestsAsError=true"]


def commands(checks):
    python = [sys.executable, "-B", "-X", "utf8"]
    if "selector" in checks:
        yield python + ["Tools/test_selection.py"]
    if "fields" in checks:
        yield python + ["Tools/check_fields.py"]
    if "progression" in checks:
        yield python + ["Tools/check_progression.py"]
    if "*" in checks:
        yield dotnet("FantasyTactics.slnx")
        return
    app = checks & {"App", "Session", "BackendContract", "Persistence", "Settlement"}
    rules = checks - {"fields", "progression", "selector"} - app - UNITY
    if rules:
        yield dotnet(PROJECT, rules)
    if app:
        yield dotnet(APP_PROJECT, app)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--full", action="store_true", help="run all local checks and refresh the snapshot")
    mode.add_argument("--changed", nargs="+", metavar="FILE", help="explicit file paths, without advancing the snapshot")
    parser.add_argument("--plan", action="store_true", help="preview without executing or saving")
    args = parser.parse_args()
    if args.changed:
        try:
            paths = [Path(p).resolve().relative_to(ROOT).as_posix() for p in args.changed]
        except ValueError:
            parser.error("Pass paths inside this project.")
        checks = select(paths)
    else:
        current = snapshot()
        previous = last_passed()
        if args.full or previous is None:
            print("Full local checks." if args.full else "No valid baseline. All local checks selected.")
            checks = ALL
        else:
            paths = sorted(p for p in current.keys() | previous.keys() if current.get(p) != previous.get(p))
            print("Changed inputs:", ", ".join(paths) if paths else "none")
            checks = select(paths)

    if not checks:
        print("No affected local checks. Nothing ran.")
        return 0
    for category in sorted(checks & UNITY):
        print("Unity Edit Mode required (run separately, outside the local snapshot):",
              "unity command --project-path ./Client test run --mode editor --filter-type category --filter",
              category, flush=True)
    if checks & UNITY:
        print("Verify nonzero discovery and all results in Unity. Zero tests is a failure.", flush=True)
    if checks & PRESENTATION:
        print("Unity Play Mode required: open Assets/Scenes/Battle.unity and inspect the Game View.", flush=True)
    if "BattleInput" in checks:
        print("Check four views, focus overrides, gestures, UI, movement preview and cancellation.", flush=True)
    for cmd in commands(checks):
        print(">", shlex.join(cmd), flush=True)
        if not args.plan:
            code = subprocess.run(cmd, cwd=ROOT).returncode
            if code:
                return code
    if not args.plan and not args.changed:
        if current != snapshot():
            print("Inputs changed during tests. Rerun to verify the latest files.", file=sys.stderr)
            return 1
        STATE.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.NamedTemporaryFile(mode="w", dir=STATE.parent, delete=False, encoding="utf-8") as temp:
            json.dump(current, temp, indent=2, sort_keys=True)
        Path(temp.name).replace(STATE)
    return 0


if __name__ == "__main__":
    sys.exit(main())
