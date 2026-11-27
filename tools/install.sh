#!/usr/bin/env bash
# From WSL: builds and installs through tools/install.ps1 (the same steps as on Windows: BepInEx if missing, BepInEx.cfg, the
# campaign loader, the editor, the studios and ctool in %LOCALAPPDATA%\UnderrailCampaignEditor, shortcuts, Campaigns\Sample).
#   tools/install.sh            build; install; create Campaigns\Sample if it doesn't exist
#   tools/install.sh --sample   also regenerate Campaigns\Sample (overwrites what you saved into it!)
#   tools/install.sh --remove   remove the plugin and the tools (BepInEx and your campaigns stay)
# UNDERRAIL_DIR_WSL=/mnt/d/SteamLibrary/steamapps/common/Underrail   when the game isn't found
set -euo pipefail
cd "$(dirname "$0")/.."
args=(-NoPause)
case "${1:-}" in
  --sample) args+=(-Sample) ;;
  --remove) args+=(-Remove) ;;
  "") ;;
  *) echo "usage: tools/install.sh [--sample|--remove]" >&2; exit 1 ;;
esac
if [[ -n "${UNDERRAIL_DIR_WSL:-}" ]]; then args+=(-GameDir "$(wslpath -w "$UNDERRAIL_DIR_WSL")"); fi
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(wslpath -w tools/install.ps1)" "${args[@]}"
chmod +x src/*/bin/Release/net48/*.exe 2>/dev/null || true   # built .exe files, to run them from WSL
