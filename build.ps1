param([switch]$Tests, [string]$LocalVersion, [string]$PromoServer, [string]$IsolatedDestination)
$ErrorActionPreference = 'Stop'
$buildRoot = $PSScriptRoot
if ($IsolatedDestination) {
    if ($LocalVersion) { throw 'An isolated build keeps the catalog version.' }
    # Only use a fresh directory. It must not contain links to published artifacts.
    $buildRoot = (New-Item -ItemType Directory -Path $IsolatedDestination).FullName
    foreach ($folder in 'src','tests','catalog','tools') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $folder) -Destination $buildRoot -Recurse
    }
    $previews = New-Item -ItemType Directory -Path (Join-Path $buildRoot 'previews')
    Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'previews') -Filter '*.png' -File |
        Copy-Item -Destination $previews.FullName
}
Push-Location $buildRoot
try {
    $catalog = Get-Content -LiteralPath 'catalog/catalog.json' -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($catalog.tag -cnotmatch '^v(\d+\.\d+\.\d+)$') { throw 'Invalid release tag' }
    $version = $Matches[1]
    $release = Join-Path 'out' $catalog.tag
    if ($IsolatedDestination) {
        New-Item -ItemType Directory -Path $release -Force | Out-Null
        Copy-Item -LiteralPath 'catalog/catalog.json' -Destination $release
    }
    if ((Get-FileHash -LiteralPath 'catalog/catalog.json').Hash -ne (Get-FileHash -LiteralPath "$release/catalog.json").Hash) {
        throw 'Staged catalog and embedded catalog do not match.'
    }
    if ($LocalVersion) {
        if ($LocalVersion -cnotmatch '^\d+\.\d+\.\d+$' -or [version]$LocalVersion -le [version]$version) {
            throw 'The local installer version must be newer than the published catalog.'
        }
        $version = $LocalVersion
        $release = Join-Path 'out/local-only' "v$version"
        New-Item -ItemType Directory -Path $release -Force | Out-Null
    }
    if ($PromoServer) {
        $localTest = $LocalVersion -and $PromoServer -cmatch '^http://127\.0\.0\.1:[0-9]+/exec$'
        if (!$localTest -and $PromoServer -cnotmatch '^https://script\.google\.com/macros/s/[a-zA-Z0-9_-]+/exec$') {
            throw 'Use the Google Apps Script web app HTTPS /exec URL.'
        }
        $PromoServer = ([Uri]$PromoServer).AbsoluteUri
    }
    $sdk = (& dotnet --list-sdks | Select-Object -Last 1)
    if ($sdk -notmatch '^(\S+) \[([^\]]+)\]') { throw 'A .NET SDK with Roslyn is required.' }
    $compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
    $refs = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
    $libs = 'mscorlib','System','System.Core','System.Security','Microsoft.CSharp','System.Xml','System.Web.Extensions','System.IO.Compression','System.Drawing','System.Xaml','WindowsBase','PresentationCore','PresentationFramework','System.Windows.Forms'
    $common = @('/nologo','/nostdlib+','/langversion:latest','/deterministic+','/optimize+','/platform:x64','/codepage:65001','/nowarn:0649','/resource:catalog/catalog.json,catalog.json')
    foreach ($lib in $libs) { $common += "/r:$refs\$lib.dll" }
    $winmd = Get-ChildItem -LiteralPath "${env:ProgramFiles(x86)}\Windows Kits\10\UnionMetadata" -Directory |
        Where-Object { $_.Name -match '^10\.0\.\d+\.\d+$' -and (Test-Path -LiteralPath "$($_.FullName)\Windows.winmd") } |
        Sort-Object { [version]$_.Name } | Select-Object -Last 1
    if (!$winmd) { throw 'Install the Windows 10 or 11 SDK for desktop notifications.' }
    $common += "/r:$refs\Facades\System.Runtime.dll", "/r:$($winmd.FullName)\Windows.winmd"
    if ($catalog.items | Where-Object bundled) { throw 'All packages must be downloadable.' }
    $manifest = '/win32manifest:src/app.manifest'
    $ui = @($manifest,'/resource:src/Main.xaml,Main.xaml','/resource:src/assets/brand.png,brand.png','/resource:src/assets/gf1r3.png,gf1r3.png','/win32icon:src/assets/brand.ico')
    foreach ($preview in Get-ChildItem -LiteralPath 'previews' -File | Sort-Object Name) {
        if ($preview.Extension -eq '.png') { $ui += "/resource:previews/$($preview.Name),previews/$($preview.Name)" }
    }
    $core = @('/resource:src/exclusions.json,exclusions.json','src/Feed.cs','src/PackageDelta.cs','src/Installer.cs','src/OldPackages.cs','src/DiscoveryHistory.cs','src/InstallerUpdate.cs','src/PromoSession.cs')
    $engine = $core + @('src/AutoUpdate.cs','src/UpdateTask.cs','src/PromoVault.cs','src/PromoWorker.cs',
        'src/BackgroundCheck.cs','src/DesktopOptions.cs','src/ResidentTray.cs','src/UpdateNotice.cs')
    $info = 'out/ReleaseInfo.g.cs'
    @(
        'using System.Reflection;'
        '[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]'
        '[assembly: AssemblyTitle("Wot Modpack by EnchantressII")]'
        '[assembly: AssemblyProduct("Wot Modpack by EnchantressII")]'
        "[assembly: AssemblyVersion(`"$version.0`")]"
        "[assembly: AssemblyFileVersion(`"$version.0`")]"
        "[assembly: AssemblyInformationalVersion(`"$version`")]"
        "[assembly: AssemblyMetadata(`"PromoServer`", `"$PromoServer`")]"
    ) | Set-Content -LiteralPath $info -Encoding Ascii
    $app = $engine + @($info,'src/Gif.cs','src/Thumbnails.cs','src/Preview.cs','src/News.cs','src/InstallDialog.cs','src/WaitTray.cs','src/ProgramUpdate.cs','src/PromoWindow.cs','src/DesktopWindow.cs','src/RemovalWindow.cs','src/CleanupWindow.cs','src/TitleBar.cs','src/ModSettings.cs','src/ColorPicker.cs','src/EditorProfile.cs','src/BoostCatalog.cs','src/BoostDownload.cs','src/BoostHardware.cs','src/FrameLimitCheck.cs','src/BoostWindow.cs','src/Window.cs')
    function Build-Executable([string]$path, [string[]]$options) {
        & dotnet $compiler @common "/out:$path" @options
        if ($LASTEXITCODE -ne 0) { throw "Compilation failed $path" }
        Write-Output "Built $path"
    }
    $app += 'src/InstalledApp.cs'
    $toolName = 'EnchantressII_Uninstall.exe'
    $tool = "out/$toolName"
    $toolInfo = 'out/UninstallInfo.g.cs'
    @(
        'using System.Reflection;'
        '[assembly: AssemblyTitle("EnchantressII Uninstaller")]'
        '[assembly: AssemblyProduct("EnchantressII Uninstaller")]'
        "[assembly: AssemblyVersion(`"$version.0`")]"
        "[assembly: AssemblyFileVersion(`"$version.0`")]"
        "[assembly: AssemblyInformationalVersion(`"$version`")]"
    ) | Set-Content -LiteralPath $toolInfo -Encoding Ascii
    $toolSources = $engine + @($toolInfo,'src/InstalledApp.cs','src/UninstallFiles.cs','src/UninstallCache.cs',
        'src/UninstallBackground.cs','src/Uninstaller.cs','src/UninstallMods.cs','src/BoostCatalog.cs','src/BoostDownload.cs',$manifest,
        '/resource:src/Uninstall.xaml,Uninstall.xaml','/resource:src/assets/brand.png,brand.png','/win32icon:src/assets/brand.ico')
    Build-Executable $tool ($toolSources + '/target:winexe' + '/main:Pack.Uninstaller')
    $fileName = "EnchantressII_v$version.exe"
    $exe = Join-Path $release $fileName
    Build-Executable $exe ($app + $ui + "/resource:$tool,$toolName" + '/target:winexe')
    # 1.0.2 looks up this exact name in the checksum list and release.
    if (!$LocalVersion -and !$IsolatedDestination) { Copy-Item -LiteralPath $exe -Destination (Join-Path $release 'EnchantressII.exe') }
    # Check the final PE, including resources added by any future build steps.
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $buildRoot $exe)))
    $resources = $assembly.GetManifestResourceNames()
    if ($assembly.GetName().Version.ToString(3) -ne $version) { throw 'Unexpected installer version.' }
    $allowed = @('catalog.json','exclusions.json','Main.xaml','brand.png','gf1r3.png',$toolName) +
        @(Get-ChildItem -LiteralPath 'previews' -File | Where-Object Extension -EQ '.png' | ForEach-Object { "previews/$($_.Name)" })
    if (Compare-Object -ReferenceObject $allowed -DifferenceObject $resources -CaseSensitive) {
        throw 'Unexpected installer resources. Only the catalog, exclusion rules, interface assets and uninstaller are allowed.'
    }
    Build-Executable 'out/Preview.exe' ($app + $ui + '/target:winexe' + '/define:DEMO')
    $client = 'out/sandbox/Client'
    New-Item -ItemType Directory -Path "$client/mods/$($catalog.game)" -Force | Out-Null
    $xml = "<version.xml><version>v.$($catalog.game) #1018</version><meta><realm>EU</realm></meta></version.xml>"
    [IO.File]::WriteAllText((Join-Path $buildRoot "$client/version.xml"), $xml)
    $files = if ($LocalVersion -or $IsolatedDestination) { $fileName } else { @($catalog.items.file) + 'catalog.json' + $fileName + 'EnchantressII.exe' }
    $hashes = foreach ($name in $files) {
        $hash = (Get-FileHash -LiteralPath (Join-Path $release $name) -Algorithm SHA256).Hash.ToLowerInvariant()
        $row = $catalog.items | Where-Object file -EQ $name
        if ($row -and $hash -ne $row.sha256) { throw "SHA-256 mismatch $name" }
        # Verify the full local set, but publish checksums only for this release's attachments.
        if (!$row -or !$row.packageTag -or $row.packageTag -ceq $catalog.tag) { "$hash  $name" }
    }
    if (!$LocalVersion -and !$IsolatedDestination) {
        foreach ($row in $catalog.items) {
            $delta = $row.delta
            if ($delta) {
                if ($delta.file -cne ($row.file + '.delta') -or $delta.file -cnotmatch '^[A-Za-z0-9_][A-Za-z0-9_.-]*\.wotmod\.delta$') {
                    throw 'Invalid delta filename'
                }
                $patch = Get-Item -LiteralPath (Join-Path $release $delta.file)
                $hash = (Get-FileHash -LiteralPath $patch.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
                if ($hash -cne $delta.sha256 -or $patch.Length -ne $delta.size) { throw "Delta mismatch $($delta.file)" }
                if ($delta.tag -ceq $catalog.tag) { $hashes += "$hash  $($delta.file)" }
            }
            $archive = $row.archive
            if (!$archive) { continue }
            if ($archive.file -cne ($row.file + '.zip') -or $archive.file -cnotmatch '^[A-Za-z0-9_][A-Za-z0-9_.-]*\.wotmod\.zip$') {
                throw 'Invalid archive filename'
            }
            $zip = Get-Item -LiteralPath (Join-Path $release $archive.file)
            $hash = (Get-FileHash -LiteralPath $zip.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($hash -cne $archive.sha256 -or $zip.Length -ne $archive.size) { throw "Archive mismatch $($archive.file)" }
            if ($archive.tag -ceq $catalog.tag) { $hashes += "$hash  $($archive.file)" }
        }
    }
    $hashes | Set-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') -Encoding Ascii
    if ($Tests) {
        Build-Executable 'out/BoostUI.exe' ($app + $ui + 'tests/BoostUI.cs' + '/target:exe' + '/main:Pack.BoostUI' + '/define:DEMO')
        Build-Executable 'out/DesktopUsage.exe' @('tests/DesktopUsage.cs','/target:exe','/main:Pack.DesktopUsage')
        Build-Executable 'out/Scheduler.exe' @('tests/Scheduler.cs','/target:exe','/main:Pack.SchedulerTests')
        Build-Executable 'out/ResidentTray.exe' @($manifest,'src/ResidentTray.cs','tests/TrayDpi.cs','tests/ResidentTray.cs','/resource:src/assets/brand.png,brand.png','/target:exe','/main:Pack.ResidentTrayTests')
        Build-Executable 'out/TraySmoke.exe' ($app + $ui + 'tests/TrayDpi.cs' + 'tests/TraySmoke.cs' + '/target:exe' + '/main:Pack.TraySmoke' + '/define:DEMO')
        $common += '/define:ISOLATED_TESTS'
        Build-Executable 'out/UninstallTests.exe' ($toolSources + "/resource:$tool,$toolName" +
            'tests/Uninstall.cs' + 'tests/UninstallBackground.cs' + 'tests/UninstallMods.cs' + '/target:exe' + '/main:Pack.UninstallTests')
        Build-Executable 'out/SettingsTests.exe' ($app + $ui + 'tests/ModSettings.cs' + '/target:exe' + '/main:Pack.SettingsTests')
        Build-Executable 'out/EditorAccess.exe' ($app + $ui + 'tests/EditorAccess.cs' + '/target:exe' + '/main:Pack.EditorAccess')
        Build-Executable 'out/Background.exe' ($app + $ui + 'tests/Background.cs' + '/target:exe' + '/main:Pack.BackgroundTests')
        Build-Executable 'out/RemovalUI.exe' ($app + $ui + 'tests/RemovalUI.cs' + '/target:exe' + '/main:Pack.RemovalUI')
        Build-Executable 'out/UpdateNotice.exe' @('src/UpdateNotice.cs','tests/UpdateNotice.cs','/resource:src/assets/brand.png,brand.png','/target:exe','/main:Pack.UpdateNoticeTests')
        Build-Executable 'out/CatalogCache.exe' ($core + @('tests/CatalogCache.cs','/target:exe','/main:Pack.CatalogCacheTests'))
        if (Test-Path -LiteralPath 'tests/Promo.cs') {
            Build-Executable 'out/Promo.exe' ($app + $ui + 'tests/Promo.cs' + '/target:exe' + '/main:Pack.PromoTests')
        }
        Build-Executable 'out/InstallerUpdate.exe' ($core + @('tests/InstallerUpdate.cs','/target:exe','/main:Pack.CheckInstallerUpdate'))
        $discovery = $app + $ui + 'tests/Discovery.cs' + '/target:exe' + '/main:Pack.Discovery'
        Build-Executable 'out/Discovery.exe' $discovery
        if ($catalog.newIds.Count) {
            # Same installer version, freshly announced packages absent from the embedded catalog.
            $baseline = Get-Content -LiteralPath 'catalog/catalog.json' -Raw -Encoding UTF8 | ConvertFrom-Json
            $baseline.items = @($baseline.items | Where-Object { $_.id -notin $catalog.newIds })
            $baseline.newIds = @()
            [IO.File]::WriteAllText((Join-Path $buildRoot 'out/baseline.json'), ($baseline | ConvertTo-Json -Depth 10))
            $standard = $common
            try {
                $common = $common -replace '^/resource:catalog/catalog.json,', '/resource:out/baseline.json,'
                Build-Executable 'out/DiscoveryBaseline.exe' $discovery
            } finally { $common = $standard }
        }
        Build-Executable 'out/Smoke.exe' ($core + @('tests/Smoke.cs','/target:exe','/main:Pack.Smoke'))
        Build-Executable 'out/OldVersions.exe' ($core + @('tests/OldVersions.cs','/target:exe','/main:Pack.OldVersions'))
        Build-Executable 'out/Transfers.exe' ($core + @('tests/Transfers.cs','/target:exe','/main:Pack.Transfers'))
        Build-Executable 'out/ArchiveTransfers.exe' ($core + @('tests/ArchiveTransfers.cs','/target:exe','/main:Pack.ArchiveTransfers'))
        Build-Executable 'out/DeltaTransfers.exe' ($engine + @('tests/DeltaTransfers.cs','/target:exe','/main:Pack.DeltaTransfers'))
        if (Test-Path -LiteralPath 'tests/PromoAuto.cs') {
            Build-Executable 'out/PromoAuto.exe' ($engine + @('tests/PromoAuto.cs','/target:exe','/main:Pack.PromoAuto'))
        }
        Build-Executable 'out/PrivateSync.exe' ($engine + @('tests/PrivateSync.cs','/target:exe','/main:Pack.PrivateSync'))
        Build-Executable 'out/PublicSync.exe' ($core + @('src/Gif.cs','src/Thumbnails.cs','tests/PublicSync.cs','/target:exe','/main:Pack.PublicSync'))
        Build-Executable 'out/Patch.exe' ($engine + @('tests/Patch.cs','/target:exe','/main:Pack.Patch'))
        if (Test-Path -LiteralPath 'tests/Snapshot.cs') {
            Build-Executable 'out/Snapshot.exe' ($app + $ui + 'tests/Snapshot.cs' + '/target:exe' + '/main:Pack.Snapshot')
        }
    }
} finally { Pop-Location }
