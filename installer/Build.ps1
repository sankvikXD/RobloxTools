#requires -Version 7.2
param([string]$Wix = 'wix', [switch]$NoRestore)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    $version = ([xml](Get-Content RobloxTools.csproj -Raw)).Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a three-part MSI version.' }
    $work = Join-Path $PWD ('obj/setup-' + [guid]::NewGuid().ToString('N').Substring(0,8))
    $payload = Join-Path $work 'RobloxTools'
    $output = Join-Path $PWD "Releases/v$version/02-Release"
    $ui = 'obj/wix/.wix/extensions/WixToolset.UI.wixext/5.0.2/wixext5/WixToolset.UI.wixext.dll'
    if (!(Test-Path -LiteralPath $ui)) {
        $tool = (Get-Command $Wix -ErrorAction Stop).Source
        New-Item 'obj/wix' -ItemType Directory -Force | Out-Null
        Push-Location 'obj/wix'
        try {
            & $tool extension add WixToolset.UI.wixext/5.0.2
            if ($LASTEXITCODE) { throw 'WiX UI extension download failed.' }
        } finally { Pop-Location }
    }
    $name = "RobloxTools-$version-win-x64"
    $publish = @('publish','RobloxTools.csproj','-c','Release','-r','win-x64','--self-contained','true',
                 '-p:DebugType=None','-p:SatelliteResourceLanguages=en','-o',$payload)
    if ($NoRestore) { $publish += '--no-restore' }
    dotnet @publish
    if ($LASTEXITCODE) { throw 'Publish failed.' }

    # Include the notices for the exact packages used in this build.
    $assets = Get-Content obj/project.assets.json -Raw | ConvertFrom-Json -AsHashtable
    $cache = $assets.packageFolders.Keys | Select-Object -First 1
    $deps = Get-Content "$payload/RobloxTools.deps.json" -Raw | ConvertFrom-Json -AsHashtable
    $packages = @{}
    foreach ($key in $deps.libraries.Keys) {
        $package,$revision = $key.ToLowerInvariant().Replace('runtimepack.','').Split('/')
        $packages[$package] = Join-Path $cache "$package/$revision"
    }
    $web = $packages['microsoft.web.webview2']
    $core = $packages['microsoft.netcore.app.runtime.win-x64']
    $desktop = $packages['microsoft.windowsdesktop.app.runtime.win-x64']
    $notices = New-Item "$payload/notices" -ItemType Directory
    Copy-Item "$web/LICENSE.txt" "$notices/WebView2-LICENSE.txt"
    Copy-Item "$web/NOTICE.txt" "$notices/WebView2-NOTICE.txt"
    Copy-Item "$core/LICENSE.TXT" "$notices/NET-LICENSE.txt"
    Copy-Item "$core/THIRD-PARTY-NOTICES.TXT" "$notices/NET-THIRD-PARTY-NOTICES.txt"
    Copy-Item "$desktop/LICENSE" "$notices/WindowsDesktop-LICENSE.txt"
    Copy-Item README.md,CHANGELOG.md $payload
    New-Item "$payload/docs" -ItemType Directory | Out-Null
    Copy-Item docs/accounts.png,docs/overlay.png,docs/resources.png,docs/ram-history.png,docs/session.png,docs/rules.png,docs/manage.png,docs/events.png,docs/mini.png,docs/themes.png,docs/regions.png,docs/alerts.png,docs/triggers.png,docs/report.jpg "$payload/docs"
    foreach ($required in 'RobloxTools.exe','RobloxCore.dll','RobloxTools.dll','WebView2Loader.dll','coreclr.dll','PresentationFramework.dll') {
        if (!(Test-Path -LiteralPath "$payload/$required")) { throw "Missing $required" }
    }

    # A stable component and per-user registry key path for each installed file.
    function Get-SetupIdentifier([string]$relative) {
        $bytes = [Text.Encoding]::UTF8.GetBytes($relative.ToLowerInvariant())
        [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).Substring(0,32)
    }
    $dirs = @{ '.' = 'INSTALLFOLDER' }
    $fragments = foreach ($directory in Get-ChildItem $payload -Directory -Recurse | Sort-Object { $_.FullName.Length }) {
        $relative = [IO.Path]::GetRelativePath($payload,$directory.FullName)
        $parent = $dirs[[IO.Path]::GetRelativePath($payload,$directory.Parent.FullName)]
        $dirs[$relative] = 'D' + (Get-SetupIdentifier $relative)
        '<DirectoryRef Id="{0}"><Directory Id="{1}" Name="{2}" /></DirectoryRef>' -f $parent,$dirs[$relative],[Security.SecurityElement]::Escape($directory.Name)
    }
    $files = Get-ChildItem $payload -File -Recurse -Force
    $components = foreach ($file in $files) {
        $relative = [IO.Path]::GetRelativePath($payload,$file.FullName)
        if ($relative -match 'profiles\.json|WebView2\\|\.pdb$|\.log$|\.env$|\.user$|test-webview|\.wixpdb$') { throw "Unexpected file $relative" }
        $dir = $dirs[[IO.Path]::GetRelativePath($payload,$file.DirectoryName)]
        $hash = Get-SetupIdentifier $relative
        if ($relative -eq 'RobloxTools.exe') { continue }
        $id = 'F' + $hash
        $componentGuid = [guid]::ParseExact((Get-SetupIdentifier "RobloxTools.PerUser.x64/$relative"),'N')
        '<Component Id="C{0}" Directory="{1}" Guid="{2}">' -f $hash,$dir,$componentGuid
        '<File Id="{0}" Source="{1}" KeyPath="no" />' -f $id,[Security.SecurityElement]::Escape($file.FullName)
        '<RegistryValue Root="HKCU" Key="Software\RobloxTools\Setup\Files" Name="{0}" Type="integer" Value="1" KeyPath="yes" />' -f $hash
        '</Component>'
    }
    $cleanup = foreach ($dir in $dirs.Values | Where-Object { $_ -ne 'INSTALLFOLDER' }) {
        '<RemoveFolder Id="Remove{0}" Directory="{0}" On="uninstall" />' -f $dir
    }
    @('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"><Fragment>'
      $fragments
      '<ComponentGroup Id="Payload">'
      $components
      '<Component Id="CleanFolders" Directory="INSTALLFOLDER" Guid="17CD6F03-680B-4A4D-998C-FECF2DAD1B64">'
      '<RegistryValue Root="HKCU" Key="Software\RobloxTools\Setup" Name="Directories" Type="integer" Value="1" KeyPath="yes"/>'
      $cleanup
      '</Component></ComponentGroup></Fragment></Wix>') | Set-Content "$work/Payload.wxs" -Encoding utf8
    & $Wix build installer/RobloxTools.wxs "$work/Payload.wxs" -ext $ui -arch x64 -d "Version=$version" -d "PayloadDir=$payload" -intermediateFolder "$work/intermediate" -o "$work/$name.msi"
    if ($LASTEXITCODE) { throw 'WiX build failed.' }

    # Extract the embedded cabinet and compare every file with the portable build.
    & $Wix msi decompile "$work/$name.msi" -x "$work/extract" -o "$work/Check.wxs"
    if ($LASTEXITCODE) { throw 'MSI extraction failed.' }
    $xml = [xml](Get-Content "$work/Check.wxs" -Raw)
    foreach ($dialog in 'WelcomeDlg','InstallDirDlg','BrowseDlg','RemovalOptions','VerifyReadyDlg','ProgressDlg','ExitDialog','SetupFailure','MaintenanceTypeDlg') {
        if (!$xml.SelectSingleNode("//*[local-name()='Dialog' and @Id='$dialog']")) {
            throw "Missing setup dialog $dialog"
        }
    }
    if (!$xml.SelectSingleNode("//*[local-name()='Property' and @Id='MsiLogging' and @Value]")) {
        throw 'Missing MSI logging configuration.'
    }
    $links = $xml.SelectNodes("//*[local-name()='Shortcut']")
    foreach ($folder in 'DesktopFolder','ProgramMenuFolder') {
        if (!($links | Where-Object { $_.Directory -eq $folder -and $_.Target -eq '[#AppExe]' })) { throw "Missing shortcut in $folder" }
    }
    $expected = $files | Get-FileHash | ForEach-Object Hash | Sort-Object
    $actual = Get-ChildItem "$work/extract/File" -Recurse -File | Get-FileHash | ForEach-Object Hash | Sort-Object
    if (Compare-Object $expected $actual) { throw 'MSI payload mismatch.' }
    [IO.Compression.ZipFile]::CreateFromDirectory($payload,"$work/$name.zip",[IO.Compression.CompressionLevel]::Optimal,$true)
    New-Item $output -ItemType Directory -Force | Out-Null
    Copy-Item "$work/$name.msi","$work/$name.zip" $output -Force
    Get-FileHash "$output/$name.msi","$output/$name.zip" | ForEach-Object {
        '{0}  {1}' -f $_.Hash.ToLowerInvariant(),[IO.Path]::GetFileName($_.Path)
    } | Set-Content "$output/SHA256SUMS.txt" -Encoding ascii
    Write-Host "Verified $($files.Count) MSI files and both shortcuts. Release files are in $output"
}
finally { Pop-Location }
