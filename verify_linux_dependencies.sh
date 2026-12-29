#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C

if [[ $# -lt 1 || $# -gt 2 ]]; then
    printf 'Usage: %s <native-library> [rid]\n' "$0" >&2
    exit 2
fi

library="$1"
rid="${2:-linux-x64}"
case "$rid" in
    linux-x64|linux-musl-x64) machine='Advanced Micro Devices X86-64'; arch=x86_64 ;;
    linux-arm64|linux-musl-arm64) machine=AArch64; arch=aarch64 ;;
    *) echo "Unsupported Linux RID: $rid" >&2; exit 2 ;;
esac
header="$(readelf -h "$library")"
if ! grep -Eq 'Class:[[:space:]]+ELF64' <<< "$header" ||
   ! grep -Eq "Machine:[[:space:]]+$machine" <<< "$header" ||
   ! grep -Eq 'Type:[[:space:]]+DYN' <<< "$header"; then
    printf 'Expected a %s shared library: %s.\n' "$rid" "$library" >&2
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
libc=libc.so.6
if [[ "$rid" == linux-musl-* ]]; then libc="libc.musl-$arch.so.1"; fi
if ! grep -Fxq "$libc" <<< "$dependencies"; then
    echo "Expected $libc for $rid: $library" >&2
    exit 1
fi
while IFS= read -r dependency; do
    if [[ "$dependency" == "$libc" || "$dependency" == libgcc_s.so.1 ]]; then continue; fi
    if [[ "$rid" == linux-musl-* ]]; then
        echo "Unexpected musl dependency: $dependency" >&2
        exit 1
    fi
    case "$dependency" in
        libm.so.6|libpthread.so.0|libdl.so.2|librt.so.1|ld-linux-x86-64.so.2|ld-linux-aarch64.so.1) ;;
        *)
            printf 'Unexpected native dependency in %s: %s.\n' "$library" "$dependency" >&2
            exit 1
            ;;
    esac
done <<< "$dependencies"

printf 'Verified %s system dependencies and full RELRO (GNU_RELRO + BIND_NOW) for %s.\n%s\n' "$rid" "$library" "$dependencies"
