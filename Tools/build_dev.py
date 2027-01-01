"""Build a development Player through the open Client Editor and retain its BuildReport."""
import argparse
import json
from pathlib import Path
import subprocess
import time
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
CLIENT = ROOT / "Client"
BUILDS = ROOT / "Artifacts/Builds"
TARGETS = {"Windows": ("StandaloneWindows64", "exe"), "Android": ("Android", "apk")}


def unity(*args):
    command = ["unity", "command", "--project-path", CLIENT, "--result-only", *args]
    return json.loads(subprocess.check_output(command))


def wait_for(*command, timeout):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        time.sleep(3)
        try:
            result = unity(*command)
        except subprocess.CalledProcessError as error:
            # Pipeline can disconnect briefly when Unity reloads scripts.
            if error.returncode == 6:
                continue
            raise
        if result["status"] in {"completed", "ready"}:
            return result
        if result["status"] in {"refused", "failed", "superseded", "blocked_by_dialog"}:
            raise SystemExit(result)
    raise SystemExit(f"Timed out waiting for {' '.join(command)}. Check the Unity Editor.")


def check_apk(apk):
    data = unity("script", "eval", "return EditorApplication.applicationContentsPath;")
    android = Path(data) / "PlaybackEngines/AndroidPlayer"
    # Invoke the bundled APK Analyzer directly. Its .bat launcher splits paths containing spaces.
    analyzer = next(android.glob("SDK/cmdline-tools/*/lib/apkanalyzer-classpath.jar"), None)
    if analyzer is None:
        raise SystemExit("APK Analyzer is missing from Unity's embedded Android SDK.")
    xml = subprocess.check_output([
        android / "OpenJDK/bin/java.exe", f"-Dcom.android.sdklib.toolsdir={analyzer.parents[1]}",
        "-classpath", analyzer,
        "com.android.tools.apk.analyzer.ApkAnalyzerCli", "manifest", "print", apk,
    ])
    (BUILDS / "AndroidManifest.xml").write_bytes(xml)
    manifest = ET.fromstring(xml)
    key = "{http://schemas.android.com/apk/res/android}"
    launcher = manifest.find("./application/activity/intent-filter/category"
                             f"[@{key}name='android.intent.category.LAUNCHER']/../..")
    # APK Analyzer prints the numeric Android enum (11 = userLandscape, 6 = sensorLandscape).
    if (manifest.get("package") != "local.fantasytactics.dev"
            or manifest.find("application").get(key + "debuggable") != "true"
            or launcher is None or launcher.get(key + "screenOrientation") not in {"11", "6"}):
        raise SystemExit("Unexpected development package, debug flag or orientation. Check AndroidManifest.xml.")
    with zipfile.ZipFile(apk) as archive:
        for library in ("libunity.so", "libil2cpp.so"):
            with archive.open("lib/arm64-v8a/" + library) as stream:
                header = stream.read(20)
            # ELF64, little-endian, EM_AARCH64.
            if header[:6] != b"\x7fELF\x02\x01" or int.from_bytes(header[18:20], "little") != 183:
                raise SystemExit(f"Unexpected CPU architecture in {library}.")
    sdk = manifest.find("uses-sdk")
    print(f'ARM64 IL2CPP, min API {sdk.get(key + "minSdkVersion")}, target API {sdk.get(key + "targetSdkVersion")}')


def activate(platform, target):
    editor = unity("editor", "status")
    if editor["status"] != "ready" or editor["sceneDirty"]:
        raise SystemExit("Wait for the Client Editor to be ready and save any scene changes first.")
    if unity("build", "get_settings")["active-build-target"] != target:
        print(f"Switching to {target}...", flush=True)
        unity("build.target", "switch", "--target", target, "--confirm", "true")
        status = wait_for("build.target", "switch_status", timeout=600)
        if not status["success"]:
            raise SystemExit(status)
        wait_for("editor", "status", timeout=600)

    unity("build", "activate_profile", "--profile", platform + "Dev")
    settings = unity("build", "get_settings")
    if settings["active-build-target"] != target or not settings["development-build"]:
        raise SystemExit(f"Expected a development profile for {target}.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("platform", choices=TARGETS)
    platform = parser.parse_args().platform
    target, extension = TARGETS[platform]
    activate(platform, target)
    output = BUILDS / platform / f"FantasyTactics.{extension}"
    output.parent.mkdir(parents=True, exist_ok=True)
    print(f"Building {output}...", flush=True)
    queued = unity("build", "run", "--profile-name", platform + "Dev",
                   "--output-path", output, "--confirm", "true")
    wait_for("build", "status", "--id", queued["buildId"], timeout=3600)
    report = unity("build", "export_status", "--output-path", BUILDS / f"{platform}.json",
                   "--confirm", "true")
    if (report["buildId"] != queued["buildId"] or report["result"] != "Succeeded"
            or report["platform"] != target or not output.is_file()):
        raise SystemExit(report)
    # Unity's Android report also counts intermediate IL2CPP outputs.
    size = output.stat().st_size if platform == "Android" else report["totalSizeBytes"]
    print(f'{report["buildId"]}: {size} bytes, '
          f'{report["buildTimeMs"] / 1000:.1f} s, {report["totalWarnings"]} warnings')
    print(report["reportPath"])
    if platform == "Android":
        check_apk(output)


if __name__ == "__main__":
    try:
        main()
    except subprocess.CalledProcessError as error:
        raise SystemExit(error.output.decode("utf-8", errors="replace") or str(error)) from error
