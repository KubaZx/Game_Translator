# Buduje wersje portable i pakuje ja do dist\GameTranslatorOverlay-v{wersja}-win-x64.zip
param([string]$Configuration = "Release")

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$props = [xml](Get-Content "$root\Directory.Build.props")
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
Write-Host "Pakowanie GameTranslatorOverlay v$version ($Configuration)..."

# Czysty katalog docelowy: zadne pozostalosci z poprzednich buildow nie moga trafic do zipa.
$output = [IO.Path]::GetFullPath((Join-Path $root 'publish'))
if (Test-Path -LiteralPath $output) {
    $current = Get-Item -LiteralPath $output -Force
    if (!$current.PSIsContainer -or $current.Parent.FullName -ne $root -or
        ($current.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Nieprawidlowy katalog publikacji: $output"
    }
    Remove-Item -LiteralPath $output -Recurse -Force
}

function Publish-PortableProject([string]$Project, [string]$Folder, [string]$Executable) {
    dotnet publish $Project -c $Configuration -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=embedded `
        -o $Folder
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish $Project zakonczyl sie bledem ($LASTEXITCODE)" }
    if (!(Test-Path -LiteralPath (Join-Path $Folder $Executable) -PathType Leaf)) {
        throw "Brak programu $Executable w $Folder"
    }
}

Publish-PortableProject 'src/GameTranslatorOverlay.App' $output 'GameTranslatorOverlay.exe'
Publish-PortableProject 'tools/GameTranslatorOverlay.CorpusTool' (Join-Path $output 'CorpusTool') 'GameTranslatorOverlay.CorpusTool.exe'

# Osadzone dane debugowania maja sciezki zrodel zmapowane na neutralny korzen (PathMap w Directory.Build.props); osobnych PDB-ow nie dystrybuujemy.
Get-ChildItem -LiteralPath $output -Filter *.pdb -Recurse -File | Remove-Item -Force
& "$PSScriptRoot\BundleDocs.ps1" -Destination $output

New-Item -ItemType Directory -Force "$root\dist" | Out-Null
$zip = "$root\dist\GameTranslatorOverlay-v$version-win-x64.zip"
Compress-Archive -Path "$output\*" -DestinationPath $zip -Force

# Upewnij sie, ze archiwum zachowalo zweryfikowane sciezki i rozmiary.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    foreach ($file in Get-ChildItem -LiteralPath $output -File -Recurse) {
        $relative = $file.FullName.Substring($output.Length + 1)
        $entry = $archive.GetEntry($relative.Replace('\', '/'))
        if (!$entry) { $entry = $archive.GetEntry($relative) } # Windows PowerShell 5.1
        if (!$entry -or $entry.Length -ne $file.Length) { throw "Brak lub zly rozmiar w ZIP: $relative" }
    }
} finally {
    $archive.Dispose()
}

$size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Gotowe: $zip ($size MB)"
