param(
    [string]$AndroidSdk = $env:ANDROID_HOME,
    [string]$JavaHome = $env:JAVA_HOME,
    [string]$Dotnet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if ($AndroidSdk) { [System.IO.File]::WriteAllText((Join-Path $projectRoot 'android\local.properties'), 'sdk.dir=' + $AndroidSdk.Replace('\', '/').Replace(':', '\:') + "`n", [System.Text.UTF8Encoding]::new($false)) }
if ($JavaHome) { $env:JAVA_HOME = $JavaHome }
Push-Location $projectRoot
$buildDrive = $null
try {
    & $Dotnet publish windows/LanMirror/LanMirror.csproj -c Release -r win-x64 --self-contained true -o dist/LanMirror-Windows
    if ($LASTEXITCODE -ne 0) { throw 'Windows build failed' }
    # Trim non-runtime XML docs, PDBs, and foreign satellite resource folders from the release output.
    Get-ChildItem -LiteralPath dist/LanMirror-Windows -Filter '*.xml' -File -ErrorAction SilentlyContinue | Remove-Item -Force
    Get-ChildItem -LiteralPath dist/LanMirror-Windows -Filter '*.pdb' -File -ErrorAction SilentlyContinue | Remove-Item -Force
    foreach ($lang in @('cs','de','es','fr','it','ja','ko','pl','pt-BR','ru','tr','zh-Hant')) {
        $langDir = Join-Path dist/LanMirror-Windows $lang
        if (Test-Path -LiteralPath $langDir) { Remove-Item -LiteralPath $langDir -Recurse -Force }
    }
    $androidProject = Join-Path $projectRoot 'android'
    # Gradle's Windows test worker cannot load classes from this workspace's non-ASCII path.
    if ($projectRoot -match '[^\x00-\x7F]') {
        $freeLetter = 90..72 | ForEach-Object { [char]$_ } | Where-Object { -not (Test-Path -LiteralPath "${_}:\") } | Select-Object -First 1
        if (-not $freeLetter) { throw 'No free drive letter for the Android build path' }
        $buildDrive = "${freeLetter}:"
        & subst.exe $buildDrive $projectRoot
        if ($LASTEXITCODE -ne 0) { throw 'Could not create temporary Android build drive' }
        $androidProject = "$buildDrive\android"
    }
    & "$androidProject\gradlew.bat" -p $androidProject :app:assembleDebug :app:testDebugUnitTest :app:lintDebug --console=plain
    if ($LASTEXITCODE -ne 0) { throw 'Android build failed' }
    New-Item -ItemType Directory -Force -Path dist/LanMirror-Windows/media | Out-Null
    Copy-Item -LiteralPath .tools/mediamtx/mediamtx.exe -Destination dist/LanMirror-Windows/media/mediamtx.exe
    Copy-Item -LiteralPath .tools/mediamtx/LICENSE -Destination dist/LanMirror-Windows/media/LICENSE-MediaMTX
    Copy-Item -LiteralPath .tools/ffmpeg/ffmpeg.exe,.tools/ffmpeg/ffprobe.exe -Destination dist/LanMirror-Windows/media
    New-Item -ItemType Directory -Force -Path dist/LanMirror-Windows/licenses | Out-Null
    Get-ChildItem -LiteralPath licenses -File | Copy-Item -Destination dist/LanMirror-Windows/licenses
    Copy-Item -LiteralPath android/app/build/outputs/apk/debug/app-debug.apk -Destination dist/LanMirror-Windows/LanMirror-Android.apk
    Copy-Item -LiteralPath README.md,THIRD-PARTY-NOTICES.md -Destination dist/LanMirror-Windows
    Write-Output (Join-Path $projectRoot 'dist\LanMirror-Windows\LanMirror.exe')
} finally {
    if ($buildDrive) { & subst.exe $buildDrive /d }
    Pop-Location
}
