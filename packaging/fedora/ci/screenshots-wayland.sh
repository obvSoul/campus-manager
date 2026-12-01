#!/usr/bin/env bash
# CI : bureau Wayland sans écran (sway headless, comme Hyprland : wlroots + layer-shell) avec une palette end4.
# Lance l'appli installée et son widget Quickshell sur une base de démonstration, capture (grim) et mesure la mémoire.
# Usage : packaging/fedora/ci/screenshots-wayland.sh <exécutable> <dossier de sortie>
set -euo pipefail
EXE=$1
OUT=$2
HERE=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$OUT"

mem() {
  awk -v w="$2" '/^Rss:/{r=$2} /^Pss:/{p=$2} /^Private_Clean:/{c=$2} /^Private_Dirty:/{d=$2}
    END{printf "%s : RSS %d Mo, PSS %d Mo, privée %d Mo\n", w, r/1024, p/1024, (c+d)/1024}' /proc/$1/smaps_rollup | tee -a "$OUT/mesures.txt"
}
top() {
  echo "--- $2 : mémoire privée par poste ---" >> "$OUT/mesures.txt"
  awk '/^[0-9a-f]+-[0-9a-f]+ /{n=($6==""?"[anonyme]":$6)} /^Private_(Clean|Dirty):/{p[n]+=$2}
    END{for(k in p) printf "%7d Ko  %s\n", p[k], k}' /proc/$1/smaps | sort -rn | sed -n 1,10p >> "$OUT/mesures.txt"
}
pid_of() { pgrep -n -f "$1" || true; }
shot() { sleep "${2:-2}"; grim "$OUT/$1.png"; }

# ----- Session -----
T=$(mktemp -d)
export XDG_RUNTIME_DIR="$T/run" XDG_STATE_HOME="$T/state" XDG_CONFIG_HOME="$T/config"
mkdir -p "$XDG_RUNTIME_DIR" "$XDG_STATE_HOME/quickshell/user/generated" "$XDG_CONFIG_HOME/sway"
chmod 700 "$XDG_RUNTIME_DIR"
cp "$HERE/colors.json" "$XDG_STATE_HOME/quickshell/user/generated/colors.json"
magick -size 1920x1080 gradient:'#3b5a2c'-'#c9a35a' -swirl 60 "$T/fond.png"
cat > "$XDG_CONFIG_HOME/sway/config" <<EOF
output HEADLESS-1 resolution 1920x1080 bg $T/fond.png fill
default_border none
for_window [app_id="fr.campusmanager.App"] floating enable, resize set 1240 800, move position 40 140
EOF
export WLR_BACKENDS=headless WLR_RENDERER=pixman WLR_LIBINPUT_NO_DEVICES=1
# sway de Fedora porte une capacité (cap_sys_nice) refusée en conteneur : une copie n'en a pas.
cp "$(command -v sway)" "$T/sway"
"$T/sway" -c "$XDG_CONFIG_HOME/sway/config" > "$OUT/sway.log" 2>&1 &
for i in $(seq 1 50); do ls "$XDG_RUNTIME_DIR"/wayland-* > /dev/null 2>&1 && break; sleep 0.2; done
export WAYLAND_DISPLAY=$(basename "$(ls "$XDG_RUNTIME_DIR"/wayland-* | grep -v lock | head -1)")
export SWAYSOCK=$(ls "$XDG_RUNTIME_DIR"/sway-ipc.* | head -1)
[ -n "$WAYLAND_DISPLAY" ] || { echo "sway n'a pas démarré"; cat "$OUT/sway.log"; exit 1; }
export GDK_BACKEND=wayland LANG=fr_FR.UTF-8
sleep 1

# ----- Base de démonstration -----
DEMO=$(mktemp -d)
dotnet run --project tools/CampusManager.DemoSeed -c Release -- "$DEMO/data" "$DEMO/cours"
export CAMPUS_DATA_DIR="$DEMO/data" CAMPUS_ROOT="$DEMO/cours"
setting() { sqlite3 "$DEMO/data/library.db" "INSERT OR REPLACE INTO settings(key,value) VALUES('$1','$2')"; }

# ----- Arrière-plan seul (démarrage avec la session) -----
"$EXE" --hidden > "$OUT/app.log" 2>&1 &
sleep 6
APP=$(pid_of "/opt/campus-manager/campus-manager")
mem "$APP" "Appli en arrière-plan (--hidden)"
top "$APP" "arrière-plan"
QS=$(pid_of "qs -p")
if [ -n "$QS" ]; then mem "$QS" "Widget Quickshell"; top "$QS" "widget"; else echo "Widget : Quickshell non lancé" | tee -a "$OUT/mesures.txt"; fi
shot 01-bureau-widget 1

