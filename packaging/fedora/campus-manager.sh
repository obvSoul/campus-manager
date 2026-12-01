#!/bin/sh
# Lanceur de Campus Manager (installé dans /usr/bin/campus-manager).
# Sans double mappage W^X : environ 12 Mo de mémoire en moins et un démarrage plus rapide.
export DOTNET_EnableWriteXorExecute=0
# Petit budget pour la génération 0 du GC : le tas .NET reste petit (appli peu gourmande en allocations).
export DOTNET_GCgen0size=0x200000
exec /opt/campus-manager/campus-manager "$@"
