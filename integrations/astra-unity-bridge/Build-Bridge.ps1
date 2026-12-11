param([string]$LabEnv = $env:ASTRA_LAB_ENV)
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
if (-not $LabEnv) {
    $candidateLab = Join-Path $PSScriptRoot '..\lab-env'
    if (Test-Path -LiteralPath (Join-Path $candidateLab 'astra\sdk\include\astra\capi\astra.h')) {
        $LabEnv = $candidateLab
    }
}
$sdk = if ($LabEnv) { Join-Path ([IO.Path]::GetFullPath($LabEnv)) 'astra\sdk' } else { $null }
if (-not $sdk -or -not (Test-Path -LiteralPath (Join-Path $sdk 'include\astra\capi\astra.h'))) {
    $scratchSdk = Join-Path $repoRoot '.scratch\dual-camera-setup\astra-sdk-2.1.3'
    if (Test-Path -LiteralPath (Join-Path $scratchSdk 'include\astra\capi\astra.h')) {
        $sdk = $scratchSdk
    } else {
        throw "Astra SDK not found. Set ASTRA_LAB_ENV or place astra-sdk-2.1.3 under .scratch\dual-camera-setup."
    }
}
$cmakeCandidates = @()
if ($LabEnv) { $cmakeCandidates += (Join-Path ([IO.Path]::GetFullPath($LabEnv)) 'cmake\tools\bin\cmake.exe') }
$cmdCmake = Get-Command cmake -ErrorAction SilentlyContinue
if ($cmdCmake) { $cmakeCandidates += $cmdCmake.Source }
$cmakeCandidates += @(
    'C:\Program Files\CMake\bin\cmake.exe',
    'D:\visual studio tools\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe',
    'C:\Program Files\Microsoft Visual Studio\2022\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe',
    'C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
)
$cmake = $cmakeCandidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if (-not $cmake) { throw 'CMake executable not found.' }

$build = Join-Path $PSScriptRoot 'build'
$output = Join-Path $build 'bin\Release'
New-Item -ItemType Directory -Force -Path $output | Out-Null

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs16 = if (Test-Path -LiteralPath $vswhere) { & $vswhere -products '*' -version '[16.0,17.0)' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath } else { $null }
$vs17 = if (Test-Path -LiteralPath $vswhere) { & $vswhere -products '*' -version '[17.0,18.0)' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath } else { $null }

$vcvarsCandidates = @(
    'D:\visual studio tools\VC\Auxiliary\Build\vcvars64.bat',
    'C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat',
    'C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\VC\Auxiliary\Build\vcvars64.bat',
    'C:\VS2019\VC\Auxiliary\Build\vcvars64.bat'
)
$ninjaCandidates = @(
    'D:\visual studio tools\Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja\ninja.exe',
    'C:\Program Files\Microsoft Visual Studio\2022\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja\ninja.exe',
    'C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja\ninja.exe'
)
$vcvars = $vcvarsCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
$ninja = $ninjaCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1

if (-not $vs17 -and -not $vs16 -and $vcvars -and $ninja) {
    $cacheFile = Join-Path $build 'CMakeCache.txt'
    if (Test-Path -LiteralPath $cacheFile) {
        $cacheText = Get-Content -LiteralPath $cacheFile -Raw
        $expectedSource = ((Join-Path $PSScriptRoot 'native') -replace '\\', '/')
        if (($cacheText -notmatch [regex]::Escape($expectedSource)) -or
            ($cacheText -notmatch 'CMAKE_GENERATOR:INTERNAL=Ninja') -or
            ($cacheText -notmatch 'CMAKE_CXX_COMPILER_WORKS:INTERNAL=TRUE')) {
            Remove-Item -LiteralPath $cacheFile -Force
            $cmakeFiles = Join-Path $build 'CMakeFiles'
            if (Test-Path -LiteralPath $cmakeFiles) { Remove-Item -LiteralPath $cmakeFiles -Recurse -Force }
        }
    }
    $nativeDir = Join-Path $PSScriptRoot 'native'
    $batchFile = Join-Path $build 'build_ninja.cmd'
    $batchLines = @(
        '@echo off',
        "call `"$vcvars`" >nul",
        'if errorlevel 1 exit /b %errorlevel%',
        "`"$cmake`" -S `"$nativeDir`" -B `"$build`" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_TRY_COMPILE_CONFIGURATION=Release -DCMAKE_MAKE_PROGRAM=`"$ninja`" -DASTRA_ROOT=`"$sdk`"",
        'if errorlevel 1 exit /b %errorlevel%',
        "`"$cmake`" --build `"$build`" --parallel 4",
        'exit /b %errorlevel%'
    )
    Set-Content -LiteralPath $batchFile -Value ($batchLines -join "`r`n") -Encoding ASCII
    try {
        & cmd.exe /c $batchFile
        if ($LASTEXITCODE -ne 0) { throw 'Bridge Ninja build failed.' }
    } finally {
        Remove-Item -LiteralPath $batchFile -ErrorAction SilentlyContinue
    }
    $ninjaExe = Join-Path $build 'bin\AstraUnityBridge.exe'
    if (Test-Path -LiteralPath $ninjaExe) {
        Copy-Item -LiteralPath $ninjaExe -Destination (Join-Path $output 'AstraUnityBridge.exe') -Force
    }
} else {
    $generator = if ($vs17) { 'Visual Studio 17 2022' } else { 'Visual Studio 16 2019' }
    $cacheFile = Join-Path $build 'CMakeCache.txt'
    if (Test-Path -LiteralPath $cacheFile) {
        $cacheText = Get-Content -LiteralPath $cacheFile -Raw
        $expectedSource = ((Join-Path $PSScriptRoot 'native') -replace '\\', '/')
        if (($cacheText -notmatch [regex]::Escape($expectedSource)) -or ($cacheText -notmatch [regex]::Escape($generator))) {
            Remove-Item -LiteralPath $cacheFile -Force
            $cmakeFiles = Join-Path $build 'CMakeFiles'
            if (Test-Path -LiteralPath $cmakeFiles) { Remove-Item -LiteralPath $cmakeFiles -Recurse -Force }
        }
    }
    $configureArgs = @('-S', (Join-Path $PSScriptRoot 'native'), '-B', $build,
        '-G', $generator, '-A', 'x64', "-DASTRA_ROOT=$sdk")
    if (-not $vs16 -and $generator -eq 'Visual Studio 16 2019' -and (Test-Path -LiteralPath 'C:\VS2019\VC\Auxiliary\Build\vcvarsall.bat')) {
        $configureArgs += '-DCMAKE_GENERATOR_INSTANCE=C:/VS2019,version=16.11.60.0'
    }
    & $cmake @configureArgs
    if ($LASTEXITCODE -ne 0) { throw 'Bridge configuration failed.' }
    & $cmake --build $build --config Release --parallel 4
    if ($LASTEXITCODE -ne 0) { throw 'Bridge build failed.' }
}
$sdkBin = Join-Path $sdk 'bin'
if (Test-Path -LiteralPath $sdkBin) {
    Get-ChildItem -LiteralPath $sdkBin |
        Where-Object { $_.Extension -ne '.exe' } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $output -Recurse -Force }
}
Write-Host "Bridge ready: $output\AstraUnityBridge.exe"
