#!/usr/bin/env bash
# Publica as pastas portáteis de Windows e Linux ao lado deste script.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

publish_portable() {
    local runtime="$1"
    local output="$ROOT/dist/CloudBackupPortable-$runtime"
    # Preserva configuração, credenciais, token, backups e logs do usuário.
    local preserved
    preserved="$(mktemp -d)"
    if [ -d "$output" ]; then
        for item in config.json db_commands.json credentials tokens backup logs staging; do
            if [ -e "$output/$item" ]; then cp -a "$output/$item" "$preserved/"; fi
        done
        find "$output" -maxdepth 1 -name 'client_secret*.json' -exec cp -a {} "$preserved/" \;
        rm -rf "$output"
    fi
    dotnet publish "$ROOT/src/CloudBackup.UI/CloudBackup.UI.csproj" \
        -c Release \
        -r "$runtime" \
        --self-contained true \
        -p:PublishSingleFile=true \
        -p:IncludeNativeLibrariesForSelfExtract=false \
        -p:EnableCompressionInSingleFile=false \
        -p:IncludeAllContentForSelfExtract=false \
        -p:Deterministic=true \
        -p:DebugType=None \
        -p:DebugSymbols=false \
        -o "$output"
    find "$output" -name '*.pdb' -delete
    cp "$ROOT/samples/db_commands.example.json" "$output/db_commands.json"
    cp "$ROOT/packaging/README-PORTABLE.txt" "$output/README-PORTABLE.txt"
    cp "$ROOT/docs/chaves-json.md" "$output/chaves-json.md"
    cp "$ROOT/docs/conta-google.md" "$output/conta-google.md"
    cp "$ROOT/docs/publicar-app-google.md" "$output/publicar-app-google.md"
    cp -a "$preserved/." "$output/"
    rm -rf "$preserved"
}

publish_portable win-x64
publish_portable linux-x64
printf 'Pastas prontas em %s\n' "$ROOT/dist"
