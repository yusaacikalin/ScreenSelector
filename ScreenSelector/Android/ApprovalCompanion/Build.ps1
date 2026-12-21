param(
    [string]$Sdk = $(if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "$env:LOCALAPPDATA\Android\Sdk" }),
    [string]$Jdk = $(if ($env:JAVA_HOME) { $env:JAVA_HOME } else { "$env:ProgramFiles\Android\Android Studio\jbr" })
)
$ErrorActionPreference = 'Stop'
$buildTools = Join-Path $Sdk 'build-tools\37.0.0'
$androidJar = Join-Path $Sdk 'platforms\android-36\android.jar'
$work = Join-Path $env:LOCALAPPDATA 'ScreenSelector\ApprovalBuild'
$key = Join-Path $env:LOCALAPPDATA 'ScreenSelector\approval-signing.jks'
$out = Join-Path $PSScriptRoot '..\ApprovalCompanion.apk'
New-Item -ItemType Directory -Force -Path $work | Out-Null
if (-not (Test-Path $key)) {
    & "$Jdk\bin\keytool.exe" -genkeypair -alias approval -keyalg RSA -keysize 3072 -validity 10000 -keystore $key -storepass changeit -keypass changeit -dname 'CN=ScreenSelector Approval Companion' -noprompt
    if ($LASTEXITCODE) { throw 'Signing key creation failed' }
}
$classes = Join-Path $work 'classes'
New-Item -ItemType Directory -Force -Path $classes | Out-Null
& "$Jdk\bin\javac.exe" -encoding UTF-8 --release 8 -Xlint:-options -classpath $androidJar -d $classes "$PSScriptRoot\ApprovalListener.java" "$PSScriptRoot\ApprovalReceiver.java" "$PSScriptRoot\ApprovalMatcherChecks.java"
if ($LASTEXITCODE) { throw 'Java compilation failed' }
& "$Jdk\bin\java.exe" -cp "$classes;$androidJar" com.screenselector.approvals.ApprovalMatcherChecks
if ($LASTEXITCODE) { throw 'Android matching checks failed' }
$classFiles = @(Get-ChildItem -LiteralPath "$classes\com\screenselector\approvals" -Filter '*.class' |
    Where-Object Name -ne 'ApprovalMatcherChecks.class' |
    Select-Object -ExpandProperty FullName)
foreach ($nested in @('ApprovalListener$BonusCandidate.class', 'ApprovalListener$BonusPreview.class')) {
    if (-not ($classFiles | Where-Object { [System.IO.Path]::GetFileName($_) -eq $nested })) {
        throw "Required Android class missing: $nested"
    }
}
& "$Jdk\bin\java.exe" -cp "$buildTools\lib\d8.jar" com.android.tools.r8.D8 --release --min-api 29 --lib $androidJar --output $work $classFiles
if ($LASTEXITCODE) { throw 'DEX compilation failed' }
$base = Join-Path $work 'base.apk'
& "$buildTools\aapt2.exe" link -o $base --manifest "$PSScriptRoot\AndroidManifest.xml" -I $androidJar
if ($LASTEXITCODE) { throw 'Manifest packaging failed' }
& "$Jdk\bin\jar.exe" uf $base -C $work classes.dex
if ($LASTEXITCODE) { throw 'DEX packaging failed' }
$aligned = Join-Path $work 'aligned.apk'
& "$buildTools\zipalign.exe" -f 4 $base $aligned
if ($LASTEXITCODE) { throw 'APK alignment failed' }
& "$buildTools\apksigner.bat" sign --ks $key --ks-key-alias approval --ks-pass pass:changeit --key-pass pass:changeit --out $out $aligned
if ($LASTEXITCODE) { throw 'APK signing failed' }
& "$buildTools\apksigner.bat" verify $out
if ($LASTEXITCODE) { throw 'APK verification failed' }
Remove-Item -LiteralPath "$out.idsig" -ErrorAction SilentlyContinue
Write-Output $out
