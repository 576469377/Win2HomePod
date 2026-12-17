[CmdletBinding()]
param(
    [string]$Archive,
    [string]$SevenZip,
    [switch]$Test,
    [switch]$Package,
    [string]$Preview,
    [string]$SignedDriver
)

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$vs) { throw 'Install Visual Studio 2022 with Desktop development with C++ and the Windows 11 SDK.' }
    $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $csc = Join-Path $vs 'MSBuild\Current\Bin\Roslyn\csc.exe'
    $msbuild = Join-Path $vs 'MSBuild\Current\Bin\MSBuild.exe'
    if ($SignedDriver) {
        if (!$Package) { throw '-SignedDriver requires -Package.' }
        & .\Driver\verify-package.ps1 -Directory $SignedDriver
        & $msbuild Driver\Device.vcxproj /p:Configuration=Release /p:Platform=x64 /nologo /v:minimal
        if ($LASTEXITCODE) { throw 'Device manager compilation failed.' }
    }

    $null = New-Item -ItemType Directory -Force -Path 'bin\engine','obj','packages'
    $engine = 'bin\engine\nyxr.exe'
    $engineHash = 'E5D95A4DF9FB90853614350E07BE2CC958A843E62D494106CBA8BD92287EF468'
    $files = @('nyxr.exe','LICENSE','LICENSE-fluentui-emoji','NOTICE')
    $missing = $files | Where-Object { !(Test-Path "bin\engine\$_") }
    if ($Archive -or $missing -or (Get-FileHash $engine -Algorithm SHA256).Hash -ne $engineHash) {
        $name = 'nyx-refrain-0.9.5-windows-x86_64-setup.exe'
        if (!$Archive) {
            $Archive = "packages\$name"
            if (!(Test-Path $Archive)) {
                & curl.exe --fail --location --silent --show-error --retry 3 --output "$Archive.part" "https://github.com/pStrikeZ/Nyx-Refrain/releases/download/v0.9.5/$name"
                if ($LASTEXITCODE) { throw 'Download failed. Supply a local file with -Archive.' }
                Move-Item -LiteralPath "$Archive.part" -Destination $Archive
            }
        }
        if ((Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash -ne '87A33A533D3F1AA6EB14A1ACD58473C57EBE6E5056E37D1B7884C61EA2EDAA19') {
            throw 'Unexpected upstream archive SHA-256. Check the archive and try again.'
        }
        if (!$SevenZip) {
            $SevenZip = (Get-Command 7z.exe -ErrorAction SilentlyContinue | Select-Object -First 1).Source
            if (!$SevenZip) { $SevenZip = "$env:ProgramFiles\7-Zip\7z.exe" }
        }
        if (!(Test-Path -LiteralPath $SevenZip)) { throw 'Install 7-Zip or pass -SevenZip with the path to 7z.exe.' }
        & $SevenZip e $Archive '-obin\engine' -y @files
        if ($LASTEXITCODE) { throw 'Engine extraction failed.' }
    }
    if ((Get-FileHash $engine -Algorithm SHA256).Hash -ne $engineHash) { throw 'Unexpected engine SHA-256.' }

    & $msbuild Audio\Loopback.vcxproj /p:Configuration=Release /p:Platform=x64 /nologo /v:minimal
    if ($LASTEXITCODE) { throw 'Native build failed.' }

    Add-Type -AssemblyName System.Drawing
    $bitmap = New-Object System.Drawing.Bitmap(64,64)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = 'AntiAlias'
    $graphics.FillEllipse([System.Drawing.Brushes]::RoyalBlue,0,0,63,63)
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White,5)
    $pen.StartCap = $pen.EndCap = 'Round'
    foreach ($i in -2..2) {
        $h = 19 - 7 * [Math]::Abs($i)
        $graphics.DrawLine($pen,32+9*$i,32-$h,32+9*$i,32+$h)
    }
    $icon = [System.Drawing.Icon]::FromHandle($bitmap.GetHicon())
    $stream = [IO.File]::Create((Join-Path $PSScriptRoot 'obj\app.ico'))
    try { $icon.Save($stream) } finally {
        $stream.Dispose()
        $icon.Dispose()
        $graphics.Dispose()
        $pen.Dispose()
        $bitmap.Dispose()
    }
    $options = @(
        '/nologo','/platform:x64','/optimize+','/deterministic+','/codepage:65001','/warnaserror+',
        '/resource:Main.xaml,Main.xaml','/win32icon:obj\app.ico','/win32manifest:app.manifest',
        "/r:$fw\WPF\PresentationFramework.dll","/r:$fw\WPF\PresentationCore.dll","/r:$fw\WPF\WindowsBase.dll",
        "/r:$fw\System.Xaml.dll","/r:$fw\System.Windows.Forms.dll","/r:$fw\System.Drawing.dll",
        'Audio\AudioSource.cs','Audio\OutputRoute.cs','Sender.cs','App.cs'
    )
    & $csc @options /target:winexe /out:bin\Win2HomePod.exe
    if ($LASTEXITCODE) { throw 'Application build failed.' }
    if ($Test -or $Preview) {
        & $csc @options /target:exe /out:bin\Tests.exe /main:Win2HomePod.Tests Tests.cs
        if ($LASTEXITCODE) { throw 'Test build failed.' }
        & .\bin\Tests.exe $Preview
        if ($LASTEXITCODE) { throw 'Tests failed.' }
    }
    if ($Package) {
        $out = "obj\portable-$([guid]::NewGuid().ToString('N'))\Win2HomePod"
        $null = New-Item -ItemType Directory -Force -Path "$out\engine","$out\docs"
        Copy-Item docs\preview.png -Destination "$out\docs"
        Copy-Item bin\Win2HomePod.exe,bin\Loopback.dll,README.md,LICENSE,THIRD_PARTY.md -Destination $out
        foreach ($file in $files) { Copy-Item "bin\engine\$file" -Destination "$out\engine" }
        $archiveName = 'Win2HomePod-win-x64.zip'
        if ($SignedDriver) {
            $archiveName = 'Win2HomePod-win-x64-device.zip'
            $null = New-Item -ItemType Directory -Force -Path "$out\Device"
            Copy-Item bin\Win2HomePodDevice.exe,Driver\PortCls\LICENSE -Destination "$out\Device"
            foreach ($type in @('inf','sys','cat')) {
                Copy-Item -LiteralPath (Join-Path $SignedDriver "Win2HomePod.$type") -Destination "$out\Device"
            }
            & .\Driver\verify-package.ps1 -Directory "$out\Device"
            $test = Start-Process -FilePath "$out\Device\Win2HomePodDevice.exe" -ArgumentList '--check' -PassThru -Wait -WindowStyle Hidden
            if ($test.ExitCode -ne 0) { throw 'SetupAPI did not accept the signed package.' }
        }
        Compress-Archive -Path $out -DestinationPath "bin\$archiveName" -Force
    }
    Write-Host 'Built bin\Win2HomePod.exe'
}
finally {
    Pop-Location
}
