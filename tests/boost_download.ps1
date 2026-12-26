$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$tmp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$name = 'BoostTest-' + [Guid]::NewGuid().ToString('N')
$folder = (New-Item -ItemType Directory -Path (Join-Path $tmp $name)).FullName
try {
    $sdk = (& dotnet --list-sdks | Select-Object -Last 1)
    if ($sdk -notmatch '^(\S+) \[([^\]]+)\]') { throw 'A .NET SDK with Roslyn is required.' }
    $compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
    $refs = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
    $dll = Join-Path $folder 'BoostTest.dll'
    $options = @('/nologo','/nostdlib+','/langversion:latest','/target:library','/codepage:65001','/nowarn:0649',"/out:$dll")
    foreach ($lib in 'mscorlib','System','System.Core','System.Xml','System.Security','System.Web.Extensions','System.IO.Compression') {
        $options += "/r:$refs\$lib.dll"
    }
    foreach ($file in 'Feed','Installer','OldPackages','DiscoveryHistory','PromoSession','BoostDownload') {
        $options += Join-Path $root "src\$file.cs"
    }
    $options += Join-Path $PSScriptRoot 'BoostDownload.cs'
    & dotnet $compiler @options
    if ($LASTEXITCODE -ne 0) { throw 'BoostDownload test compilation failed.' }
    $type = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll)).GetType('Pack.CheckBoostDownload', $true)
    $type::Run($folder)
    Write-Output 'BoostDownload local checks passed.'
}
finally {
    if ([IO.Path]::GetFullPath($folder) -cne [IO.Path]::GetFullPath((Join-Path $tmp $name))) {
        throw 'Unexpected test directory.'
    }
    Remove-Item -LiteralPath $folder -Recurse -Force
}
