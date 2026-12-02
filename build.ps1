# Builds PixelLogic.exe with the C# compiler that is part of Windows (.NET Framework 4.8).
# No Visual Studio, .NET SDK or packages are needed.
#   powershell -ExecutionPolicy Bypass -File .\build.ps1          build
#   powershell -ExecutionPolicy Bypass -File .\build.ps1 -Test    build and run the tests
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$bin = Join-Path $root 'bin'
$obj = Join-Path $root 'obj'
New-Item -ItemType Directory -Force $bin, $obj | Out-Null

# ---- icon: a pointer on a pixel grid, drawn at several sizes
Add-Type -AssemblyName System.Drawing
function New-IconPng([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $u = $s / 32.0
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = 14 * $u; $m = $s - 1
    $path.AddArc(0, 0, $r, $r, 180, 90); $path.AddArc($m - $r, 0, $r, $r, 270, 90)
    $path.AddArc($m - $r, $m - $r, $r, $r, 0, 90); $path.AddArc(0, $m - $r, $r, $r, 90, 90); $path.CloseFigure()
    $fill = New-Object System.Drawing.Drawing2D.LinearGradientBrush (
        (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF $s, $s),
        [System.Drawing.Color]::FromArgb(79, 140, 255), [System.Drawing.Color]::FromArgb(124, 77, 235))
    $g.FillPath($fill, $path)
    $g.SmoothingMode = 'None'
    $soft = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(110, 255, 255, 255))
    $mint = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(110, 240, 190))
    foreach ($c in @(@(5, 5, $mint), @(12, 5, $soft), @(19, 5, $soft), @(5, 12, $soft), @(5, 19, $soft))) {
        $g.FillRectangle($c[2], [int][Math]::Round($c[0] * $u), [int][Math]::Round($c[1] * $u), [int][Math]::Round(5 * $u), [int][Math]::Round(5 * $u))
    }
    $g.SmoothingMode = 'AntiAlias'
    $pts = @(@(12, 11), @(27, 18.5), @(20.5, 20.5), @(18, 27)) | ForEach-Object { New-Object System.Drawing.PointF ([single]($_[0] * $u)), ([single]($_[1] * $u)) }
    $g.FillPolygon([System.Drawing.Brushes]::White, [System.Drawing.PointF[]]$pts)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return , $ms.ToArray()
}
$ico = Join-Path $obj 'app.ico'
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = @(); foreach ($s in $sizes) { $pngs += , (New-IconPng $s) }
$w = New-Object System.IO.BinaryWriter ([System.IO.File]::Create($ico))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $d = $sizes[$i] % 256
    $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
[System.IO.File]::WriteAllBytes((Join-Path $root 'assets\icon.png'), $pngs[-1])

# ---- compile
$refs = 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Xaml.dll',
        'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'WPF\WindowsBase.dll', 'WPF\UIAutomationTypes.dll' | ForEach-Object { "/r:$fx\$_" }
$common = @('/nologo', '/utf8output', '/codepage:65001', '/platform:x64', '/optimize+', '/warn:4', '/warnaserror+') + $refs + @(
    "/win32manifest:$root\src\App\app.manifest", "/resource:$ico,app.ico", "/resource:$root\src\UI\Theme.xaml,Theme.xaml", "/resource:$root\src\App\pl.txt,pl.txt", "/resource:$root\src\App\en.txt,en.txt")
$sources = Get-ChildItem "$root\src" -Recurse -Filter *.cs | ForEach-Object FullName

& "$fx\csc.exe" @common /target:winexe "/win32icon:$ico" /main:PixelLogic.App "/out:$bin\PixelLogic.exe" @sources
if ($LASTEXITCODE) { throw 'Build failed' }
Write-Host "Built $bin\PixelLogic.exe ($([int]((Get-Item "$bin\PixelLogic.exe").Length / 1KB)) KB)"

if ($Test) {
    # tests and developer tools (screenshots, example export) are compiled into a separate program
    $tests = Get-ChildItem "$root\tests" -Filter *.cs | ForEach-Object FullName
    & "$fx\csc.exe" @common /target:exe /main:PixelLogic.Tests.Program "/out:$obj\PixelLogic.Tests.exe" @sources @tests
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & "$obj\PixelLogic.Tests.exe" $root
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
