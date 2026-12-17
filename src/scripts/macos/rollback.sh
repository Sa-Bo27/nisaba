#!/bin/bash
# Revient à la version précédente de Nisaba (celle gardée dans bin.previous), sans droits administrateur.
#
#   - arrête l'agent ;
#   - si la mise à jour a fait évoluer la base, la remet dans l'état d'avant la mise à jour, à partir de la
#     sauvegarde que l'agent crée automatiquement avant chaque mise à niveau (data/backups). Les changements
#     détectés depuis la mise à jour sont alors perdus ; la base remplacée est gardée (data/changes-replaced-*.db) ;
#   - remet le programme précédent en place, met à jour install.json et relance l'agent.
#   Rien n'est modifié sans confirmation, sauf avec --force. Un seul niveau de retour arrière : la version
#   d'avant la précédente n'est pas conservée.
#
# Usage : bash ~/Library/Application\ Support/Nisaba/rollback.sh [--force] [--no-start]
#   --force     ne demande pas de confirmation (usage scripté, ou appel par install.sh --rollback-on-failure)
#   --no-start  ne relance pas l'agent (il démarrera à la prochaine ouverture de session)
set -euo pipefail

force=false
no_start=false
while [ $# -gt 0 ]; do
    case "$1" in
        --force) force=true ;;
        --no-start) no_start=true ;;
        -h | --help) sed -n '2,15p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "Option inconnue : $1 (voir --help)" >&2; exit 2 ;;
    esac
    shift
done

fail() { echo "Erreur : $*" >&2; exit 1; }

label=io.github.sa-bo27.nisaba
exe_name=Nisaba
install_root=${NISABA_HOME:-"$HOME/Library/Application Support/Nisaba"}
bin_dir="$install_root/bin"
previous_dir="$install_root/bin.previous"
discard_dir="$install_root/bin.rolledback"
install_file="$install_root/install.json"
exe_path="$bin_dir/$exe_name"
backup_dir="$install_root/data/backups"
plist_path="${NISABA_LAUNCH_AGENTS_DIR:-"$HOME/Library/LaunchAgents"}/$label.plist"
domain="gui/$(id -u)"
use_launchd=true
[ -z "${NISABA_LAUNCH_AGENTS_DIR:-}" ] || use_launchd=false

[ -x "$previous_dir/$exe_name" ] || fail "aucune version précédente dans $previous_dir : rien à restaurer."
[ -f "$install_file" ] || fail "$install_file introuvable : impossible de savoir quelle mise à jour annuler."

json_get() { plutil -extract "$1" raw -o - "$install_file" 2>/dev/null || true; }
json_string() { if [ -n "$1" ]; then printf '"%s"' "$(printf '%s' "$1" | sed 's/\\/\\\\/g; s/"/\\"/g')"; else printf null; fi; }
json_number() { if [ -n "$1" ]; then printf '%s' "$1"; else printf null; fi; }

current_version=$(json_get version)
previous_version=$(json_get previousVersion)
previous_schema=$(json_get previousSchemaVersion)
previous_at=$(json_get previousInstalledAtUtc)
installed_at=$(json_get installedAtUtc)
if [ -z "$previous_version" ]; then
    # Sortie capturée entière : avec pipefail, « | head » peut faire échouer la commande (SIGPIPE).
    previous_info=$("$previous_dir/$exe_name" --version 2>/dev/null || true)
    previous_version=$(printf '%s\n' "$previous_info" | sed -n '1s/^Nisaba[[:space:]]*//p' | sed 's/+.*//')
fi

# Base à restaurer : la plus ancienne sauvegarde créée depuis l'installation de la version actuelle, c'est-à-dire
# l'état de la base juste avant que cette version la mette à niveau. Aucune : le schéma n'a pas changé.
# Les horodatages (changes-vN-AAAAMMJJTHHMMSSZ.db, installedAtUtc) se comparent comme du texte, une fois mis
# sous la même forme ; une seconde de marge, le nom étant à la seconde près.
restore=''
if [ -d "$backup_dir" ] && [ -n "$installed_at" ]; then
    compact=$(printf '%s' "$installed_at" | sed -E 's/^([0-9]{4})-([0-9]{2})-([0-9]{2})T([0-9]{2}):([0-9]{2}):([0-9]{2}).*/\1\2\3T\4\5\6Z/')
    threshold=$(date -j -u -v-1S -f '%Y%m%dT%H%M%SZ' "$compact" '+%Y%m%dT%H%M%SZ' 2>/dev/null || printf '%s' "$compact")
    best=''
    for file in "$backup_dir"/changes-v*.db; do
        [ -e "$file" ] || continue
        stamp=$(basename "$file" | sed -nE 's/^changes-v[0-9]+-([0-9]{8}T[0-9]{6}Z)\.db$/\1/p')
        [ -n "$stamp" ] || continue
        if [ ! "$stamp" \< "$threshold" ] && { [ -z "$best" ] || [ "$stamp" \< "$best" ]; }; then
            best=$stamp
            restore=$file
        fi
    done
fi

echo "Retour arrière : $current_version -> $previous_version"
if [ -n "$restore" ]; then
    echo "La base sera remise dans son état d'avant la mise à jour (sauvegarde $(basename "$restore"))."
    echo "Les changements détectés depuis la mise à jour seront perdus (la base actuelle est gardée à part)."
else
    echo "La base n'a pas changé de schéma depuis la mise à jour : elle est conservée telle quelle."
fi
if [ "$force" != true ]; then
    printf 'Continuer ? Tapez OUI pour confirmer : '
    answer=''
    read -r answer || true
    if [ "$answer" != OUI ]; then
        echo "Retour arrière annulé : rien n'a été modifié."
        exit 0
    fi
fi

if [ "$use_launchd" = true ] && launchctl print "$domain/$label" >/dev/null 2>&1; then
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

# Restauration faite par l'agent actuel : il connaît les sauvegardes et vérifie leur intégrité.
if [ -n "$restore" ]; then
    NISABA_HOME="$install_root" "$exe_path" --restore-backup "$restore" \
        || fail "restauration de la base impossible (code $?) : programme et base inchangés."
fi

rm -rf "$discard_dir"
mv "$bin_dir" "$discard_dir"
mv "$previous_dir" "$bin_dir"
rm -rf "$discard_dir"

restored_at=$previous_at
[ -n "$restored_at" ] || restored_at=$(date -u +%Y-%m-%dT%H:%M:%SZ)
cat > "$install_file" <<EOF
{
  "version": $(json_string "$previous_version"),
  "schemaVersion": $(json_number "$previous_schema"),
  "installedAtUtc": $(json_string "$restored_at"),
  "previousVersion": null,
  "previousSchemaVersion": null,
  "previousInstalledAtUtc": null
}
EOF

if [ "$no_start" != true ]; then
    if ! { [ "$use_launchd" = true ] && [ -f "$plist_path" ] && launchctl bootstrap "$domain" "$plist_path" 2>/dev/null; }; then
        (cd "$bin_dir" && NISABA_HOME="$install_root" exec nohup "$exe_path" </dev/null >/dev/null 2>&1) &
    fi
    echo "Version $previous_version remise en place et relancée."
else
    echo "Version $previous_version remise en place."
fi
echo "Pour réessayer la mise à jour plus tard : relancer install.sh depuis la nouvelle version."
