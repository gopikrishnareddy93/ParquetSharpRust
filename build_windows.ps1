[CmdletBinding()]
param(
    [ValidateSet("generate", "verify", "build", "test", "pack")]
    [string] $Action = "build"
)

$ErrorActionPreference = "Stop"
$Root = $PSScriptRoot
$CbindgenVersion = "0.29.4"
$HeaderRelativePath = "rust\include\parquet_sharp_rust_ffi.h"
$BindingsRelativePath = "csharp\Interop\Generated\NativeMethods.cs"
$GenerationDirectory = Join-Path $Root "csharp\Interop\Generation"

function Invoke-Checked {
    param(
        [Parameter(Mandatory = $true)][string] $File,
        [Parameter(Mandatory = $true)][string[]] $Arguments
    )

    & $File @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$File failed with exit code $LASTEXITCODE."
    }
}

function Get-DotnetPath {
    $candidates = [System.Collections.Generic.List[string]]::new()
    $onPath = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -ne $onPath) {
        $candidates.Add($onPath.Source)
    }
    if ($env:DOTNET_ROOT) {
        $candidates.Add((Join-Path $env:DOTNET_ROOT "dotnet.exe"))
    }
    $candidates.Add((Join-Path $HOME ".dotnet\dotnet.exe"))
    $candidates.Add((Join-Path $HOME ".dotnet-sdk10\dotnet.exe"))
    if ($env:ProgramFiles) {
        $candidates.Add((Join-Path $env:ProgramFiles "dotnet\dotnet.exe"))
    }

    foreach ($candidate in ($candidates | Select-Object -Unique)) {
        if (-not (Test-Path $candidate)) {
            continue
        }
        & $candidate --version 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) {
            return $candidate
        }
    }

    throw "A .NET SDK compatible with global.json was not found. Install one or set DOTNET_ROOT."
}

function Get-CargoPath {
    $onPath = Get-Command cargo -ErrorAction SilentlyContinue
    if ($null -ne $onPath) {
        return $onPath.Source
    }

    $cargo = Join-Path $HOME ".cargo\bin\cargo.exe"
    if (Test-Path $cargo) {
        return $cargo
    }

    throw "Cargo was not found. Install Rust with rustup; the toolchain is configured in rust-toolchain.toml."
}

function Get-CbindgenPath {
    $cargoBin = Join-Path $HOME ".cargo\bin"
    $env:Path = "$cargoBin;$env:Path"
    $cbindgen = Join-Path $cargoBin "cbindgen.exe"
    if (-not (Test-Path $cbindgen)) {
        $onPath = Get-Command cbindgen -ErrorAction SilentlyContinue
        if ($null -ne $onPath) {
            $cbindgen = $onPath.Source
        }
    }

    if (Test-Path $cbindgen) {
        $version = & $cbindgen --version
        if ("$version".Trim() -eq "cbindgen $CbindgenVersion") {
            return $cbindgen
        }
    }

    Invoke-Checked $script:Cargo @("install", "cbindgen", "--version", $CbindgenVersion, "--locked")
    $cbindgen = Join-Path $cargoBin "cbindgen.exe"
    if (-not (Test-Path $cbindgen)) {
        throw "Pinned cbindgen was installed but was not found at $cbindgen."
    }
    $version = & $cbindgen --version
    if ("$version".Trim() -ne "cbindgen $CbindgenVersion") {
        throw "Expected cbindgen $CbindgenVersion after installation, found: $version"
    }
    return $cbindgen
}

