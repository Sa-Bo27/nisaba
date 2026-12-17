#!/bin/bash
# Test de bout en bout des scripts macOS (CI et poste de développement) : installation, démarrage, instance
# unique, interface, désinstallation, puis mise à jour, réparation, refus d'une version plus ancienne et retour
# arrière avec restauration d'une sauvegarde de la base. Équivalent des étapes Windows de la CI.
#
# Usage : bash test-install.sh <paquet testé> <paquet plus ancien, ex. 0.1.0>
# Les chemins suivent install.sh : NISABA_HOME, NISABA_LAUNCH_AGENTS_DIR et NISABA_APPLICATIONS_DIR permettent
# de tester sans toucher à la session (launchd n'est alors pas utilisé). Sans ces variables, l'installation est
# réelle : à lancer seulement sur une machine de test.
set -euo pipefail

new_package=$(cd "$1" && pwd)
old_package=$(cd "$2" && pwd)
label=io.github.sa-bo27.nisaba
root=${NISABA_HOME:-"$HOME/Library/Application Support/Nisaba"}
plist="${NISABA_LAUNCH_AGENTS_DIR:-"$HOME/Library/LaunchAgents"}/$label.plist"
apps=${NISABA_APPLICATIONS_DIR:-"$HOME/Applications"}
exe="$root/bin/Nisaba"

fail() { echo "ÉCHEC : $*" >&2; exit 1; }
agent_pid() {
    local pid
    for pid in $(pgrep -x Nisaba 2>/dev/null || true); do
        if [ "$(ps -o comm= -p "$pid" 2>/dev/null || true)" = "$exe" ]; then echo "$pid"; return 0; fi
    done
    return 1
}
wait_for() { # <secondes> <commande...>
    local deadline=$(($(date +%s) + $1)); shift
    until "$@"; do [ "$(date +%s)" -lt "$deadline" ] || return 1; sleep 0.5; done
}
installed() { plutil -extract "$1" raw -o - "$root/install.json" 2>/dev/null || true; }
agent() { NISABA_HOME="$root" "$exe" "$@"; }

echo "== Installation, démarrage, instance unique, interface, désinstallation"
bash "$new_package/install.sh"
[ -f "$plist" ] || fail "agent launchd absent ($plist)."
plutil -lint "$plist" >/dev/null || fail "agent launchd invalide."
[ -x "$apps/Nisaba.app/Contents/MacOS/launcher" ] || fail "application Nisaba absente."
[ -d "$apps/Guide Nisaba.app" ] || fail "application Guide Nisaba absente."
[ -f "$root/bin/wwwroot/index.html" ] || fail "interface web non installée."
for language in fr en; do grep -q '<section>' "$root/bin/GUIDE.$language.html" || fail "guide ($language) non installé."; done
wait_for 30 agent_pid >/dev/null || fail "l'agent ne tourne pas."
wait_for 30 test -f "$root/data/changes.db" || fail "base non créée."
wait_for 30 test -f "$root/ui.json" || fail "ui.json absent."
url=$(plutil -extract url raw -o - "$root/ui.json")
page=$(curl -fsS "$url/") || fail "interface web injoignable."
[[ "$page" == *'<app-root'* ]] || fail "interface web non servie."
[ "$(curl -s -o /dev/null -w '%{http_code}' "$url/api/status")" = 401 ] || fail "l'API répond sans jeton."
token=$(tr -d '[:space:]' < "$root/ui-token")
schema=$(curl -fsS -H "Authorization: Bearer $token" "$url/api/status" | plutil -extract database.schemaVersion raw -o - -)
[ "$schema" -ge 2 ] || fail "schéma de base inattendu ($schema)."
status=0; agent >/dev/null 2>&1 || status=$?
[ "$status" -eq 4 ] || fail "une seconde instance aurait dû être refusée (code $status)."

bash "$root/uninstall.sh" --keep-data
! agent_pid >/dev/null || fail "agent toujours lancé après désinstallation."
[ ! -e "$plist" ] || fail "agent launchd non retiré."
[ ! -e "$apps/Nisaba.app" ] && [ ! -e "$apps/Guide Nisaba.app" ] || fail "applications non retirées."
[ ! -e "$root/bin" ] || fail "programme non supprimé."
[ -f "$root/data/changes.db" ] || fail "l'historique aurait dû être conservé."
bash "$root/uninstall.sh" --remove-data --force
[ ! -e "$root" ] || fail "données non supprimées."
echo "Cycle installation / désinstallation OK"

echo "== Mise à jour, réparation, refus d'une version plus ancienne, retour arrière"
# Première ligne de --version, « Nisaba X.Y.Z » (sortie capturée entière : pas de « | head » avec pipefail).
first_line() { printf '%s\n' "$1" | sed -n '1p'; }
version_of() { first_line "$("$1/Nisaba" --version)" | sed -E 's/^Nisaba[[:space:]]+//; s/\+.*//'; }
old_version=$(version_of "$old_package")
new_version=$(version_of "$new_package")
bash "$old_package/install.sh" --no-start
[ "$(installed version)" = "$old_version" ] || fail "version inattendue après la première installation : $(installed version)."
[ ! -e "$root/bin.previous" ] || fail "aucune version précédente attendue après une première installation."

bash "$new_package/install.sh" --no-start
[ "$(installed version)" = "$new_version" ] || fail "mise à jour non enregistrée : $(installed version)."
[ "$(installed previousVersion)" = "$old_version" ] || fail "version précédente non enregistrée : $(installed previousVersion)."
[ -x "$root/bin.previous/Nisaba" ] || fail "bin.previous absent."
[ -f "$root/rollback.sh" ] || fail "rollback.sh non installé."

# Réparation (même version) : la version précédente est conservée.
bash "$new_package/install.sh" --no-start
[ "$(installed previousVersion)" = "$old_version" ] || fail "la réparation a perdu la version précédente."

if bash "$old_package/install.sh" --no-start >/dev/null 2>&1; then fail "la rétrogradation aurait dû être refusée."; fi

# L'agent tourne une fois (il crée sa base), puis une sauvegarde cohérente est faite avec --backup, nommée comme
# celle d'une migration de schéma après la mise à jour : le retour arrière doit la restaurer.
(cd "$root/bin" && NISABA_HOME="$root" exec "$exe" </dev/null >/dev/null 2>&1) &
wait_for 30 test -f "$root/data/changes.db" || fail "base non créée par l'agent."
sleep 3
backup="$root/data/backups/changes-v$(installed schemaVersion)-$(date -u +%Y%m%dT%H%M%SZ).db"
agent --backup "$backup" || fail "--backup a échoué."
pid=$(agent_pid) && kill "$pid"
wait_for 15 sh -c "! kill -0 $pid 2>/dev/null" || fail "l'agent ne s'arrête pas."

bash "$root/rollback.sh" --force --no-start
[ "$(installed version)" = "$old_version" ] || fail "retour arrière non enregistré : $(installed version)."
[ ! -e "$root/bin.previous" ] || fail "bin.previous devrait avoir disparu après un retour arrière."
ls "$root"/data/changes-replaced-*.db >/dev/null 2>&1 || fail "base remplacée non conservée."
version=$(first_line "$(agent --version)")
[ "$version" = "Nisaba $old_version" ] || fail "programme inattendu après le retour arrière : $version."

bash "$root/uninstall.sh" --remove-data --force
[ ! -e "$root" ] || fail "données non supprimées."
echo "Mise à jour / réparation / refus de rétrogradation / retour arrière OK"
