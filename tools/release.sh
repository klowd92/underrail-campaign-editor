#!/usr/bin/env bash
# Builds the release zip (from WSL): tools/release.sh <version>   e.g. tools/release.sh 1.0.2  ->  out/UnderrailCampaignEditor-1.0.2.zip
# Set the version in Directory.Build.props and the plugin's [BepInPlugin] first.
# Layout (README.txt explains it to people):
#   README.txt, install.ps1, LICENSE.txt                  start here; the one thing to run
#   AGENT-GUIDE.md, ART-GUIDE.md, examples\, .claude\skills\build-campaign   for AI assistants started in this folder
#   docs\Manual.md                                        the full manual (README.md)
#   files\app, files\plugin, files\bepinex, files\UnderrailSetup.ps1   what install.ps1 installs (BepInEx pinned in
#                                                         tools/bepinex.txt, SHA-256 checked). No game files.
#   files\works\CampaignRuntime                           the UnderRailWorks mod (campaign zips bundle it): built against
#                                                         WORKS_DIR, a Windows folder with UnderRailWorks.dll and FNA.dll
#                                                         (Works' dist/UnderRailWorks, or a game with Works installed)
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION="${1:?usage: tools/release.sh <version>}"
grep -q "<Version>$VERSION</Version>" Directory.Build.props || { echo "Directory.Build.props doesn't say $VERSION" >&2; exit 1; }
grep -q "\"Underrail Campaign\", \"$VERSION\"" src/Underrail.Campaign.Plugin/Plugin.cs || { echo "the plugin's [BepInPlugin] doesn't say $VERSION" >&2; exit 1; }
grep -q "\"version\": \"$VERSION\"" src/Underrail.Campaign.Works/mod.json || { echo "CampaignRuntime's mod.json doesn't say $VERSION" >&2; exit 1; }
WORKS_DIR="${WORKS_DIR:?set WORKS_DIR to a Windows folder with UnderRailWorks.dll and FNA.dll (the CampaignRuntime mod is built against it)}"
DOTNET="/mnt/c/Program Files/dotnet/dotnet.exe"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(wslpath -w tools/get-bepinex.ps1)"
"$DOTNET" build "$(wslpath -w UnderrailCampaign.slnx)" -c Release -v q -nologo --no-incremental
"$DOTNET" build "$(wslpath -w src/Underrail.Campaign.Works/Underrail.Campaign.Works.csproj)" -c Release -v q -nologo --no-incremental "-p:WorksDir=$WORKS_DIR"
NAME="UnderrailCampaignEditor-$VERSION"
STAGE="out/release/$NAME"
rm -rf "out/release"; mkdir -p "$STAGE/files/app" "$STAGE/files/plugin" "$STAGE/docs" "$STAGE/examples" "$STAGE/.claude/skills"
for p in Editor Studio Npcs; do cp src/Underrail.Campaign.$p/bin/Release/net48/*.{exe,dll,config} "$STAGE/files/app/"; done
cp src/Underrail.Campaign.Tool/bin/Release/net48/ctool.exe{,.config} "$STAGE/files/app/"
cp src/Underrail.Campaign.Plugin/bin/Release/net48/Underrail.Campaign.Plugin.dll "$STAGE/files/plugin/"
cp -r out/bepinex "$STAGE/files/bepinex"
mkdir -p "$STAGE/files/works/CampaignRuntime"
cp src/Underrail.Campaign.Works/bin/Release/CampaignRuntime/{CampaignRuntime.dll,mod.json} "$STAGE/files/works/CampaignRuntime/"
cp tools/UnderrailSetup.ps1 "$STAGE/files/"
cp tools/install.ps1 release/README.txt "$STAGE/"
sed 's/$/\r/' LICENSE > "$STAGE/LICENSE.txt"
cp AGENT-GUIDE.md ART-GUIDE.md "$STAGE/"
cp README.md "$STAGE/docs/Manual.md"
cp examples/example-campaign.json "$STAGE/examples/"
cp -r .claude/skills/build-campaign "$STAGE/.claude/skills/"
# Built binaries must not name the build machine's folders (Directory.Build.props maps them to /_/).
if grep -rl -a -i -E 'wsl\.localhost|\\Users\\|/home/' "$STAGE/files/app" "$STAGE/files/plugin" "$STAGE/files/works"; then echo "local paths in the binaries" >&2; exit 1; fi
rm -f "out/$NAME.zip"
(cd out/release && python3 -m zipfile -c "../$NAME.zip" "$NAME")
echo "out/$NAME.zip"