function Get-ClangIncludeArguments {
    $arguments = [System.Collections.Generic.List[string]]::new()
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (-not (Test-Path $vswhere)) {
        throw "Visual Studio's vswhere.exe was not found; ClangSharp generation needs MSVC and Windows SDK headers."
    }

    $installation = & $vswhere -latest -products "*" -property installationPath
    if ($LASTEXITCODE -ne 0 -or -not $installation) {
        throw "A Visual Studio C++ toolchain installation was not found."
    }
    $msvcRoot = Join-Path $installation "VC\Tools\MSVC"
    $msvc = Get-ChildItem $msvcRoot -Directory | Sort-Object Name -Descending | Select-Object -First 1
    $windowsKitRoot = Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\Include"
    $windowsKit = Get-ChildItem $windowsKitRoot -Directory |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [Version]$_.Name } -Descending |
        Select-Object -First 1
    if ($null -eq $msvc -or $null -eq $windowsKit) {
        throw "The MSVC or Windows SDK include directory required by ClangSharp was not found."
    }

    foreach ($includeDirectory in @(
        (Join-Path $msvc.FullName "include"),
        (Join-Path $windowsKit.FullName "ucrt")
    )) {
        if (-not (Test-Path $includeDirectory)) {
            throw "Required native include directory does not exist: $includeDirectory"
        }
        $arguments.Add("-I")
        $arguments.Add($includeDirectory)
    }

    return $arguments.ToArray()
}

function Invoke-GenerateBindings {
    param(
        [Parameter(Mandatory = $true)][string] $HeaderPath,
        [Parameter(Mandatory = $true)][string] $BindingsPath
    )

    $responsePath = Join-Path $GenerationDirectory "generate.rsp"
    $response = [System.IO.File]::ReadAllText($responsePath)
    $response = $response.Replace(
        "..\..\..\rust\include\parquet_sharp_rust_ffi.h",
        $HeaderPath
    ).Replace("..\Generated\NativeMethods.cs", $BindingsPath)

    $temporaryResponse = Join-Path $GenerationDirectory ("generate." + [Guid]::NewGuid().ToString("N") + ".rsp")
    [System.IO.File]::WriteAllText($temporaryResponse, $response)
    try {
        Push-Location $GenerationDirectory
        try {
            $arguments = @(
                "tool", "run", "ClangSharpPInvokeGenerator", "--",
                "@$temporaryResponse"
            ) + (Get-ClangIncludeArguments)
            Invoke-Checked $script:Dotnet $arguments

            $generatedContent = [System.IO.File]::ReadAllText($BindingsPath)
            $generatedContent = $generatedContent.Replace(
                '[DllImport("parquet_sharp_rust_ffi", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]',
                "[LibraryImport(`"parquet_sharp_rust_ffi`")]`n        [UnmanagedCallConv(CallConvs = new Type[] { typeof(CallConvCdecl) })]"
            ).Replace(
                'public static extern ',
                'public static partial '
            )
            [System.IO.File]::WriteAllText($BindingsPath, $generatedContent, [System.Text.UTF8Encoding]::new($false))
        }
        finally {
            Pop-Location
        }
    }
    finally {
        Remove-Item $temporaryResponse -Force -ErrorAction SilentlyContinue
    }
}

