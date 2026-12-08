using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Lazo.Core;

/// <summary>
/// C# (P/Invoke a lazo_core) contra el par en Rust (examples/peer.rs), por TCP real.
/// Mismas reglas que peer.rs: lo enviado se confirma con su SHA-256 y la respuesta son 3 MB deterministas.
/// </summary>
internal static class Lazo4Interop
{
    private const string MyId = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee";
    private const int Reply = 3000017;

    private static byte[] Pattern(int length)
    {
        byte[] data = new byte[length];
        for (int i = 0; i < length; i++)
        {
            uint x = unchecked((uint)i * 2654435761u);
            data[i] = (byte)((x >> 13) | (x << 19));
        }
        return data;
    }

    private static int Main(string[] args)
    {
        if (LazoNative.lazo_abi_version() != LazoNative.AbiVersion) { Console.WriteLine("FALLO versión de ABI"); return 1; }
        Lazo4Identity me = new Lazo4Identity(MyId, Lazo4Identity.NewSecret());
        if (args[0] == "send") return Send(me, int.Parse(args[1]), int.Parse(args[2]), args[3]);
        return Serve(me, int.Parse(args[1]));
    }

    private static int Send(Lazo4Identity me, int port, int bytes, string expectedFingerprint)
    {
        using (TcpClient client = new TcpClient())
        {
            client.Connect(IPAddress.Loopback, port);
            client.ReceiveTimeout = 20000;
            Lazo4Session session = Lazo4Session.Connect(client.GetStream(), me);
            if (session.PeerFingerprint != expectedFingerprint) { Console.WriteLine("FALLO huella distinta de la anunciada"); return 1; }
            Console.WriteLine("PAR " + session.PeerId + " SAS " + session.Sas);
            byte[] data = Pattern(bytes);
            // Escritura en trozos irregulares desde otro hilo mientras este lee: prueba la independencia de los dos sentidos.
            Task writer = Task.Run(() =>
            {
                int offset = 0, k = 1;
                while (offset < data.Length)
                {
                    int take = Math.Min(k * 7919 % 150000 + 1, data.Length - offset);
                    session.Stream.Write(data, offset, take);
                    if (k % 5 == 0) session.Stream.Flush();
                    offset += take;
                    k++;
                }
                session.Stream.Flush();
                client.Client.Shutdown(SocketShutdown.Send);
            });
            MemoryStream got = new MemoryStream();
            session.Stream.CopyTo(got);
            writer.Wait();
            byte[] reply = got.ToArray();
            byte[] hash;
            using (SHA256 sha = SHA256.Create()) hash = sha.ComputeHash(data);
            bool ok = reply.Length == 32 + Reply && reply.Take(32).SequenceEqual(hash) && reply.Skip(32).SequenceEqual(Pattern(Reply));
            Console.WriteLine(ok ? "OK    C# → Rust: " + bytes + " bytes confirmados; Rust → C#: " + Reply + " bytes idénticos" : "FALLO respuesta distinta");
            session.Stream.Dispose();
            return ok ? 0 : 1;
        }
    }

    private static int Serve(Lazo4Identity me, int port)
    {
        TcpListener listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        Console.WriteLine("LISTO " + MyId + " " + me.Fingerprint);
        using (TcpClient client = listener.AcceptTcpClient())
        {
            client.ReceiveTimeout = 20000;
            NetworkStream network = client.GetStream();
            byte[] magic = Lazo4Stream.ReadExactly(network, 5);
            if (System.Text.Encoding.ASCII.GetString(magic) != "LAZO4") { Console.WriteLine("FALLO cabecera"); return 1; }
            Lazo4Session session = Lazo4Session.Accept(network, me);
            Console.WriteLine("PAR " + session.PeerId + " SAS " + session.Sas);
            MemoryStream got = new MemoryStream();
            session.Stream.CopyTo(got);
            byte[] hash;
            using (SHA256 sha = SHA256.Create()) hash = sha.ComputeHash(got.ToArray());
            session.Stream.Write(hash, 0, hash.Length);
            byte[] reply = Pattern(Reply);
            session.Stream.Write(reply, 0, reply.Length);
            session.Stream.Flush();
            client.Client.Shutdown(SocketShutdown.Send);
            Console.WriteLine("OK    C# recibió " + got.Length + " bytes");
            session.Stream.Dispose();
        }
        listener.Stop();
        return 0;
    }
}
