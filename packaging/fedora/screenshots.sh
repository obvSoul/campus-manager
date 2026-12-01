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
# Les 12 plus gros postes de mémoire privée, par bibliothèque.
top() {
  awk '/^[0-9a-f]+-[0-9a-f]+ /{n=($6==""?"[anonyme]":$6)} /^Private_(Clean|Dirty):/{p[n]+=$2}
    END{for(k in p) printf "%7d Ko  %s\n", p[k], k}' /proc/$1/smaps | sort -rn | sed -n 1,12p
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
for page in files tdtp assignments recent favorites; do
  "$EXE" --page $page
  sleep 2
  import -window root "$OUT/0$n-$page.png"
  n=$((n + 1))
done
mem $APP "RAM après toutes les pages" | tee -a "$OUT/mesures.txt"

"$EXE" --page settings; sleep 2
import -window root "$OUT/07-parametres.png"
xdotool key Escape; sleep 1

# Recherche dans le texte puis sélection d'un fichier (détails + aperçu PDF).
"$EXE" --page files; sleep 1
xdotool mousemove 880 27 click 1; sleep 0.5
xdotool type --delay 60 "boucle"; sleep 2
import -window root "$OUT/10-recherche.png"
xdotool key Escape; sleep 1
xdotool mousemove 700 110 click 1; sleep 3
import -window root "$OUT/11-details.png"
xdotool mousemove 700 110 click 3; sleep 1
import -window root "$OUT/12-menu.png"
xdotool key Escape
mem $APP "RAM après recherche et aperçu" | tee -a "$OUT/mesures.txt"
echo "--- mémoire privée par bibliothèque (fenêtre ouverte) ---" >> "$OUT/mesures.txt"
top $APP >> "$OUT/mesures.txt"

# Démarrage caché (arrière-plan) : mémoire sans fenêtre.
kill $APP; wait $APP 2>/dev/null || true
"$EXE" --hidden >> "$OUT/app.log" 2>&1 &
APP=$!
sleep 4
mem $APP "RAM en arrière-plan (--hidden)" | tee -a "$OUT/mesures.txt"
echo "--- mémoire privée par bibliothèque (arrière-plan) ---" >> "$OUT/mesures.txt"
top $APP >> "$OUT/mesures.txt"
kill $APP; wait $APP 2>/dev/null || true

# Variante : rendu OpenGL (désactivé par défaut) pour comparer.
CAMPUS_GL=1 "$EXE" >> "$OUT/app.log" 2>&1 &
APP=$!
sleep 5
mem $APP "RAM accueil AVEC OpenGL (comparaison)" | tee -a "$OUT/mesures.txt"
kill $APP
cp "$DEMO/data/logs/campus.log" "$OUT/" 2>/dev/null || true

# Connexion UPEC simulée : faux EPREL qui renvoie moodlemobile://token=… ; le jeton doit être intercepté et gardé.
wait $APP 2>/dev/null || true
cp -r "$DEMO/data" "$DEMO/data-login"
python3 packaging/fedora/fake-moodle.py 8765 2> "$OUT/fake-moodle.log" &
FAKE=$!
sleep 1
# Conteneur sans espaces de noms : le bac à sable de WebKit ne peut pas démarrer (inutile sur un vrai PC).
CAMPUS_DATA_DIR="$DEMO/data-login" EPREL_URL=http://127.0.0.1:8765 WEBKIT_DISABLE_SANDBOX_THIS_IS_DANGEROUS=1 \
  "$EXE" >> "$OUT/app.log" 2>&1 &
APP=$!
xdotool search --sync --onlyvisible --name "Campus Manager" > /dev/null; sleep 2
xdotool mousemove 27 27 click 1     # bouton « Synchroniser » : pas de jeton, la fenêtre de connexion s'ouvre
for i in $(seq 1 40); do [ -f "$DEMO/data-login/token" ] && break; sleep 0.5; done
sleep 2
import -window root "$OUT/13-apres-connexion.png"
if [ -f "$DEMO/data-login/token" ] && [ "$(cat "$DEMO/data-login/token")" = "jeton-de-test-0123456789" ]; then
  echo "connexion simulée : jeton intercepté et gardé (fichier 0600 : $(stat -c %a "$DEMO/data-login/token"))" | tee -a "$OUT/mesures.txt"
else
  echo "connexion simulée : ÉCHEC, aucun jeton" | tee -a "$OUT/mesures.txt"
  cp "$DEMO/data-login/logs/campus.log" "$OUT/campus-login.log" 2>/dev/null || true
  kill $APP $FAKE; exit 1
fi
grep -c "jeton-de-test" "$DEMO/data-login/logs/campus.log" > /dev/null && { echo "ÉCHEC : le jeton apparaît dans le journal"; exit 1; } || true
cp "$DEMO/data-login/logs/campus.log" "$OUT/campus-login.log"
kill $APP $FAKE
