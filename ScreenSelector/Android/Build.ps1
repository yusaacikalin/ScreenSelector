# Run after changing the helper. The .NET build embeds the checked-in DEX without requiring an Android SDK.
param(
    [string]$Sdk = $(if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "$env:LOCALAPPDATA\Android\Sdk" }),
    [string]$Jdk = $(if ($env:JAVA_HOME) { $env:JAVA_HOME } else { "$env:ProgramFiles\Android\Android Studio\jbr" })
)
$ErrorActionPreference = 'Stop'
$classes = Join-Path $PSScriptRoot '..\obj\Android'
$android = Join-Path $Sdk 'platforms\android-36\android.jar'
$d8 = Join-Path $Sdk 'build-tools\37.0.0\lib\d8.jar'
New-Item -ItemType Directory -Force -Path $classes | Out-Null

& "$Jdk\bin\javac.exe" -encoding UTF-8 --release 8 -Xlint:-options -classpath $android -d $classes `
    "$PSScriptRoot\DismissSmsNotification.java" "$PSScriptRoot\..\..\ScreenSelector.Tests\DismissSmsNotificationChecks.java"
if ($LASTEXITCODE) { throw 'Java compilation failed' }
& "$Jdk\bin\java.exe" -cp "$classes;$android" DismissSmsNotificationChecks
if ($LASTEXITCODE) { throw 'Notification checks failed' }
& "$Jdk\bin\java.exe" -cp $d8 com.android.tools.r8.D8 --release --min-api 29 --lib $android `
    --output $classes "$classes\DismissSmsNotification.class"
if ($LASTEXITCODE) { throw 'DEX compilation failed' }
Copy-Item -LiteralPath "$classes\classes.dex" -Destination "$PSScriptRoot\DismissSmsNotification.dex"
