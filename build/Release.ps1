param([Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Set-Location (Split-Path $PSScriptRoot)
$project = 'DeltaruneMusic.csproj'
$declared = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version
if ($Version -cnotmatch '^[0-9]+(\.[0-9]+){1,3}$' -or $Version -cne $declared) {
    throw "Enter the exact version from $project ($declared)"
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Join-Path $PWD 'artifacts'
$output = Join-Path $root 'release'
if (Test-Path $output) { throw "Use a clean build directory. Already exists: $output" }
$null = New-Item -ItemType Directory -Path $output
$checksums = foreach ($kind in 'compact','standalone') {
    $selfContained = if ($kind -eq 'standalone') { 'true' } else { 'false' }
    $folder = Join-Path $root "publish-$kind"
    if (Test-Path $folder) { throw "Already exists: $folder" }
    dotnet publish $project -c Release -r win-x64 --self-contained $selfContained -o $folder -p:DebugType=None -p:DebugSymbols=false | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $kind" }
    $product = (Get-Item "$folder/DeltaruneMusic.dll").VersionInfo.ProductVersion
    if ($product -cne $Version) { throw "Unexpected product version: $product" }
    if ((Test-Path "$folder/coreclr.dll") -ne ($kind -eq 'standalone')) { throw 'Runtime mismatch' }

    $readme = Get-Content README.md -Raw -Encoding utf8
    $readme = $readme -replace '(?m)^!\[.*?\]\(docs/.*?\)\r?\n',''
    $readme = $readme -replace '(?s)<details>\s*<summary>(Building from source|Сборка из исходников)</summary>.*?</details>',''
    $readme = $readme.Replace('(docs/', '(https://github.com/Qvazar127/DeltaruneMusic/blob/v' + $Version + '/docs/')
    $readme = $readme.Replace('(.github/workflows/', '(https://github.com/Qvazar127/DeltaruneMusic/actions/workflows/')
    Set-Content "$folder/README.md" $readme -Encoding utf8
    Copy-Item LICENSE,NAudio-LICENSE.txt,NVorbis-LICENSE.txt -Destination $folder
    $name = "DeltaruneMusic-v$Version-$kind.zip"
    $path = Join-Path $output $name
    [IO.Compression.ZipFile]::CreateFromDirectory($folder, $path)
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        foreach ($file in 'DeltaruneMusic.exe','DeltaruneMusic.dll','README.md','LICENSE','NAudio-LICENSE.txt','NVorbis-LICENSE.txt') {
            if (!$zip.GetEntry($file) -or !$zip.GetEntry($file).Length) { throw "Missing $file" }
        }
        if ($zip.Entries.FullName -match '\.(pdb|mp3|ogg|wav|deltacfg)$|^sans\.json$') { throw 'Unexpected release files' }
    } finally { $zip.Dispose() }
    (Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant() + "  $name"
}
$checksums | Set-Content "$output/SHA256-v$Version.txt" -Encoding ascii
$checksums
