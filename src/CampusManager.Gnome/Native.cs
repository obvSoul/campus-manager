using System.Runtime.InteropServices;

namespace CampusManager.Gnome;

/// <summary>Quelques appels GTK/GLib que les liaisons Gir.Core n'exposent pas (listes chaînées GSList).</summary>
static partial class Native
{
    [LibraryImport("libgtk-4.so.1")] private static partial IntPtr gdk_file_list_get_files(IntPtr list);
    [LibraryImport("libgio-2.0.so.0")] private static partial IntPtr g_file_get_path(IntPtr file);
    [LibraryImport("libglib-2.0.so.0")] private static partial void g_free(IntPtr p);
    [LibraryImport("libglib-2.0.so.0")] private static partial void g_slist_free(IntPtr list);

    [LibraryImport("libc")] private static partial int malloc_trim(nuint pad);

    /// <summary>Rend au système la mémoire libérée par GTK (le tas C ne rétrécit pas tout seul).</summary>
    public static void TrimNativeHeap() { try { malloc_trim(0); } catch { /* libc sans malloc_trim */ } }

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)] private static partial int setenv(string name, string value, int overwrite);

    /// <summary>
    /// Variable d'environnement vue par GTK (Environment.SetEnvironmentVariable ne change pas l'environnement natif sous Linux).
    /// N'écrase pas une valeur déjà choisie par l'utilisateur.
    /// </summary>
    public static void SetDefaultEnv(string name, string value) => setenv(name, value, 0);

    /// <summary>Chemins locaux d'une GdkFileList (fichiers glissés depuis Fichiers / Nautilus).</summary>
    public static List<string> FileListPaths(IntPtr fileList)
    {
        var paths = new List<string>();
        var head = gdk_file_list_get_files(fileList); // liste à libérer, éléments empruntés
        for (var node = head; node != IntPtr.Zero; node = Marshal.ReadIntPtr(node, IntPtr.Size))
        {
            var p = g_file_get_path(Marshal.ReadIntPtr(node));
            if (p == IntPtr.Zero) continue; // fichier distant (sans chemin local)
            paths.Add(Marshal.PtrToStringUTF8(p)!);
            g_free(p);
        }
        g_slist_free(head);
        return paths;
    }
}
