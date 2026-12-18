param(
    [ValidateSet('x64', 'arm64')]
    [string]$Architecture = 'x64',
    [string]$BuildId = $env:OPENTW_BUILD_ID,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') {
    throw 'Run this script on Windows.'
}

function Invoke-Checked {
    param([string]$Executable, [string[]]$Arguments)
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Executable failed with exit code $LASTEXITCODE."
    }
}

$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).ProviderPath
$installer = Join-Path $repo 'deploy\installer\windows'
$version = (Get-Content -LiteralPath (Join-Path $repo 'VERSION') -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Invalid installer version: $version"
}
if (-not $BuildId) { $BuildId = 'local' }
if ($BuildId -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]*$') {
    throw "Invalid build ID: $BuildId"
}
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $repo 'bin' }
$output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$rid = "win-$Architecture"
$work = Join-Path ([IO.Path]::GetTempPath()) ("opentw-msi-" + [Guid]::NewGuid().ToString('N'))
$payload = Join-Path $work 'payload'
$publishArgs = @(
    '-c', 'Release', '-r', $rid, '--self-contained', 'true',
    "-p:Version=$version", "-p:InformationalVersion=$version+$BuildId",
    '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:DebugType=None', '-p:DebugSymbols=false'
)

Push-Location -LiteralPath $repo
try {
    Invoke-Checked dotnet @('--version')
    Invoke-Checked dotnet (@('publish', 'src\OpenTW.Server\OpenTW.Server.csproj') + $publishArgs +
        @('-p:OpenTWWindowsService=true', '-o', (Join-Path $payload 'server')))
    Invoke-Checked dotnet (@('publish', 'src\OpenTW.Admin\OpenTW.Admin.csproj') + $publishArgs +
        @('-o', (Join-Path $payload 'admin')))

    $notices = Join-Path $payload 'notices'
    Invoke-Checked python @('tools\collect_runtime_notices.py', 'src\OpenTW.Server\obj\project.assets.json', $notices, $rid)
    Copy-Item -LiteralPath 'LICENSE', 'docs\operations.md' -Destination $notices
    Copy-Item -LiteralPath (Join-Path $installer 'OpenTW.WindowsInstaller.wixproj'), (Join-Path $installer 'Package.wxs') -Destination $work
    Invoke-Checked dotnet @(
        'build', (Join-Path $work 'OpenTW.WindowsInstaller.wixproj'), '-c', 'Release',
        "-p:InstallerPlatform=$Architecture", "-p:ProductVersion=$version", "-p:PayloadRoot=$payload"
    )

    $msi = Join-Path $output "opentw-$version-$rid-$BuildId.msi"
    Copy-Item -LiteralPath (Join-Path $work "bin\Release\$Architecture\OpenTW.msi") -Destination $msi -Force
    $hash = (Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($msi))" | Set-Content -LiteralPath "$msi.sha256" -Encoding Ascii
    Write-Host "Built $msi"
} finally {
    Pop-Location
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Force -Recurse }
}
