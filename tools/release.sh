#!/usr/bin/env bash
# Builds the release zip (from WSL): tools/release.sh <version>   e.g. tools/release.sh 1.0.0  ->  out/UnderrailCampaignEditor-1.0.0.zip
# Layout: app\ (editor, studios, ctool), plugin\ (campaign loader), bepinex\ (BepInEx, pinned in tools/bepinex.txt, SHA-256
# checked), tools\install.ps1 + UnderrailSetup.ps1 (install from those folders), the guides, the example campaign and the
# build-campaign skill for agents. No game files.
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION="${1:?usage: tools/release.sh <version>}"
DOTNET="/mnt/c/Program Files/dotnet/dotnet.exe"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(wslpath -w tools/get-bepinex.ps1)"
"$DOTNET" build "$(wslpath -w UnderrailCampaign.slnx)" -c Release -v q -nologo --no-incremental
NAME="UnderrailCampaignEditor-$VERSION"
STAGE="out/release/$NAME"
rm -rf "out/release"; mkdir -p "$STAGE/app" "$STAGE/plugin" "$STAGE/tools" "$STAGE/examples" "$STAGE/.claude/skills"
for p in Editor Studio Npcs; do cp src/Underrail.Campaign.$p/bin/Release/net48/*.{exe,dll,config} "$STAGE/app/"; done
cp src/Underrail.Campaign.Tool/bin/Release/net48/ctool.exe{,.config} "$STAGE/app/"
cp src/Underrail.Campaign.Plugin/bin/Release/net48/Underrail.Campaign.Plugin.dll "$STAGE/plugin/"
cp tools/install.ps1 tools/UnderrailSetup.ps1 "$STAGE/tools/"
cp -r out/bepinex "$STAGE/bepinex"
cp README.md LICENSE AGENT-GUIDE.md ART-GUIDE.md "$STAGE/"
cp examples/example-campaign.json "$STAGE/examples/"
cp -r .claude/skills/build-campaign "$STAGE/.claude/skills/"
# Built binaries must not name the build machine's folders (Directory.Build.props maps them to /_/).
if grep -rl -a -i -E 'wsl\.localhost|\\Users\\|/home/' "$STAGE/app" "$STAGE/plugin"; then echo "local paths in the binaries" >&2; exit 1; fi
rm -f "out/$NAME.zip"
(cd out/release && python3 -m zipfile -c "../$NAME.zip" "$NAME")
echo "out/$NAME.zip"
