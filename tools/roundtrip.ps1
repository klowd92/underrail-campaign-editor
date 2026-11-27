# Load game data files with the game's own serializer and write them back as <file>.rt, to check that a file type
# can be written safely. Compare the result with the original (e.g. tools/dump.py on both).
#
# Run with the 32-bit PowerShell (underrail.exe is x86), from WSL:
#   /mnt/c/Windows/SysWOW64/WindowsPowerShell/v1.0/powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(wslpath -w tools/roundtrip.ps1)" <WinPathToCore.dll> <TAG> <WinPathToFile> [<TAG> <file> ...]
# Root tags: Z zone (.uz), ZL zone layer (.uzl), LE2 entity prototype (.ue), DM dialog (.udlg), EB entity blueprint (.upeb), MU sprite model (.mu).
# Core.dll is the save editor's UnderrailSaveEditor.Core.dll (github.com/klowd92/underrail-save-editor, Release build).
param([Parameter(Mandatory)][string]$CoreDll, [Parameter(ValueFromRemainingArguments)][string[]]$Files)
$ErrorActionPreference = 'Stop'
$game = if ($env:UNDERRAIL_DIR) { $env:UNDERRAIL_DIR } else {
    @("${env:ProgramFiles(x86)}\Steam\steamapps\common\Underrail", "${env:ProgramFiles(x86)}\GOG Galaxy\Games\UnderRail") |
        Where-Object { Test-Path "$_\underrail.exe" } | Select-Object -First 1 }   # elsewhere: set UNDERRAIL_DIR
Set-Location $game; [Environment]::CurrentDirectory = $game

# \\wsl.localhost paths are refused by LoadFrom; load from bytes.
$core = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($CoreDll))
$rtType = $core.GetType('UnderrailSaveEditor.Core.GameRuntime')
$rt = $rtType.GetMethod('Load').Invoke($null, @($game))
$flags = [Reflection.BindingFlags]'NonPublic,Instance'
$deserialize = $rtType.GetMethod('Deserialize', $flags)
$serialize = $rtType.GetMethod('Serialize', $flags)

for ($i = 0; $i -lt $Files.Count; $i += 2) {
    $tag = $Files[$i]; $path = [string]$Files[$i + 1]
    $type = $rt.TypeForTag($tag)
    # Files are gzipped when the stream after the 24-byte header starts with 1f 8b (zones, layers, dialogs); prototypes are not.
    $bytes = [IO.File]::ReadAllBytes($path)
    $gzip = $bytes[24] -eq 0x1f -and $bytes[25] -eq 0x8b
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $graph = $deserialize.Invoke($rt, @($path, $type, $gzip))
    $serialize.Invoke($rt, @([string]($path + '.rt'), $type, $graph, $gzip))
    '{0}: {1} ({2}) round-tripped in {3} ms' -f $path, $tag, $type.FullName, $sw.ElapsedMilliseconds
}
