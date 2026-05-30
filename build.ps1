$ErrorActionPreference = "Stop"

$outputDir = Join-Path $PSScriptRoot "build"
$outputExe = Join-Path $outputDir "mini_taskbar.exe"
$compiler = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$manifest = Join-Path $PSScriptRoot "app.manifest"

if (-not (Test-Path -LiteralPath $compiler)) {
    throw "csc.exe not found: $compiler"
}

New-Item -ItemType Directory -Force -Path $outputDir | Out-Null

& $compiler `
    /nologo `
    /target:winexe `
    /platform:x64 `
    /optimize+ `
    /reference:Accessibility.dll `
    /win32manifest:$manifest `
    /out:$outputExe `
    (Join-Path $PSScriptRoot "src\Program.cs")

if ($LASTEXITCODE -ne 0) {
    throw "MiniTaskbar build failed."
}

$item = Get-Item -LiteralPath $outputExe
[pscustomobject]@{
    Path = $item.FullName
    Bytes = $item.Length
}
