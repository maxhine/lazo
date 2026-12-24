using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Lazo;

/// <summary>Compara los trazos de src/EyeArt.cs con los que escribe `lazo-interop eyes` (EyeArt.swift): deben ser los mismos.</summary>
internal static class EyesDump
{
    private sealed class Recorder : IEyeCanvas
    {
        public readonly List<string> Names = new List<string>();
        public readonly List<double[]> Values = new List<double[]>();
        public int Clips;

        private void Add(string name, double[] points, params double[] rest)
        {
            double[] all = new double[points.Length + rest.Length];
            points.CopyTo(all, 0);
            rest.CopyTo(all, points.Length);
            foreach (double v in all)
                if (double.IsNaN(v) || double.IsInfinity(v)) throw new Exception("Número no válido en " + name);
            Names.Add(name);
            Values.Add(all);
        }

        public void Fill(double[] p, uint c) { Add("fill", p, c); }
        public void FillVertical(double[] p, double y0, uint c0, double y1, uint c1) { Add("vertical", p, y0, c0, y1, c1); }
        public void Line(double[] p, double width, uint c) { Add("line", p, width, c); }
        public void Ellipse(double cx, double cy, double rx, double ry, uint c) { Add("ellipse", new double[0], cx, cy, rx, ry, c); }
        public void Glow(double cx, double cy, double rx, double ry, uint c) { Add("glow", new double[0], cx, cy, rx, ry, c); }
        public void PushClip(double[] p) { Clips++; Add("clip", p); }
        public void PopClip() { Clips--; if (Clips < 0) throw new Exception("PopClip de más"); Add("pop", new double[0]); }
    }

    private static int Main(string[] args)
    {
        int compared = 0;
        using (StreamReader reader = new StreamReader(args[0]))
        {
            foreach (EyeDesign design in Enum.GetValues(typeof(EyeDesign)))
            {
                if (EyeArt.Parse(EyeArt.Key(design)) != design) return Fail("la clave de " + design + " no vuelve a su estilo");
                if (design == EyeDesign.Classic) continue;
                for (int step = 0; step < 45; step++)
                {
                    double t = step * 0.47;
                    Recorder r = new Recorder();
                    EyeArt.DrawScene(r, design, 1920, 900, t);
                    EyeArt.DrawThumb(r, design, 56, 40, t);
                    if (r.Clips != 0) return Fail(design + ": recortes sin cerrar en t = " + t);
                    for (int i = 0; i < r.Names.Count; i++)
                    {
                        string line = reader.ReadLine();
                        string where = design + " t = " + t.ToString(CultureInfo.InvariantCulture) + " trazo " + i;
                        if (line == null) return Fail(where + ": Swift dibuja menos trazos");
                        string[] parts = line.Split(' ');
                        double[] mine = r.Values[i];
                        if (parts[0] != r.Names[i] || parts.Length != mine.Length + 1) return Fail(where + ": " + r.Names[i] + " en C#, " + parts[0] + " en Swift");
                        for (int k = 0; k < mine.Length; k++)
                            if (Math.Abs(double.Parse(parts[k + 1], CultureInfo.InvariantCulture) - mine[k]) > 0.002)
                                return Fail(where + " (" + r.Names[i] + "), valor " + k + ": " + mine[k] + " en C#, " + parts[k + 1] + " en Swift");
                        compared++;
                    }
                }
            }
            if (reader.ReadLine() != null) return Fail("Swift dibuja más trazos");
        }
        Console.WriteLine("OK    ojos: " + compared + " trazos iguales en Windows y Mac");
        return 0;
    }

    private static int Fail(string text)
    {
        Console.WriteLine("FALLO ojos: " + text);
        return 1;
    }
}
