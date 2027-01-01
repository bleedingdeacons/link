<#
.SYNOPSIS
Builds Link's UI-test app, installs it on one Android device and runs the UI tests.

.DESCRIPTION
The app it installs is "Link UI Tests", with an id of its own. The Link
the device already has is not touched, replaced or read. The tests take over
the device's screen, so nobody can use it until they finish. An emulator is
silent while they run. A real device keeps the sound its owner chose.

.EXAMPLE
Utils\ui-tests.ps1 -Serial (C:\Data\dev\.claude\scripts\emulator.ps1 -Device phone)

.EXAMPLE
Utils\ui-tests.ps1 -Serial R5CX81X7C8P -NoBuild -Flow MessagesFlow
#>
[CmdletBinding()]
param(
	# The device, as "adb devices" lists it. Never guessed.
	[Parameter(Mandatory)] [string] $Serial,

	# One class from the Flows folder, instead of them all.
	[string] $Flow = '*',

	# Use the app already on the device.
	[switch] $NoBuild
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$app = Join-Path $repo 'TheBleedingDeacons.Intergroup.Link'
$tests = Join-Path $repo 'TheBleedingDeacons.Intergroup.Link.UiTests'

function Assert-Success([string] $what) {
	if ($LASTEXITCODE -ne 0) { throw "$what failed ($LASTEXITCODE)." }
}

if (-not $NoBuild) {
	# For this device's processor only, which takes a fraction of the time.
	$abi = (adb -s $Serial shell getprop ro.product.cpu.abi | Out-String).Trim()
	$runtime = @{ 'x86_64' = 'android-x64'; 'arm64-v8a' = 'android-arm64'; 'armeabi-v7a' = 'android-arm' }[$abi]
	if (-not $runtime) { throw "$Serial did not say what processor it has, or has one Link is not built for: '$abi'." }

	dotnet build $app -c Debug -p:LinkAndroidOnly=true -p:LinkUiTests=true "-p:LinkUiTestRuntime=$runtime" -nologo -v:minimal
	Assert-Success 'Building the UI-test app'

	$apk = Get-ChildItem (Join-Path $app 'bin\uitests') -Recurse -Filter '*.uitests-Signed.apk' |
		Sort-Object LastWriteTime | Select-Object -Last 1
	if (-not $apk) { throw 'The build left no UI-test APK.' }

	# An incremental install of a .NET app reports success and dies at launch.
	adb -s $Serial install --no-incremental -r $apk.FullName
	Assert-Success 'Installing the UI-test app'
}

# 0 is off and 2 is total silence, in Android's own numbers for Do Not Disturb.
function Get-Silence { (adb -s $Serial shell settings get global zen_mode | Out-String).Trim() }
$silenced = $false

$previous = $env:LINK_UITEST_SERIAL
try {
	if ($Serial -like 'emulator-*' -and (Get-Silence) -eq '0') {
		$silenced = $true
		adb -s $Serial shell cmd notification set_dnd none | Out-Null
		if ((Get-Silence) -ne '2') { Write-Warning "$Serial could not be silenced, so the tests will make their sounds." }
	}

	$env:LINK_UITEST_SERIAL = $Serial
	dotnet run --project $tests -- --filter-class "TheBleedingDeacons.Intergroup.Link.UiTests.Flows.$Flow"
	exit $LASTEXITCODE
}
finally {
	$env:LINK_UITEST_SERIAL = $previous
	if ($silenced) { adb -s $Serial shell cmd notification set_dnd off | Out-Null }
}