function Invoke-Generate {
    param([switch] $WriteOutputs)

    $temporaryDirectory = Join-Path ([System.IO.Path]::GetTempPath()) ("parquet-sharp-rust-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $temporaryDirectory | Out-Null
    $generatedHeader = Join-Path $temporaryDirectory "parquet_sharp_rust_ffi.h"
    $generatedBindings = Join-Path $temporaryDirectory "NativeMethods.cs"
    try {
        Push-Location (Join-Path $Root "rust")
        try {
            Invoke-Checked $script:Cbindgen @(
                "--config", "cbindgen.toml",
                "--crate", "parquet_sharp_rust_ffi",
                "--output", $generatedHeader
            )
        }
        finally {
            Pop-Location
        }
        Invoke-GenerateBindings $generatedHeader $generatedBindings

        $checkedInHeader = Join-Path $Root $HeaderRelativePath
        $checkedInBindings = Join-Path $Root $BindingsRelativePath
        if ($WriteOutputs) {
            Copy-Item $generatedHeader $checkedInHeader -Force
            Copy-Item $generatedBindings $checkedInBindings -Force
            return
        }

        foreach ($pair in @(
            @($generatedHeader, $checkedInHeader),
            @($generatedBindings, $checkedInBindings)
        )) {
            $generatedHash = (Get-FileHash $pair[0] -Algorithm SHA256).Hash
            $checkedInHash = (Get-FileHash $pair[1] -Algorithm SHA256).Hash
            if ($generatedHash -ne $checkedInHash) {
                throw "Generated file is stale: $($pair[1]). Run .\build_windows.ps1 generate."
            }
        }
    }
    finally {
        Remove-Item $temporaryDirectory -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Push-Location $Root
try {
    $script:Dotnet = Get-DotnetPath
    $script:Cargo = Get-CargoPath
    $script:Cbindgen = $null
    Invoke-Checked $script:Dotnet @("tool", "restore")
    $script:Cbindgen = Get-CbindgenPath

    if ($Action -eq "generate") {
        Invoke-Generate -WriteOutputs
        return
    }

    Invoke-Generate
    switch ($Action) {
        "verify" {
            Write-Host "Generated native header and managed bindings are current."
        }
        "build" {
            Invoke-Checked $script:Cargo @("build", "--locked", "--release", "--target", "x86_64-pc-windows-msvc", "--manifest-path", "rust\Cargo.toml")
            & (Join-Path $Root "verify_native_dependencies.ps1") -LibraryPath (Join-Path $Root "rust\target\x86_64-pc-windows-msvc\release\parquet_sharp_rust_ffi.dll")
            Invoke-Checked $script:Dotnet @("build", "ParquetSharpRust.sln", "--configuration", "Release")
        }
        "test" {
            Invoke-Checked $script:Cargo @("test", "--locked", "--target", "x86_64-pc-windows-msvc", "--manifest-path", "rust\Cargo.toml")
            Invoke-Checked $script:Cargo @("build", "--locked", "--release", "--target", "x86_64-pc-windows-msvc", "--manifest-path", "rust\Cargo.toml")
            & (Join-Path $Root "verify_native_dependencies.ps1") -LibraryPath (Join-Path $Root "rust\target\x86_64-pc-windows-msvc\release\parquet_sharp_rust_ffi.dll")
            Invoke-Checked $script:Dotnet @("test", "csharp.test\ParquetSharpRust.Test.csproj", "--configuration", "Release")
            Invoke-Checked $script:Dotnet @("build", "csharp.smoketest\ParquetSharpRust.SmokeTest.csproj", "--configuration", "Release")
            foreach ($framework in @("net8.0", "net10.0", "net11.0")) {
                Invoke-Checked $script:Dotnet @("run", "--project", "csharp.smoketest\ParquetSharpRust.SmokeTest.csproj", "--configuration", "Release", "--framework", $framework, "--no-build")
            }
            Invoke-Checked $script:Dotnet @("publish", "csharp.smoketest\ParquetSharpRust.SmokeTest.csproj", "--configuration", "Release", "--framework", "net8.0", "-r", "win-x64", "-p:PublishAot=true", "-p:RestorePackagesWithLockFile=false")
            & (Join-Path $Root "csharp.smoketest\bin\Release\net8.0\win-x64\publish\ParquetSharpRust.SmokeTest.exe")
            if ($LASTEXITCODE -ne 0) {
                throw "Native AOT smoke test failed with exit code $LASTEXITCODE."
            }
        }
        "pack" {
            Invoke-Checked $script:Cargo @("build", "--locked", "--release", "--target", "x86_64-pc-windows-msvc", "--manifest-path", "rust\Cargo.toml")
            $architecture = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
            if ($architecture -ne "x64") { throw "Windows native builds require x64; found $architecture." }
            $nativeDirectory = Join-Path $Root "artifacts\native\win-$architecture\native"
            New-Item -ItemType Directory -Path $nativeDirectory -Force | Out-Null
            Copy-Item (Join-Path $Root "rust\target\x86_64-pc-windows-msvc\release\parquet_sharp_rust_ffi.dll") $nativeDirectory -Force
            $symbols = Join-Path $Root "rust\target\x86_64-pc-windows-msvc\release\parquet_sharp_rust_ffi.pdb"
            if (Test-Path $symbols) { Copy-Item $symbols $nativeDirectory -Force }
            & (Join-Path $Root "build_package.ps1") -Dotnet $script:Dotnet
        }
    }
}
finally {
    Pop-Location
}
