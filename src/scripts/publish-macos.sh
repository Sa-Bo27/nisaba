#!/bin/bash
# Publie l'agent pour macOS Apple Silicon (osx-arm64) : exécutable autonome (aucun .NET à installer),
# interface web (Angular, construite au passage : Node.js requis), guide et scripts d'installation.
#
# Usage : bash publish-macos.sh [--version 1.2.0] [--skip-frontend-build] [--artifacts <dossier>]
# Produit <artifacts>/Nisaba-<version>-osx-arm64/ et l'archive .tar.gz correspondante (dossier racine compris).
#
# À lancer sur un Mac : le SDK .NET y signe l'exécutable (signature ad hoc, sans identité), ce qu'exige
# macOS sur Apple Silicon. Publié depuis Windows ou Linux, le binaire ne démarrerait pas.
set -euo pipefail

script_dir=$(cd "$(dirname "$0")" && pwd)
version=1.0.0
build_frontend=true
artifacts="$script_dir/../../artifacts"

while [ $# -gt 0 ]; do
    case "$1" in
        --version) version=$2; shift 2 ;;
        --skip-frontend-build) build_frontend=false; shift ;;
        --artifacts) artifacts=$2; shift 2 ;;
        *) echo "Option inconnue : $1" >&2; exit 2 ;;
    esac
done

if [ "$(uname -s)" != Darwin ]; then
    echo "publish-macos.sh doit être lancé sur macOS (signature du binaire)." >&2
    exit 1
fi

mkdir -p "$artifacts"
artifacts=$(cd "$artifacts" && pwd)
name="Nisaba-$version-osx-arm64"
output="$artifacts/$name"
archive="$output.tar.gz"
rm -rf "$output" "$archive"

# Fichier unique, sauf la bibliothèque native SQLite (libe_sqlite3.dylib) laissée à côté de l'exécutable,
# comme sous Windows : rien n'est extrait dans un dossier temporaire au lancement.
dotnet publish "$script_dir/../ChangeIntelligence.Agent/ChangeIntelligence.Agent.csproj" \
    --configuration Release \
    --runtime osx-arm64 \
    --self-contained true \
    --output "$output" \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=false \
    -p:DebugType=None \
    -p:Version="$version" \
    -p:BuildFrontend="$build_frontend"

# Le binaire doit porter une signature valide (au moins ad hoc) : sinon macOS refuse de le lancer.
codesign --verify --strict "$output/Nisaba"

for script in install.sh uninstall.sh rollback.sh; do
    cp "$script_dir/macos/$script" "$output/$script"
    chmod 755 "$output/$script"
done
cp "$script_dir/macos/INSTALL-macOS.txt" "$output/INSTALL.txt"

# Guide utilisateur (D32) : une page HTML autonome par langue.
node "$script_dir/build-guide.mjs" "$output"

# COPYFILE_DISABLE : pas de fichiers « ._* » de métadonnées macOS dans l'archive.
COPYFILE_DISABLE=1 tar -czf "$archive" -C "$artifacts" "$name"

echo ""
echo "Publié  : $output"
echo "Archive : $archive"
du -sh "$output"/* | sort -h
