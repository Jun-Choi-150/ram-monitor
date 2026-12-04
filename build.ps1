# RAM Monitor build script
# Uses the C# compiler that ships with Windows (.NET Framework 4.x csc.exe) - nothing to install.
# Output: dist\RamMonitor.exe (the app), dist\RamMonitor-Setup.exe (installer, app embedded)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'csc.exe (.NET Framework 4.x) not found' }

$src  = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$obj  = Join-Path $root 'obj'
New-Item -ItemType Directory -Force $dist, $obj | Out-Null

function Invoke-Csc([string[]]$cscArgs) {
    & $csc /nologo /noconfig /utf8output /codepage:65001 /optimize+ /warn:4 @cscArgs
    if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
}

# Icon (generated once)
$ico = Join-Path $src 'app.ico'
if (-not (Test-Path $ico)) {
    $tool = Join-Path $obj 'MakeIcon.exe'
    Invoke-Csc @('/target:exe', '/reference:System.dll', '/reference:System.Drawing.dll', "/out:$tool", (Join-Path $root 'tools\MakeIcon.cs'))
    & $tool $ico (Join-Path $obj 'icon-preview.png')
    if ($LASTEXITCODE -ne 0) { throw 'icon generation failed' }
}

# App: only mscorlib is referenced -> smallest possible memory footprint
Invoke-Csc @('/target:winexe', '/platform:anycpu', '/unsafe', "/win32icon:$ico", "/win32manifest:$src\app.manifest",
             "/out:$dist\RamMonitor.exe", "$src\RamMonitor.cs", "$src\Common.cs")

# Installer: embeds RamMonitor.exe as a resource
Invoke-Csc @('/target:winexe', '/platform:anycpu', '/reference:System.dll', "/win32icon:$ico", "/win32manifest:$src\app.manifest",
             "/resource:$dist\RamMonitor.exe,RamMonitor.exe", "/out:$dist\RamMonitor-Setup.exe", "$src\Setup.cs", "$src\Common.cs")

Get-ChildItem $dist | Select-Object Name, @{n='KB'; e={[math]::Round($_.Length / 1KB, 1)}} | Format-Table -AutoSize
