param(
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot 'src\DevEnvManager\DevEnvManager.csproj'
if (-not (Test-Path -LiteralPath $project)) {
    throw "找不到项目文件：$project"
}

$localDotnet = Join-Path $PSScriptRoot '.tools\dotnet\dotnet.exe'
if (Test-Path -LiteralPath $localDotnet) {
    $dotnet = $localDotnet
    $env:DOTNET_ROOT = Split-Path -Parent $localDotnet
} else {
    $command = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if (-not $command) {
        throw '未找到 .NET SDK。请安装 .NET 10 SDK，或把 SDK 放到项目内的 .tools\dotnet 后重试。'
    }

    $dotnet = $command.Source
}

$output = Join-Path $PSScriptRoot 'dist'
if (Test-Path -LiteralPath $output) {
    Remove-Item -LiteralPath $output -Recurse -Force
}

$selfContainedValue = if ($SelfContained) { 'true' } else { 'false' }
$publishArguments = @(
    'publish', $project,
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', $selfContainedValue,
    '-p:PublishSingleFile=true',
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
    '-o', $output,
    '--nologo'
)

if ($SelfContained) {
    $publishArguments += '-p:IncludeNativeLibrariesForSelfExtract=true'
}

& $dotnet @publishArguments
if ($LASTEXITCODE -ne 0) {
    throw "发布失败，退出码：$LASTEXITCODE"
}

$builtExe = Join-Path $output 'AIEnvManager2612.exe'
$releaseFileName = 'WDC-AI-Env-Manager-26.12.exe'
$releaseExe = Join-Path $output $releaseFileName
if (-not (Test-Path -LiteralPath $builtExe)) {
    throw "未找到发布输出：$builtExe"
}

Move-Item -LiteralPath $builtExe -Destination $releaseExe -Force
Write-Host "发布完成：$releaseExe"
