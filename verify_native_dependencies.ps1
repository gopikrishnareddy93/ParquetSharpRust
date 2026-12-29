[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string] $LibraryPath,
    [ValidateSet("win-x64", "win-arm64")][string] $Rid = "win-x64"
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
        $machine = if ($Rid -eq "win-x64") { "Amd64" } else { "Arm64" }
        if ($pe.PEHeaders.CoffHeader.Machine -ne $machine `
            -or -not $pe.PEHeaders.IsDll) {
            throw "Expected a $Rid native DLL: $LibraryPath."
        }
        $header = $pe.PEHeaders.PEHeader
        $requiredCharacteristics = @(
            [System.Reflection.PortableExecutable.DllCharacteristics]::HighEntropyVirtualAddressSpace
            [System.Reflection.PortableExecutable.DllCharacteristics]::DynamicBase
            [System.Reflection.PortableExecutable.DllCharacteristics]::NxCompatible
            [System.Reflection.PortableExecutable.DllCharacteristics]::ControlFlowGuard
        )
        $missingCharacteristics = @($requiredCharacteristics | Where-Object {
            ($header.DllCharacteristics -band $_) -ne $_
        })
        if ($missingCharacteristics.Count -ne 0) {
            throw "Native DLL is missing required DllCharacteristics flags ($($missingCharacteristics -join ', ')): $($header.DllCharacteristics)."
        }

        $debugEntries = $pe.ReadDebugDirectory()
        $exCharacteristicsEntries = @($debugEntries | Where-Object { [int]$_.Type -eq 20 })
        if ($Rid -eq "win-x64" -and $exCharacteristicsEntries.Count -eq 0) {
            throw "Native DLL is missing IMAGE_DEBUG_TYPE_EX_DLLCHARACTERISTICS (type 20) for /CETCOMPAT."
        }
        $cetCompatVerified = $false
        foreach ($entry in $exCharacteristicsEntries) {
            $dataReader = $pe.GetSectionData($entry.DataRelativeVirtualAddress).GetReader()
            if ($entry.DataSize -ge 4) {
                $exFlags = $dataReader.ReadUInt32()
                if (($exFlags -band 0x0001) -eq 0x0001) {
                    $cetCompatVerified = $true
                    break
                }
            }
        }
        if ($Rid -eq "win-x64" -and -not $cetCompatVerified) {
            throw "Native DLL does not have IMAGE_DLLCHARACTERISTICS_EX_CET_COMPAT (0x0001) set in IMAGE_DEBUG_TYPE_EX_DLLCHARACTERISTICS."
        }

        $imports = @(
            Get-ImportedLibraries -Pe $pe -Directory $header.ImportTableDirectory
            Get-ImportedLibraries -Pe $pe -Directory $header.DelayImportTableDirectory -Delay
        ) | Sort-Object -Unique
        $runtimeImports = @($imports | Where-Object {
            $_ -match '^(vcruntime.*|msvcp.*|msvcr.*|ucrtbased?|api-ms-win-crt-.*|concrt.*|vcomp.*|vccorlib.*)\.dll$'
        })
        if ($runtimeImports.Count -ne 0) {
            throw "Native DLL depends on external C/C++ runtime libraries: $($runtimeImports -join ', '). Rebuild with the repository's static CRT settings and an explicit MSVC target."
        }
        Write-Host "Verified static CRT dependencies and $Rid PE hardening for $LibraryPath."
        Write-Host "Imported Windows libraries: $($imports -join ', ')."
    }
    finally { $pe.Dispose() }
}
finally { $stream.Dispose() }
