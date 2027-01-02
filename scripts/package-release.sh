#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"

VERSION="$(python3 -c 'import xml.etree.ElementTree as ET; print(ET.parse("Directory.Build.props").findtext(".//Version"))')"
DIST_DIR="$ROOT_DIR/dist"
BEP_ZIP="$ROOT_DIR/.local/cache/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.791.zip"
BEP_SHA256=bb1c510909b69522733791f3a0817a487379a52da6468a492f1c9c19b3ec6f9a

(cd integrations/career-archive && python3 -B -m unittest test_save_snapshot test_position_depth test_dispatch.ProofTests test_dispatch_match test_dispatch_proposals test_existing_training test_existing_settings test_dispatch_inbox test_dispatch_contract test_dispatch_context test_dispatch_staff test_dispatch_issues test_academy test_collector test_management_cycle test_mentoring_import test_manager_awards)
dotnet build Fm27AiAssistant.slnx -c Release
dotnet test Fm27AiAssistant.slnx -c Release --no-build --filter 'FullyQualifiedName!~LiveDgxIntegration'

mkdir -p "$DIST_DIR"
STAGE="$(mktemp -d "$DIST_DIR/.fm27-mcp.XXXXXX")"
trap 'rm -rf -- "$STAGE"' EXIT
mkdir -p "$STAGE/plugin" "$STAGE/bootstrap" "$STAGE/mcp" "$STAGE/bepinex"

PLUGIN_OUT="$ROOT_DIR/src/Fm27AiAssistant.Plugin/bin/Release/net6.0"
cp "$PLUGIN_OUT/Fm27AiAssistant.Plugin.dll" "$PLUGIN_OUT/Fm27AiAssistant.Core.dll" "$STAGE/plugin/"
cp "$ROOT_DIR/src/Fm27AiAssistant.Bootstrap/bin/Release/net6.0/Fm27AiAssistant.Bootstrap.dll" "$STAGE/bootstrap/"
dotnet publish src/Fm27AiAssistant.Mcp/Fm27AiAssistant.Mcp.csproj -c Release -r win-x64 --self-contained \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "$STAGE/publish"
cp "$STAGE/publish/Fm27AiAssistant.Mcp.exe" "$STAGE/mcp/"
rm -rf -- "$STAGE/publish"
cp scripts/{install,fm27-directory,disable-mod,enable-mod}.ps1 INSTALL.md README.md README.en.md LICENSE THIRD_PARTY_NOTICES.md "$STAGE/"
cp -R skills "$STAGE/"
printf '%s\n' "$VERSION" > "$STAGE/version.txt"

if [ ! -s "$BEP_ZIP" ]; then
  mkdir -p "$(dirname "$BEP_ZIP")"
  curl -fL --retry 3 -m 120 -o "$BEP_ZIP.part" \
    'https://builds.bepinex.dev/projects/bepinex_be/791/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.791%2Bb782da4.zip'
  printf '%s  %s\n' "$BEP_SHA256" "$BEP_ZIP.part" | sha256sum --check --status
  mv "$BEP_ZIP.part" "$BEP_ZIP"
fi
printf '%s  %s\n' "$BEP_SHA256" "$BEP_ZIP" | sha256sum --check --status

ZIP="$DIST_DIR/FM27AiAssistant-v${VERSION}-win-x64-full.zip"
HERMES_ZIP="$DIST_DIR/FM27AiAssistant-v${VERSION}-hermes.zip"
python3 - "$BEP_ZIP" "$STAGE" "$ZIP" "$HERMES_ZIP" <<'PY'
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile
import sys

loader, staging, archive, hermes_archive = map(Path, sys.argv[1:])
with ZipFile(loader) as bundle:
    bundle.extractall(staging / "bepinex")
with ZipFile(archive, "w", ZIP_DEFLATED, compresslevel=6) as bundle:
    for item in sorted(staging.rglob("*")):
        if item.is_file() and "__pycache__" not in item.parts and item.suffix != ".pyc":
            bundle.write(item, item.relative_to(staging).as_posix())
integration = Path("integrations/hermes/fm27-career-rotation")
with ZipFile(hermes_archive, "w", ZIP_DEFLATED, compresslevel=6) as bundle:
    for name in ("HOOK.yaml", "handler.py", "SOUL-addendum.md", "README.md"):
        bundle.write(integration / name, f"fm27-career-rotation/{name}")
    bundle.write(integration.parent / "fm27-career-context/SOUL.md", "fm27-career-context/SOUL.md")
    for name in ("plugin.yaml", "__init__.py", "README.md"):
        plugin = Path("fm27_dispatch_tools") / name
        bundle.write(integration.parent / plugin, plugin.as_posix())
    for skill in ("fm27-mcp-use", "fm27-career-project", "fm27-tactical-coaching", "fm27-squad-planning"):
        for item in sorted((Path("skills") / skill).rglob("*")):
            if item.is_file() and "__pycache__" not in item.parts and item.suffix != ".pyc":
                bundle.write(item, item.as_posix())
    bundle.write(staging / "version.txt", "version.txt")
    bundle.write("LICENSE", "LICENSE")
PY

(cd "$DIST_DIR" && sha256sum "$(basename "$ZIP")" "$(basename "$HERMES_ZIP")" > SHA256SUMS.txt)
ls -lh "$ZIP" "$HERMES_ZIP" "$DIST_DIR/SHA256SUMS.txt"
