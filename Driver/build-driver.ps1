[CmdletBinding()]
param([string]$Proxy)

$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    $version = '10.0.26100.6584'
    $kit = '10.0.26100.0'
    $kmdf = '1.33'
    $obj = 'obj\driver'
    $out = 'bin\driver-unsigned'
    $null = New-Item -ItemType Directory -Force -Path 'packages',$obj,$out

    # Build in isolation, without installing a WDK or modifying the machine's SDK.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    function Get-KitFolder([string]$Id,[string]$Name,[string]$Hash) {
        $archive = Join-Path $PWD "packages\$Name.nupkg"
        $folder = Join-Path $PWD "packages\$Name"
        if (!(Test-Path -LiteralPath $archive)) {
            $argsForCurl = @('--fail','--location','--silent','--show-error','--retry','3')
            if ($Proxy) { $argsForCurl += @('--proxy',$Proxy) }
            & curl.exe @argsForCurl -o "$archive.part" "https://api.nuget.org/v3-flatcontainer/$Id/$version/$Id.$version.nupkg"
            if ($LASTEXITCODE) { throw "Could not download $Id." }
            Move-Item -LiteralPath "$archive.part" -Destination $archive
        }
        if ((Get-FileHash -Algorithm SHA256 -LiteralPath $archive).Hash -ne $Hash) {
            throw "Hash mismatch for $archive. Check the archive and retry."
        }
        if (!(Test-Path -LiteralPath $folder)) {
            [System.IO.Compression.ZipFile]::ExtractToDirectory($archive,$folder)
        }
        return "$folder\c"
    }

    $wdk = Get-KitFolder 'microsoft.windows.wdk.x64' 'wdk' 'C393D03DFB640B5C92F546B32F6770EF68CD3AAF691956E7D66D8E2C28A1B55E'
    $sdk = Get-KitFolder 'microsoft.windows.sdk.cpp' 'microsoft.windows.sdk.cpp' '5D31B38205BDD9AC761B4CB39FBBC6B7209B01C11194324AFC674D7D119483A0'
    $where = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vs = & $where -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$vs) { throw 'Visual Studio C++ x64 build tools are required.' }
    $vc = (Get-Content -Raw "$vs\VC\Auxiliary\Build\Microsoft.VCToolsVersion.default.txt").Trim()
    $tools = "$vs\VC\Tools\MSVC\$vc\bin\Hostx64\x64"
    $src = 'Driver\PortCls'
    $files = @(Get-ChildItem $src -Recurse -Filter '*.cpp' | Sort-Object FullName)
    $options = @('/nologo','/c','/kernel','/Zi','/O2','/GS','/guard:cf','/Gy','/Zc:threadSafeInit-',
        '/Zp8','/W4','/WX','/std:c++17','/X','/utf-8','/GR-','/Gz','/Zl','/D_AMD64_','/DAMD64',
        '/external:W0','/D_WIN64','/D_WIN32','/D_WIN32_WINNT=0x0A00','/DWINVER=0x0A00',
        '/DNTDDI_VERSION=0x0A00000B','/DUNICODE','/D_UNICODE','/DPC_IMPLEMENTATION','/D_NEW_DELETE_OPERATORS_','/DDBG=0',
        '/DKMDF_VERSION_MAJOR=1','/DKMDF_VERSION_MINOR=33','/DKMDF_MINIMUM_VERSION_REQUIRED=33',
        "/I$src\Inc","/I$src\Main","/I$src\Filters","/I$src\Utilities",
        "/external:I$wdk\Include\$kit\km","/external:I$wdk\Include\$kit\km\crt","/external:I$wdk\Include\wdf\kmdf\$kmdf",
        "/external:I$wdk\Include\$kit\shared","/external:I$sdk\Include\$kit\shared","/external:I$sdk\Include\$kit\ucrt",
        "/external:I$vs\VC\Tools\MSVC\$vc\include","/Fd$obj\compiler.pdb")
    & "$tools\cl.exe" @options "/Fo$obj\ClockTests.obj" Driver\ClockTests.cpp
    if ($LASTEXITCODE) { throw 'Render clock checks failed.' }
    foreach ($file in $files) {
        & "$tools\cl.exe" @options "/Fo$obj\$($file.BaseName).obj" $file.FullName
        if ($LASTEXITCODE) { throw "Driver compilation failed for $($file.Name)." }
    }
    & "$sdk\bin\$kit\x64\rc.exe" /nologo /x "/i$sdk\Include\$kit\um" "/i$sdk\Include\$kit\shared" "/fo$obj\Version.res" Driver\Version.rc
    if ($LASTEXITCODE) { throw 'Driver resource build failed.' }
    $objects = $files | ForEach-Object { "$obj\$($_.BaseName).obj" }
    $link = @('/nologo','/driver','/kernel','/machine:x64','/nodefaultlib','/subsystem:native,10.00',
        '/entry:FxDriverEntry','/dynamicbase','/nxcompat','/guard:cf','/debug:full','/opt:ref','/opt:icf',
        '/pdbaltpath:Win2HomePod.pdb',"/pdb:$obj\Win2HomePod.pdb","/out:$out\Win2HomePod.sys",
        "/libpath:$wdk\Lib\$kit\km\x64","/libpath:$wdk\Lib\wdf\kmdf\x64\$kmdf",
        'ntoskrnl.lib','hal.lib','wmilib.lib','portcls.lib','ksguid.lib','stdunk.lib','libcntpr.lib',
        'WdfLdr.lib','WdfDriverEntry.lib','BufferOverflowFastFailK.lib',"$obj\Version.res")
    & "$tools\link.exe" @link @objects
    if ($LASTEXITCODE) { throw 'Driver link failed.' }

    Copy-Item Driver\Win2HomePod.inf -Destination $out
    & "$wdk\tools\$kit\x64\InfVerif.exe" /w "$out\Win2HomePod.inf"
    if ($LASTEXITCODE) { throw 'INF verification failed.' }
    & "$wdk\tools\$kit\x64\InfVerif.exe" /h "$out\Win2HomePod.inf"
    if ($LASTEXITCODE) { throw 'Hardware submission INF verification failed.' }
    & "$wdk\bin\$kit\x64\ApiValidator.exe" "-BinaryPath:$PWD\$out\Win2HomePod.sys" "-SupportedApiXmlFiles:$wdk\build\$kit\universalDDIs\x64\UniversalDDIs.xml"
    if ($LASTEXITCODE) { throw 'Universal driver API validation failed.' }
    & "$wdk\bin\$kit\x86\Inf2Cat.exe" "/driver:$PWD\$out" /os:10_CO_X64,10_NI_X64,10_GE_X64 /uselocaltime
    if ($LASTEXITCODE) { throw 'Catalog generation failed.' }
    & "$vs\MSBuild\Current\Bin\MSBuild.exe" Driver\Device.vcxproj /p:Configuration=Release /p:Platform=x64 /nologo /v:minimal
    if ($LASTEXITCODE) { throw 'Device manager compilation failed.' }
    $checkPath = "$obj\unsigned-check"
    $null = New-Item -ItemType Directory -Force -Path $checkPath
    Copy-Item 'bin\Win2HomePodDevice.exe',"$out\Win2HomePod.*" -Destination $checkPath
    $test = Start-Process -FilePath "$checkPath\Win2HomePodDevice.exe" -ArgumentList '--check' -WindowStyle Hidden -PassThru -Wait
    if ($test.ExitCode -ne 2) { throw "Unexpected signature check exit code: $($test.ExitCode)" }
    Write-Host 'PASS  Device manager rejects unsigned driver'
    Write-Host "Unsigned development package: $out. No device has been installed."
}
finally {
    Pop-Location
}
