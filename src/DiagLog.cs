using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Lazo
{
    /// <summary>
    /// Registro de diagnóstico en <c>%APPDATA%\Lazo\lazo.log</c> (sin contenido de mensajes ni de archivos). Se recorta a 1 MB.
    /// Sirve para saber por qué falla una conexión o una transmisión cuando no hay forma de verla en pantalla.
    /// </summary>
    internal static class DiagLog
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, DateTime> LastError = new Dictionary<string, DateTime>();

        /// <summary>
        /// Registra una excepción atrapada que antes se callaba. Para no llenar el registro con bucles de red, el mismo
        /// lugar con el mismo tipo de error se anota como mucho una vez por minuto.
        /// </summary>
        public static void Error(string where, Exception ex)
        {
            if (ex == null) return;
            string key = where + "|" + ex.GetType().FullName;
            DateTime now = DateTime.UtcNow;
            lock (Gate)
            {
                DateTime last;
                if (LastError.TryGetValue(key, out last) && (now - last).TotalSeconds < 60) return;
                if (LastError.Count > 256) LastError.Clear();
                LastError[key] = now;
            }
            Write(where + ": " + ex.GetType().Name + ": " + ex.Message);
        }

        public static string Path
        {
            get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lazo", "lazo.log"); }
        }

        public static void Write(string text)
        {
            try
            {
                lock (Gate)
                {
                    string path = Path;
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                    FileInfo info = new FileInfo(path);
                    if (info.Exists && info.Length > (1 << 20)) File.Delete(path);
                    File.AppendAllText(path, DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") + " " + text + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }
}