# ----- Fenêtre -----
start=$(date +%s%N)
"$EXE" --page home
for i in $(seq 1 50); do swaymsg -t get_tree | grep -q '"app_id": "fr.campusmanager.App"' && break; sleep 0.1; done
echo "ouverture de la fenêtre (appli déjà en arrière-plan) : $(( ($(date +%s%N) - start) / 1000000 )) ms" | tee -a "$OUT/mesures.txt"
shot 02-accueil 3
mem "$APP" "Fenêtre ouverte (accueil)"
top "$APP" "fenêtre ouverte"
n=3
for page in files tdtp assignments recent; do "$EXE" --page $page; shot "0$n-$page"; n=$((n + 1)); done
for mode in compact grid large; do setting uiMode $mode; "$EXE" --page files; shot "0$n-fichiers-$mode"; n=$((n + 1)); done
setting uiMode list
"$EXE" --page files; sleep 1
wtype -M ctrl f -m ctrl; wtype "boucle"; shot 10-recherche
wtype -k Escape
"$EXE" --page settings; shot 11-parametres 3
sleep 4
mem "$APP" "Fenêtre après toutes les pages"
# Fuites : on refait 3 tours de toutes les pages, la mémoire ne doit presque plus monter.
for tour in 1 2 3; do for page in home files tdtp assignments recent favorites; do "$EXE" --page $page; sleep 0.7; done; done
sleep 5
mem "$APP" "Fenêtre après 3 tours de plus (fuites)"

# ----- Thème clair de l'appli (sans end4) -----
setting followEnd4 0; setting gnomeTheme light; setting uiOpacity 0.92
pkill -f "/opt/campus-manager/campus-manager"; pkill -f "qs -p" || true; sleep 1
"$EXE" > /dev/null 2>&1 &
shot 12-theme-clair 5
setting followEnd4 1; setting gnomeTheme dark; setting uiOpacity 0.78

# ----- Fermeture de la fenêtre : la mémoire doit redescendre -----
pkill -f "/opt/campus-manager/campus-manager"; pkill -f "qs -p" || true; sleep 1
"$EXE" --hidden >> "$OUT/app.log" 2>&1 &
sleep 5
APP=$(pid_of "/opt/campus-manager/campus-manager")
"$EXE" --page files; sleep 3
"$EXE" --page assignments; sleep 2
swaymsg '[app_id="fr.campusmanager.App"] kill' > /dev/null
sleep 6
mem "$APP" "Après fermeture de la fenêtre"
top "$APP" "après fermeture"

# ----- Connexion UPEC simulée (faux EPREL) -----
pkill -f "/opt/campus-manager/campus-manager"; pkill -f "qs -p" || true; sleep 1
cp -r "$DEMO/data" "$DEMO/data-login"; rm -f "$DEMO/data-login/token"
python3 packaging/fedora/fake-moodle.py 8765 2> "$OUT/fake-moodle.log" &
FAKE=$!
sleep 1
CAMPUS_DATA_DIR="$DEMO/data-login" EPREL_URL=http://127.0.0.1:8765 WEBKIT_DISABLE_SANDBOX_THIS_IS_DANGEROUS=1 "$EXE" --sync >> "$OUT/app.log" 2>&1 &
for i in $(seq 1 60); do [ -f "$DEMO/data-login/token" ] && break; sleep 0.5; done
shot 13-apres-connexion 2
if [ "$(cat "$DEMO/data-login/token" 2>/dev/null)" = "jeton-de-test-0123456789" ]; then
  echo "connexion simulée : jeton intercepté et gardé (droits $(stat -c %a "$DEMO/data-login/token"))" | tee -a "$OUT/mesures.txt"
else
  echo "connexion simulée : ÉCHEC" | tee -a "$OUT/mesures.txt"; cp "$DEMO/data-login/logs/campus.log" "$OUT/campus-login.log" 2>/dev/null || true; exit 1
fi
if grep -q "jeton-de-test" "$DEMO/data-login/logs/campus.log"; then echo "ÉCHEC : jeton dans le journal"; exit 1; fi
kill $FAKE || true
cp "$DEMO/data/logs/campus.log" "$OUT/" 2>/dev/null || true
