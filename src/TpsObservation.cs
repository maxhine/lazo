using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Lazo
{
    internal sealed class TpsObservation : IDisposable
    {
        private readonly string _folder;
        private readonly string _input;
        private readonly long _length;
        private readonly DateTime _modified;
        public string[] Outputs { get; private set; }
        public RinexSummary Summary { get; private set; }

        private TpsObservation(string input)
        {
            FileInfo info = new FileInfo(input);
            _input = info.FullName;
            _length = info.Length;
            _modified = info.LastWriteTimeUtc;
            _folder = Path.Combine(Path.GetTempPath(), "lazo-tps-" + Guid.NewGuid().ToString("N"));
        }

        /// <summary>Ruta de tps2rin.exe: en la misma carpeta que Lazo.exe.</summary>
        public static string ConverterPath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tps2rin.exe"); }
        }

        public static TpsObservation Analyze(string input, CancellationToken token)
        {
            TpsObservation result = new TpsObservation(input);
            Directory.CreateDirectory(result._folder);
            try
            {
                result.Run(token);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        private void Run(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            // TPS2RIN se instala junto a Lazo.exe (Archivos de programa). Antes iba incrustado y se extraía a %TEMP% para
            // ejecutarlo, que es justo lo que hacen los troyanos «dropper» y lo que los antivirus castigan.
            string executable = ConverterPath;
            if (!File.Exists(executable))
                throw new InvalidOperationException("No se encontró tps2rin.exe junto a Lazo.exe. Reinstala Lazo con el instalador.");
            var start = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = "-q -o \"" + _folder + "\" -i \"" + _input + "\"",
                WorkingDirectory = _folder,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            string diagnostic;
            using (Process process = Process.Start(start))
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                Stopwatch clock = Stopwatch.StartNew();
                try
                {
                    while (!process.WaitForExit(150))
                    {
                        token.ThrowIfCancellationRequested();
                        if (clock.Elapsed.TotalMinutes >= 3) throw new TimeoutException("TPS2RIN tardó más de tres minutos.");
                    }
                    diagnostic = (stdout.GetAwaiter().GetResult() + " " + stderr.GetAwaiter().GetResult()).Trim();
                    if (process.ExitCode != 0)
                        throw new IOException(diagnostic.Length == 0 ? "TPS2RIN terminó con código " + process.ExitCode + "." : diagnostic);
                }
                finally
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                        process.WaitForExit();
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            Outputs = Directory.GetFiles(_folder).Where(IsRinex).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
            RinexSummary[] observations = Outputs.Where(f => char.ToUpperInvariant(Path.GetExtension(f)[3]) == 'O')
                .Select(f => RinexReader.Read(f)).Where(s => s.HasTimes).OrderBy(s => s.First).ToArray();
            if (observations.Length == 0)
                throw new IOException(diagnostic.Length == 0 ? "TPS2RIN no generó un RINEX con épocas de observación." : diagnostic);
            Summary = observations[0];
            foreach (RinexSummary next in observations.Skip(1))
            {
                double step = (next.First - Summary.Last).TotalSeconds;
                if (Summary.Interval > 0 && step > Summary.Interval * 1.5)
                {
                    Summary.Gaps++;
                    Summary.MissingSeconds += step - Summary.Interval;
                }
                if (next.Last > Summary.Last) Summary.Last = next.Last;
                Summary.Epochs += next.Epochs;
                Summary.Gaps += next.Gaps;
                Summary.MissingSeconds += next.MissingSeconds;
            }
            if (Summary.Interval > 0)
                Summary.Expected = (int)Math.Round((Summary.Last - Summary.First).TotalSeconds / Summary.Interval) + 1;
        }

        private static bool IsRinex(string path)
        {
            string extension = Path.GetExtension(path);
            return extension.Length == 4 && char.IsDigit(extension[1]) && char.IsDigit(extension[2]) && char.IsLetter(extension[3]);
        }

        public List<string> Save(string name, string folder)
        {
            FileInfo info = new FileInfo(_input);
            if (!info.Exists || info.LastWriteTimeUtc != _modified || info.Length != _length)
                throw new IOException("El TPS cambió después del análisis. Vuelve a analizarlo.");
            string baseName = new string((name ?? "").Where(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) < 0).ToArray()).Trim().TrimEnd(' ', '.');
            if (baseName.Length == 0) baseName = Path.GetFileNameWithoutExtension(_input);
            if (System.Text.RegularExpressions.Regex.IsMatch(baseName, @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(?:\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                baseName = "_" + baseName;
            string target = folder ?? Path.GetDirectoryName(_input);
            List<string> written = new List<string>();
            try
            {
                foreach (var group in Outputs.GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase))
                {
                    string stem = baseName;
                    for (int n = 2; group.Any(f => Exists(target, stem + Path.GetExtension(f))); n++)
                        stem = baseName + " (" + n + ")";
                    foreach (string file in group)
                    {
                        string destination = Path.Combine(target, stem + Path.GetExtension(file));
                        using (FileStream source = File.OpenRead(file))
                        using (FileStream output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
                        {
                            written.Add(destination);
                            source.CopyTo(output);
                        }
                    }
                }
                return written;
            }
            catch
            {
                foreach (string path in written)
                {
                    try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                throw;
            }
        }

        private static bool Exists(string folder, string name)
        {
            string path = Path.Combine(folder, name);
            return File.Exists(path) || Directory.Exists(path);
        }

        public void Dispose()
        {
            try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
