using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lazo;

// Entrar a mirar una pantalla compartida: varias personas entran una tras otra mientras la imagen está quieta y todas la
// reciben entera, una invitación que no llega dice a quién y no corta la transmisión, y en el inicio se ve quién comparte.
internal static class ShareJoinSmoke
{
    /// <summary>Lee la transmisión como lo haría cualquier versión de Lazo y anota lo que llega.</summary>
    private sealed class Recorder : IScreenSink
    {
        private readonly object _lock = new object();
        private int _width, _height;
        private long _covered;
        private bool _ended;
        private string _problem;

        public bool Ended { get { lock (_lock) return _ended; } }

        /// <summary>El fallo, o null si llegó la imagen entera y en orden.</summary>
        public string Failure
        {
            get
            {
                lock (_lock)
                {
                    if (_problem != null) return _problem;
                    if (_width == 0) return "no llegó el tamaño";
                    return _covered >= (long)_width * _height ? null : "solo llegaron " + _covered + " de " + (long)_width * _height + " píxeles";
                }
            }
        }

        public void Run(Stream network)
        {
            try
            {
                BinaryReader reader = new BinaryReader(network);
                while (true)
                {
                    byte type = reader.ReadByte();
                    if (type == (byte)'E') { lock (_lock) _ended = true; return; }
                    if (type == (byte)'K') continue;
                    if (type == (byte)'S')
                    {
                        int width = reader.ReadInt32(), height = reader.ReadInt32();
                        lock (_lock) { _width = width; _height = height; _covered = 0; }
                        continue;
                    }
                    if (type != (byte)'F') throw new InvalidDataException("paquete inesperado " + (char)type);
                    reader.ReadInt32();
                    reader.ReadInt32();
                    int count = reader.ReadInt32();
                    lock (_lock) if (_width == 0) _problem = "llegó un fotograma antes que el tamaño";
                    for (int i = 0; i < count; i++)
                    {
                        int x = reader.ReadUInt16(), y = reader.ReadUInt16(), w = reader.ReadUInt16(), h = reader.ReadUInt16();
                        reader.ReadBytes(reader.ReadInt32());
                        lock (_lock)
                        {
                            if (x + w > _width || y + h > _height) _problem = "bloque fuera de la imagen";
                            _covered += w * h;
                        }
                    }
                }
            }
            catch (Exception ex) { lock (_lock) if (_problem == null) _problem = ex.Message; }
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        string output = args.Length > 0 ? args[0] : "share-join";
        Directory.CreateDirectory(output);
        Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int code = 1;
        app.Startup += async (s, e) =>
        {
            try { code = await Run(output) ? 0 : 1; }
            catch (Exception ex) { Console.WriteLine("ERROR: " + ex); code = 1; }
            app.Shutdown();
        };
        app.Run();
        return code;
    }

    private static bool Check(bool condition, string what)
    {
        Console.WriteLine((condition ? "OK    " : "FALLO ") + what);
        return condition;
    }

    private static async Task<bool> Until(Func<bool> condition, int milliseconds)
    {
        for (int waited = 0; waited < milliseconds; waited += 50)
        {
            if (condition()) return true;
            await Task.Delay(50);
        }
        return condition();
    }

    private static async Task<bool> Run(string output)
    {
        Theme.Load();
        bool ok = Home(output);
        bool? open = await Task.Run(() => NetworkProfile.AnyPublic());
        ok &= Check(open.HasValue, "Windows informa el perfil de la red (" + (open == true ? "Pública" : "no Pública") + ")");
        IPAddress local = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address)
            .First(a => { byte[] b = a.GetAddressBytes(); return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] <= 31; });

        // Una ventana que no cambia: lo que antes dejaba sin imagen a quien entraba tarde.
        Window shared = new Window { Title = "Lazo prueba quieta", Width = 700, Height = 460, Content = new Grid { Background = Brushes.Beige, Children = { new TextBlock { Text = "Imagen quieta", FontSize = 40, Margin = new Thickness(30) } } } };
        shared.Show();
        await Task.Delay(500);
        ShareSource source = new ShareSource { IsWindow = true, Handle = new System.Windows.Interop.WindowInteropHelper(shared).Handle, Label = "Lazo prueba quieta" };

