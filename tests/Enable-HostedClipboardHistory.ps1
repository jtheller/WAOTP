# Enable local history in a fresh GitHub-hosted desktop before the Win+V test.
# This script is not included in the app, installer, or local build.
#requires -Version 5.1
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This fixture is only for a disposable GitHub-hosted runner.'
}
$clip = [Windows.ApplicationModel.DataTransfer.Clipboard,Windows.ApplicationModel.DataTransfer,ContentType=WindowsRuntime]
if ($clip::IsHistoryEnabled()) { return }

Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$ui = [Windows.Automation.AutomationElement]
$togglePattern = [Windows.Automation.TogglePattern]::Pattern
$scope = [Windows.Automation.TreeScope]
$name = [Windows.Automation.PropertyCondition]::new($ui::NameProperty, 'Settings')
$toggles = [Windows.Automation.PropertyCondition]::new($ui::IsTogglePatternAvailableProperty, $true)
Start-Process 'ms-settings:clipboard' -WindowStyle Hidden
$wait = [Diagnostics.Stopwatch]::StartNew()
do {
    $window = $ui::RootElement.FindFirst($scope::Children, $name)
    if ($window) {
        $options = $window.FindAll($scope::Descendants, $toggles)
        $option = $options | Where-Object {
            ($_.Current.Name -match '^Clipboard history($|,|\s+Save)' -or $_.Current.AutomationId -match 'Clipboard.*History') -and
            ($_.Current.Name + ' ' + $_.Current.AutomationId -notmatch 'across|cloud|sync|clear|suggest')
        } | Select-Object -First 1
        if ($option) {
            if (-not $option.Current.IsEnabled) { throw 'Windows Settings has disabled the local history switch.' }
            $historyToggle = $option.GetCurrentPattern($togglePattern)
            if ($historyToggle.Current.ToggleState -eq 'Off') { $historyToggle.Toggle() }
            break
        }
    }
    Start-Sleep -Milliseconds 250
} while ($wait.Elapsed.TotalSeconds -lt 20)
if (-not $option) {
    foreach ($item in $options) { Write-Host ('Settings switch: ' + $item.Current.AutomationId + ' ' + $item.Current.Name) }
    throw 'Could not find the local Clipboard history switch in Windows Settings.'
}
for ($i = 0; $i -lt 40; ++$i) {
    if ($clip::IsHistoryEnabled()) { Write-Host 'Local Win+V history enabled in the hosted test desktop.'; return }
    Start-Sleep -Milliseconds 250
}
throw 'Windows did not enable clipboard history for the test account.'
