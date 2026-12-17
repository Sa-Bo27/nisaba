#!/bin/bash
# Désinstalle Nisaba pour l'utilisateur courant sur macOS, sans droits administrateur.
#
#   - arrête l'agent et retire son démarrage automatique (launchd) ;
#   - supprime « Nisaba » et « Guide Nisaba » de ~/Applications, puis le programme ;
#   - l'historique, la configuration et les logs sont conservés, sauf confirmation explicite.
#
# Usage : bash ~/Library/Application\ Support/Nisaba/uninstall.sh [--keep-data | --remove-data [--force]]
#   --keep-data    conserve les données sans poser de question
#   --remove-data  supprime les données (après confirmation ; --force pour ne pas la demander)
set -euo pipefail

keep_data=false
remove_data=false
force=false
while [ $# -gt 0 ]; do
    case "$1" in
        --keep-data) keep_data=true ;;
        --remove-data) remove_data=true ;;
        --force) force=true ;;
        -h | --help) sed -n '2,11p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "Option inconnue : $1 (voir --help)" >&2; exit 2 ;;
    esac
    shift
done
if [ "$keep_data" = true ] && [ "$remove_data" = true ]; then
    echo "Erreur : --keep-data et --remove-data sont incompatibles." >&2
    exit 2
fi

label=io.github.sa-bo27.nisaba
exe_name=Nisaba
install_root=${NISABA_HOME:-"$HOME/Library/Application Support/Nisaba"}
bin_dir="$install_root/bin"
previous_dir="$install_root/bin.previous"
exe_path="$bin_dir/$exe_name"
plist_path="${NISABA_LAUNCH_AGENTS_DIR:-"$HOME/Library/LaunchAgents"}/$label.plist"
applications_dir=${NISABA_APPLICATIONS_DIR:-"$HOME/Applications"}
domain="gui/$(id -u)"

if [ -z "${NISABA_LAUNCH_AGENTS_DIR:-}" ] && launchctl print "$domain/$label" >/dev/null 2>&1; then
    launchctl bootout "$domain/$label" 2>/dev/null || true
fi
for pid in $(pgrep -x "$exe_name" 2>/dev/null || true); do
    [ "$(ps -o comm= -p "$pid" 2>/dev/null || true)" = "$exe_path" ] || continue
    echo "Arrêt de l'agent (PID $pid)..."
    kill "$pid" 2>/dev/null || true
    waited=0
    while kill -0 "$pid" 2>/dev/null && [ "$waited" -lt 20 ]; do sleep 0.5; waited=$((waited + 1)); done
    kill -9 "$pid" 2>/dev/null || true
done

if [ -f "$plist_path" ]; then
    rm -f "$plist_path"
    echo "Démarrage automatique retiré."
fi
for app in "$applications_dir/Nisaba.app" "$applications_dir/Guide Nisaba.app"; do
    if [ -d "$app" ]; then
        rm -rf "$app"
        echo "Supprimé : $app"
    fi
done
if [ -d "$bin_dir" ]; then
    rm -rf "$bin_dir"
    echo "Programme supprimé : $bin_dir"
fi
# Version précédente (retour arrière) et fichiers d'installation : ils appartiennent au programme.
if [ -d "$previous_dir" ]; then
    rm -rf "$previous_dir"
    echo "Version précédente supprimée : $previous_dir"
fi
rm -f "$install_root/install.json" "$install_root/rollback.sh"

delete_data=false
if [ "$remove_data" = true ] && [ "$force" = true ]; then
    delete_data=true
elif [ "$remove_data" = true ] || [ "$keep_data" != true ]; then
    echo ""
    echo "L'historique des changements, la configuration et les logs se trouvent dans $install_root."
    printf 'Les supprimer DÉFINITIVEMENT ? Tapez OUI pour confirmer (Entrée = conserver) : '
    answer=''
    read -r answer || true
    [ "$answer" != OUI ] || delete_data=true
fi
if [ "$delete_data" = true ]; then
    rm -rf "$install_root"
    echo "Données supprimées : $install_root"
else
    echo "Données conservées : $install_root"
    echo "(une réinstallation reprendra l'historique existant)"
fi
echo "Désinstallation terminée."
