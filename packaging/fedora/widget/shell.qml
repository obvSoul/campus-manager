// Widget de bureau Campus Manager pour Hyprland + end4-pC (Quickshell).
// Lancé par l'appli : qs -p /usr/share/campus-manager/widget
// Données : $CAMPUS_WIDGET_DATA (widget.json écrit par l'appli). Couleurs : palette Material d'end4 (colors.json).
import QtQuick
import QtQuick.Layouts
import Quickshell
import Quickshell.Io
import Quickshell.Wayland

ShellRoot {
    id: root

    property var feed: ({ settings: { enabled: true, opacity: 0.0, corner: "top-right", margin: 24 }, assignments: [], work: [], recent: [], progress: null })
    property var pal: ({})
    readonly property var cfg: feed.settings || {}
    readonly property string exe: Quickshell.env("CAMPUS_EXE") || "campus-manager"

    // Palette end4 (même fichier que celui qu'end4 lit) ; repli : sombre, accent ocre.
    function c(key, fallback) { return pal[key] !== undefined ? pal[key] : fallback }
    readonly property color surface: c("surface_container", "#231f17")
    readonly property color surfaceHigh: c("surface_container_high", "#2e2921")
    readonly property color onSurface: c("on_surface", "#ebe1d4")
    readonly property color onSurfaceVariant: c("on_surface_variant", "#d0c5b4")
    readonly property color primary: c("primary", "#e6c07b")
    readonly property color onPrimary: c("on_primary", "#3f2e00")
    readonly property color secondaryContainer: c("secondary_container", "#4f4532")
    readonly property color onSecondaryContainer: c("on_secondary_container", "#efe0c6")
    readonly property color tertiary: c("tertiary", "#b5cfa1")
    readonly property color error: c("error", "#ffb4ab")
    // Opacité du fond des cartes : 0 = verre très léger, 1 = carte pleine (comme les widgets d'end4).
    readonly property real cardAlpha: 0.35 + 0.6 * (cfg.opacity !== undefined ? cfg.opacity : 0.5)

    function open(page) { Quickshell.execDetached([root.exe, "--page", page]) }
    function urgencyColor(u) { return u === "late" || u === "24h" ? root.error : u === "48h" ? root.tertiary : u === "7d" ? root.primary : root.onSurfaceVariant }

    FileView {
        id: feedFile
        path: Quickshell.env("CAMPUS_WIDGET_DATA") || (Quickshell.env("HOME") + "/.local/share/campus-manager/widget.json")
        watchChanges: true
        onFileChanged: reload()
        onLoaded: { try { root.feed = JSON.parse(text()) } catch (e) { /* écriture en cours : on garde l'affichage */ } }
    }
    FileView {
        id: colorsFile
        path: (Quickshell.env("XDG_STATE_HOME") || (Quickshell.env("HOME") + "/.local/state")) + "/quickshell/user/generated/colors.json"
        watchChanges: true
        onFileChanged: reload()
        onLoaded: { try { root.pal = JSON.parse(text()) } catch (e) { } }
    }

    PanelWindow {
        id: win
        visible: root.cfg.enabled !== false
        screen: Quickshell.screens.length > 0 ? Quickshell.screens[0] : null
        color: "transparent"
        exclusionMode: ExclusionMode.Ignore
        WlrLayershell.layer: WlrLayer.Bottom          // au-dessus du fond d'écran, sous les fenêtres
        WlrLayershell.namespace: "campus-manager-widget"
        WlrLayershell.keyboardFocus: WlrKeyboardFocus.None

        readonly property string corner: root.cfg.corner || "top-right"
        readonly property int m: root.cfg.margin !== undefined ? root.cfg.margin : 24
        anchors {
            top: corner.indexOf("top") === 0
            bottom: corner.indexOf("bottom") === 0
            left: corner.indexOf("left") > 0
            right: corner.indexOf("right") > 0
        }
        margins { top: m; bottom: m; left: m; right: m }
        implicitWidth: 340
        implicitHeight: column.implicitHeight

        ColumnLayout {
            id: column
            width: parent.width
            spacing: 10

            // ----- En-tête -----
            Card {
                Layout.fillWidth: true
                implicitHeight: 64
                RowLayout {
                    anchors.fill: parent
                    anchors.margins: 12
                    spacing: 12
                    Rectangle {
                        Layout.preferredWidth: 40; Layout.preferredHeight: 40
                        radius: 14
                        color: root.primary
                        Text { anchors.centerIn: parent; text: "C"; color: root.onPrimary; font.pixelSize: 20; font.weight: Font.Black }
                    }
                    ColumnLayout {
                        spacing: 0
                        Layout.fillWidth: true
                        Text { text: "Campus Manager"; color: root.onSurface; font.pixelSize: 15; font.weight: Font.Bold }
                        Text {
                            text: root.feed.lastSync ? "Synchro : " + root.feed.lastSync : "Jamais synchronisé"
                            color: root.onSurfaceVariant; font.pixelSize: 11
                        }
                    }
                }
                MouseArea { anchors.fill: parent; cursorShape: Qt.PointingHandCursor; onClicked: root.open("home") }
            }

            // ----- Devoirs -----
            Card {
                visible: (root.feed.assignments || []).length > 0
                Layout.fillWidth: true
                implicitHeight: assignCol.implicitHeight + 24
                ColumnLayout {
                    id: assignCol
                    anchors { left: parent.left; right: parent.right; top: parent.top; margins: 12 }
                    spacing: 6
                    SectionTitle { text: "Devoirs à venir" }
                    Repeater {
                        model: (root.feed.assignments || []).slice(0, 5)
                        delegate: Rectangle {
                            required property var modelData
                            Layout.fillWidth: true
                            implicitHeight: 48
                            radius: 14
                            color: Qt.rgba(root.surfaceHigh.r, root.surfaceHigh.g, root.surfaceHigh.b, 0.7)
                            RowLayout {
                                anchors.fill: parent; anchors.leftMargin: 12; anchors.rightMargin: 12
                                spacing: 10
                                Rectangle { Layout.preferredWidth: 8; Layout.preferredHeight: 8; radius: 4; color: root.urgencyColor(modelData.urgency) }
                                ColumnLayout {
                                    Layout.fillWidth: true; spacing: 0
                                    Text { Layout.fillWidth: true; text: modelData.name; color: root.onSurface; font.pixelSize: 13; font.weight: Font.DemiBold; elide: Text.ElideRight }
                                    Text { Layout.fillWidth: true; text: modelData.course; color: root.onSurfaceVariant; font.pixelSize: 10; elide: Text.ElideRight }
                                }
                                Text { text: modelData.left; color: root.urgencyColor(modelData.urgency); font.pixelSize: 11; font.weight: Font.DemiBold }
                            }
                            MouseArea { anchors.fill: parent; cursorShape: Qt.PointingHandCursor; onClicked: root.open("assignments") }
                        }
                    }
                }
            }

            // ----- TD / TP récents, dernières publications -----
            FileCard { title: "TD / TP récents"; files: root.feed.work || []; page: "tdtp" }
            FileCard { title: "Dernières publications"; files: root.feed.recent || []; page: "recent" }

            // ----- Progression -----
            Card {
                id: prog
                visible: root.feed.progress !== null && root.feed.progress !== undefined
                Layout.fillWidth: true
                implicitHeight: 78
                readonly property var p: root.feed.progress || { done: 0, open: 0, late: 0 }
                ColumnLayout {
                    anchors { fill: parent; margins: 12 }
                    spacing: 6
                    SectionTitle { text: "Progression" }
                    Rectangle {
                        Layout.fillWidth: true; implicitHeight: 8; radius: 4
                        color: Qt.rgba(root.onSurface.r, root.onSurface.g, root.onSurface.b, 0.12)
                        Rectangle {
                            height: parent.height; radius: 4; color: root.primary
                            width: parent.width * (prog.p.done / Math.max(1, prog.p.done + prog.p.open))
                        }
                    }
                    Text {
                        text: prog.p.done + " terminés · " + prog.p.open + " restants" + (prog.p.late > 0 ? " · " + prog.p.late + " en retard" : "")
                        color: prog.p.late > 0 ? root.error : root.onSurfaceVariant; font.pixelSize: 11
                    }
                }
                MouseArea { anchors.fill: parent; cursorShape: Qt.PointingHandCursor; onClicked: root.open("assignments") }
            }
        }
    }

    // Carte au style end4-pC : coins très arrondis, fond translucide de la palette Material.
    component Card: Rectangle {
        radius: 22
        color: Qt.rgba(root.surface.r, root.surface.g, root.surface.b, root.cardAlpha)
        border.width: 0
    }

    component SectionTitle: Text {
        color: root.onSurfaceVariant
        font.pixelSize: 11
        font.weight: Font.Bold
        font.letterSpacing: 0.8
        font.capitalization: Font.AllUppercase
    }

    component FileCard: Card {
        id: fc
        property string title
        property var files: []
        property string page
        visible: files.length > 0
        Layout.fillWidth: true
        implicitHeight: fcCol.implicitHeight + 24
        ColumnLayout {
            id: fcCol
            anchors { left: parent.left; right: parent.right; top: parent.top; margins: 12 }
            spacing: 4
            SectionTitle { text: fc.title }
            Repeater {
                model: fc.files.slice(0, 4)
                delegate: RowLayout {
                    required property var modelData
                    Layout.fillWidth: true
                    spacing: 8
                    Text { Layout.fillWidth: true; text: modelData.name; color: root.onSurface; font.pixelSize: 12; elide: Text.ElideMiddle }
                    Rectangle {
                        implicitWidth: catText.implicitWidth + 14; implicitHeight: 20; radius: 10
                        color: Qt.rgba(Qt.color(modelData.color).r, Qt.color(modelData.color).g, Qt.color(modelData.color).b, 0.22)
                        Text { id: catText; anchors.centerIn: parent; text: modelData.category; color: modelData.color; font.pixelSize: 10; font.weight: Font.DemiBold }
                    }
                }
            }
        }
        MouseArea { anchors.fill: parent; cursorShape: Qt.PointingHandCursor; onClicked: root.open(fc.page) }
    }
}
