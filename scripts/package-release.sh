#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"

VERSION="$(python3 -c '
import xml.etree.ElementTree as ET
tree = ET.parse("Directory.Build.props")
v = tree.find(".//Version")
print(v.text.strip() if v is not None and v.text else "0.1.0")
')"

TAG="v${VERSION}"
DIST_DIR="$ROOT_DIR/dist"
STAGE_FULL="$DIST_DIR/stage-full"
STAGE_PLUGIN="$DIST_DIR/stage-plugin"
BEP_ZIP="$ROOT_DIR/.local/cache/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.791.zip"

echo "=== Packaging FM27 AI Assistant ${TAG} ==="

dotnet build Fm27AiAssistant.slnx -c Release
no_proxy=127.0.0.1,localhost,192.168.1.123 NO_PROXY=127.0.0.1,localhost,192.168.1.123 \
  dotnet test tests/Fm27AiAssistant.Core.Tests/Fm27AiAssistant.Core.Tests.csproj -c Release --no-build

PLUGIN_OUT="$ROOT_DIR/src/Fm27AiAssistant.Plugin/bin/Release/net6.0"
test -f "$PLUGIN_OUT/Fm27AiAssistant.Plugin.dll"
test -f "$PLUGIN_OUT/Fm27AiAssistant.Core.dll"

rm -rf "$DIST_DIR"
mkdir -p "$STAGE_FULL/plugin" "$STAGE_PLUGIN/plugin"

# Copy shared plugin & scripts
for target in "$STAGE_FULL" "$STAGE_PLUGIN"; do
  cp "$PLUGIN_OUT/Fm27AiAssistant.Plugin.dll" "$target/plugin/"
  cp "$PLUGIN_OUT/Fm27AiAssistant.Core.dll" "$target/plugin/"
  cp "$ROOT_DIR/scripts/install.ps1" "$target/"
  cp "$ROOT_DIR/scripts/fm27-directory.ps1" "$target/"
  cp "$ROOT_DIR/scripts/update.ps1" "$target/"
  cp "$ROOT_DIR/scripts/disable-mod.ps1" "$target/"
  cp "$ROOT_DIR/scripts/enable-mod.ps1" "$target/"
  cp "$ROOT_DIR/LICENSE" "$target/"
  cp "$ROOT_DIR/THIRD_PARTY_NOTICES.md" "$target/"
  cp "$ROOT_DIR/CHANGELOG.md" "$target/"
done

cat > "$STAGE_FULL/README-INSTALL.txt" <<EOF
FM27 AI Assistant ${TAG} (Windows x64 Full Package)
===================================================
Includes:
- BepInEx 6.0.0-be.791 (Unity IL2CPP win-x64, LGPL-2.1)
- Fm27AiAssistant.Plugin.dll & Fm27AiAssistant.Core.dll (${TAG}, MIT)
- One-click PowerShell scripts: install.ps1 / disable-mod.ps1 / enable-mod.ps1

Quick Install:
1. Close Football Manager 27.
2. Extract this ZIP to any folder.
3. Run in PowerShell inside the extracted folder:
     powershell -ExecutionPolicy Bypass -File .\install.ps1
   (If FM27 is in a custom path, add: -FM27Dir "C:\Games\Football Manager 27")
4. Launch FM27 via Steam. First start with BepInEx takes ~1-2 minutes.
5. Click the right-edge "AI 助教" handle (or press F8), open "模型设置", configure your API URL / Model / API Key, and click "测试连接".
EOF

cat > "$STAGE_PLUGIN/README-INSTALL.txt" <<EOF
FM27 AI Assistant ${TAG} (Plugin-Only Upgrade Package)
======================================================
For users who already have BepInEx 6 IL2CPP (6.0.0-be.791) installed in FM27.

Quick Upgrade:
1. Close Football Manager 27.
2. Extract this ZIP and run:
     powershell -ExecutionPolicy Bypass -File .\install.ps1 -SkipBepInEx
EOF

# Include BepInEx 6.0.0-be.791 in the full bundle
if [ ! -s "$BEP_ZIP" ]; then
  mkdir -p "$(dirname "$BEP_ZIP")"
  curl -fL --retry 3 -m 120 -o "$BEP_ZIP.part" \
    "https://builds.bepinex.dev/projects/bepinex_be/791/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.791%2Bb782da4.zip"
  mv "$BEP_ZIP.part" "$BEP_ZIP"
fi

mkdir -p "$STAGE_FULL/bepinex"
python3 -c "import zipfile; zipfile.ZipFile('$BEP_ZIP').extractall('$STAGE_FULL/bepinex')"

FULL_ZIP="$DIST_DIR/FM27AiAssistant-${TAG}-win-x64-full.zip"
PLUGIN_ZIP="$DIST_DIR/FM27AiAssistant-${TAG}-plugin-only.zip"

python3 - "$STAGE_FULL" "$FULL_ZIP" "$STAGE_PLUGIN" "$PLUGIN_ZIP" << 'PY'
import pathlib, sys, zipfile

def make_zip(src_dir: str, out_zip: str):
    src = pathlib.Path(src_dir)
    with zipfile.ZipFile(out_zip, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for p in sorted(src.rglob("*")):
            if p.is_file():
                zf.write(p, p.relative_to(src).as_posix())

make_zip(sys.argv[1], sys.argv[2])
make_zip(sys.argv[3], sys.argv[4])
PY

rm -rf "$STAGE_FULL" "$STAGE_PLUGIN"
(cd "$DIST_DIR" && sha256sum "$(basename "$FULL_ZIP")" "$(basename "$PLUGIN_ZIP")" > SHA256SUMS.txt)

ls -lh "$DIST_DIR"
cat "$DIST_DIR/SHA256SUMS.txt"
