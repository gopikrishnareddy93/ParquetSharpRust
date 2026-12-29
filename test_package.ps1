[CmdletBinding()]
param(
    [string] $PackagePath,
    [string] $PublishDirectory,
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

$targets = Import-PowerShellDataFile "$PSScriptRoot\native_targets.psd1"
$runtimeIdentifier = [Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
if (-not $targets.ContainsKey($runtimeIdentifier)) { throw "Unsupported RID: $runtimeIdentifier" }
if ($PublishDirectory) { $PublishDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($PublishDirectory) }
if (-not $PackagePath) {
    $propertiesJson = & $Dotnet msbuild (Join-Path $PSScriptRoot "csharp\ParquetSharpRust.csproj") `
        -nologo -getProperty:PackageId,PackageVersion
    if ($LASTEXITCODE -ne 0) { throw "Cannot read the project package identity." }
    $properties = ($propertiesJson | ConvertFrom-Json).Properties
    if (-not $properties.PackageId -or -not $properties.PackageVersion) { throw "The project package identity is missing." }
    $PackagePath = Join-Path $PSScriptRoot "artifacts\packages\$($properties.PackageId).$($properties.PackageVersion).nupkg"
}
$package = (Resolve-Path $PackagePath).Path
$size = (Get-Item $package).Length
Write-Host "NuGet package: $size bytes"
if ($size -gt 100MB) { throw "Package exceeds the 100 MiB compressed size budget." }
$temporary = Join-Path ([IO.Path]::GetTempPath()) ("psr-package-test-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $temporary | Out-Null
try {
    $archive = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $manifest = Read-PackageManifest $archive
        $packageId = $manifest.package.metadata.id
        $version = $manifest.package.metadata.version
        if ($packageId -ne "ParquetSharpRust" -or -not $version) { throw "Expected a versioned ParquetSharpRust package." }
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
        $hashes = @{}
        foreach ($rid in $targets.Keys) {
            $library = $targets[$rid].Library
            $entry = $archive.GetEntry("runtimes/$rid/native/$library")
            if (-not $entry -or $entry.Length -eq 0) { throw "Missing native library for $rid." }
            Write-Host "${rid}: $($entry.Length) bytes ($($entry.CompressedLength) compressed)"
            $path = Join-Path $temporary "$rid-$library"
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $path)
            $hashes[$rid] = (Get-FileHash $path).Hash
            if ($rid -like "win-*") {
                & "$PSScriptRoot\verify_native_dependencies.ps1" -LibraryPath $path -Rid $rid
            } elseif ($IsLinux -and $rid -like "linux-*") {
                & bash (Join-Path $PSScriptRoot "verify_linux_dependencies.sh") $path $rid
                if ($LASTEXITCODE -ne 0) { throw "Packaged dependency verification failed for $rid." }
            }
        }
        if (@($archive.Entries | Where-Object FullName -like 'runtimes/*').Count -ne $targets.Count `
            -or ($archive.Entries | Where-Object FullName -match '\.(pdb|debug|dSYM)(/|$)')) {
            throw "Unexpected runtime assets or detached symbols in the package."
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
    $feed = [Security.SecurityElement]::Escape($packageDirectory)
    @"
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$feed" />
    <add key="nuget" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="ParquetSharpRust" /></packageSource>
    <packageSource key="nuget"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content (Join-Path $projectDirectory "NuGet.Config")
    $restorePath = Join-Path $temporary "packages"
    Push-Location $projectDirectory
    try {
        if ($PublishDirectory) {
            foreach ($rid in $targets.Keys) {
                $output = Join-Path $PublishDirectory $rid
                & $Dotnet publish $project -nodeReuse:false -c Release -f net11.0 -r $rid --no-self-contained -p:UseAppHost=false `
                    "-p:TargetFrameworks=net11.0" "-p:SmokePackageId=$packageId" "-p:SmokePackageVersion=$version" `
                    "-p:RestorePackagesPath=$restorePath" -o $output
                if ($LASTEXITCODE -ne 0) { throw "Package publish failed for $rid." }
                $files = @(Get-ChildItem $output -Recurse -File -Filter "*parquet_sharp_rust_ffi.*")
                if ($files.Count -ne 1 -or $files[0].Name -cne $targets[$rid].Library `
                    -or (Get-FileHash $files[0].FullName).Hash -ne $hashes[$rid]) {
                    throw "Expected only the exact $rid native library in publish output."
                }
            }
            return
        }
        $nativeExecutableName = if ($IsWindows) { "ParquetSharpRust.SmokeTest.exe" } else { "ParquetSharpRust.SmokeTest" }
        foreach ($framework in $frameworks) {
            & $Dotnet restore $project -nodeReuse:false "-p:TargetFrameworks=$framework" "-p:SmokePackageId=$packageId" "-p:SmokePackageVersion=$version" `
                --packages $restorePath
            if ($LASTEXITCODE -ne 0) { throw "Outside-checkout package restore failed." }
            & $Dotnet build $project -nodeReuse:false --no-restore -c Release "-p:TargetFrameworks=$framework" "-p:SmokePackageId=$packageId" "-p:SmokePackageVersion=$version"
            if ($LASTEXITCODE -ne 0) { throw "Outside-checkout package build failed." }
            & $Dotnet (Join-Path $projectDirectory "bin\Release\$framework\ParquetSharpRust.SmokeTest.dll")
            if ($LASTEXITCODE -ne 0) { throw "Outside-checkout package execution failed for $framework." }
        }
        & $Dotnet publish $project -nodeReuse:false -c Release -f net8.0 -r $runtimeIdentifier -p:PublishAot=true `
            "-p:TargetFrameworks=net8.0" "-p:SmokePackageId=$packageId" "-p:SmokePackageVersion=$version" `
            "-p:RestorePackagesPath=$restorePath"
        if ($LASTEXITCODE -ne 0) { throw "Outside-checkout Native AOT publish failed." }
        & (Join-Path $projectDirectory "bin\Release\net8.0\$runtimeIdentifier\publish\$nativeExecutableName")
        if ($LASTEXITCODE -ne 0) { throw "Outside-checkout Native AOT execution failed." }
    }
    finally { Pop-Location }
}
finally {
    Remove-Item $temporary -Recurse -Force
}
