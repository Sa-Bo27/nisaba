#!/bin/bash
# Installe Nisaba pour l'utilisateur courant sur macOS (Apple Silicon), sans droits administrateur.
#
#   - vérifie la signature des fichiers du paquet ;
#   - copie l'agent dans ~/Library/Application Support/Nisaba/bin ;
#   - crée un agent launchd (~/Library/LaunchAgents) pour qu'il démarre à chaque ouverture de session ;
#   - crée « Nisaba » et « Guide Nisaba » dans ~/Applications (Spotlight, Launchpad) ;
#   - affiche les diagnostics puis lance l'agent.
#   Aucun sudo, aucun fichier hors du dossier personnel.
#
# Mise à jour : relancer ce script depuis la nouvelle version. L'historique est conservé ; la version installée
# est gardée dans bin.previous (retour arrière : rollback.sh) et l'agent sauvegarde la base avant de la mettre
# à niveau. Une version plus ancienne que celle installée est refusée, sauf avec --allow-downgrade. Réinstaller
# la même version répare l'installation.
#
# Usage : bash install.sh [--no-start] [--allow-downgrade] [--rollback-on-failure] [--yes]
#   --no-start             installe sans lancer l'agent (il démarrera à la prochaine ouverture de session)
#   --allow-downgrade      accepte une version plus ancienne (préférer rollback.sh, qui restaure aussi la base)
#   --rollback-on-failure  revient à la version précédente si les diagnostics de la mise à jour échouent
#   --yes                  ne demande pas de confirmation pour retirer la quarantaine d'un paquet téléchargé
#
# Variables (tests) : NISABA_HOME (dossier d'installation et de données, transmis à l'agent),
# NISABA_LAUNCH_AGENTS_DIR et NISABA_APPLICATIONS_DIR. Si NISABA_LAUNCH_AGENTS_DIR est défini, launchctl
# n'est jamais appelé : l'agent est lancé directement.
set -euo pipefail

no_start=false
allow_downgrade=false
rollback_on_failure=false
assume_yes=false
while [ $# -gt 0 ]; do
    case "$1" in
        --no-start) no_start=true ;;
        --allow-downgrade) allow_downgrade=true ;;
        --rollback-on-failure) rollback_on_failure=true ;;
        --yes) assume_yes=true ;;
        -h | --help) sed -n '2,25p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "Option inconnue : $1 (voir --help)" >&2; exit 2 ;;
    esac
    shift
done

fail() { echo "Erreur : $*" >&2; exit 1; }
warn() { echo "Attention : $*" >&2; }

[ "$(uname -s)" = Darwin ] || fail "ce script est pour macOS. Sous Windows, utiliser install-user-startup.ps1."
[ "$(sysctl -n hw.optional.arm64 2>/dev/null || echo 0)" = 1 ] || fail "ce paquet est pour les Mac Apple Silicon (M1 et suivants)."
[ "$(id -u)" -ne 0 ] || fail "ne pas lancer ce script avec sudo : Nisaba s'installe dans votre dossier personnel."

label=io.github.sa-bo27.nisaba
exe_name=Nisaba
source_dir=$(cd "$(dirname "$0")" && pwd)
install_root=${NISABA_HOME:-"$HOME/Library/Application Support/Nisaba"}
bin_dir="$install_root/bin"
previous_dir="$install_root/bin.previous"
install_file="$install_root/install.json"
exe_path="$bin_dir/$exe_name"
launch_agents_dir=${NISABA_LAUNCH_AGENTS_DIR:-"$HOME/Library/LaunchAgents"}
applications_dir=${NISABA_APPLICATIONS_DIR:-"$HOME/Applications"}
plist_path="$launch_agents_dir/$label.plist"
app_path="$applications_dir/Nisaba.app"
guide_app_path="$applications_dir/Guide Nisaba.app"
domain="gui/$(id -u)"
use_launchd=true
[ -z "${NISABA_LAUNCH_AGENTS_DIR:-}" ] || use_launchd=false

[ -x "$source_dir/$exe_name" ] || fail "$exe_name introuvable dans $source_dir. Lancer ce script depuis le dossier extrait de l'archive."

