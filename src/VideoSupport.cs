using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Lazo
{
    /// <summary>
    /// Qué partes de la ruta de vídeo se pueden usar en este equipo. Se comprueba una vez por ejecución en un proceso
    /// aparte (<c>Lazo.exe --video-probe</c>): si un controlador de vídeo se cae, se cae ese proceso y Lazo sigue con
    /// GDI y JPEG como antes. La variable de entorno <c>LAZO_VIDEO</c> permite forzar la ruta:
    /// <c>off</c> (GDI + JPEG, como 0.7), <c>gdi</c> (H.264 sin Desktop Duplication) o <c>software</c> (sin codificador de la GPU).
    /// </summary>
    internal static class VideoSupport
    {
        public const int CanDuplicate = 1, CanEncode = 2, CanDecode = 4;
        private static readonly string Mode = (Environment.GetEnvironmentVariable("LAZO_VIDEO") ?? "").Trim().ToLowerInvariant();
        private static readonly object Gate = new object();
        private static Task<int> _probe;
        private static volatile int _result = -1;

        public static bool Disabled { get { return Mode == "off" || Mode == "jpeg"; } }
        public static bool SoftwareOnly { get { return Mode == "software"; } }
        /// <summary>-1 mientras se comprueba; luego la suma de <see cref="CanDuplicate"/>, <see cref="CanEncode"/> y <see cref="CanDecode"/>.</summary>
        public static int Result { get { return _result; } }
        public static string Description { get; private set; }

        public static bool DuplicationAllowed { get { return !Disabled && Mode != "gdi" && _result > 0 && (_result & CanDuplicate) != 0; } }
        public static bool EncodeReady { get { return !Disabled && _result > 0 && (_result & CanEncode) != 0; } }
        public static bool DecodeReady { get { return !Disabled && _result > 0 && (_result & CanDecode) != 0; } }

        /// <summary>Empieza la comprobación (si no se hizo) y devuelve su resultado cuando termine.</summary>
        public static Task<int> Probe()
        {
            lock (Gate)
            {
                if (_probe == null)
                {
                    _probe = Task.Run(() =>
                    {
                        int value = 0;
                        try { value = Disabled ? 0 : InProcess ? ProbeHere(null) : ProbeChild(); }
                        catch (Exception ex) { DiagLog.Write("vídeo: no se pudo comprobar: " + ex.Message); }
                        _result = value;
                        DiagLog.Write("vídeo: captura DXGI " + Yes(value & CanDuplicate) + ", codificar H.264 " + Yes(value & CanEncode) + ", decodificar " + Yes(value & CanDecode) +
                                      (Description != null ? " · " + Description : "") + (Mode.Length > 0 ? " · LAZO_VIDEO=" + Mode : ""));
                        return value;
                    });
                }
                return _probe;
            }
        }

        private static string Yes(int flag) { return flag != 0 ? "sí" : "no"; }

        /// <summary>Las pruebas compilan el código sin <c>Program</c>: allí no hay <c>--video-probe</c> y se comprueba en el mismo proceso.</summary>
        private static bool InProcess
        {
            get
            {
                Assembly entry = Assembly.GetEntryAssembly();
                return entry == null || entry.GetType("Lazo.Program", false) == null;
            }
        }

        private static int ProbeChild()
        {
            ProcessStartInfo start = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--video-probe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (Process child = Process.Start(start))
            {
                Task<string> output = child.StandardOutput.ReadToEndAsync();
                if (!child.WaitForExit(20000))
                {
                    try { child.Kill(); } catch { }
                    DiagLog.Write("vídeo: la comprobación no terminó en 20 s");
                    return 0;
                }
                string text = output.Wait(2000) ? output.Result.Trim() : "";
                if (text.Length > 0) Description = text.Replace("\r", "").Replace("\n", " · ");
                int code = child.ExitCode;
                if (code < 100 || code > 107)
                {
                    DiagLog.Write("vídeo: la comprobación terminó con el código 0x" + code.ToString("X") + "; se sigue con GDI y JPEG");
                    return 0;
                }
                return code - 100;
            }
        }

        /// <summary>Punto de entrada de <c>Lazo.exe --video-probe</c>: devuelve 100 + lo que funciona.</summary>
        public static int RunProbeProcess()
        {
            // Sin el cuadro «dejó de funcionar» si un controlador se cae aquí.
            Mf.SetErrorMode(0x0001 | 0x0002 | 0x8000);
            StringBuilder notes = new StringBuilder();
            int value = 0;
            // Media Foundation y DXGI se usan en hilos MTA, como en la transmisión; Main es STA.
            Thread worker = new Thread(() => value = ProbeHere(notes));
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
            worker.Join();
            try { Console.Out.Write(notes.ToString()); Console.Out.Flush(); } catch { }
            return 100 + value;
        }

        /// <summary>Prueba Desktop Duplication en el monitor principal y un viaje de ida y vuelta H.264 de 320 × 180.</summary>
        private static int ProbeHere(StringBuilder notes)
        {
            if (notes == null) notes = new StringBuilder();
            IntPtr dpi = Native.EnterPerMonitorDpi();
            int value = 0;
            try
            {
                try
                {
                    ShareSource screen = ScreenSources.Primary();
                    if (screen != null)
                    {
                        using (DesktopDuplicator duplicator = DesktopDuplicator.Create(screen.Handle))
                        {
                            IntPtr buffer = Marshal.AllocHGlobal(duplicator.Width * duplicator.Height * 4);
                            try { if (duplicator.Acquire(500, false, buffer, duplicator.Width * 4) != DesktopDuplicator.Lost) value |= CanDuplicate; }
                            finally { Marshal.FreeHGlobal(buffer); }
                        }
                    }
                }
                catch (Exception ex) { notes.AppendLine("Desktop Duplication: " + ex.Message); }

                const int width = 320, height = 180;
                List<VideoUnit> units = new List<VideoUnit>();
                byte[] last = null;
                try
                {
                    using (H264Encoder encoder = H264Encoder.Create(width, height, 60))
                    {
                        notes.AppendLine(encoder.Name + (encoder.Hardware ? " (GPU)" : " (software)"));
                        for (int i = 0; i < 8; i++)
                        {
                            last = Synthetic(width, height, i);
                            GCHandle pin = GCHandle.Alloc(last, GCHandleType.Pinned);
                            try { units.AddRange(encoder.Encode(pin.AddrOfPinnedObject(), width * 4, i == 0, i * 166666L)); }
                            finally { pin.Free(); }
                        }
                    }
                    if (units.Count > 0 && units[0].Key) value |= CanEncode;
                    else notes.AppendLine("El codificador no entregó un fotograma clave al empezar");
                }
                catch (Exception ex) { notes.AppendLine("Codificador: " + ex.Message); }

                if ((value & CanEncode) != 0)
                {
                    try
                    {
                        byte[] frame = new byte[width * height * 4];
                        int decoded = 0;
                        using (H264Decoder decoder = new H264Decoder())
                            foreach (VideoUnit unit in units) if (decoder.Decode(unit.Data, frame, width, height)) decoded++;
                        // El fondo es liso: el color de una esquina tiene que llegar casi igual.
                        bool close = decoded > 0 && Math.Abs(frame[0] - last[0]) < 24 && Math.Abs(frame[1] - last[1]) < 24 && Math.Abs(frame[2] - last[2]) < 24;
                        if (close) value |= CanDecode;
                        else notes.AppendLine("Decodificador: " + decoded + " fotogramas, color " + frame[2] + "," + frame[1] + "," + frame[0]);
                    }
                    catch (Exception ex) { notes.AppendLine("Decodificador: " + ex.Message); }
                }
            }
            finally { Native.LeaveDpi(dpi); }
            return value;
        }

        /// <summary>Fondo liso con un recuadro blanco que se mueve.</summary>
        private static byte[] Synthetic(int width, int height, int phase)
        {
            byte[] pixels = new byte[width * height * 4];
            for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = 40; pixels[i + 1] = 120; pixels[i + 2] = 200; pixels[i + 3] = 255; }
            int left = 60 + phase * 12, top = 50;
            for (int y = top; y < top + 60; y++)
                for (int x = left; x < left + 80 && x < width; x++)
                {
                    int i = (y * width + x) * 4;
                    pixels[i] = pixels[i + 1] = pixels[i + 2] = 255;
                }
            return pixels;
        }

        // ── Banco de latencia: Lazo.exe --video-bench ──

        /// <summary>
        /// Mide en este equipo cada etapa de las dos rutas con el monitor principal: captura (GDI frente a Desktop Duplication),
        /// codificación (JPEG por bloques frente a H.264) y decodificación. Escribe el informe en %TEMP%\lazo-video-bench.txt.
        /// </summary>
        public static int RunBench(int frames)
        {
            StringBuilder report = new StringBuilder();
            string path = Path.Combine(Path.GetTempPath(), "lazo-video-bench.txt");
            Thread worker = new Thread(() =>
            {
                try { Bench(report, frames); }
                catch (Exception ex) { report.AppendLine("ERROR: " + ex); }
            });
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
            worker.Join();
            File.WriteAllText(path, report.ToString(), Encoding.UTF8);
            try { Console.Out.Write(report.ToString()); Console.Out.Flush(); } catch { }
            return 0;
        }

        private static void Bench(StringBuilder report, int frames)
        {
            Native.EnterPerMonitorDpi();
            ShareSource screen = ScreenSources.Primary();
            report.AppendLine("Lazo " + typeof(VideoSupport).Assembly.GetName().Version + " · banco de vídeo · " + Environment.OSVersion + " · " + Environment.ProcessorCount + " núcleos");
            report.AppendLine("Monitor principal: " + screen.Width + " × " + screen.Height);
            ProbeHere(report);

            // 1. Captura.
            List<double> gdi = new List<double>();
            int width, height;
            IntPtr frame;
            int stride;
            using (FrameCapturer capturer = new FrameCapturer(screen, null))
            {
                for (int i = 0; i < Math.Min(frames, 60); i++)
                {
                    Stopwatch t = Stopwatch.StartNew();
                    capturer.Capture(0, false);
                    gdi.Add(t.Elapsed.TotalMilliseconds);
                }
                width = capturer.Width;
                height = capturer.Height;
                stride = width * 4;
                frame = Marshal.AllocHGlobal(stride * height);
                for (int y = 0; y < height; y++) Native.CopyMemory(frame + y * stride, capturer.Bits + y * capturer.Stride, (UIntPtr)stride);
            }
            report.AppendLine();
            report.AppendLine("Resolución transmitida: " + width + " × " + height);
            report.AppendLine(Line("Captura GDI (BitBlt)", gdi));
            if (screen.Width == width && screen.Height == height)
            {
                try
                {
                    List<double> copy = new List<double>();
                    using (DesktopDuplicator duplicator = DesktopDuplicator.Create(screen.Handle))
                    {
                        IntPtr target = Marshal.AllocHGlobal(duplicator.Width * duplicator.Height * 4);
                        try
                        {
                            duplicator.Acquire(500, false, target, duplicator.Width * 4);
                            for (int i = 0; i < Math.Min(frames, 60); i++)
                            {
                                Stopwatch t = Stopwatch.StartNew();
                                duplicator.Acquire(0, true, target, duplicator.Width * 4);
                                copy.Add(t.Elapsed.TotalMilliseconds);
                            }
                        }
                        finally { Marshal.FreeHGlobal(target); }
                    }
                    report.AppendLine(Line("Captura Desktop Duplication (copia GPU → memoria)", copy));
                }
                catch (Exception ex) { report.AppendLine("Captura Desktop Duplication: no disponible (" + ex.Message + ")"); }
            }
            else report.AppendLine("Captura Desktop Duplication: no se usa a esta resolución (se reduce con GDI)");

            try
            {
                foreach (int percent in new[] { 100, 10 })
                {
                    report.AppendLine();
                    report.AppendLine("Escena: cambia el " + percent + " % de la pantalla en cada fotograma");
                    BenchJpeg(report, frame, stride, width, height, frames, percent);
                    BenchH264(report, frame, stride, width, height, frames, percent);
                }
            }
            finally { Marshal.FreeHGlobal(frame); }
            report.AppendLine();
            report.AppendLine("Latencia de extremo a extremo ≈ captura + codificar + red + decodificar + pintar (≈ 1 refresco).");
        }

        /// <summary>Dibuja una franja animada sobre el porcentaje indicado de la imagen.</summary>
        private static void Animate(IntPtr frame, int stride, int width, int height, int percent, int phase)
        {
            int rows = Math.Max(16, height * percent / 100);
            int top = percent >= 100 ? 0 : (phase * 7) % Math.Max(1, height - rows);
            byte[] row = new byte[width * 4];
            for (int y = top; y < top + rows && y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = x * 4;
                    row[i] = (byte)(x + phase * 5);
                    row[i + 1] = (byte)(y * 2 + phase * 3);
                    row[i + 2] = (byte)((x ^ y) + phase);
                    row[i + 3] = 255;
                }
                Marshal.Copy(row, 0, frame + y * stride, row.Length);
            }
        }

        private static void BenchJpeg(StringBuilder report, IntPtr frame, int stride, int width, int height, int frames, int percent)
        {
            List<double> encode = new List<double>(), decode = new List<double>();
            long bytes = 0;
            using (TileEncoder encoder = new TileEncoder())
            {
                for (int i = 0; i < frames; i++)
                {
                    Animate(frame, stride, width, height, percent, i);
                    Stopwatch t = Stopwatch.StartNew();
                    List<EncodedTile> tiles = encoder.Encode(frame, stride, width, height, i == 0);
                    double spent = t.Elapsed.TotalMilliseconds;
                    t.Restart();
                    Parallel.ForEach(tiles, tile => ScreenViewer.DecodeTile(tile.Jpeg, tile.W, tile.H));
                    if (i > 0) { encode.Add(spent); decode.Add(t.Elapsed.TotalMilliseconds); bytes += tiles.Sum(x => (long)x.Jpeg.Length + 12); }
                }
            }
            report.AppendLine(Line("  JPEG por bloques · codificar", encode) + Rate(bytes, frames - 1));
            report.AppendLine(Line("  JPEG por bloques · decodificar", decode));
        }

        private static void BenchH264(StringBuilder report, IntPtr frame, int stride, int width, int height, int frames, int percent)
        {
            List<double> encode = new List<double>(), decode = new List<double>();
            long bytes = 0;
            try
            {
                Mf.Start();
                byte[] output = new byte[width * height * 4];
                using (H264Encoder encoder = H264Encoder.Create(width, height, 60))
                using (H264Decoder decoder = new H264Decoder())
                {
                    report.AppendLine("  Codificador: " + encoder.Name + (encoder.Hardware ? " (GPU)" : " (software)") + ", " + H264Encoder.Bitrate(width, height, 60) / 1000000 + " Mb/s");
                    Stopwatch clock = Stopwatch.StartNew();
                    for (int i = 0; i < frames; i++)
                    {
                        Animate(frame, stride, width, height, percent, i);
                        Stopwatch t = Stopwatch.StartNew();
                        List<VideoUnit> units = encoder.Encode(frame, stride, i == 0, i * 166666L);
                        double spent = t.Elapsed.TotalMilliseconds;
                        t.Restart();
                        foreach (VideoUnit unit in units) decoder.Decode(unit.Data, output, width, height);
                        if (i > 0) { encode.Add(spent); decode.Add(t.Elapsed.TotalMilliseconds); bytes += units.Sum(u => (long)u.Data.Length + 14); }
                        // Ritmo real de 60 fps: el control de tasa del codificador depende de él.
                        long next = (i + 1) * 1000L / 60;
                        int rest = (int)(next - clock.ElapsedMilliseconds);
                        if (rest > 0) Thread.Sleep(rest);
                    }
                }
                report.AppendLine(Line("  H.264 · codificar (incluye BGRA → NV12)", encode) + Rate(bytes, frames - 1));
                report.AppendLine(Line("  H.264 · decodificar (incluye NV12 → BGRA)", decode));
            }
            catch (Exception ex) { report.AppendLine("  H.264: no disponible (" + ex.Message + ")"); }
        }

        private static string Line(string name, List<double> samples)
        {
            if (samples.Count == 0) return name + ": sin datos";
            List<double> sorted = samples.OrderBy(x => x).ToList();
            double p95 = sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.95))];
            return name + ": media " + sorted.Average().ToString("0.0") + " ms · p95 " + p95.ToString("0.0") + " ms";
        }

        private static string Rate(long bytes, int frames)
        {
            if (frames <= 0) return "";
            double perFrame = bytes / (double)frames;
            return " · " + (perFrame / 1024).ToString("0") + " KB/fotograma (" + (perFrame * 8 * 60 / 1e6).ToString("0.0") + " Mb/s a 60 fps)";
        }
    }
}
