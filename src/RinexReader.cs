using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Lazo
{
    /// <summary>Lo que dice un RINEX de observación: cuándo se observó, cada cuánto y con qué.</summary>
    internal sealed class RinexSummary
    {
        public DateTime First, Last;
        public bool HasTimes;
        public double Interval;
        public int Epochs;
        /// <summary>Épocas que habría con el intervalo y sin huecos.</summary>
        public int Expected;
        public int Gaps;
        public double MissingSeconds;
        public int LeapSeconds;
        public string Marker = "", Receiver = "", Antenna = "", Program = "";
        public int Satellites;
        public string Systems = "";
    }

    /// <summary>Lee la cabecera y las épocas de un RINEX 2 de observación (lo que escribe TPS2RIN).</summary>
    internal static class RinexReader
    {
        private static readonly Regex Epoch = new Regex(@"^\s(\d\d)\s+(\d{1,2})\s+(\d{1,2})\s+(\d{1,2})\s+(\d{1,2})\s+(\d{1,2}\.\d+)\s+([0-6])\s*(\d+)", RegexOptions.Compiled);

        private static string Label(string line)
        {
            return line.Length > 60 ? line.Substring(60).Trim() : "";
        }

        private static string Field(string line, int start, int length)
        {
            if (line.Length <= start) return "";
            return line.Substring(start, Math.Min(length, line.Length - start)).Trim();
        }

        public static RinexSummary Read(string path)
        {
            RinexSummary s = new RinexSummary();
            List<DateTime> epochs = new List<DateTime>();
            bool header = true;
            HashSet<string> systems = new HashSet<string>();
            using (StreamReader reader = new StreamReader(path, Encoding.ASCII))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (header)
                    {
                        switch (Label(line))
                        {
                            case "MARKER NAME": s.Marker = Field(line, 0, 60); break;
                            case "REC # / TYPE / VERS": s.Receiver = Field(line, 20, 20); break;
                            case "ANT # / TYPE": s.Antenna = Field(line, 20, 20); break;
                            case "PGM / RUN BY / DATE": s.Program = Field(line, 0, 20); break;
                            case "INTERVAL":
                                double interval;
                                if (double.TryParse(Field(line, 0, 10), NumberStyles.Float, CultureInfo.InvariantCulture, out interval)) s.Interval = interval;
                                break;
                            case "LEAP SECONDS":
                                int leap;
                                if (int.TryParse(Field(line, 0, 6), out leap)) s.LeapSeconds = leap;
                                break;
                            case "# OF SATELLITES":
                                int count;
                                if (int.TryParse(Field(line, 0, 6), out count)) s.Satellites = count;
                                break;
                            case "PRN / # OF OBS":
                                string prn = Field(line, 3, 3);
                                if (prn.Length > 0 && char.IsLetter(line[3])) systems.Add(line.Substring(3, 1));
                                break;
                            case "END OF HEADER": header = false; break;
                        }
                        continue;
                    }
                    Match m = Epoch.Match(line);
                    if (!m.Success || (m.Groups[7].Value != "0" && m.Groups[7].Value != "1")) continue;
                    int year = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    year += year >= 80 ? 1900 : 2000;
                    double seconds = double.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture);
                    try
                    {
                        epochs.Add(new DateTime(year, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value),
                            int.Parse(m.Groups[5].Value), 0).AddSeconds(seconds));
                    }
                    catch (ArgumentOutOfRangeException) { }
                }
            }
            s.Epochs = epochs.Count;
            s.Systems = string.Concat(systems.OrderBy(x => x));
            if (epochs.Count == 0) return s;
            s.HasTimes = true;
            s.First = epochs[0];
            s.Last = epochs[epochs.Count - 1];
            if (s.Interval <= 0 && epochs.Count > 1)
            {
                // Sin INTERVAL en la cabecera: el paso más frecuente entre épocas.
                s.Interval = epochs.Zip(epochs.Skip(1), (a, b) => Math.Round((b - a).TotalSeconds, 3)).GroupBy(x => x).OrderByDescending(g => g.Count()).First().Key;
            }
            if (s.Interval > 0)
            {
                s.Expected = (int)Math.Round((s.Last - s.First).TotalSeconds / s.Interval) + 1;
                for (int i = 1; i < epochs.Count; i++)
                {
                    double step = (epochs[i] - epochs[i - 1]).TotalSeconds;
                    if (step > s.Interval * 1.5)
                    {
                        s.Gaps++;
                        s.MissingSeconds += step - s.Interval;
                    }
                }
            }
            return s;
        }
    }
}
