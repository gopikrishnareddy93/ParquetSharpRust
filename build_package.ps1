[CmdletBinding()]
param(
    [string] $Dotnet = "dotnet"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$assets = Join-Path $root "artifacts\native"
$expected = @{
    "win-x64" = "parquet_sharp_rust_ffi.dll"
    "linux-x64" = "libparquet_sharp_rust_ffi.so"
}
$missing = @()
foreach ($rid in $expected.Keys) {
    if (-not (Test-Path (Join-Path $assets "$rid\native\$($expected[$rid])"))) { $missing += $rid }
}
if ($missing.Count -gt 0) {
    throw "Cannot assemble the Windows/Linux x64 package. Missing native assets: $($missing -join ', ')."
}

& (Join-Path $root "verify_native_dependencies.ps1") -LibraryPath (Join-Path $assets "win-x64\native\parquet_sharp_rust_ffi.dll")
if ($IsLinux) {
    & bash (Join-Path $root "verify_linux_dependencies.sh") (Join-Path $assets "linux-x64\native\libparquet_sharp_rust_ffi.so")
    if ($LASTEXITCODE -ne 0) { throw "Linux native dependency verification failed." }
}

$metadataJson = & cargo metadata --locked --format-version 1 --manifest-path (Join-Path $root "rust\Cargo.toml")
if ($LASTEXITCODE -ne 0) { throw "Cargo dependency metadata failed." }
$metadata = $metadataJson | ConvertFrom-Json
$included = [Collections.Generic.HashSet[string]]::new()
foreach ($target in @("x86_64-pc-windows-msvc", "x86_64-unknown-linux-gnu")) {
    $targetJson = & cargo metadata --locked --format-version 1 --manifest-path (Join-Path $root "rust\Cargo.toml") --filter-platform $target
    if ($LASTEXITCODE -ne 0) { throw "Dependency graph failed for $target." }
    foreach ($node in ($targetJson | ConvertFrom-Json).resolve.nodes) { [void]$included.Add($node.id) }
}
$notices = Join-Path $root "artifacts\notices"
if (Test-Path $notices) { Remove-Item $notices -Recurse -Force }
New-Item -ItemType Directory -Path $notices -Force | Out-Null
$inventory = foreach ($package in $metadata.packages | Sort-Object name, version) {
    if (-not $package.source -or -not $included.Contains($package.id)) { continue }
    $packageRoot = Split-Path $package.manifest_path
    $destination = Join-Path $notices "$($package.name)-$($package.version)"
    $files = @(Get-ChildItem $packageRoot -File -Recurse | Where-Object {
        $_.Name -match '^(LICENSE|LICENCE|NOTICE|COPYING|COPYRIGHT|UNLICENSE)([-.]|$)' `
            -or $_.FullName.Substring($packageRoot.Length) -match '[/\\](LICENSES?|LICENCES?)[/\\]'
    })
    if ($files.Count -eq 0) {
        $sharedApacheCrates = @(
            @{ name = "flatbuffers"; version = "25.12.19" },
            @{ name = "parquet-variant"; version = "60.1.0" },
            @{ name = "parquet-variant-compute"; version = "60.1.0" },
            @{ name = "parquet-variant-json"; version = "60.1.0" }
        )
        $matchedApache = $sharedApacheCrates | Where-Object {
            $_.name -eq $package.name -and $_.version -eq $package.version -and $package.license -eq "Apache-2.0"
        }
        $sharedBsdCrates = @(
            @{ name = "alloc-stdlib"; version = "0.3.0"; companion = "alloc-no-stdlib"; companionVersion = "3.0.0" }
        )
        $matchedBsd = $sharedBsdCrates | Where-Object {
            $_.name -eq $package.name -and $_.version -eq $package.version -and $package.license -eq "BSD-3-Clause"
        }
        if ($matchedApache) {
            if (-not (Test-Path (Join-Path $root "LICENSE.txt") -PathType Leaf)) {
                throw "The shared Apache-2.0 license for $($package.name) is missing: LICENSE.txt."
            }
        }
        elseif ($matchedBsd) {
            $companion = $metadata.packages | Where-Object {
                $_.name -eq $matchedBsd.companion -and $_.version -eq $matchedBsd.companionVersion
            } | Select-Object -First 1
            $companionLicense = if ($companion) { Join-Path (Split-Path $companion.manifest_path) "LICENSE" } else { $null }
            if (-not $companionLicense -or -not (Test-Path $companionLicense -PathType Leaf)) {
                throw "The shared BSD-3-Clause license for $($package.name) is missing from $($matchedBsd.companion) $($matchedBsd.companionVersion)."
            }
            New-Item -ItemType Directory -Path $destination -Force | Out-Null
            Copy-Item $companionLicense (Join-Path $destination "LICENSE") -Force
        }
        else {
            throw "No license files found for $($package.name) $($package.version)."
        }
    }
    foreach ($file in $files) {
        $relative = [IO.Path]::GetRelativePath($packageRoot, $file.FullName)
        $target = Join-Path $destination $relative
        New-Item -ItemType Directory -Path (Split-Path $target) -Force | Out-Null
        Copy-Item $file.FullName $target -Force
    }
    [ordered]@{ name = $package.name; version = $package.version; license = $package.license; source = $package.source }
}
$inventory | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $notices "native-dependencies.json") -Encoding utf8
Copy-Item (Join-Path $root "rust\Cargo.lock") (Join-Path $notices "Cargo.lock") -Force

& $Dotnet restore (Join-Path $root "csharp\ParquetSharpRust.csproj") --locked-mode
if ($LASTEXITCODE -ne 0) { throw "Locked managed restore failed." }
& $Dotnet pack (Join-Path $root "csharp\ParquetSharpRust.csproj") --no-restore --configuration Release `
    --output (Join-Path $root "artifacts\packages") -p:UseDevelopmentNative=false
if ($LASTEXITCODE -ne 0) { throw "Managed package assembly failed." }
