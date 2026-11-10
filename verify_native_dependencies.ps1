[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string] $LibraryPath
)

$ErrorActionPreference = "Stop"

function Get-ImportedLibraries {
    param(
        [System.Reflection.PortableExecutable.PEReader] $Pe,
        [System.Reflection.PortableExecutable.DirectoryEntry] $Directory,
        [switch] $Delay
    )

    if ($Directory.Size -eq 0) { return }
    $reader = $Pe.GetSectionData($Directory.RelativeVirtualAddress).GetReader()
    $fieldCount = if ($Delay) { 8 } else { 5 }
    $recordSize = $fieldCount * 4
    for ($offset = 0; $offset + $recordSize -le $Directory.Size; $offset += $recordSize) {
        $fields = for ($index = 0; $index -lt $fieldCount; $index++) { $reader.ReadUInt32() }
        if (@($fields | Where-Object { $_ -ne 0 }).Count -eq 0) { return }
        if ($Delay) {
            if ($fields[0] -ne 1) { throw "Unsupported delay-import address format in $LibraryPath." }
            $nameRva = $fields[1]
        }
        else {
            $nameRva = $fields[3]
        }
        if ($nameRva -eq 0) { throw "Missing import library name in $LibraryPath." }
        $nameReader = $Pe.GetSectionData([int]$nameRva).GetReader()
        $name = [System.Text.StringBuilder]::new()
        while (($character = $nameReader.ReadByte()) -ne 0) {
            [void]$name.Append([char]$character)
        }
        if ($name.Length -eq 0) { throw "Empty import library name in $LibraryPath." }
        $name.ToString()
    }
    throw "Unterminated import table in $LibraryPath."
}

$stream = [System.IO.File]::OpenRead((Resolve-Path -LiteralPath $LibraryPath).Path)
try {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        if ($pe.PEHeaders.CoffHeader.Machine -ne [System.Reflection.PortableExecutable.Machine]::Amd64 `
            -or -not $pe.PEHeaders.IsDll) {
            throw "Expected a Windows x64 native DLL: $LibraryPath."
        }
        $header = $pe.PEHeaders.PEHeader
        $imports = @(
            Get-ImportedLibraries -Pe $pe -Directory $header.ImportTableDirectory
            Get-ImportedLibraries -Pe $pe -Directory $header.DelayImportTableDirectory -Delay
        ) | Sort-Object -Unique
        $runtimeImports = @($imports | Where-Object {
            $_ -match '^(vcruntime.*|msvcp.*|msvcr.*|ucrtbased?|api-ms-win-crt-.*|concrt.*|vcomp.*|vccorlib.*)\.dll$'
        })
        if ($runtimeImports.Count -ne 0) {
            throw "Native DLL depends on external C/C++ runtime libraries: $($runtimeImports -join ', '). Rebuild with the repository's static CRT settings and an explicit --target x86_64-pc-windows-msvc."
        }
        Write-Host "Verified static CRT dependencies for $LibraryPath."
        Write-Host "Imported Windows libraries: $($imports -join ', ')."
    }
    finally { $pe.Dispose() }
}
finally { $stream.Dispose() }