        int port = FreePort();
        using (NetworkEngine viewerSide = new NetworkEngine(Path.Combine(output, "inbox"), FreeUdp(), port, Path.Combine(output, "perfil-visor")))
        using (NetworkEngine sharer = new NetworkEngine(Path.Combine(output, "inbox2"), FreeUdp(), FreePort(), Path.Combine(output, "perfil-emisor")))
        {
            List<Recorder> recorders = new List<Recorder>();
            bool silent = false;
            viewerSide.ScreenOffered += invite =>
            {
                // Como Lazo 0.7.0 y 0.7.1: la conexión se cierra sin responder a la invitación.
                if (silent) throw new InvalidOperationException("versión sin pantalla compartida");
                Recorder recorder = new Recorder();
                recorders.Add(recorder);
                return Task.FromResult<IScreenSink>(recorder);
            };
            viewerSide.Start();

            ScreenShareSession session = new ScreenShareSession(sharer, source);
            bool ended = false;
            session.Ended += () => ended = true;
            string failure = null;
            Guid failed = Guid.Empty;
            session.InviteFailed += (id, reason) => { failed = id; failure = reason; };

            Peer closed = new Peer { Id = Guid.NewGuid(), Name = "Equipo apagado", Address = local, Port = FreePort() };
            session.Invite(closed);
            session.Start();
            ok &= Check(await Until(() => failure != null, 12000) && failed == closed.Id && failure.Contains("Equipo apagado"),
                "si no se puede conectar, el aviso dice con quién (" + failure + ")");

            Peer viewer = new Peer { Id = viewerSide.SelfId, Name = "Visor", Address = local, Port = port };
            silent = true;
            failure = null;
            session.Invite(viewer);
            ok &= Check(await Until(() => failure != null, 12000) && failure.Contains("no le llegó") && failure.Contains("Visor"),
                "una versión que no recibe pantallas se explica (" + failure + ")");
            silent = false;
            await Task.Delay(2500);
            ok &= Check(!ended, "aunque la invitación falle se sigue compartiendo para que alguien pueda unirse");

            for (int i = 0; i < 3; i++)
            {
                int index = i;
                session.Invite(viewer);
                bool whole = await Until(() => recorders.Count > index && recorders[index].Failure == null, 8000);
                ok &= Check(whole, "la persona " + (i + 1) + " entra con la imagen quieta y la recibe entera" +
                    (whole ? "" : " (" + (recorders.Count > index ? recorders[index].Failure : "no llegó la invitación") + ")"));
            }
            session.Stop();
            ok &= Check(await Until(() => ended && recorders.All(r => r.Ended), 5000), "al terminar se avisa a todos");
        }
        shared.Close();
        Console.WriteLine(ok ? "OK: entrar a mirar una pantalla compartida" : "FALLO: entrar a mirar una pantalla compartida");
        return ok;
    }

    /// <summary>El inicio muestra «Ver pantalla» solo en quien comparte. Guarda la imagen para revisarla.</summary>
    private static bool Home(string output)
    {
        MainWindow window = new MainWindow(true);
        BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        MethodInfo tile = typeof(MainWindow).GetMethod("DeviceTile", flags);
        StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Background = Theme.CardSurface };
        Button quiet = (Button)tile.Invoke(window, new object[] { new Peer { Id = Guid.NewGuid(), Name = "Ana", Photo = "" } });
        Button live = (Button)tile.Invoke(window, new object[] { new Peer { Id = Guid.NewGuid(), Name = "Luis", Photo = "", Sharing = "Pantalla 1" } });
        row.Children.Add(quiet);
        row.Children.Add(live);
        row.Measure(new Size(400, 200));
        row.Arrange(new Rect(0, 0, 400, 200));
        row.UpdateLayout();
        RenderTargetBitmap bitmap = new RenderTargetBitmap(800, 400, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(row);
        PngBitmapEncoder png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (FileStream file = File.Create(Path.Combine(output, "inicio-en-vivo.png"))) png.Save(file);
        return Check(HasText(live, "Ver pantalla") && !HasText(quiet, "Ver pantalla"), "en el inicio se ve quién comparte, con «Ver pantalla»");
    }

    private static bool HasText(DependencyObject root, string text)
    {
        TextBlock block = root as TextBlock;
        if (block != null && block.Text == text) return true;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (HasText(VisualTreeHelper.GetChild(root, i), text)) return true;
        return false;
    }

    private static int FreePort()
    {
        TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static int FreeUdp()
    {
        using (UdpClient probe = new UdpClient(0)) return ((IPEndPoint)probe.Client.LocalEndPoint).Port;
    }
}
