[CmdletBinding()]
param(
    [string] $PackagePath,
    [string] $Dotnet = "dotnet"
)

$ErrorActionPreference = "Stop"
$frameworks = @("net8.0", "net10.0", "net11.0")

function Read-PackageManifest {
    param([IO.Compression.ZipArchive] $Archive)

    $entries = @($Archive.Entries | Where-Object { $_.FullName -notmatch '[/\\]' -and $_.FullName -like "*.nuspec" })
    if ($entries.Count -ne 1) { throw "Package must contain exactly one root nuspec." }
    $reader = [IO.StreamReader]::new($entries[0].Open())
    try { [xml]$manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
    return $manifest
}

$windows = [Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([Runtime.InteropServices.OSPlatform]::Windows)
$linux = [Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([Runtime.InteropServices.OSPlatform]::Linux)
if ((-not $windows -and -not $linux) `
    -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne [Runtime.InteropServices.Architecture]::X64) {
    throw "The package-consumption test requires Windows x64 or Linux x64."
}
if (-not $PackagePath) {
    $propertiesJson = & $Dotnet msbuild (Join-Path $PSScriptRoot "csharp\ParquetSharpRust.csproj") `
        -nologo -getProperty:PackageId,PackageVersion
    if ($LASTEXITCODE -ne 0) { throw "Cannot read the project package identity." }
    $properties = ($propertiesJson | ConvertFrom-Json).Properties
    if (-not $properties.PackageId -or -not $properties.PackageVersion) { throw "The project package identity is missing." }
    $PackagePath = Join-Path $PSScriptRoot "artifacts\packages\$($properties.PackageId).$($properties.PackageVersion).nupkg"
}
$package = (Resolve-Path $PackagePath).Path
$temporary = Join-Path ([IO.Path]::GetTempPath()) ("psr-package-test-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $temporary | Out-Null
try {
    $archive = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $manifest = Read-PackageManifest $archive
        $packageId = $manifest.package.metadata.id
        $version = $manifest.package.metadata.version
        if (-not $packageId -or -not $version) { throw "Package ID and version are required." }
        $license = $manifest.package.metadata.license
        if ($null -eq $license -or $license.type -ne "expression" -or $license.InnerText -ne "Apache-2.0") {
            throw "Package must declare the Apache-2.0 license expression."
        }
        $repository = $manifest.package.metadata.repository
        if ($null -eq $repository -or $repository.type -ne "git" -or [string]::IsNullOrWhiteSpace($repository.url)) {
            throw "Package must declare a git repository URL."
        }
        if ([string]::IsNullOrWhiteSpace([string]$manifest.package.metadata.tags)) {
            throw "Package must declare NuGet search tags."
        }
        $icon = [string]$manifest.package.metadata.icon
        if ($icon -ne "icon.png") {
            throw "Package must declare icon.png as its PackageIcon."
        }
        $iconEntry = $archive.GetEntry("icon.png")
        if (-not $iconEntry -or $iconEntry.Length -le 0) {
            throw "Package is missing a non-empty icon.png."
        }
        if (-not $archive.GetEntry("LICENSE.txt")) {
            throw "Package is missing LICENSE.txt."
        }
        if (-not $archive.GetEntry("llms.txt")) {
            throw "Package is missing llms.txt."
        }
        if (-not $archive.GetEntry("skills/parquetsharprust/SKILL.md")) {
            throw "Package is missing skills/parquetsharprust/SKILL.md."
        }
        foreach ($nativeAsset in @(
            "runtimes/win-x64/native/parquet_sharp_rust_ffi.dll",
            "runtimes/linux-x64/native/libparquet_sharp_rust_ffi.so"
        )) {
            if (-not $archive.GetEntry($nativeAsset)) {
                throw "Package is missing the native library: $nativeAsset."
            }
        }
        $nativePath = Join-Path $temporary "parquet_sharp_rust_ffi.dll"
        [IO.Compression.ZipFileExtensions]::ExtractToFile(
            $archive.GetEntry("runtimes/win-x64/native/parquet_sharp_rust_ffi.dll"), $nativePath)
        & (Join-Path $PSScriptRoot "verify_native_dependencies.ps1") -LibraryPath $nativePath
        if ($linux) {
            $linuxPath = Join-Path $temporary "libparquet_sharp_rust_ffi.so"
            [IO.Compression.ZipFileExtensions]::ExtractToFile(
                $archive.GetEntry("runtimes/linux-x64/native/libparquet_sharp_rust_ffi.so"), $linuxPath)
            & bash (Join-Path $PSScriptRoot "verify_linux_dependencies.sh") $linuxPath
            if ($LASTEXITCODE -ne 0) { throw "Packaged Linux native dependency verification failed." }
        }
        if ($archive.Entries | Where-Object {
            $_.FullName -like "runtimes/*" -and $_.FullName -notlike "runtimes/win-x64/*" `
                -and $_.FullName -notlike "runtimes/linux-x64/*"
        }) {
            throw "The package must contain only Windows x64 and Linux x64 native assets."
        }
        foreach ($framework in $frameworks) {
            if (-not $archive.GetEntry("lib/$framework/ParquetSharpRust.dll")) {
                throw "Package is missing the $framework managed library."
            }
        }
        if ($archive.Entries | Where-Object {
            ($_.FullName -like "lib/*" -and ($_.FullName -split "/")[1] -notin $frameworks) `
                -or $_.FullName -like "buildTransitive/*"
        }) {
            throw "The current release must not contain legacy framework assets or copy targets."
        }
    }
    finally { $archive.Dispose() }

    $symbols = [IO.Compression.ZipFile]::OpenRead([IO.Path]::ChangeExtension($package, ".snupkg"))
    try {
        $symbolManifest = Read-PackageManifest $symbols
        if ($symbolManifest.package.metadata.id -ne $packageId -or $symbolManifest.package.metadata.version -ne $version) {
            throw "Symbol package identity must match the main package."
        }
        $expectedSymbols = @($frameworks | ForEach-Object { "lib/$_/ParquetSharpRust.pdb" })
        if ($symbols.Entries | Where-Object { $_.FullName -like "*.pdb" -and $_.FullName -notin $expectedSymbols }) {
            throw "The symbol package must contain only the managed portable PDBs; native Windows PDBs are not supported by nuget.org."
        }
        foreach ($symbolPath in $expectedSymbols) {
            $entry = $symbols.GetEntry($symbolPath)
            if (-not $entry) { throw "Symbol package is missing $symbolPath." }
            $stream = $entry.Open()
            $buffer = [IO.MemoryStream]::new()
            try {
                $stream.CopyTo($buffer)
                $buffer.Position = 0
                $provider = [Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream(
                    $buffer, [Reflection.Metadata.MetadataStreamOptions]::LeaveOpen, 0)
                try { [void]$provider.GetMetadataReader() } finally { $provider.Dispose() }
            }
            finally { $buffer.Dispose(); $stream.Dispose() }
        }
    }
    finally { $symbols.Dispose() }

    $projectDirectory = Join-Path $temporary "project"
    New-Item -ItemType Directory -Path $projectDirectory | Out-Null
    Copy-Item (Join-Path $PSScriptRoot "csharp.smoketest\ParquetSharpRust.SmokeTest.csproj") $projectDirectory
    Copy-Item (Join-Path $PSScriptRoot "csharp.smoketest\Program.cs") $projectDirectory
    Copy-Item (Join-Path $PSScriptRoot "global.json") $projectDirectory
    $project = Join-Path $projectDirectory "ParquetSharpRust.SmokeTest.csproj"
    $packageDirectory = Split-Path $package
    Push-Location $projectDirectory
    try {
        $runtimeIdentifier = if ($windows) { "win-x64" } else { "linux-x64" }
        $nativeExecutableName = if ($windows) { "ParquetSharpRust.SmokeTest.exe" } else { "ParquetSharpRust.SmokeTest" }
        foreach ($framework in $frameworks) {
            & $Dotnet restore $project -nodeReuse:false "-p:TargetFrameworks=$framework" "-p:SmokePackageId=$packageId" "-p:SmokePackageVersion=$version" `
                "-p:RestoreAdditionalProjectSources=$packageDirectory" --packages (Join-Path $temporary "packages")
            if ($LASTEXITCODE -ne 0) { throw "Outside-checkout package restore failed." }
            & $Dotnet build $project -nodeReuse:false --no-restore -c Release "-p:TargetFrameworks=$framework" "-p:SmokePackageId=$packageId" "-p:SmokePackageVersion=$version"
            if ($LASTEXITCODE -ne 0) { throw "Outside-checkout package build failed." }
            & $Dotnet (Join-Path $projectDirectory "bin\Release\$framework\ParquetSharpRust.SmokeTest.dll")
            if ($LASTEXITCODE -ne 0) { throw "Outside-checkout package execution failed for $framework." }
        }
        & $Dotnet publish $project -nodeReuse:false -c Release -f net8.0 -r $runtimeIdentifier -p:PublishAot=true `
            "-p:TargetFrameworks=net8.0" "-p:SmokePackageId=$packageId" "-p:SmokePackageVersion=$version" `
            "-p:RestoreAdditionalProjectSources=$packageDirectory" --packages (Join-Path $temporary "packages")
        if ($LASTEXITCODE -ne 0) { throw "Outside-checkout Native AOT publish failed." }
        & (Join-Path $projectDirectory "bin\Release\net8.0\$runtimeIdentifier\publish\$nativeExecutableName")
        if ($LASTEXITCODE -ne 0) { throw "Outside-checkout Native AOT execution failed." }
    }
    finally { Pop-Location }
}
finally {
    Remove-Item $temporary -Recurse -Force
}
