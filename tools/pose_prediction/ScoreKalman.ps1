param(
    [Parameter(Mandatory, Position=0)] [string] $InputCsv,
    [Parameter(Mandatory, Position=1)] [string] $OutputCsv,
    [string] $UnityCoreModule = $env:UNITY_CORE_MODULE,
    [string] $Model,
    [switch] $Benchmark,
    [switch] $Integrated
)
$ErrorActionPreference = 'Stop'
if (-not $UnityCoreModule) {
    $versionFile = Join-Path $PSScriptRoot '../../unity/ProjectSettings/ProjectVersion.txt'
    $versionLine = Get-Content -LiteralPath $versionFile | Select-String '^m_EditorVersion: (.+)$'
    $editorVersion = $versionLine.Matches[0].Groups[1].Value.Trim()
    $UnityCoreModule = Join-Path $env:ProgramFiles "Unity/Hub/Editor/$editorVersion/Editor/Data/Managed/UnityEngine/UnityEngine.CoreModule.dll"
}
$modulePath = (Resolve-Path -LiteralPath $UnityCoreModule).Path
$project = Join-Path $PSScriptRoot 'ScoreKalman.csproj'
$sourceCsv = (Resolve-Path -LiteralPath $InputCsv).Path
$destinationCsv = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputCsv)
$scoreArguments = @($sourceCsv, $destinationCsv)
if ($Model) { $scoreArguments += (Resolve-Path -LiteralPath $Model).Path }
if ($Benchmark) {
    if (-not $Model) { throw '-Benchmark requires -Model.' }
    $scoreArguments += '--benchmark'
}
if ($Integrated) {
    if (-not $Model) { throw '-Integrated requires -Model.' }
    $scoreArguments += '--integrated'
}
dotnet run --project $project --configuration Release "-p:UnityCoreModule=$modulePath" -- @scoreArguments
exit $LASTEXITCODE
