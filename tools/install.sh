#!/usr/bin/env bash
# Builds everything, regenerates the sample campaign and installs plugin + campaign into the game folder.
#   tools/install.sh            build; install the plugin, the editor and the asset studio; create Campaigns\Sample if it doesn't exist
#   tools/install.sh --sample   also regenerate Campaigns\Sample (overwrites what you saved into it!)
#   tools/install.sh --remove   remove the plugin and the tools (BepInEx and your campaigns stay)
# Game files are never modified: the plugin lives in BepInEx\plugins\UnderrailCampaign, content in Campaigns\<name>.
set -euo pipefail
cd "$(dirname "$0")/.."
DOTNET="/mnt/c/Program Files/dotnet/dotnet.exe"

# The game folder: UNDERRAIL_DIR_WSL, else what ctool finds (Steam libraries first, then GOG), else the default folders.
find_game() {
  if [[ -n "${UNDERRAIL_DIR_WSL:-}" ]]; then echo "$UNDERRAIL_DIR_WSL"; return; fi
  local ctool=src/Underrail.Campaign.Tool/bin/Release/net48/ctool.exe
  if [[ -x "$ctool" ]]; then
    local found; found="$("$ctool" where 2>/dev/null | sed -n 's/^game: //p' | tr -d '\r')"
    if [[ -n "$found" && "$found" != not* ]]; then wslpath "$found"; return; fi
  fi
  for d in "/mnt/c/Program Files (x86)/Steam/steamapps/common/Underrail" "/mnt/c/Program Files (x86)/GOG Galaxy/Games/UnderRail" "/mnt/c/GOG Games/Underrail"; do
    if [[ -f "$d/underrail.exe" ]]; then echo "$d"; return; fi
  done
  echo "Underrail not found: set UNDERRAIL_DIR_WSL to the game folder (e.g. /mnt/d/SteamLibrary/steamapps/common/Underrail)" >&2
  exit 1
}
GAME="$(find_game)"

# The editor is copied to the local disk: started from \\wsl.localhost, Windows treats it as a network file and asks
# for confirmation every time.
APPDATA_WIN="$(cmd.exe /c 'echo %LOCALAPPDATA%' 2>/dev/null | tr -d '\r')"
EDITOR_DIR="$(wslpath "$APPDATA_WIN")/UnderrailCampaignEditor"
PROGRAMS_WIN="$(cmd.exe /c 'echo %APPDATA%' 2>/dev/null | tr -d '\r')\Microsoft\Windows\Start Menu\Programs"

if [[ "${1:-}" == "--remove" ]]; then
  rm -rf "$GAME/BepInEx/plugins/UnderrailCampaign" "$EDITOR_DIR"   # campaigns hold your work: delete those by hand
  rm -f "$(wslpath "$PROGRAMS_WIN\Underrail Campaign Editor.lnk")" "$(wslpath "$PROGRAMS_WIN\Underrail Asset Studio.lnk")" "$(wslpath "$PROGRAMS_WIN\Underrail NPC Studio.lnk")"
  echo "removed the plugin and the tools (campaigns in $GAME/Campaigns are kept)"
  exit 0
fi

if tasklist.exe 2>/dev/null | grep -qi "BepInEx.NET.Framework"; then
  echo "The game is running under BepInEx; close it first." >&2
  exit 1
fi
if tasklist.exe 2>/dev/null | grep -qi "UnderrailCampaignEditor\|UnderrailAssetStudio\|UnderrailNpcStudio"; then
  echo "The editor, the asset studio or the NPC studio is running; close it first." >&2
  exit 1
fi

"$DOTNET" build "$(wslpath -w UnderrailCampaign.slnx)" -c Release -v q -nologo "-p:GameDir=$(wslpath -w "$GAME")"
chmod +x src/Underrail.Campaign.Tool/bin/Release/net48/ctool.exe
mkdir -p "$GAME/BepInEx/plugins/UnderrailCampaign" "$GAME/Campaigns"
cp src/Underrail.Campaign.Plugin/bin/Release/net48/Underrail.Campaign.Plugin.dll "$GAME/BepInEx/plugins/UnderrailCampaign/"

# The sample campaign is generated from the user's game files. Never overwrite it silently: the editor saves into it.
if [[ ! -d "$GAME/Campaigns/Sample" || "${1:-}" == "--sample" ]]; then
  # ctool runs in the game folder, so give it an absolute path (wslpath -w only makes existing paths absolute).
  rm -rf out/sample && mkdir -p out/sample
  src/Underrail.Campaign.Tool/bin/Release/net48/ctool.exe sample "$(wslpath -w "$PWD/out/sample")"
  rm -rf "$GAME/Campaigns/Sample"
  cp -r out/sample "$GAME/Campaigns/Sample"
fi

# Both tools in one folder: they share Underrail.Campaign.Core.dll and Underrail.Campaign.UI.dll.
mkdir -p "$EDITOR_DIR"
cp src/Underrail.Campaign.Editor/bin/Release/net48/*.{exe,dll,config} "$EDITOR_DIR/"
cp src/Underrail.Campaign.Studio/bin/Release/net48/*.{exe,dll,config} "$EDITOR_DIR/"
cp src/Underrail.Campaign.Npcs/bin/Release/net48/*.{exe,dll,config} "$EDITOR_DIR/"
cp src/Underrail.Campaign.Tool/bin/Release/net48/ctool.{exe,exe.config} "$EDITOR_DIR/"   # batch import (ART-GUIDE.md) and checks
shortcut() {  # name, exe
  powershell.exe -NoProfile -Command "\$s = (New-Object -ComObject WScript.Shell).CreateShortcut('$PROGRAMS_WIN\\$1.lnk'); \$s.TargetPath = '$(wslpath -w "$EDITOR_DIR")\\$2'; \$s.WorkingDirectory = '$(wslpath -w "$EDITOR_DIR")'; \$s.Description = '$1'; \$s.Save()"
}
shortcut "Underrail Campaign Editor" UnderrailCampaignEditor.exe
shortcut "Underrail Asset Studio" UnderrailAssetStudio.exe
shortcut "Underrail NPC Studio" UnderrailNpcStudio.exe
echo "installed: BepInEx/plugins/UnderrailCampaign, Campaigns/Sample, editor, asset studio and NPC studio in $(wslpath -w "$EDITOR_DIR") (Start menu: Underrail Campaign Editor, Underrail Asset Studio, Underrail NPC Studio)"
