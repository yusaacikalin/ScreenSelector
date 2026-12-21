# Prepare the optional Android companion and the Windows x64 display component before dotnet build.
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$archive = Join-Path $project 'obj\scrcpy-win64-v5.1.zip'
$destination = Join-Path $project 'obj\mirror'
New-Item -ItemType Directory -Path $destination -Force | Out-Null
if (!(Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest -Uri 'https://github.com/Genymobile/scrcpy/releases/download/v5.1/scrcpy-win64-v5.1.zip' -OutFile $archive
}
# Published at https://github.com/Genymobile/scrcpy/blob/v5.1/doc/windows.md
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne 'c605b06a5875f54dcceecc499dcee0eca0e3102ecfacf738660c12dbcbdc78d4') {
    throw 'Unexpected scrcpy archive checksum.'
}
Expand-Archive -LiteralPath $archive -DestinationPath $destination -Force
Push-Location -LiteralPath (Join-Path $PSScriptRoot 'Approvals')
try {
    .\gradlew.bat assembleDebug
    if ($LASTEXITCODE) { throw 'Companion build failed.' }
} finally { Pop-Location }
