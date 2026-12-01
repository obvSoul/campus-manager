#!/usr/bin/env bash
# Prépare une Fedora (WSL ou PC) pour compiler, tester et empaqueter Campus Manager.
# Usage : sudo packaging/fedora/setup-wsl.sh
set -euo pipefail
dnf install -y \
  dotnet-sdk-10.0 \
  gtk4 libadwaita webkitgtk6.0 libsecret poppler-utils xdg-user-dirs \
  rpm-build \
  google-noto-sans-fonts google-noto-emoji-fonts
echo "Prêt : dotnet $(dotnet --version)"
