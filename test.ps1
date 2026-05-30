param(
    [switch]$SkipDesktopChecks
)

$ErrorActionPreference = "Stop"

$outputDir = Join-Path $PSScriptRoot "build"
$testExe = Join-Path $outputDir "mini_taskbar_tests.exe"
$compiler = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$temporaryRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("MiniTaskbarInstallTests-" + [System.Guid]::NewGuid().ToString("N"))
$temporaryInstallDir = Join-Path $temporaryRoot "install"
$temporaryRegistryRoot = "HKCU:\Software\MiniTaskbarTests"
$temporaryRegistryPath = $temporaryRegistryRoot + "\" + [System.Guid]::NewGuid().ToString("N")
$unexpectedInstallDir = Join-Path ([System.IO.Path]::GetPathRoot($temporaryRoot)) ("MiniTaskbarUnexpected-" + [System.Guid]::NewGuid().ToString("N"))
$arbitraryTemporaryDir = Join-Path ([System.IO.Path]::GetTempPath()) ("MiniTaskbarArbitrary-" + [System.Guid]::NewGuid().ToString("N"))

if (-not (Test-Path -LiteralPath $compiler)) {
    throw "csc.exe not found: $compiler"
}

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null

try {
    & (Join-Path $PSScriptRoot "build.ps1") | Out-Null

    & $compiler `
        /nologo `
        /target:exe `
        /platform:x64 `
        /optimize+ `
        /reference:Accessibility.dll `
        /main:MiniTaskbar.Tests.TestProgram `
        /out:$testExe `
        (Join-Path $PSScriptRoot "src\Program.cs") `
        (Join-Path $PSScriptRoot "tests\MiniTaskbar.Tests.cs")

    if ($LASTEXITCODE -ne 0) {
        throw "MiniTaskbar test build failed."
    }

    $testArguments = @()
    if ($SkipDesktopChecks) {
        $testArguments += "--skip-desktop-checks"
    }

    & $testExe @testArguments
    if ($LASTEXITCODE -ne 0) {
        throw "MiniTaskbar tests failed."
    }

    if (-not $SkipDesktopChecks) {
        $checkProcess = Start-Process `
            -FilePath (Join-Path $outputDir "mini_taskbar.exe") `
            -ArgumentList "--check" `
            -WindowStyle Hidden `
            -Wait `
            -PassThru

        if ($checkProcess.ExitCode -ne 0) {
            throw "MiniTaskbar check mode failed."
        }
    }
    else {
        Write-Host "SKIP executable --check desktop shell integration check"
    }

    & (Join-Path $PSScriptRoot "install.ps1") `
        -InstallDir $temporaryInstallDir `
        -RunKey $temporaryRegistryPath `
        -SkipBuildAndTest `
        -WhatIf | Out-Null

    if ((Test-Path -LiteralPath $temporaryInstallDir) -or (Test-Path -LiteralPath $temporaryRegistryPath)) {
        throw "MiniTaskbar installation preview mutated temporary state."
    }
    Write-Host "PASS installation preview is non-mutating"

    & (Join-Path $PSScriptRoot "install.ps1") `
        -InstallDir $temporaryInstallDir `
        -RunKey $temporaryRegistryPath `
        -SkipBuildAndTest | Out-Null

    $installedExe = Join-Path $temporaryInstallDir "mini_taskbar.exe"
    $startupValue = (Get-ItemProperty -LiteralPath $temporaryRegistryPath).MiniTaskbar
    if (-not (Test-Path -LiteralPath $installedExe) -or $startupValue -ne ('"' + $installedExe + '" --resident')) {
        throw "MiniTaskbar isolated installation is incomplete."
    }
    Write-Host "PASS isolated install copies executable and startup value"

    & (Join-Path $PSScriptRoot "uninstall.ps1") `
        -InstallDir $temporaryInstallDir `
        -RunKey $temporaryRegistryPath `
        -SkipRestore `
        -WhatIf | Out-Null

    if (-not (Test-Path -LiteralPath $installedExe) -or
        $null -eq (Get-ItemProperty -LiteralPath $temporaryRegistryPath).PSObject.Properties["MiniTaskbar"]) {
        throw "MiniTaskbar uninstallation preview mutated temporary state."
    }
    Write-Host "PASS uninstallation preview is non-mutating"

    & (Join-Path $PSScriptRoot "uninstall.ps1") `
        -InstallDir $temporaryInstallDir `
        -RunKey $temporaryRegistryPath `
        -SkipRestore | Out-Null

    if ((Test-Path -LiteralPath $temporaryInstallDir) -or
        $null -ne (Get-ItemProperty -LiteralPath $temporaryRegistryPath).PSObject.Properties["MiniTaskbar"]) {
        throw "MiniTaskbar isolated uninstallation left state behind."
    }
    Write-Host "PASS isolated uninstall removes executable and startup value"

    try {
        & (Join-Path $PSScriptRoot "install.ps1") -SkipBuildAndTest -WhatIf | Out-Null
        throw "MiniTaskbar accepted SkipBuildAndTest for the real installation."
    }
    catch {
        if ($_.Exception.Message -notlike "SkipBuildAndTest is allowed only*") {
            throw
        }
    }
    Write-Host "PASS test-only build bypass refuses real installation"

    try {
        & (Join-Path $PSScriptRoot "uninstall.ps1") -SkipRestore -WhatIf | Out-Null
        throw "MiniTaskbar accepted SkipRestore for the real installation."
    }
    catch {
        if ($_.Exception.Message -notlike "SkipRestore is allowed only*") {
            throw
        }
    }
    Write-Host "PASS test-only restore bypass refuses real installation"

    try {
        & (Join-Path $PSScriptRoot "install.ps1") -InstallDir $unexpectedInstallDir -WhatIf | Out-Null
        throw "MiniTaskbar accepted an unexpected installation directory."
    }
    catch {
        if ($_.Exception.Message -notlike "Refusing to install into an unexpected target:*") {
            throw
        }
    }
    Write-Host "PASS unexpected installation directory rejected"

    try {
        & (Join-Path $PSScriptRoot "uninstall.ps1") `
            -InstallDir $arbitraryTemporaryDir `
            -RunKey $temporaryRegistryPath `
            -SkipRestore `
            -WhatIf | Out-Null
        throw "MiniTaskbar accepted an arbitrary temporary uninstallation directory."
    }
    catch {
        if ($_.Exception.Message -notlike "Refusing to uninstall an unexpected target:*") {
            throw
        }
    }
    Write-Host "PASS arbitrary temporary uninstallation directory rejected"
}
finally {
    Remove-Item -LiteralPath $testExe -Force -ErrorAction SilentlyContinue

    $resolvedTemporaryRoot = [System.IO.Path]::GetFullPath($temporaryRoot)
    $temporaryBase = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath()).TrimEnd([System.IO.Path]::DirectorySeparatorChar)
    $temporaryPrefix = Join-Path $temporaryBase "MiniTaskbarInstallTests-"
    $temporaryPattern = '^' + [System.Text.RegularExpressions.Regex]::Escape($temporaryPrefix) + '[0-9a-f]{32}$'
    if ($resolvedTemporaryRoot -notmatch $temporaryPattern) {
        throw "Refusing to remove an unexpected test directory: $resolvedTemporaryRoot"
    }

    Remove-Item -LiteralPath $resolvedTemporaryRoot -Recurse -Force -ErrorAction SilentlyContinue

    if ($temporaryRegistryPath -match '^HKCU:\\Software\\MiniTaskbarTests\\[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $temporaryRegistryPath -Recurse -Force -ErrorAction SilentlyContinue
    }

    if (Test-Path -LiteralPath $temporaryRegistryRoot) {
        $rootChildren = @(Get-ChildItem -LiteralPath $temporaryRegistryRoot -ErrorAction SilentlyContinue)
        $rootProperties = @((Get-ItemProperty -LiteralPath $temporaryRegistryRoot).PSObject.Properties |
            Where-Object { $_.Name -notmatch '^PS' })
        if ($rootChildren.Count -eq 0 -and $rootProperties.Count -eq 0) {
            Remove-Item -LiteralPath $temporaryRegistryRoot -Force -ErrorAction SilentlyContinue
        }
    }
}
