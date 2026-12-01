#!/usr/bin/env bash
# Construit le paquet Fedora : tests, publication (.NET inclus), essai de démarrage, rpmbuild.
# Usage (à la racine du dépôt, sous Fedora) : packaging/fedora/build-rpm.sh [version]
set -euo pipefail
VERSION=${1:-0.2.0}
ROOT=$(pwd)
PKG="$ROOT/packaging/fedora"
PUB="$PKG/out/publish"
rm -rf "$PUB" && mkdir -p "$PKG/out"

dotnet test tests/CampusManager.Portable.Tests -c Release
dotnet publish src/CampusManager.Gnome -c Release -r linux-x64 --self-contained \
  -p:PublishReadyToRun=true -p:DebugType=none -p:Version="$VERSION" -o "$PUB"

# Essai de démarrage : 5 s en arrière-plan sur des données jetables, le processus doit être encore vivant.
TMP=$(mktemp -d)
CAMPUS_DATA_DIR="$TMP/data" CAMPUS_ROOT="$TMP/cours" "$PUB/campus-manager" --hidden > "$TMP/log" 2>&1 &
PID=$!
sleep 5
if ! kill -0 $PID 2>/dev/null; then echo "L'appli s'est arrêtée au démarrage :"; cat "$TMP/log"; exit 1; fi
kill $PID; rm -rf "$TMP"

rpmbuild -bb "$PKG/campus-manager.spec" \
  --define "_topdir $PKG/out/rpmbuild" --define "_rpmdir $PKG/out" \
  --define "app_version $VERSION" --define "publish_dir $PUB" --define "pkg_dir $PKG" \
  --define "icon $ROOT/build/icon.png"
RPM=$(ls "$PKG"/out/x86_64/campus-manager-"$VERSION"-1.x86_64.rpm)
cp "$RPM" "$PKG/out/"
echo "Paquet : $PKG/out/$(basename "$RPM") ($(du -h "$RPM" | cut -f1))"
sha256sum "$PKG/out/$(basename "$RPM")"
