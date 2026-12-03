param([switch]$Test,[switch]$Online,[string]$OutputDirectory='dist',[string]$WixPath)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework 4.8 is required.' }
$buildDirectory = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot $OutputDirectory))
New-Item -ItemType Directory -Path $buildDirectory -Force | Out-Null
$appName = 'GuardCamera.exe'
$appOutput = '/out:' + (Join-Path $buildDirectory $appName)
$testOutput = '/out:' + (Join-Path $buildDirectory 'GuardCamera.Tests.exe')
$appIcon = '/win32icon:' + (Join-Path $PSScriptRoot 'assets\GuardCamera.ico')
$refs = @('/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Net.Http.dll','/r:System.Web.Extensions.dll','/r:System.Security.dll')
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName)
& $compiler /nologo /utf8output /codepage:65001 /target:winexe /platform:x86 /optimize+ /warn:4 /warnaserror+ /win32manifest:app.manifest $appIcon $appOutput @refs @sources
if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'video-logging.properties') -Destination (Join-Path $buildDirectory 'log4cxx.properties') -Force
$examplesDirectory = Join-Path $buildDirectory 'examples'
New-Item -ItemType Directory -Path $examplesDirectory -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'examples\recognition_client.py'),(Join-Path $PSScriptRoot 'examples\model_plugin.py') -Destination $examplesDirectory -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'examples\GuardCamera-Control.ps1') -Destination $buildDirectory -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'examples\Export-GuardCameraArchive.ps1'),(Join-Path $PSScriptRoot 'examples\Mux-GuardCameraArchive.py') -Destination $buildDirectory -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'docs\recognition.md') -Destination (Join-Path $buildDirectory 'Поток_для_ИИ.md') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'docs\account-storage.md') -Destination (Join-Path $buildDirectory 'Сохранение_входа.md') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'docs\multiview.md') -Destination (Join-Path $buildDirectory 'Раскладки_камер.md') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'docs\live-recovery.md') -Destination (Join-Path $buildDirectory 'Восстановление_эфира.md') -Force
if ($Test) {
    $testSources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'tests') -Filter '*.cs' | ForEach-Object FullName)
    & $compiler /nologo /utf8output /codepage:65001 /target:exe /main:VisionDesk.Tests /platform:x86 /warn:4 /warnaserror+ $testOutput @refs @sources @testSources
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    $testArgs = @()
    if ($Online) { $testArgs += '--online' }
    & (Join-Path $buildDirectory 'GuardCamera.Tests.exe') @testArgs
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}
Write-Output (Join-Path $buildDirectory $appName)
if ($WixPath) {
    $appVersion = (Get-Item -LiteralPath (Join-Path $buildDirectory $appName)).VersionInfo.ProductVersion
    $msiOutput = Join-Path $buildDirectory "GuardCamera-${appVersion}-Setup.msi"
    $wixArguments = @(
        'build', '-arch', 'x86', '-pdbtype', 'none',
        '-d', "ProductVersion=$appVersion",
        '-d', "BuildDirectory=$buildDirectory",
        '-d', ('IconPath=' + (Join-Path $PSScriptRoot 'assets\GuardCamera.ico')),
        '-d', ('LicensePath=' + (Join-Path $PSScriptRoot 'LICENSE')),
        '-out', $msiOutput, (Join-Path $PSScriptRoot 'installer\GuardCamera.wxs')
    )
    if ($WixPath.EndsWith('.dll', [StringComparison]::OrdinalIgnoreCase)) {
        & dotnet $WixPath @wixArguments
    } else {
        & $WixPath @wixArguments
    }
    if ($LASTEXITCODE -ne 0) { throw 'MSI build failed.' }
    Write-Output $msiOutput
}
