#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C

if [[ $# -ne 1 ]]; then
    printf 'Usage: %s <native-library>\n' "$0" >&2
    exit 2
fi

library="$1"
header="$(readelf -h "$library")"
if ! grep -Eq 'Class:[[:space:]]+ELF64' <<< "$header" ||
   ! grep -Eq 'Machine:[[:space:]]+Advanced Micro Devices X86-64' <<< "$header" ||
   ! grep -Eq 'Type:[[:space:]]+DYN' <<< "$header"; then
    printf 'Expected a Linux x64 shared library: %s.\n' "$library" >&2
    exit 1
fi

program_headers="$(readelf -l "$library")"
if ! grep -Eq '^[[:space:]]*GNU_RELRO[[:space:]]' <<< "$program_headers"; then
    printf 'Expected GNU_RELRO program header in %s.\n' "$library" >&2
    exit 1
fi

dynamic_section="$(readelf -d "$library")"
if ! grep -Eq '\(BIND_NOW\)|\(FLAGS\)[[:space:]].*BIND_NOW|\(FLAGS_1\)[[:space:]].*NOW' <<< "$dynamic_section"; then
    printf 'Expected full RELRO (BIND_NOW / DF_1_NOW) in dynamic section of %s.\n' "$library" >&2
    exit 1
fi

dependencies="$(awk '/\(NEEDED\)/ {gsub(/\[|\]/, "", $NF); print $NF}' <<< "$dynamic_section" | sort -u)"
while IFS= read -r dependency; do
    case "$dependency" in
        ""|libc.so.6|libm.so.6|libgcc_s.so.1|libpthread.so.0|libdl.so.2|librt.so.1|ld-linux-x86-64.so.2) ;;
        *)
            printf 'Unexpected native dependency in %s: %s.\n' "$library" "$dependency" >&2
            exit 1
            ;;
    esac
done <<< "$dependencies"

printf 'Verified Linux x64 system dependencies and full RELRO (GNU_RELRO + BIND_NOW) for %s.\n%s\n' "$library" "$dependencies"
