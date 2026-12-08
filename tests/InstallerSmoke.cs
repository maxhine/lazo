using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

internal static class InstallerSmoke
{
    private static void Main(string[] args)
    {
        Assembly setup = Assembly.LoadFile(Path.GetFullPath(args[0]));
        byte[] embedded;
        using (Stream resource = setup.GetManifestResourceStream("Lazo.Payload"))
        {
            if (resource == null) throw new Exception("El instalador no contiene la aplicación.");
            using (MemoryStream memory = new MemoryStream())
            {
                resource.CopyTo(memory);
                embedded = memory.ToArray();
            }
        }
        byte[] original = File.ReadAllBytes(args[1]);
        using (SHA256 sha = SHA256.Create())
        {
            if (!sha.ComputeHash(embedded).SequenceEqual(sha.ComputeHash(original)))
                throw new Exception("El ejecutable incluido difiere de la compilación.");
        }
        Type work = setup.GetType("LazoInstaller.InstallWork", true);
        MethodInfo shortcut = work.GetMethod("CreateShortcut", BindingFlags.NonPublic | BindingFlags.Static);
        string link = Path.Combine(Path.GetDirectoryName(args[1]), "InstallerSmoke.lnk");
        try
        {
            shortcut.Invoke(null, new object[] { link, Path.GetFullPath(args[1]) });
            if (!File.Exists(link)) throw new Exception("No se pudo crear el acceso directo.");
        }
        finally { if (File.Exists(link)) File.Delete(link); }
        using (Stream converter = setup.GetManifestResourceStream("Lazo.Converter"))
            if (converter == null || converter.Length == 0) throw new Exception("El instalador no contiene tps2rin.exe.");
        if (Array.IndexOf(args, "--firewall") >= 0) Firewall(work);
        Console.WriteLine("OK: instalador autónomo con Lazo.exe íntegro (" + embedded.Length + " bytes)");
    }

    /// <summary>Crea y borra una regla de prueba con la API COM del firewall (requiere administrador; en la CI lo es).</summary>
    private static void Firewall(Type work)
    {
        const string name = "Lazo prueba del instalador";
        MethodInfo add = work.GetMethod("AddRule", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo delete = work.GetMethod("DeleteRule", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo exists = work.GetMethod("RuleExists", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(string) }, null);
        try
        {
            add.Invoke(null, new object[] { name, @"C:\Program Files\Lazo\Lazo.exe", "TCP", "48352" });
            add.Invoke(null, new object[] { name, @"C:\Program Files\Lazo\Lazo.exe", "UDP", "48351" });
            if (!(bool)exists.Invoke(null, new object[] { name })) throw new Exception("No se creó la regla del firewall.");
        }
        finally { delete.Invoke(null, new object[] { name }); }
        if ((bool)exists.Invoke(null, new object[] { name })) throw new Exception("No se borraron las reglas de prueba del firewall.");
        Console.WriteLine("OK: reglas del firewall con la API COM");
    }
}
