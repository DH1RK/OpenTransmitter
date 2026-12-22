using System;
using System.IO;

namespace DH1RK
{
    /// <summary>
    /// Der Ordner "userdata" mit allem, was dem Anwender gehoert: seine Profile, die Einstellungen (auch die Programm-Tasten)
    /// und eigene Kommando-Vorlagen. Er liegt bewusst nicht im Ausgabeordner (bin\x64\...): der wird beim Aufraeumen geloescht,
    /// und Debug und Release teilen sich so dieselben Daten.
    /// Gesucht wird ab dem Ordner der exe nach oben (hoechstens 6 Ebenen); gefunden wird im Entwicklungsverzeichnis der Ordner
    /// neben "sources". Gibt es keinen, entsteht er neben der exe (so laeuft die App auch als fertige Kopie).
    /// </summary>
    internal static class UserData
    {
        private static string _root;

        public static string Root { get { return _root ?? (_root = Find()); } }
        public static string Settings { get { return Path.Combine(Root, "settings"); } }
        public static string Profiles { get { return Path.Combine(Root, "profiles"); } }
        public static string Templates { get { return Path.Combine(Root, "templates"); } }

        private static string Find()
        {
            string start = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            string dir = start;
            for (int level = 0; level < 6 && !string.IsNullOrEmpty(dir); level++)
            {
                string candidate = Path.Combine(dir, "userdata");
                if (Directory.Exists(candidate)) return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            return Path.Combine(start, "userdata");
        }
    }
}
