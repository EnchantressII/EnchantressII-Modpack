param([Parameter(Mandatory=$true)][string]$Ffmpeg, [string]$Key)
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $sdk = (& dotnet --list-sdks | Select-Object -Last 1)
    if ($sdk -notmatch '^(\S+) \[([^\]]+)\]') {throw 'Expected .NET SDK'}
    $compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
    $refs = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
    $libs = 'mscorlib','System','System.Core','System.Drawing','System.Web.Extensions'
    $options = @('/nologo','/nostdlib+','/langversion:latest','/optimize+','/platform:x64','/codepage:65001')
    foreach ($lib in $libs) { $options += "/r:$refs\$lib.dll" }
    & dotnet $compiler @options '/out:out/Examples.exe' tools/Examples.cs
    if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
    if ($Key) { & ./out/Examples.exe $Ffmpeg $Key } else { & ./out/Examples.exe $Ffmpeg }
    if($LASTEXITCODE -ne 0){throw 'Rendering failed'}
} finally { Pop-Location }
