#!/usr/bin/env bash
# Lance Campus Manager (GNOME) sur un écran virtuel avec la base de démonstration,
# capture chaque page et mesure la mémoire et le temps d'ouverture.
# Usage (dans dbus-run-session) : packaging/fedora/screenshots.sh <exécutable> <dossier de sortie>
set -euo pipefail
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
echo "RAM accueil : $(( $(ps -o rss= -p $APP) / 1024 )) Mo" | tee -a "$OUT/mesures.txt"

n=2
for page in files tdtp assignments recent favorites settings; do
  "$EXE" --page $page
  sleep 2
  import -window root "$OUT/0$n-$page.png"
  n=$((n + 1))
done
echo "RAM après toutes les pages : $(( $(ps -o rss= -p $APP) / 1024 )) Mo" | tee -a "$OUT/mesures.txt"

# Démarrage caché (arrière-plan) : mémoire sans fenêtre.
kill $APP; wait $APP 2>/dev/null || true
"$EXE" --hidden >> "$OUT/app.log" 2>&1 &
APP=$!
sleep 4
echo "RAM en arrière-plan (--hidden) : $(( $(ps -o rss= -p $APP) / 1024 )) Mo" | tee -a "$OUT/mesures.txt"
kill $APP
cp "$DEMO/data/logs/campus.log" "$OUT/" 2>/dev/null || true
