# Presses buttons and picks options in an application window through UI Automation: no mouse, no keyboard, no focus needed,
# so it never touches what the user is doing.
#   uia.ps1 <process> invoke <name>     press a button / pick a radio button or check box by its visible text
#   uia.ps1 <process> set <id> <text>   type into a text box by its x:Name (AutomationId)
#   uia.ps1 <process> list              print the named controls
param([Parameter(Mandatory)][string]$Process, [Parameter(Mandatory)][string]$Command, [string]$Name, [string]$Value)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$proc = Get-Process -Name $Process -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $proc) { Write-Error "No window for process '$Process'"; exit 1 }
# Every top-level window of the process (the main window and the ones it opens: Items, Stores...), the newest first.
$mine = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
$windows = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $mine))
$all = @(); foreach ($w in $windows) { $all += @($w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) }
if ($Command -eq 'list') { $all | Where-Object { $_.Current.Name -or $_.Current.AutomationId } | ForEach-Object { "$($_.Current.ControlType.ProgrammaticName)  '$($_.Current.Name)'$(if ($_.Current.AutomationId) { "  #$($_.Current.AutomationId)" })" }; exit 0 }
if ($Command -eq 'set') {
  $box = $all | Where-Object { $_.Current.AutomationId -eq $Name } | Select-Object -First 1
  if (-not $box) { Write-Error "No control with id '$Name'"; exit 1 }
  $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Value); "set $Name = $Value"; exit 0
}
$target = $all | Where-Object { $_.Current.Name -eq $Name -and $_.Current.IsEnabled } | Select-Object -First 1
if (-not $target) {
  # A button whose content is a text block: the text is a child; take its parent control.
  $text = $all | Where-Object { $_.Current.Name -eq $Name } | Select-Object -First 1
  if ($text) { $target = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($text) }
}
if (-not $target) { Write-Error "No control named '$Name'"; exit 1 }
# The control itself, or the nearest ancestor that can be pressed or selected (a tab whose header is a text block).
$walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
for ($el = $target; $el -ne $null; $el = $walker.GetParent($el)) {
  foreach ($p in @([System.Windows.Automation.InvokePattern]::Pattern, [System.Windows.Automation.SelectionItemPattern]::Pattern, [System.Windows.Automation.TogglePattern]::Pattern)) {
    $o = $null
    if ($el.TryGetCurrentPattern($p, [ref]$o)) {
      if ($o -is [System.Windows.Automation.InvokePattern]) { $o.Invoke() }
      elseif ($o -is [System.Windows.Automation.SelectionItemPattern]) { $o.Select() }
      else { $o.Toggle() }
      "done: $($el.Current.ControlType.ProgrammaticName) '$Name'"; exit 0
    }
  }
}
Write-Error "'$Name' can't be pressed"; exit 1
