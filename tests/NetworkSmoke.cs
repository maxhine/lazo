using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Lazo;

/// <summary>
/// Prueba de red de extremo a extremo con el protocolo seguro LAZO3: descubrimiento, rechazo de conexiones
/// sin cifrar, nada se envía sin emparejar, emparejamiento con código, transferencia con SHA-256 y chat.
/// Dos motores en el mismo equipo, cada uno con su propia identidad.
/// </summary>
internal static class NetworkSmoke
{
    private static int Main(string[] args)
    {
        try { Run(args.Length > 0 ? args[0] : "network-smoke").GetAwaiter().GetResult(); return 0; }
        catch (Exception ex) { Console.WriteLine("FALLO: " + ex.Message); return 1; }
    }

    private static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        string input = Path.Combine(directory, "origen.bin");
        byte[] data = new byte[3 * 1024 * 1024 + 57];
        new Random(42).NextBytes(data);
        File.WriteAllBytes(input, data);
        IPAddress local = LocalAddress();
        int receiverPort = FreePort(), receiverUdp = FreeUdp();

        using (NetworkEngine receiver = new NetworkEngine(Path.Combine(directory, "recibidos"), receiverUdp, receiverPort, Path.Combine(directory, "perfil-receptor")))
        using (NetworkEngine sender = new NetworkEngine(Path.Combine(directory, "recibidos-emisor"), FreeUdp(), FreePort(), Path.Combine(directory, "perfil-emisor")))
        {
            Check(receiver.SelfFingerprint != sender.SelfFingerprint && receiver.SelfFingerprint.Length == 64, "cada equipo tiene su propia clave");
            TaskCompletionSource<string> finished = new TaskCompletionSource<string>();
            string receivedPath = null;
            Guid offerPeer = Guid.Empty;
            receiver.OfferReceived += offer => { offerPeer = offer.PeerId; return Task.FromResult(true); };
            receiver.ReceiveFinished += (id, message, path) => { receivedPath = path; finished.TrySetResult(message); };
            string chat = null;
            Guid chatFrom = Guid.Empty;
            receiver.ChatReceived += (id, name, text) => { chatFrom = id; chat = text; };
            byte signalKind = 0; string signalBody = null;
            receiver.ChatSignal += (id, name, kind, body) => { signalKind = kind; signalBody = body; };
            receiver.Start();

            // Descubrimiento: anuncio LAZO3 con huella.
            Guid remoteId = Guid.NewGuid();
            TaskCompletionSource<bool> appeared = new TaskCompletionSource<bool>();
            TaskCompletionSource<bool> photo = new TaskCompletionSource<bool>();
            receiver.PeersChanged += peers =>
            {
                Peer peer = peers.FirstOrDefault(item => item.Id == remoteId);
                if (peer == null) return;
                if (peer.Fingerprint == new string('a', 64) && !peer.Paired) appeared.TrySetResult(true);
                if (peer.Photo == "dGVzdA==") photo.TrySetResult(true);
            };
            using (UdpClient announcer = new UdpClient(new IPEndPoint(local, 0)))
            {
                Action<string> announce = message =>
                {
                    byte[] packet = Encoding.UTF8.GetBytes(message);
                    announcer.Send(packet, packet.Length, new IPEndPoint(local, receiverUdp));
                };
                announce("LAZO1|" + Guid.NewGuid() + "|Antiguo|" + receiverPort);
                announce("LAZO3|" + remoteId + "|Foto prueba|" + receiverPort + "|" + new string('a', 64));
                await Expect(appeared.Task, 3000, "descubrimiento LAZO3 con huella");
                announce("LAZO3A|" + remoteId + "|dGVzdA==");
                await Expect(photo.Task, 3000, "foto por UDP");
            }
            Check(!receiver.Snapshot().Any(p => p.Name == "Antiguo"), "los anuncios de 0.4.x se ignoran");

            // Una conexión sin cifrar (protocolo anterior) se cierra sin respuesta.
            using (TcpClient legacy = new TcpClient())
            {
                await legacy.ConnectAsync(local, receiverPort);
                legacy.ReceiveTimeout = 3000;
                NetworkStream stream = legacy.GetStream();
                byte[] hello = Encoding.ASCII.GetBytes("LAZOC");
                stream.Write(hello, 0, hello.Length);
                int answer;
                try { answer = stream.ReadByte(); } catch (IOException) { answer = -1; }
                Check(answer == -1, "una conexión sin cifrar se rechaza");
            }

            Peer target = new Peer { Id = receiver.SelfId, Name = "Receptor", Address = local, Port = receiverPort, Fingerprint = receiver.SelfFingerprint };

            // Alguien se adelanta con el identificador de un compañero que se anuncia con otra clave: se rechaza y no se recuerda.
            string victimProfile = Path.Combine(directory, "perfil-adelantado");
            Directory.CreateDirectory(victimProfile);
            File.WriteAllText(Path.Combine(victimProfile, "device.id"), remoteId.ToString("D"));
            using (NetworkEngine early = new NetworkEngine(Path.Combine(directory, "recibidos-adelantado"), FreeUdp(), FreePort(), victimProfile))
            {
                bool refused = false;
                try { await early.SendChatAsync(target, "me hago pasar por otro"); }
                catch (Exception) { refused = true; }
                Check(refused && chat == null && receiver.Pairings.Get(remoteId.ToString("D")) == null,
                    "quien usa el identificador de un compañero anunciado con otra clave es rechazado");
            }

            // El emisor se anuncia, como hace cada 2,5 s: así el receptor puede confirmar su clave al primer contacto.
            using (UdpClient announcer = new UdpClient(new IPEndPoint(local, 0)))
            {
                TaskCompletionSource<bool> seen = new TaskCompletionSource<bool>();
                receiver.PeersChanged += peers => { if (peers.Any(p => p.Id == sender.SelfId)) seen.TrySetResult(true); };
                byte[] packet = Encoding.UTF8.GetBytes("LAZO3|" + sender.SelfId + "|Emisor|" + receiverPort + "|" + sender.SelfFingerprint);
                announcer.Send(packet, packet.Length, new IPEndPoint(local, receiverUdp));
                await Expect(seen.Task, 3000, "el receptor ve el anuncio del emisor");
            }

            // Primer contacto: se recuerdan las claves sin pedir ningún código.
            int prompts = 0;
            bool acceptCode = false;
            string codeSeenBySender = null, codeSeenByReceiver = null;
            sender.PairingPrompt += request => { prompts++; codeSeenBySender = request.Code; return Task.FromResult(acceptCode); };
            receiver.PairingPrompt += request => { codeSeenByReceiver = request.Code; return Task.FromResult(true); };
            await sender.SendAsync(target, input, null);
            await Expect(finished.Task, 15000, "transferencia al primer contacto");
            if (finished.Task.Result.StartsWith("Error:")) throw new Exception(finished.Task.Result);
            Check(prompts == 0, "no se pide ningún código para enviar");
            Check(receiver.Pairings.Get(sender.SelfId.ToString("D")) != null && sender.Pairings.Get(receiver.SelfId.ToString("D")) != null, "los dos recuerdan la clave del otro");
            Check(offerPeer == sender.SelfId, "la oferta llega con la identidad comprobada de quien envía");
            string received = Path.Combine(directory, "recibidos", "origen.bin");
            Check(receivedPath == received && File.ReadAllBytes(received).SequenceEqual(data), "archivo cifrado recibido íntegro (" + data.Length + " bytes)");

            await sender.SendChatAsync(target, "hola por canal cifrado");
            await Task.Delay(300);
            Check(chat == "hola por canal cifrado" && chatFrom == sender.SelfId, "chat con la identidad real");
            string packed = "grupo" + (char)10 + "id" + (char)10 + "texto";
            await sender.SendReliableSignalAsync(target, NetworkEngine.ChatKindGroupMessage, packed);
            await Task.Delay(300);
            Check(signalKind == NetworkEngine.ChatKindGroupMessage && signalBody == packed, "mensaje de grupo por el canal cifrado, con entrega confirmada");
            bool undeliverable = false;
            try { await sender.SendReliableSignalAsync(new Peer { Id = Guid.NewGuid(), Name = "nadie" }, NetworkEngine.ChatKindDelete, "x"); }
            catch { undeliverable = true; }
            Check(undeliverable, "enviar a quien no está conectado avisa del fallo (para dejarlo en cola)");

            // Quién está compartiendo (anuncio LAZO3P) y pedir unirse por el canal cifrado.
            using (UdpClient announcer = new UdpClient(new IPEndPoint(local, 0)))
            {
                Action<string> announce = label =>
                {
                    byte[] packet = Encoding.UTF8.GetBytes("LAZO3P|" + sender.SelfId + "|" + label);
                    announcer.Send(packet, packet.Length, new IPEndPoint(local, receiverUdp));
                };
                TaskCompletionSource<bool> live = new TaskCompletionSource<bool>(), over = new TaskCompletionSource<bool>();
                receiver.PeersChanged += peers =>
                {
                    Peer peer = peers.FirstOrDefault(p => p.Id == sender.SelfId);
                    if (peer == null) return;
                    if (peer.Sharing == "Pantalla 1") live.TrySetResult(true);
                    else if (peer.Sharing == null && live.Task.IsCompleted) over.TrySetResult(true);
                };
                announce("Pantalla 1");
                await Expect(live.Task, 3000, "se ve quién está compartiendo y qué");
                announce("");
                await Expect(over.Task, 3000, "al dejar de compartir sale de la lista");
            }
            // El anuncio lo hace de verdad el motor: otro oyente en su puerto UDP recibe que empieza y que termina.
            using (UdpClient listener = new UdpClient(AddressFamily.InterNetwork))
            {
                listener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                listener.Client.Bind(new IPEndPoint(local, receiverUdp));
                receiver.SetSharing("Pantalla 1");
                Check(await Heard(listener, "LAZO3P|" + receiver.SelfId.ToString("D") + "|Pantalla 1", 6000), "al compartir, el motor lo anuncia a los demás");
                receiver.SetSharing(null);
                Check(await Heard(listener, "LAZO3P|" + receiver.SelfId.ToString("D") + "|", 6000), "al terminar, el motor anuncia que ya no comparte");
            }
            Guid joinFrom = Guid.Empty;
            string joinName = null;
            bool sharingNow = true;
            receiver.JoinRequested += (id, name) => { joinFrom = id; joinName = name; return sharingNow; };
            Check(await sender.RequestJoinAsync(target) && joinFrom == sender.SelfId && !string.IsNullOrEmpty(joinName),
                "pedir unirse llega con la identidad comprobada");
            sharingNow = false;
            Check(!await sender.RequestJoinAsync(target), "si ya no comparte, la solicitud no se atiende");
            Guid askFrom = Guid.Empty;
            receiver.ShareRequested += (id, name) => { askFrom = id; return true; };
            Check(await sender.RequestShareAsync(target) && askFrom == sender.SelfId, "pedir que comparta llega con la identidad comprobada");

            // Carpeta de recepción elegida en Ajustes: se recuerda y lo siguiente llega allí.
            string chosen = Path.Combine(directory, "elegida");
            receiver.SetReceiveDirectory(chosen);
            Check(receiver.ReceiveDirectory == Path.GetFullPath(chosen) && File.ReadAllText(Path.Combine(directory, "perfil-receptor", "receive-folder.txt")).Trim() == Path.GetFullPath(chosen),
                "la carpeta de recepción elegida se guarda");
            finished = new TaskCompletionSource<string>();
            await sender.SendAsync(target, input, null);
            await Expect(finished.Task, 15000, "envío a la carpeta elegida");
            Check(receivedPath != null && Path.GetDirectoryName(receivedPath) == Path.GetFullPath(chosen) && File.ReadAllBytes(receivedPath).SequenceEqual(data), "lo recibido queda en la carpeta elegida");

            // Verificación opcional: si alguien cancela no queda verificado; si los dos confirman, sí.
            Check(!await sender.VerifyAsync(target) && !sender.Pairings.Get(receiver.SelfId.ToString("D")).Verified, "verificación cancelada no marca nada");
            acceptCode = true;
            Check(await sender.VerifyAsync(target), "verificación confirmada por los dos");
            Check(codeSeenBySender != null && codeSeenBySender == codeSeenByReceiver && codeSeenBySender.Length == 6, "los dos equipos muestran el mismo código (" + codeSeenBySender + ")");
            await Task.Delay(200);
            Check(sender.Pairings.Get(receiver.SelfId.ToString("D")).Verified && receiver.Pairings.Get(sender.SelfId.ToString("D")).Verified, "los dos lo marcan como verificado");

            // Otro equipo que dice ser el emisor (mismo id, otra clave) es rechazado.
            string clone = Path.Combine(directory, "perfil-clon");
            Directory.CreateDirectory(clone);
            File.Copy(Path.Combine(directory, "perfil-emisor", "device.id"), Path.Combine(clone, "device.id"));
            using (NetworkEngine impostor = new NetworkEngine(Path.Combine(directory, "recibidos-clon"), FreeUdp(), FreePort(), clone))
            {
                impostor.PairingPrompt += request => Task.FromResult(true);
                bool blocked = false;
                try { await impostor.SendChatAsync(target, "suplantación"); }
                catch (Exception) { blocked = true; }
                Check(blocked && chat == "hola por canal cifrado", "un equipo que suplanta el identificador es rechazado");
            }
        }
        Console.WriteLine("OK: protocolo seguro de extremo a extremo");
    }

    private static void Check(bool condition, string what)
    {
        Console.WriteLine((condition ? "OK    " : "FALLO ") + what);
        if (!condition) throw new Exception(what);
    }

    private static async Task Expect(Task task, int milliseconds, string what)
    {
        if (await Task.WhenAny(task, Task.Delay(milliseconds)) != task) throw new Exception("Tiempo agotado: " + what);
        Console.WriteLine("OK    " + what);
    }

    private static async Task<bool> Heard(UdpClient listener, string text, int milliseconds)
    {
        DateTime limit = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < limit)
        {
            if (listener.Available == 0) { await Task.Delay(30); continue; }
            IPEndPoint from = null;
            if (Encoding.UTF8.GetString(listener.Receive(ref from)) == text) return true;
        }
        return false;
    }

    internal static IPAddress LocalAddress()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => a.Address)
            .First(a => { byte[] b = a.GetAddressBytes(); return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] <= 31; });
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