# Un paquet téléchargé avec un navigateur porte l'attribut de quarantaine : macOS (Gatekeeper) refuserait de
# lancer un binaire qui n'est pas signé par un développeur Apple. L'archive doit avoir été vérifiée avant
# (SHA256SUMS.txt ou gh attestation verify, voir INSTALL.txt) ; la quarantaine n'est alors retirée que sur ce
# paquet, après confirmation. Les contrôles gérés par l'entreprise (MDM, antivirus) s'appliquent toujours.
# Sorties capturées avant d'être examinées : avec pipefail, « commande | grep -q » échoue au hasard (grep -q
# s'arrête à la première correspondance, la commande reçoit alors SIGPIPE).
attributes=$(xattr -r "$source_dir" 2>/dev/null || true)
if [[ "$attributes" == *com.apple.quarantine* ]]; then
    echo "Ce paquet a été téléchargé avec un navigateur : macOS l'a mis en quarantaine."
    echo "Nisaba n'est pas encore signé par un développeur Apple, donc macOS bloquerait son lancement."
    echo "Ne continuez que si vous avez vérifié l'archive (empreinte SHA-256 ou attestation, voir INSTALL.txt)."
    if [ "$assume_yes" != true ]; then
        printf 'Retirer la quarantaine de ce paquet ? Tapez OUI pour confirmer : '
        answer=''
        read -r answer || true
        [ "$answer" = OUI ] || fail "installation annulée : rien n'a été modifié."
    fi
    xattr -dr com.apple.quarantine "$source_dir"
fi

# Authenticité du paquet, vérifiée avant de modifier quoi que ce soit. Une signature qui ne correspond plus
# au contenu signale un fichier modifié après sa construction : l'installation s'arrête. Une signature ad hoc
# (sans identité de développeur, paquets actuels) est seulement signalée.
adhoc=''
for binary in "$source_dir/$exe_name" "$source_dir"/*.dylib; do
    [ -e "$binary" ] || continue
    codesign --verify --strict "$binary" 2>/dev/null \
        || fail "signature de $(basename "$binary") invalide : fichier modifié après sa construction. Installation annulée."
    signature=$(codesign -dv "$binary" 2>&1 || true)
    if [[ "$signature" == *Signature=adhoc* ]]; then
        adhoc="$adhoc $(basename "$binary")"
    fi
done
[ -z "$adhoc" ] || warn "fichiers non signés par un développeur Apple :$adhoc. Installez uniquement une archive dont vous avez vérifié l'empreinte SHA-256 ou l'attestation (voir INSTALL.txt)."

# Version X.Y.Z (sans métadonnées de build) d'un texte comme « Nisaba 1.2.0 » ou « 1.2.0+abc ».
core_version() { printf '%s\n' "$1" | sed -nE 's/^[^0-9]*([0-9]+)\.([0-9]+)\.([0-9]+).*/\1.\2.\3/p'; }

# Vrai si la version $1 (X.Y.Z) est strictement plus ancienne que $2.
version_lt() {
    local a1 a2 a3 b1 b2 b3
    IFS=. read -r a1 a2 a3 <<EOF
$1
EOF
    IFS=. read -r b1 b2 b3 <<EOF
$2
EOF
    [ "$a1" -lt "$b1" ] && return 0; [ "$a1" -gt "$b1" ] && return 1
    [ "$a2" -lt "$b2" ] && return 0; [ "$a2" -gt "$b2" ] && return 1
    [ "$a3" -lt "$b3" ]
}

# Valeur d'une clé de install.json (vide si absente ou nulle). plutil est fourni avec macOS.
json_get() { plutil -extract "$1" raw -o - "$install_file" 2>/dev/null || true; }

# Texte JSON entre guillemets, ou null s'il est vide ; nombre, ou null.
json_string() { if [ -n "$1" ]; then printf '"%s"' "$(printf '%s' "$1" | sed 's/\\/\\\\/g; s/"/\\"/g')"; else printf null; fi; }
json_number() { if [ -n "$1" ]; then printf '%s' "$1"; else printf null; fi; }

xml_escape() { printf '%s' "$1" | sed 's/&/\&amp;/g; s/</\&lt;/g; s/>/\&gt;/g'; }

# Arrête l'agent installé : d'abord launchd (sinon il le relancerait), puis tout processus restant lancé depuis
# bin. SIGTERM laisse l'agent s'arrêter proprement ; SQLite (mode WAL) reste cohérent même après SIGKILL.
stop_agent() {
    if [ "$use_launchd" = true ] && launchctl print "$domain/$label" >/dev/null 2>&1; then
        launchctl bootout "$domain/$label" 2>/dev/null || true
    fi
    local pid command waited
    for pid in $(pgrep -x "$exe_name" 2>/dev/null || true); do
        command=$(ps -o comm= -p "$pid" 2>/dev/null || true)
        [ "$command" = "$exe_path" ] || continue
        echo "Arrêt de l'agent en cours (PID $pid)..."
        kill "$pid" 2>/dev/null || true
        waited=0
        while kill -0 "$pid" 2>/dev/null && [ "$waited" -lt 20 ]; do sleep 0.5; waited=$((waited + 1)); done
        kill -9 "$pid" 2>/dev/null || true
    done
}

