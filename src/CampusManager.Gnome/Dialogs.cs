namespace CampusManager.Gnome;

/// <summary>Boîtes de dialogue libadwaita (confirmation, saisie, choix).</summary>
public static class Dialogs
{
    /// <summary>Dialogue « Annuler / <paramref name="confirm"/> » ; <paramref name="onConfirm"/> seulement si confirmé.</summary>
    public static void Ask(Gtk.Widget parent, string heading, string body, Gtk.Widget? extra, string confirm, bool destructive, Action onConfirm)
    {
        var d = Adw.AlertDialog.New(heading, body);
        d.AddResponse("cancel", "Annuler");
        d.AddResponse("ok", confirm);
        d.SetResponseAppearance("ok", destructive ? Adw.ResponseAppearance.Destructive : Adw.ResponseAppearance.Suggested);
        d.SetDefaultResponse("ok");
        d.SetCloseResponse("cancel");
        if (extra != null) d.SetExtraChild(extra);
        d.OnResponse += (_, e) => { if (e.Response == "ok") onConfirm(); };
        d.Present(parent);
    }
}
