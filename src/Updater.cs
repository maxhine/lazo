using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Lazo
{
    internal static class Updater
    {
        public const string Repo = "maxhine/lazo";
        private const string TagPrefix = "windows-v";
        private const long MaxInstallerBytes = 512L * 1024 * 1024;
        private static readonly Version Current = Assembly.GetExecutingAssembly().GetName().Version;
        private static int _checking;

        [DataContract]
        internal sealed class WindowsRelease
        {
            [DataMember(Name = "tag_name")] public string Tag { get; set; }
            [DataMember(Name = "draft")] public bool Draft { get; set; }
            [DataMember(Name = "prerelease")] public bool Prerelease { get; set; }
            [DataMember(Name = "assets")] public InstallerAsset[] Assets { get; set; }
        }

        [DataContract]
        internal sealed class InstallerAsset
        {
            [DataMember(Name = "name")] public string Name { get; set; }
            [DataMember(Name = "size")] public long Size { get; set; }
            [DataMember(Name = "digest")] public string Digest { get; set; }
        }

        public static bool Enabled { get; private set; }

        public static void Load()
        {
            try { Enabled = File.ReadAllText(Path()).Trim() != "0"; }
            catch { Enabled = true; }
        }

        public static void Set(bool enabled, bool persist)
        {
            Enabled = enabled;
            if (!persist) return;
            try
            {
                string path = Path();
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                File.WriteAllText(path, enabled ? "1" : "0");
            }
            catch { }
        }

        public static void CheckInBackground(Action<string> report, Action shutdown)
        {
            if (!Enabled) return;
            Check(report, shutdown);
        }

        public static void Check(Action<string> report, Action shutdown)
        {
            if (Interlocked.CompareExchange(ref _checking, 1, 0) != 0) return;
            Task.Run(() =>
            {
                string setup = null;
                try
                {
                    report("Buscando actualizaciones de Windows…");
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    Version remote;
                    string installed = Current.ToString(3);
                    using (HttpWebResponse response = Request(new Uri("https://api.github.com/repos/" + Repo + "/releases?per_page=100")))
                    using (Stream body = response.GetResponseStream())
                    {
                        InstallerAsset installer = LatestWindows(body, out remote);
                        if (installer == null)
                        {
                            report("Lazo Classic " + installed + " · No hay una publicación para Windows.");
                            return;
                        }
                        if (remote <= Current)
                        {
                            report("Lazo Classic " + installed + " está actualizado.");
                            return;
                        }
                        setup = DownloadInstaller(remote, installer);
                    }

                    report("Instalando Lazo Classic " + remote.ToString(3) + "…");
                    Process.Start(new ProcessStartInfo { FileName = setup, Arguments = "/update", UseShellExecute = true });
                    setup = null; // El instalador necesita el archivo después de que Lazo se cierre.
                    shutdown();
                }
                catch (UpdateRejectedException ex) { report(ex.Message); }
                catch { report("No se pudo comprobar o descargar la actualización de Windows."); }
                finally
                {
                    if (setup != null) DeleteFolder(System.IO.Path.GetDirectoryName(setup));
                    Interlocked.Exchange(ref _checking, 0);
                }
            });
        }

        /// <summary>Busca el instalador de Classic que corresponde a la etiqueta de Windows más alta.</summary>
        internal static InstallerAsset LatestWindows(Stream json, out Version version)
        {
            var serializer = new DataContractJsonSerializer(typeof(WindowsRelease[]));
            var releases = (WindowsRelease[])serializer.ReadObject(json);
            if (releases == null) throw new UpdateRejectedException("GitHub no devolvió la lista de publicaciones.");
            InstallerAsset best = null;
            version = null;
            foreach (WindowsRelease release in releases)
            {
                if (release == null || release.Draft || release.Prerelease || release.Tag == null ||
                    !Regex.IsMatch(release.Tag, @"\Awindows-v[0-9]+\.[0-9]+\.[0-9]+\z") || release.Assets == null)
                    continue;

                Version candidate;
                if (!Version.TryParse(release.Tag.Substring(TagPrefix.Length) + ".0", out candidate) ||
                    (version != null && candidate <= version)) continue;

                string name = InstallerName(candidate);
                InstallerAsset asset = release.Assets.FirstOrDefault(a => a != null && a.Name == name);
                if (asset == null) continue;
                best = asset;
                version = candidate;
            }
            return best;
        }

        private static string InstallerName(Version version) { return "Lazo-Setup-" + version.ToString(3) + ".exe"; }

        internal static string DownloadInstaller(Version version, InstallerAsset installer)
        {
            if (installer.Size <= 0 || installer.Size > MaxInstallerBytes ||
                installer.Digest == null || !Regex.IsMatch(installer.Digest, @"\Asha256:[0-9a-fA-F]{64}\z"))
                throw new UpdateRejectedException("GitHub no publicó un SHA-256 y tamaño válidos para el instalador.");

            string name = InstallerName(version);
            var url = new Uri("https://github.com/" + Repo + "/releases/download/" + TagPrefix + version.ToString(3) + "/" + name);
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Lazo-update-" + Guid.NewGuid().ToString("N"));
            string file = System.IO.Path.Combine(folder, name);
            Directory.CreateDirectory(folder);
            try
            {
                using (HttpWebResponse response = Request(url))
                using (Stream body = response.GetResponseStream())
                using (FileStream output = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
                {
                    byte[] buffer = new byte[65536];
                    long received = 0;
                    int read;
                    while ((read = body.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        received += read;
                        if (received > installer.Size) throw new UpdateRejectedException("El tamaño del instalador difiere del publicado.");
                        output.Write(buffer, 0, read);
                    }
                    if (received != installer.Size) throw new UpdateRejectedException("La descarga del instalador está incompleta.");
                }
                using (SHA256 sha = SHA256.Create())
                using (FileStream input = File.OpenRead(file))
                {
                    string digest = "sha256:" + BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                    if (!string.Equals(digest, installer.Digest, StringComparison.OrdinalIgnoreCase))
                        throw new UpdateRejectedException("El SHA-256 del instalador difiere del publicado.");
                }
                return file;
            }
            catch
            {
                DeleteFolder(folder);
                throw;
            }
        }

        private sealed class UpdateRejectedException : Exception
        {
            public UpdateRejectedException(string message) : base(message) { }
        }

        private static HttpWebResponse Request(Uri url)
        {
            for (int hop = 0; hop < 6; hop++)
            {
                if (url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length != 0 ||
                    (url.Host != "api.github.com" && url.Host != "github.com" &&
                     url.Host != "objects.githubusercontent.com" && url.Host != "release-assets.githubusercontent.com"))
                    throw new UpdateRejectedException("La descarga se redirigió fuera de GitHub.");

                var request = (HttpWebRequest)WebRequest.Create(url);
                request.AllowAutoRedirect = false;
                request.UserAgent = "Lazo";
                request.Accept = url.Host == "api.github.com" ? "application/vnd.github+json" : "application/octet-stream";
                request.Timeout = 15000;
                request.ReadWriteTimeout = 30000;
                var response = (HttpWebResponse)request.GetResponse();
                if (response.StatusCode == HttpStatusCode.OK) return response;
                using (response)
                {
                    int code = (int)response.StatusCode;
                    Uri target;
                    if (code < 300 || code >= 400 || !Uri.TryCreate(url, response.Headers[HttpResponseHeader.Location], out target))
                        throw new UpdateRejectedException("GitHub no respondió con una descarga válida.");
                    url = target;
                }
            }
            throw new UpdateRejectedException("GitHub devolvió demasiadas redirecciones.");
        }

        private static void DeleteFolder(string folder)
        {
            try { Directory.Delete(folder, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string Path()
        {
            return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lazo", "updates.txt");
        }
    }
}