# Lance l'agent : par launchd (comme à l'ouverture de session), sinon directement, en arrière-plan.
start_agent() {
    if [ "$use_launchd" = true ] && launchctl bootstrap "$domain" "$plist_path" 2>/dev/null; then
        return 0
    fi
    [ "$use_launchd" = false ] || warn "launchd n'a pas accepté l'agent (session sans interface graphique ?) : lancement direct. Il démarrera par launchd à la prochaine ouverture de session."
    # Le sous-shell est remplacé par l'agent (exec) et ne garde aucune sortie ouverte : le script se termine
    # sans attendre, même quand sa sortie passe par un tube (CI).
    (cd "$bin_dir" && NISABA_HOME="$install_root" exec nohup "$exe_path" </dev/null >/dev/null 2>&1) &
}

# Version du paquet : demandée à son agent (--version, première ligne stable ; dernière ligne : schéma de base).
package_info=$("$source_dir/$exe_name" --version 2>/dev/null) || fail "le programme du paquet ne démarre pas (--version)."
package_version_text=$(printf '%s\n' "$package_info" | sed -n '1s/^Nisaba[[:space:]]*//p')
package_version=$(core_version "$package_version_text")
[ -n "$package_version" ] || fail "version du paquet illisible ($package_info)."
package_schema=$(printf '%s\n' "$package_info" | sed -nE 's/.*v([0-9]+)[[:space:]]*$/\1/p' | tail -n 1)

installed_version_text=''
installed_schema=''
installed_at=''
previous_version_text=''
previous_schema=''
previous_at=''
if [ -f "$install_file" ]; then
    installed_version_text=$(json_get version)
    installed_schema=$(json_get schemaVersion)
    installed_at=$(json_get installedAtUtc)
    previous_version_text=$(json_get previousVersion)
    previous_schema=$(json_get previousSchemaVersion)
    previous_at=$(json_get previousInstalledAtUtc)
fi
installed_version=$(core_version "$installed_version_text")

if [ -n "$installed_version" ] && version_lt "$package_version" "$installed_version" && [ "$allow_downgrade" != true ]; then
    fail "la version $installed_version_text est installée, ce paquet est la $package_version_text (plus ancienne).
Pour revenir à la version précédente, utiliser rollback.sh (il restaure aussi la base).
Sinon, relancer avec --allow-downgrade : la base mise à niveau par la version récente devra alors être restaurée (--restore-backup)."
fi
is_upgrade=false
if [ -n "$installed_version" ] && [ "$package_version" != "$installed_version" ]; then is_upgrade=true; fi

stop_agent

# Changement de version : la version installée est gardée telle quelle dans bin.previous (une seule).
# Même version : réparation, bin est simplement remplacé et bin.previous ne change pas.
mkdir -p "$install_root"
if [ -d "$bin_dir" ]; then
    if [ "$is_upgrade" = true ]; then
        rm -rf "$previous_dir"
        mv "$bin_dir" "$previous_dir"
        echo "Version $installed_version_text conservée dans $previous_dir (retour arrière possible)."
    else
        rm -rf "$bin_dir"
    fi
