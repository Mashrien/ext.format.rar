#!/usr/bin/env bash
set -euo pipefail
root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
rid="${1:-linux-x64}"
output="${2:-$root/../MNX_Builds/ext.format.rar/$rid}"
dotnet publish "$root/ext.format.rar.csproj" -c Release -r "$rid" -o "$output"
