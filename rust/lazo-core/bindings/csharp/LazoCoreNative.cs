using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Lazo.Core
{
    /// <summary>
    /// Enlace P/Invoke con lazo_core.dll (rust/lazo-core). C# 5 y .NET Framework 4.8, sin /unsafe.
    /// La DLL va junto a Lazo.exe; en Windows x64 se compila con
    /// <c>cargo build --release --target x86_64-pc-windows-msvc</c> (y aarch64-pc-windows-msvc para ARM).
    /// </summary>
    internal static class LazoNative
    {
        private const string Dll = "lazo_core";
        public const int AbiVersion = 1;
        public const int KeyLength = 32;
        public const int DeviceIdLength = 36;
        public const int HandshakeMax = 256;
        public const int MaxFrame = 65535;
        public const int MaxPlain = 65519;
        public const int RecordOverhead = 18;

        public const int Ok = 0;
        public const int ErrBuffer = -3;

        [StructLayout(LayoutKind.Sequential)]
        public struct PeerInfo
        {
            public uint Sas;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] StaticKey;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] HandshakeHash;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 36)] public byte[] DeviceId;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)] public byte[] FingerprintHex;
        }

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern uint lazo_abi_version();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr lazo_error_message(int code);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lazo_identity_generate(byte[] secretOut, byte[] publicOut);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lazo_identity_public(byte[] secret, byte[] publicOut);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lazo_fingerprint(byte[] publicKey, byte[] hexOut);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr lazo_handshake_new(int initiator, byte[] secret, byte[] deviceId, out int error);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lazo_handshake_next(IntPtr hs);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lazo_handshake_write(IntPtr hs, byte[] output, UIntPtr cap, out UIntPtr written);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lazo_handshake_read(IntPtr hs, byte[] body, UIntPtr length);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lazo_handshake_finish(IntPtr hs, out PeerInfo peer, out IntPtr sender, out IntPtr receiver);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void lazo_handshake_free(IntPtr hs);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lazo_seal(IntPtr sender, byte[] plain, UIntPtr length, byte[] output, UIntPtr cap, out UIntPtr written);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int lazo_open(IntPtr receiver, byte[] body, UIntPtr length, byte[] output, UIntPtr cap, out UIntPtr written);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void lazo_sender_free(IntPtr sender);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void lazo_receiver_free(IntPtr receiver);

        public static string Message(int code)
        {
            IntPtr text = lazo_error_message(code);
            int length = 0;
            while (Marshal.ReadByte(text, length) != 0) length++;
            byte[] bytes = new byte[length];
            Marshal.Copy(text, bytes, 0, length);
            return Encoding.UTF8.GetString(bytes);
        }

        /// <summary>Convierte un código de error en excepción. Los fallos de protocolo son InvalidDataException, como en LAZO3.</summary>
        public static void Check(int code)
        {
            if (code == Ok) return;
            if (code == -2 || code == -3) throw new ArgumentException(Message(code));
            throw new InvalidDataException(Message(code));
        }
    }

    /// <summary>Identidad LAZO4: par X25519. El anfitrión guarda la privada con DPAPI como hoy identity.key.</summary>
    internal sealed class Lazo4Identity
    {
        public readonly string Id;
        public readonly byte[] PublicKey;
        public readonly string Fingerprint;
        internal readonly byte[] Secret;

        public Lazo4Identity(string id, byte[] secret)
        {
            if (secret == null || secret.Length != LazoNative.KeyLength) throw new ArgumentException("Clave privada no válida.");
            Id = id;
            Secret = (byte[])secret.Clone();
            PublicKey = new byte[LazoNative.KeyLength];
            LazoNative.Check(LazoNative.lazo_identity_public(Secret, PublicKey));
            byte[] hex = new byte[64];
            LazoNative.Check(LazoNative.lazo_fingerprint(PublicKey, hex));
            Fingerprint = Encoding.ASCII.GetString(hex);
        }

        public static byte[] NewSecret()
        {
            byte[] secret = new byte[LazoNative.KeyLength], pub = new byte[LazoNative.KeyLength];
            LazoNative.Check(LazoNative.lazo_identity_generate(secret, pub));
            return secret;
        }
    }

    /// <summary>Saludo LAZO4 terminado: quién es el otro equipo y el canal cifrado. Misma forma que SecureSession.</summary>
    internal sealed class Lazo4Session
    {
        public Lazo4Stream Stream;
        public string PeerId;
        public byte[] PeerKey;
        public string PeerFingerprint;
        public byte[] Transcript;
        public string Sas;

        /// <summary>Lado que conecta. Envía la cabecera "LAZO4".</summary>
        public static Lazo4Session Connect(Stream network, Lazo4Identity me)
        {
            return Run(network, me, true);
        }

        /// <summary>Lado que escucha, después de leer la cabecera "LAZO4" (igual que hoy con "LAZO3").</summary>
        public static Lazo4Session Accept(Stream network, Lazo4Identity me)
        {
            return Run(network, me, false);
        }

        private static Lazo4Session Run(Stream network, Lazo4Identity me, bool initiator)
        {
            int error;
            byte[] id = Encoding.ASCII.GetBytes(me.Id);
            if (id.Length != LazoNative.DeviceIdLength) throw new ArgumentException("Identificador no válido.");
            IntPtr hs = LazoNative.lazo_handshake_new(initiator ? 1 : 0, me.Secret, id, out error);
            if (hs == IntPtr.Zero) LazoNative.Check(error);
            bool finished = false;
            try
            {
                byte[] buffer = new byte[LazoNative.HandshakeMax];
                while (true)
                {
                    int next = LazoNative.lazo_handshake_next(hs);
                    if (next == 0)
                    {
                        UIntPtr written;
                        LazoNative.Check(LazoNative.lazo_handshake_write(hs, buffer, (UIntPtr)buffer.Length, out written));
                        network.Write(buffer, 0, (int)written.ToUInt32());
                        network.Flush();
                    }
                    else if (next == 1)
                    {
                        int length = Lazo4Stream.ReadLength(network, false);
                        if (length > LazoNative.HandshakeMax) throw new InvalidDataException("Mensaje de saludo demasiado largo.");
                        byte[] body = Lazo4Stream.ReadExactly(network, length);
                        LazoNative.Check(LazoNative.lazo_handshake_read(hs, body, (UIntPtr)length));
                    }
                    else if (next == 2)
                    {
                        LazoNative.PeerInfo peer;
                        IntPtr sender, receiver;
                        finished = true; // finish libera hs pase lo que pase
                        LazoNative.Check(LazoNative.lazo_handshake_finish(hs, out peer, out sender, out receiver));
                        return new Lazo4Session
                        {
                            Stream = new Lazo4Stream(network, sender, receiver),
                            PeerId = Encoding.ASCII.GetString(peer.DeviceId),
                            PeerKey = peer.StaticKey,
                            PeerFingerprint = Encoding.ASCII.GetString(peer.FingerprintHex),
                            Transcript = peer.HandshakeHash,
                            Sas = peer.Sas.ToString("000000")
                        };
                    }
                    else LazoNative.Check(next);
                }
            }
            finally
            {
                if (!finished) LazoNative.lazo_handshake_free(hs);
            }
        }
    }

    /// <summary>
    /// Registros LAZO4. Sustituye a SecureStream con la misma semántica: lectura y escritura
    /// independientes (un hilo puede leer mientras otro escribe) y lo escrito se acumula hasta
    /// <see cref="Flush"/> o hasta llenar un registro (65 519 bytes).
    /// </summary>
    internal sealed class Lazo4Stream : Stream
    {
        public const int MaxPlain = LazoNative.MaxPlain;
        private readonly Stream _inner;
        private IntPtr _sender, _receiver;
        private readonly object _readLock = new object(), _writeLock = new object();
        private readonly byte[] _pending = new byte[MaxPlain];
        private int _pendingLength;
        private readonly byte[] _wire = new byte[MaxPlain + LazoNative.RecordOverhead];
        private readonly byte[] _body = new byte[LazoNative.MaxFrame];
        private readonly byte[] _plain = new byte[MaxPlain];
        private int _plainOffset, _plainLength;
        private bool _ended;

        internal Lazo4Stream(Stream inner, IntPtr sender, IntPtr receiver)
        {
            _inner = inner;
            _sender = sender;
            _receiver = receiver;
        }

        public Stream Inner { get { return _inner; } }
        public override bool CanRead { get { return true; } }
        public override bool CanWrite { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override int ReadTimeout { get { return _inner.ReadTimeout; } set { _inner.ReadTimeout = value; } }
        public override int WriteTimeout { get { return _inner.WriteTimeout; } set { _inner.WriteTimeout = value; } }
        public override bool CanTimeout { get { return _inner.CanTimeout; } }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (count == 0) return 0;
            lock (_readLock)
            {
                while (_plainOffset >= _plainLength)
                {
                    if (_ended || !ReadRecord()) { _ended = true; return 0; }
                }
                int take = Math.Min(count, _plainLength - _plainOffset);
                Buffer.BlockCopy(_plain, _plainOffset, buffer, offset, take);
                _plainOffset += take;
                return take;
            }
        }

        private bool ReadRecord()
        {
            if (_receiver == IntPtr.Zero) throw new ObjectDisposedException("Lazo4Stream");
            int length = ReadLength(_inner, true);
            if (length < 0) return false;
            int done = 0;
            while (done < length)
            {
                int read = _inner.Read(_body, done, length - done);
                if (read <= 0) throw new EndOfStreamException();
                done += read;
            }
            UIntPtr written;
            LazoNative.Check(LazoNative.lazo_open(_receiver, _body, (UIntPtr)length, _plain, (UIntPtr)_plain.Length, out written));
            _plainOffset = 0;
            _plainLength = (int)written.ToUInt32();
            return true;
        }

        /// <summary>u16 big endian. Con <paramref name="cleanEnd"/>, un cierre antes del primer byte devuelve −1.</summary>
        internal static int ReadLength(Stream stream, bool cleanEnd)
        {
            int high = stream.ReadByte();
            if (high < 0)
            {
                if (cleanEnd) return -1;
                throw new EndOfStreamException();
            }
            int low = stream.ReadByte();
            if (low < 0) throw new EndOfStreamException();
            return (high << 8) | low;
        }

        internal static byte[] ReadExactly(Stream stream, int count)
        {
            byte[] buffer = new byte[count];
            int done = 0;
            while (done < count)
            {
                int read = stream.Read(buffer, done, count - done);
                if (read <= 0) throw new EndOfStreamException();
                done += read;
            }
            return buffer;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            lock (_writeLock)
            {
                while (count > 0)
                {
                    int take = Math.Min(count, MaxPlain - _pendingLength);
                    Buffer.BlockCopy(buffer, offset, _pending, _pendingLength, take);
                    _pendingLength += take;
                    offset += take;
                    count -= take;
                    if (_pendingLength == MaxPlain) EmitPending();
                }
            }
        }

        public override void Flush()
        {
            lock (_writeLock)
            {
                EmitPending();
                _inner.Flush();
            }
        }

        private void EmitPending()
        {
            if (_pendingLength == 0) return;
            if (_sender == IntPtr.Zero) throw new ObjectDisposedException("Lazo4Stream");
            UIntPtr written;
            LazoNative.Check(LazoNative.lazo_seal(_sender, _pending, (UIntPtr)_pendingLength, _wire, (UIntPtr)_wire.Length, out written));
            _pendingLength = 0;
            _inner.Write(_wire, 0, (int)written.ToUInt32());
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _inner.Dispose(); } catch { }
            }
            // Se toman los dos cerrojos para no liberar mientras otro hilo cifra o descifra.
            lock (_writeLock)
            {
                if (_sender != IntPtr.Zero) { LazoNative.lazo_sender_free(_sender); _sender = IntPtr.Zero; }
            }
            lock (_readLock)
            {
                if (_receiver != IntPtr.Zero) { LazoNative.lazo_receiver_free(_receiver); _receiver = IntPtr.Zero; }
            }
            base.Dispose(disposing);
        }

        ~Lazo4Stream()
        {
            Dispose(false);
        }
    }
}