fi
mkdir -p "$bin_dir"
for entry in "$source_dir"/*; do
    case "$(basename "$entry")" in
        install.sh | uninstall.sh | rollback.sh | INSTALL.txt) ;;
        *) cp -R "$entry" "$bin_dir/" ;;
    esac
done
[ -d "$bin_dir/wwwroot" ] || warn "dossier wwwroot absent du paquet : l'agent tournera sans interface web."
for script in uninstall.sh rollback.sh; do
    cp "$source_dir/$script" "$install_root/$script"
    chmod 755 "$install_root/$script"
done

# Démarrage à l'ouverture de session : agent launchd de l'utilisateur (aucun droit administrateur). Pas de
# relance automatique (comme le raccourci Démarrage sous Windows) ; priorité basse, en arrière-plan.
# PATH : celui de launchd ne contient pas Homebrew, où Git est souvent installé.
environment="    <key>PATH</key><string>/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin</string>"
if [ -n "${NISABA_HOME:-}" ]; then
    environment="$environment
    <key>NISABA_HOME</key><string>$(xml_escape "$install_root")</string>"
fi
mkdir -p "$launch_agents_dir"
cat > "$plist_path" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key><string>$label</string>
  <key>ProgramArguments</key>
  <array><string>$(xml_escape "$exe_path")</string></array>
  <key>WorkingDirectory</key><string>$(xml_escape "$bin_dir")</string>
  <key>EnvironmentVariables</key>
  <dict>
$environment
  </dict>
  <key>RunAtLoad</key><true/>
  <key>ProcessType</key><string>Background</string>
</dict>
</plist>
EOF
plutil -lint "$plist_path" >/dev/null || fail "fichier launchd invalide : $plist_path"

# Applications dans ~/Applications : de petits lanceurs créés sur place (donc sans quarantaine), retrouvés par
# Spotlight et le Launchpad. « Nisaba » ouvre l'interface de l'agent en cours d'exécution (--open).
create_launcher() {
    local path=$1 name=$2 identifier=$3 command=$4
    rm -rf "$path"
    mkdir -p "$path/Contents/MacOS"
    cat > "$path/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>$name</string>
  <key>CFBundleDisplayName</key><string>$name</string>
  <key>CFBundleIdentifier</key><string>$identifier</string>
  <key>CFBundleExecutable</key><string>launcher</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$package_version</string>
  <key>LSUIElement</key><true/>
</dict>
</plist>
EOF
    printf '#!/bin/sh\n%s\n' "$command" > "$path/Contents/MacOS/launcher"
    chmod 755 "$path/Contents/MacOS/launcher"
}

# Chemin entre apostrophes pour un script shell.
shell_quote() { printf "'%s'" "$(printf '%s' "$1" | sed "s/'/'\\\\''/g")"; }

mkdir -p "$applications_dir"
open_command="exec $(shell_quote "$exe_path") --open"
if [ -n "${NISABA_HOME:-}" ]; then open_command="NISABA_HOME=$(shell_quote "$install_root") $open_command"; fi
create_launcher "$app_path" Nisaba "$label.open" "$open_command"

# Guide utilisateur, dans la langue du système (anglais si elle n'est pas le français) ; page locale, hors ligne.
guide_language=en
languages=$(defaults read -g AppleLanguages 2>/dev/null || true)
first_language=$(printf '%s\n' "$languages" | sed -n '2p' | tr -d ' "')
if [[ "$first_language" == fr* ]]; then guide_language=fr; fi
guide_path="$bin_dir/GUIDE.$guide_language.html"
if [ -f "$guide_path" ]; then
    create_launcher "$guide_app_path" "Guide Nisaba" "$label.guide" "exec open $(shell_quote "$guide_path")"
fi

# Ce qui est installé, et ce qui l'était avant (retour arrière). Écrit avant les diagnostics : la mise à niveau
# de la base (et sa sauvegarde) a lieu à leur première ouverture par le nouvel agent, donc après installedAtUtc.
now=$(date -u +%Y-%m-%dT%H:%M:%SZ)
if [ "$is_upgrade" = true ]; then
    previous_version_text=$installed_version_text
    previous_schema=$installed_schema
    previous_at=$installed_at
elif [ ! -f "$install_file" ]; then
    previous_version_text=''
    previous_schema=''
    previous_at=''
fi
cat > "$install_file" <<EOF
{
  "version": $(json_string "$package_version_text"),
  "schemaVersion": $(json_number "$package_schema"),
  "installedAtUtc": $(json_string "$now"),
  "previousVersion": $(json_string "$previous_version_text"),
  "previousSchemaVersion": $(json_number "$previous_schema"),
  "previousInstalledAtUtc": $(json_string "$previous_at")
}
EOF

echo ""
echo "Diagnostics :"
diagnostics_status=0
NISABA_HOME="$install_root" "$exe_path" --diagnostics || diagnostics_status=$?
if [ "$diagnostics_status" -ne 0 ]; then
    if [ "$is_upgrade" = true ] && [ "$rollback_on_failure" = true ]; then
        warn "les diagnostics de la nouvelle version échouent : retour à la version précédente."
        rollback_options=--force
        [ "$no_start" != true ] || rollback_options="--force --no-start"
        # shellcheck disable=SC2086
        bash "$install_root/rollback.sh" $rollback_options
        fail "mise à jour vers $package_version_text annulée (voir $install_root/diagnostics.txt)."
    fi
    warn "les diagnostics signalent un problème (voir ci-dessus, ou $install_root/diagnostics.txt)."
    if [ "$is_upgrade" = true ]; then
        warn "pour revenir à la version $installed_version_text : bash \"$install_root/rollback.sh\""
    fi
fi

if [ "$no_start" != true ]; then start_agent; fi

echo ""
if [ "$is_upgrade" = true ]; then echo "Mise à jour     : $installed_version_text -> $package_version_text"
else echo "Version         : $package_version_text"; fi
echo "Installé dans   : $bin_dir"
echo "Démarrage auto  : $plist_path"
echo "Interface       : $app_path (Spotlight : « Nisaba »), ou \"$exe_path\" --open"
if [ -f "$guide_path" ]; then echo "Guide           : $guide_app_path ($guide_path)"; fi
echo "Configuration   : $install_root/config.json (redémarrer l'agent après modification)"
echo "Historique      : $install_root/data/changes.db"
echo "Logs            : $install_root/logs"
if [ -d "$previous_dir" ]; then echo "Retour arrière  : bash \"$install_root/rollback.sh\""; fi
echo "Désinstaller    : bash \"$install_root/uninstall.sh\""
if [ "$no_start" != true ]; then echo "Agent lancé."
else echo "Agent non lancé (--no-start) : il démarrera à la prochaine ouverture de session."; fi
