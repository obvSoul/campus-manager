#!/usr/bin/env bash
# Lance Campus Manager (GNOME) sur un écran virtuel avec la base de démonstration,
# capture chaque page et mesure la mémoire et le temps d'ouverture.
# Usage (dans dbus-run-session) : packaging/fedora/screenshots.sh <exécutable> <dossier de sortie>
set -euo pipefail
# Mémoire : RSS (ce que montre le Moniteur système) et part propre au processus (PSS / privée).
mem() {
  awk -v w="$2" '/^Rss:/{r=$2} /^Pss:/{p=$2} /^Private_Clean:/{c=$2} /^Private_Dirty:/{d=$2}
    END{printf "%s : RSS %d Mo, PSS %d Mo, privée %d Mo\n", w, r/1024, p/1024, (c+d)/1024}' /proc/$1/smaps_rollup
}
EXE=$1
OUT=$2
mkdir -p "$OUT"
DEMO=$(mktemp -d)
dotnet run --project tools/CampusManager.DemoSeed -c Release -- "$DEMO/data" "$DEMO/cours"

Xvfb :99 -screen 0 1280x820x24 -nolisten tcp &
XVFB=$!
trap 'kill $XVFB 2>/dev/null || true' EXIT
export DISPLAY=:99 GDK_BACKEND=x11 GSK_RENDERER=cairo LANG=fr_FR.UTF-8
export CAMPUS_DATA_DIR="$DEMO/data" CAMPUS_ROOT="$DEMO/cours"
sleep 1

start=$(date +%s%N)
"$EXE" > "$OUT/app.log" 2>&1 &
APP=$!
xdotool search --sync --onlyvisible --name "Campus Manager" > /dev/null
ready=$(date +%s%N)
echo "ouverture de la fenêtre : $(( (ready - start) / 1000000 )) ms" | tee "$OUT/mesures.txt"
sleep 3
import -window root "$OUT/01-accueil.png"
mem $APP "RAM accueil" | tee -a "$OUT/mesures.txt"

n=2
for page in files tdtp assignments recent favorites settings; do
  "$EXE" --page $page
  sleep 2
  import -window root "$OUT/0$n-$page.png"
  n=$((n + 1))
done
mem $APP "RAM après toutes les pages" | tee -a "$OUT/mesures.txt"

# Démarrage caché (arrière-plan) : mémoire sans fenêtre.
kill $APP; wait $APP 2>/dev/null || true
"$EXE" --hidden >> "$OUT/app.log" 2>&1 &
APP=$!
sleep 4
mem $APP "RAM en arrière-plan (--hidden)" | tee -a "$OUT/mesures.txt"
kill $APP; wait $APP 2>/dev/null || true

# Variante : rendu sans OpenGL (évite de charger le pilote graphique).
GDK_DISABLE=gl "$EXE" >> "$OUT/app.log" 2>&1 &
APP=$!
sleep 5
mem $APP "RAM accueil sans OpenGL" | tee -a "$OUT/mesures.txt"
import -window root "$OUT/09-accueil-sans-gl.png"
kill $APP
cp "$DEMO/data/logs/campus.log" "$OUT/" 2>/dev/null || true
