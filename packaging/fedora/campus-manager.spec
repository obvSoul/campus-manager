# Paquet binaire : l'appli est publiée (dotnet publish, .NET inclus) avant rpmbuild par build-rpm.sh.
%global debug_package %{nil}
%global __strip /bin/true
%define _build_id_links none

Name:           campus-manager
Version:        %{app_version}
Release:        1
Summary:        Tes cours EPREL (UPEC) rangés sur ton PC
License:        MIT
URL:            https://github.com/obvSoul/campus-manager
ExclusiveArch:  x86_64
# .NET est inclus : on ne laisse pas rpm deviner des dépendances internes.
AutoReqProv:    no
Requires:       gtk4 >= 4.14
Requires:       libadwaita >= 1.6
Requires:       webkitgtk6.0
Requires:       libsecret
Requires:       poppler-utils
Requires:       xdg-user-dirs
Requires:       libicu
Requires:       openssl-libs
Requires:       glibc-langpack-fr
# Widget de bureau (fourni avec end4-pC / illogical-impulse).
Recommends:     quickshell

%description
Synchronise tes cours EPREL (Moodle de l'UPEC) dans un dossier rangé par semestre,
matière et catégorie, suit tes devoirs et cherche dans le texte de tes fichiers.
Version GNOME (GTK4 + libadwaita).

%install
mkdir -p %{buildroot}/opt/campus-manager %{buildroot}%{_bindir} \
         %{buildroot}%{_datadir}/applications %{buildroot}%{_datadir}/metainfo \
         %{buildroot}%{_datadir}/icons/hicolor/256x256/apps %{buildroot}%{_datadir}/campus-manager/widget
cp -a %{publish_dir}/. %{buildroot}/opt/campus-manager/
install -m 0755 %{pkg_dir}/campus-manager.sh %{buildroot}%{_bindir}/campus-manager
install -m 0644 %{pkg_dir}/fr.campusmanager.App.desktop %{buildroot}%{_datadir}/applications/
install -m 0644 %{pkg_dir}/fr.campusmanager.App.metainfo.xml %{buildroot}%{_datadir}/metainfo/
install -m 0644 %{pkg_dir}/widget/shell.qml %{buildroot}%{_datadir}/campus-manager/widget/
install -m 0644 %{icon} %{buildroot}%{_datadir}/icons/hicolor/256x256/apps/fr.campusmanager.App.png

%files
/opt/campus-manager
%{_bindir}/campus-manager
%{_datadir}/applications/fr.campusmanager.App.desktop
%{_datadir}/metainfo/fr.campusmanager.App.metainfo.xml
%{_datadir}/icons/hicolor/256x256/apps/fr.campusmanager.App.png
%{_datadir}/campus-manager

%changelog
* Tue Dec 01 2026 Campus Manager - 0.3.0-1
- Style end4-pC (couleurs Material du fond d'écran, fenêtre translucide), interface de la version Windows,
  widget de bureau Quickshell, paramètres manquants, moins de mémoire.
* Tue Dec 01 2026 Campus Manager - 0.2.0-1
- Première version Fedora (GTK4 + libadwaita).
