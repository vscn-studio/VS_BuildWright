param([string]$Version = '1.0.11')

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Assert-Check($condition, [string]$message) {
    if (-not $condition) { throw $message }
}

function Read-ZipText($zip, [string]$name) {
    $reader = [IO.StreamReader]::new($zip.GetEntry($name).Open())
    try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
}

function Test-Package([string]$modid, [string]$assembly, [string]$side, [hashtable]$files) {
    $package = Join-Path $projectRoot "artifacts/$modid-$Version.zip"
    $zip = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $actual = @($zip.Entries | Where-Object { $_.Name } | ForEach-Object { $_.FullName.Replace('\', '/') })
        $difference = @(Compare-Object @($files.Keys | Sort-Object) @($actual | Sort-Object))
        Assert-Check ($difference.Count -eq 0) "$modid package contains missing, duplicate or unexpected files: $($difference | Out-String)"
        foreach ($name in $files.Keys) {
            $entry = $zip.GetEntry($name)
            $stream = $entry.Open()
            $sha = [Security.Cryptography.SHA256]::Create()
            try { $hash = [Convert]::ToHexString($sha.ComputeHash($stream)) }
            finally { $stream.Dispose(); $sha.Dispose() }
            $sourceHash = (Get-FileHash -LiteralPath (Join-Path $projectRoot $files[$name]) -Algorithm SHA256).Hash
            Assert-Check ($hash -eq $sourceHash) "$modid/$name differs from the current source or Release build"
        }
        $manifest = Read-ZipText $zip 'modinfo.json' | ConvertFrom-Json
        Assert-Check ($manifest.modid -ceq $modid -and $manifest.version -ceq $Version -and $manifest.side -ceq $side) "$modid has incorrect identity/version/side"
        $assemblyPath = Join-Path $projectRoot $files[$assembly]
        $assemblyVersion = [Reflection.AssemblyName]::GetAssemblyName($assemblyPath).Version.ToString()
        $expectedAssemblyVersion = ($Version -split '-', 2)[0] + '.0'
        Assert-Check ($assemblyVersion -ceq $expectedAssemblyVersion) "$modid assembly version is $assemblyVersion"
        if ($side -eq 'Client') {
            Assert-Check ($manifest.dependencies.PSObject.Properties.Name -notcontains 'vsimgui') 'Client package must not require VSImGui'
            $en = Read-ZipText $zip 'assets/buildwright/lang/en.json' | ConvertFrom-Json -AsHashtable
            $zh = Read-ZipText $zip 'assets/buildwright/lang/zh-cn.json' | ConvertFrom-Json -AsHashtable
            $keyDifference = @(Compare-Object @($en.Keys | Sort-Object) @($zh.Keys | Sort-Object))
            Assert-Check ($keyDifference.Count -eq 0) 'Client language key sets differ'
            foreach ($language in @($en, $zh)) {
                Assert-Check (-not @($language.Keys | Where-Object { $_ -match 'website|ui\.schematics\.' }).Count) 'Legacy website keys remain in the package'
                Assert-Check (-not [string]::IsNullOrWhiteSpace($language['buildwright:ui.workbench.dock.community'])) 'Community browser menu is missing'
                foreach ($entry in @('title', 'network-title', 'network', 'rights-title', 'rights', 'allow')) {
                    Assert-Check (-not [string]::IsNullOrWhiteSpace($language["buildwright:ui.community.consent-$entry"])) "Missing community notice text for $entry"
                }
                Assert-Check (-not [string]::IsNullOrWhiteSpace($language['buildwright:ui.community.download'])) 'Community download action is missing'
                Assert-Check (-not [string]::IsNullOrWhiteSpace($language['buildwright:ui.community.downloaded-title'])) 'Community download completion title is missing'
                Assert-Check ($language['buildwright:ui.community.downloaded-title'] -notmatch '\{\d+\}') 'Community download completion title must not contain format placeholders'
                Assert-Check ($language['buildwright:ui.kofi'] -like '*Ko-fi*') 'Ko-fi button is missing'
                Assert-Check (-not [string]::IsNullOrWhiteSpace($language['buildwright:ui.model.material-rights'])) 'Model material-rights notice is missing'
            }
        }
        Write-Output "$modid $Version passed: $($actual.Count) files, assembly $assemblyVersion, source/ZIP SHA256 match."
    } finally { $zip.Dispose() }
}

$clientFiles = @{
    'Buildwright.dll' = 'bin/Release/Mods/buildwright/Buildwright.dll'
    'modinfo.json' = 'modinfo.json'
    'modicon.png' = 'modicon.png'
    'COPYRIGHT.md' = 'COPYRIGHT.md'
    'LICENSE' = 'LICENSE'
    'LICENSE-Fieldwright.txt' = 'LICENSE-Fieldwright.txt'
    'LICENSE-QPTech.txt' = 'LICENSE-QPTech.txt'
    'assets/buildwright/lang/en.json' = 'assets/buildwright/lang/en.json'
    'assets/buildwright/lang/zh-cn.json' = 'assets/buildwright/lang/zh-cn.json'
}
$icons = Get-ChildItem -LiteralPath (Join-Path $projectRoot 'assets/buildwright/textures/icons') -Filter '*.svg' -File
$kofiIcon = 'assets/buildwright/textures/icons/kofi_symbol.png'
Assert-Check (Test-Path -LiteralPath (Join-Path $projectRoot $kofiIcon)) 'Ko-fi symbol is missing'
$clientFiles[$kofiIcon] = $kofiIcon
foreach ($icon in $icons) {
    $path = "assets/buildwright/textures/icons/$($icon.Name)"
    $clientFiles[$path] = $path
    $svg = [xml](Get-Content -LiteralPath $icon.FullName -Raw)
    Assert-Check ($svg.svg.viewBox -eq '0 0 512 512') "Invalid workbench icon $path"
}
Test-Package 'buildwright' 'Buildwright.dll' 'Client' $clientFiles
Test-Package 'buildwrightserver' 'BuildwrightServer.dll' 'Server' @{
    'BuildwrightServer.dll' = 'bin/Release/Mods/buildwrightserver/BuildwrightServer.dll'
    'modinfo.json' = 'BuildwrightServer/modinfo.json'
    'modicon.png' = 'BuildwrightServer/modicon.png'
    'COPYRIGHT.md' = 'BuildwrightServer/COPYRIGHT.md'
    'LICENSE' = 'LICENSE'
}
