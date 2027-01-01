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
TESTS = "Client/Assets/Game/Tests/EditMode/Rules/"
APP = "Client/Assets/Game/Runtime/App/"
APP_TESTS = "Client/Assets/Game/Tests/EditMode/App/"
ADAPTERS = "Client/Assets/Game/Runtime/Adapters/"
BOOTSTRAP = "Client/Assets/Game/Runtime/Bootstrap/"
EDITOR = "Client/Assets/Game/Editor/"
CONTENT_TESTS = "Client/Assets/Game/Tests/EditMode/ContentLoad/"
CONTENT_MODULES = (ADAPTERS, BOOTSTRAP, EDITOR, CONTENT_TESTS)
PROJECT = "DotNet/Rules.Tests/Game.Rules.Tests.csproj"
APP_PROJECT = "DotNet/App.Tests/Game.App.Tests.csproj"
UNITY = {"ContentLoad"}
ALL = {"*", "fields", "progression", "selector"} | UNITY
# An input may affect several independent checks, including tests in other fixtures.
IMPACT = {
    RULES + "Board/Movement.cs": {"Movement"},
    TESTS + "BoardTests.cs": {"Board"},
    TESTS + "BattleSetupTests.cs": {"Board"},
    TESTS + "CampaignTests.cs": {"Campaign"},
    TESTS + "CombatTests.cs": {"Combat"},
    APP + "Game.App.asmdef": {"App", "selector", "ContentLoad"},
    APP + "BattlefieldDefinition.cs": {"App", "ContentLoad"},
    APP + "BattlefieldReader.cs": {"App", "ContentLoad"},
    APP + "BattlefieldView.cs": {"App", "ContentLoad"},
    ADAPTERS + "Game.Adapters.asmdef": {"ContentLoad", "selector"},
    BOOTSTRAP + "Game.Bootstrap.asmdef": {"ContentLoad", "selector"},
    EDITOR + "Game.Editor.asmdef": {"ContentLoad", "selector"},
    CONTENT_TESTS + "Game.ContentLoad.Tests.asmdef": {"ContentLoad", "selector"},
    APP_TESTS + "Game.App.Tests.asmdef": {"App", "selector"},
    "DotNet/App/Game.App.csproj": {"App", "selector"},
    APP_PROJECT: {"App", "selector"},
    "Content/Campaign-Fields.json": {"Campaign", "fields", "progression", "ContentLoad"},
    "Content/Account-Progression.json": {"progression"},
    "Tools/check_fields.py": {"fields"},
    "Tools/check_progression.py": {"progression"},
    "Tools/test_selection.py": {"selector"},
}


def affected(path):
    if path.endswith(".meta"):
        path = path[:-5]
        if path + "/" in (APP, APP_TESTS):
            return {"App"}
        if path + "/" in CONTENT_MODULES:
            return {"ContentLoad", "selector"}
    if path in IMPACT:
        return IMPACT[path]
    if path.endswith(".cs"):
        if path.startswith(CONTENT_MODULES):
            # Check assembly boundaries locally. Only the Editor can execute these NUnit tests.
            return {"ContentLoad", "selector"}
        if path.startswith((APP, APP_TESTS)):
            return {"App"}
        if path.startswith(RULES + "Board/"):
            return {"Board", "App", "ContentLoad"}
        if path.startswith(RULES + "Combat/"):
            return {"Combat", "App", "ContentLoad"}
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
    if "Board" in checks:  # Both smaller suites are included in Board.
        checks -= {"Movement", "Campaign"}
    return checks


def inputs():
    # Visit large directory trees once. Never open art assets or generated Unity projects.
    for module in (RULES, TESTS, APP, APP_TESTS, *CONTENT_MODULES):
        yield ROOT / (module.rstrip("/") + ".meta")
    for folder, suffixes in (
        ("Client/Assets", (".cs", ".cs.meta", ".asmdef", ".asmdef.meta", ".asmref", ".asmref.meta", ".rsp", ".rsp.meta")),
        ("DotNet", ("",)), ("Content", ("",)), ("Prototypes/Campaign", ("",)), ("Tools", (".py",)),
    ):
        for base, directories, names in os.walk(ROOT / folder):
            directories[:] = [d for d in directories if d not in {"bin", "obj", "TestResults", "__pycache__"}]
            for name in names:
                if name.endswith(suffixes):
                    yield Path(base) / name
    for pattern in ("Client/Packages/*.json", "Client/ProjectSettings/ProjectVersion.txt",
                    "Client/ProjectSettings/ProjectSettings.asset", "*.sln*", "*.props",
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
    rules = checks - {"fields", "progression", "selector", "App"} - UNITY
    if rules:
        yield dotnet(PROJECT, rules)
    if "App" in checks:
        yield dotnet(APP_PROJECT, ["App"])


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
