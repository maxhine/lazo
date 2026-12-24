using System;
using System.Collections.Generic;

namespace Lazo
{
    /// <summary>Ojos del descanso visual. Classic es el original y lo dibuja EyeGaze; el resto, EyeArt.</summary>
    internal enum EyeDesign { Classic, Heroic, Villain, Moe, Sharp, Tsundere, Lazy, Ethereal, Realistic, Creepy }

    /// <summary>Lienzo mínimo para EyeArt. Los puntos van como x0,y0,x1,y1… en píxeles; los colores, 0xAARRGGBB.</summary>
    internal interface IEyeCanvas
    {
        void Fill(double[] points, uint color);
        void FillVertical(double[] points, double y0, uint color0, double y1, uint color1);
        void Line(double[] points, double width, uint color);
        void Ellipse(double cx, double cy, double rx, double ry, uint color);
        void Glow(double cx, double cy, double rx, double ry, uint color);
        void PushClip(double[] points);
        void PopClip();
    }

    /// <summary>Forma de un ojo. Se define el derecho (el izquierdo es su reflejo) en unidades de cara: x = 0 entre los dos ojos.</summary>
    internal sealed class EyeSpec
    {
        public string Key, Name;
        public double[] Upper;        // párpado de arriba, del lagrimal a la esquina exterior (cúbica)
        public double[] Lower;        // párpado de abajo, de la esquina exterior al lagrimal (cúbica)
        public double[] UpperInk;     // grosor de la línea: inicio, medio, final
        public double[] LowerInk;     // desde, hasta, grosor
        public double[] Wing;         // punta del delineado (x, y); null = sin punta
        public double[] Lashes;       // t, dx, dy, grosor…
        public double[] LowerLashes;  // t, dx, dy, grosor…
        public double[] Brow;         // cúbica + tres grosores; null = sin ceja
        public double[] Iris;         // x, y, rx, ry, pupila
        public double[][] Folds;      // pliegues y arrugas: cúbica + grosor
        public double Thumb;          // instante que muestra la miniatura quieta
    }

    internal struct EyePose
    {
        public double LidLeft, LidRight, LookX, LookY, Lift, BrowIn, BrowOut, Squint;
        public double Iris, Pupil, Blush, Accent, ShakeX, ShakeY;
    }

    /// <summary>
    /// Dibuja los ojos de estilo anime. La pose depende solo del tiempo, así que todas las pantallas van a la par.
    /// Es gemelo de mac/Sources/LazoCore/EyeArt.swift: un cambio aquí va también allí (scripts/test-eyes.sh los compara).
    /// </summary>
    internal static class EyeArt
    {
        private const uint Paper = 0xFFECECEC;
        private const uint White = 0xFFFFFFFF;
        private const uint Ink = 0xFF121212;
        private const uint Rose = 0xFFE8606C;
        private const int Steps = 36;

        private static readonly EyeSpec[] Specs = BuildSpecs();

        public static EyeSpec Spec(EyeDesign design)
        {
            return design == EyeDesign.Classic ? null : Specs[(int)design - 1];
        }

        public static string Name(EyeDesign design)
        {
            return design == EyeDesign.Classic ? "Clásico" : Spec(design).Name;
        }

        public static string Key(EyeDesign design)
        {
            return design == EyeDesign.Classic ? "clasico" : Spec(design).Key;
        }

        public static EyeDesign Parse(string key)
        {
            foreach (EyeDesign design in Enum.GetValues(typeof(EyeDesign)))
                if (Key(design) == key) return design;
            return EyeDesign.Classic;
        }

        // ---------- Formas ----------

        private static EyeSpec[] BuildSpecs()
        {
            return new EyeSpec[]
            {
                new EyeSpec
                {
                    Key = "heroico", Name = "Heroico", Thumb = 1.6,
                    Upper = new double[] { 0.60, 0.14, 0.80, -0.46, 1.35, -0.52, 2.02, -0.24 },
                    Lower = new double[] { 2.02, -0.24, 1.90, 0.55, 1.00, 0.80, 0.60, 0.14 },
                    UpperInk = new double[] { 0.05, 0.17, 0.22 },
                    LowerInk = new double[] { 0.30, 0.80, 0.045 },
                    Wing = new double[] { 2.46, -0.50 },
                    Lashes = new double[] { 0.02, -0.10, 0.12, 0.04, 0.10, -0.12, 0.08, 0.04, 0.76, 0.16, -0.26, 0.08, 0.90, 0.26, -0.20, 0.08 },
                    LowerLashes = new double[] { 0.30, 0.12, 0.08, 0.04, 0.38, 0.08, 0.10, 0.04 },
                    Brow = new double[] { 0.36, -0.28, 0.90, -0.62, 1.40, -0.98, 2.36, -1.14, 0.16, 0.19, 0.01 },
                    Iris = new double[] { 1.24, 0.04, 0.42, 0.50, 0.44 },
                    Folds = new double[][]
                    {
                        new double[] { 0.80, -0.46, 1.10, -0.66, 1.50, -0.68, 1.95, -0.52, 0.03 }
                    }
                },
                new EyeSpec
                {
                    Key = "villano", Name = "Villano", Thumb = 2.6,
                    Upper = new double[] { 0.62, 0.18, 1.00, -0.12, 1.50, -0.30, 2.15, -0.22 },
                    Lower = new double[] { 2.15, -0.22, 1.95, 0.36, 1.30, 0.50, 0.62, 0.18 },
                    UpperInk = new double[] { 0.05, 0.10, 0.12 },
                    LowerInk = new double[] { 0.00, 0.95, 0.10 },
                    Wing = new double[] { 2.50, -0.36 },
                    Lashes = new double[] { 0.02, -0.12, 0.08, 0.04 },
                    LowerLashes = new double[0],
                    Brow = new double[] { 0.32, -0.20, 0.95, -0.24, 1.45, -1.06, 2.46, -0.84, 0.13, 0.13, 0.01 },
                    Iris = new double[] { 1.30, 0.00, 0.29, 0.29, 0.30 },
                    Folds = new double[][]
                    {
                        new double[] { 0.92, -0.20, 1.20, -0.44, 1.60, -0.52, 2.00, -0.44, 0.035 },
                        new double[] { 0.26, -0.28, 0.14, -0.42, 0.14, -0.62, 0.26, -0.80, 0.035 },
                        new double[] { 0.24, -0.16, 0.18, -0.12, 0.14, -0.10, 0.12, -0.02, 0.035 },
                        new double[] { 0.52, 0.02, 0.40, 0.10, 0.30, 0.22, 0.26, 0.44, 0.030 },
                        new double[] { 0.74, 0.38, 1.05, 0.56, 1.50, 0.58, 1.86, 0.40, 0.040 },
                        new double[] { 0.92, 0.56, 1.10, 0.66, 1.30, 0.70, 1.50, 0.68, 0.028 },
                        new double[] { 0.62, 0.02, 0.72, -0.06, 0.80, -0.14, 0.88, -0.26, 0.022 },
                        new double[] { 0.56, 0.00, 0.64, -0.08, 0.72, -0.16, 0.78, -0.26, 0.022 },
                        new double[] { 2.02, 0.12, 1.96, 0.22, 1.88, 0.30, 1.78, 0.36, 0.022 },
                        new double[] { 2.10, 0.08, 2.05, 0.20, 1.97, 0.30, 1.88, 0.37, 0.022 }
                    }
                },
                new EyeSpec
                {
                    Key = "moe", Name = "Moe", Thumb = 1.7,
                    Upper = new double[] { 0.66, -0.12, 0.75, -1.02, 1.90, -1.06, 2.00, 0.30 },
                    Lower = new double[] { 2.00, 0.30, 1.85, 0.85, 0.95, 0.95, 0.66, -0.12 },
                    UpperInk = new double[] { 0.05, 0.20, 0.07 },
                    LowerInk = new double[] { 0.34, 0.74, 0.040 },
                    Wing = null,
                    Lashes = new double[] { 0.46, 0.02, -0.24, 0.08, 0.62, 0.16, -0.24, 0.09, 0.74, 0.24, -0.18, 0.09, 0.85, 0.28, -0.10, 0.09, 0.95, 0.26, -0.02, 0.08 },
                    LowerLashes = new double[] { 0.34, 0.09, 0.09, 0.03, 0.72, -0.09, 0.08, 0.03 },
                    Brow = new double[] { 0.72, -1.46, 1.10, -1.68, 1.75, -1.52, 2.16, -1.06, 0.09, 0.07, 0.01 },
                    Iris = new double[] { 1.27, 0.00, 0.49, 0.64, 0.46 },
                    Folds = new double[][]
                    {
                        new double[] { 0.78, -0.82, 1.05, -1.08, 1.45, -1.08, 1.75, -0.84, 0.03 }
                    }
                },
                new EyeSpec
                {
                    Key = "afilado", Name = "Afilado", Thumb = 1.2,
                    Upper = new double[] { 0.55, 0.20, 0.95, -0.25, 1.50, -0.36, 2.10, -0.22 },
                    Lower = new double[] { 2.10, -0.22, 1.85, 0.40, 1.10, 0.44, 0.55, 0.20 },
                    UpperInk = new double[] { 0.03, 0.10, 0.13 },
                    LowerInk = new double[] { 0.12, 0.90, 0.035 },
                    Wing = new double[] { 2.52, -0.32 },
                    Lashes = new double[] { 0.02, -0.10, 0.09, 0.03, 0.09, -0.12, 0.05, 0.03, 0.86, 0.22, -0.13, 0.05 },
                    LowerLashes = new double[] { 0.16, 0.16, 0.06, 0.03, 0.24, 0.12, 0.08, 0.03 },
                    Brow = new double[] { 0.34, -0.22, 0.90, -0.62, 1.50, -0.86, 2.38, -0.88, 0.11, 0.10, 0.01 },
                    Iris = new double[] { 1.28, -0.02, 0.33, 0.33, 0.36 },
                    Folds = new double[][]
                    {
                        new double[] { 0.78, -0.14, 1.10, -0.42, 1.55, -0.50, 2.02, -0.42, 0.028 },
                        new double[] { 0.92, -0.32, 1.15, -0.46, 1.35, -0.52, 1.60, -0.54, 0.020 }
                    }
                },
                new EyeSpec
                {
                    Key = "tsundere", Name = "Tsundere", Thumb = 5.2,
                    Upper = new double[] { 0.55, 0.12, 0.85, -0.44, 1.35, -0.54, 2.05, -0.36 },
                    Lower = new double[] { 2.05, -0.36, 1.85, 0.55, 1.10, 0.75, 0.55, 0.12 },
                    UpperInk = new double[] { 0.04, 0.13, 0.20 },
                    LowerInk = new double[] { 0.34, 0.80, 0.040 },
                    Wing = new double[] { 2.46, -0.62 },
                    Lashes = new double[] { 0.02, -0.10, 0.12, 0.04, 0.09, -0.12, 0.08, 0.04, 0.70, 0.13, -0.22, 0.07, 0.86, 0.24, -0.20, 0.07 },
                    LowerLashes = new double[] { 0.34, 0.12, 0.06, 0.03 },
                    Brow = new double[] { 0.26, -0.40, 0.85, -0.58, 1.40, -0.98, 2.16, -1.26, 0.10, 0.09, 0.01 },
                    Iris = new double[] { 1.22, 0.02, 0.39, 0.46, 0.42 },
                    Folds = new double[][]
                    {
                        new double[] { 0.80, -0.42, 1.10, -0.62, 1.40, -0.66, 1.72, -0.62, 0.028 },
                        new double[] { 0.18, -0.30, 0.13, -0.34, 0.10, -0.40, 0.08, -0.48, 0.030 }
                    }
                },
                new EyeSpec
                {
                    Key = "perezoso", Name = "Perezoso", Thumb = 1.0,
                    Upper = new double[] { 0.62, 0.02, 0.90, -0.20, 1.60, -0.24, 2.12, 0.00 },
                    Lower = new double[] { 2.12, 0.00, 2.00, 0.58, 1.00, 0.72, 0.62, 0.02 },
                    UpperInk = new double[] { 0.05, 0.11, 0.09 },
                    LowerInk = new double[] { 0.02, 0.86, 0.045 },
                    Wing = new double[] { 2.36, 0.02 },
                    Lashes = new double[] { 0.03, -0.12, 0.02, 0.04, 0.84, 0.20, -0.09, 0.05, 0.93, 0.22, -0.03, 0.05 },
                    LowerLashes = new double[0],
                    Brow = new double[] { 0.56, -1.04, 1.00, -1.32, 1.80, -1.28, 2.38, -0.84, 0.14, 0.11, 0.01 },
                    Iris = new double[] { 1.27, 0.00, 0.40, 0.40, 0.42 },
                    Folds = new double[][]
                    {
                        new double[] { 0.66, -0.26, 0.86, -0.92, 1.50, -0.80, 2.06, -0.40, 0.028 },
                        new double[] { 0.76, -0.20, 1.10, -0.34, 1.60, -0.36, 2.02, -0.22, 0.026 },
                        new double[] { 0.86, 0.50, 1.15, 0.72, 1.60, 0.70, 1.92, 0.46, 0.028 },
                        new double[] { 0.98, 0.68, 1.12, 0.78, 1.30, 0.80, 1.46, 0.77, 0.022 }
                    }
                },
                new EyeSpec
                {
                    Key = "etereo", Name = "Etéreo", Thumb = 1.4,
                    Upper = new double[] { 0.58, 0.12, 0.80, -0.54, 1.50, -0.64, 2.05, 0.00 },
                    Lower = new double[] { 2.05, 0.00, 1.80, 0.52, 1.00, 0.68, 0.58, 0.12 },
                    UpperInk = new double[] { 0.04, 0.14, 0.10 },
                    LowerInk = new double[] { 0.36, 0.76, 0.028 },
                    Wing = new double[] { 2.42, -0.02 },
                    Lashes = new double[] { 0.02, -0.09, 0.12, 0.03, 0.40, -0.04, -0.16, 0.03, 0.56, 0.06, -0.20, 0.04, 0.68, 0.14, -0.22, 0.05, 0.79, 0.22, -0.20, 0.06, 0.89, 0.30, -0.14, 0.06 },
                    LowerLashes = new double[] { 0.24, 0.12, 0.08, 0.02, 0.32, 0.09, 0.10, 0.02, 0.40, 0.06, 0.10, 0.02 },
                    Brow = new double[] { 0.56, -0.92, 1.00, -1.24, 1.80, -1.12, 2.40, -0.70, 0.07, 0.07, 0.01 },
                    Iris = new double[] { 1.27, 0.02, 0.42, 0.46, 0.34 },
                    Folds = new double[][]
                    {
                        new double[] { 0.72, -0.34, 1.00, -0.68, 1.45, -0.70, 1.80, -0.46, 0.024 }
                    }
                },
                new EyeSpec
                {
                    Key = "realista", Name = "Realista", Thumb = 1.0,
                    Upper = new double[] { 0.58, 0.24, 0.95, -0.46, 1.60, -0.54, 2.10, 0.04 },
                    Lower = new double[] { 2.10, 0.04, 1.80, 0.52, 1.15, 0.52, 0.58, 0.24 },
                    UpperInk = new double[] { 0.02, 0.07, 0.08 },
                    LowerInk = new double[] { 0.02, 0.96, 0.025 },
                    Wing = new double[] { 2.24, 0.02 },
                    Lashes = new double[]
                    {
                        0.24, -0.06, -0.09, 0.022, 0.32, -0.04, -0.12, 0.024, 0.40, -0.02, -0.14, 0.026, 0.48, 0.02, -0.16, 0.028, 0.56, 0.06, -0.17, 0.030,
                        0.64, 0.10, -0.17, 0.032, 0.72, 0.14, -0.16, 0.034, 0.79, 0.17, -0.14, 0.034, 0.86, 0.20, -0.11, 0.034, 0.92, 0.21, -0.07, 0.034, 0.98, 0.20, -0.03, 0.030
                    },
                    LowerLashes = new double[]
                    {
                        0.10, 0.09, 0.05, 0.016, 0.18, 0.08, 0.08, 0.016, 0.26, 0.06, 0.09, 0.016, 0.34, 0.04, 0.09, 0.016, 0.42, 0.02, 0.09, 0.016,
                        0.50, 0.00, 0.08, 0.014, 0.58, -0.02, 0.07, 0.014
                    },
                    Brow = new double[] { 0.48, -0.62, 1.10, -0.92, 1.75, -1.32, 2.44, -0.68, 0.16, 0.20, 0.01 },
                    Iris = new double[] { 1.32, 0.00, 0.36, 0.36, 0.38 },
                    Folds = new double[][]
                    {
                        new double[] { 0.62, -0.02, 0.95, -0.66, 1.62, -0.76, 2.14, -0.16, 0.026 },
                        new double[] { 0.84, 0.50, 1.10, 0.66, 1.40, 0.68, 1.70, 0.58, 0.020 },
                        new double[] { 0.34, -0.42, 0.24, -0.24, 0.18, -0.06, 0.20, 0.10, 0.018 },
                        new double[] { 0.18, 0.20, 0.14, 0.40, 0.14, 0.60, 0.18, 0.78, 0.018 }
                    }
                },
                new EyeSpec
                {
                    Key = "espeluznante", Name = "Espeluznante", Thumb = 1.0,
                    Upper = new double[] { 0.62, 0.17, 0.74, -0.86, 2.02, -0.92, 2.15, 0.00 },
                    Lower = new double[] { 2.15, 0.00, 2.05, 0.88, 0.98, 0.86, 0.62, 0.17 },
                    UpperInk = new double[] { 0.04, 0.09, 0.08 },
                    LowerInk = new double[] { 0.00, 0.96, 0.075 },
                    Wing = null,
                    Lashes = new double[0],
                    LowerLashes = new double[0],
                    Brow = null,
                    Iris = new double[] { 1.41, 0.00, 0.25, 0.25, 1.00 },
                    Folds = new double[][]
                    {
                        new double[] { 0.72, -0.44, 0.95, -0.90, 1.70, -0.98, 2.08, -0.52, 0.035 },
                        new double[] { 0.86, -0.72, 1.10, -0.92, 1.45, -0.96, 1.75, -0.86, 0.025 },
                        new double[] { 0.50, 0.10, 0.44, -0.15, 0.48, -0.42, 0.62, -0.62, 0.026 },
                        new double[] { 0.40, 0.14, 0.34, -0.15, 0.36, -0.46, 0.50, -0.70, 0.022 },
                        new double[] { 0.31, 0.10, 0.27, -0.12, 0.28, -0.34, 0.36, -0.54, 0.018 },
                        new double[] { 0.70, 0.46, 0.92, 0.84, 1.40, 0.96, 1.86, 0.78, 0.035 },
                        new double[] { 0.82, 0.70, 1.05, 0.92, 1.35, 1.00, 1.68, 0.94, 0.030 },
                        new double[] { 0.98, 0.90, 1.10, 1.00, 1.25, 1.05, 1.42, 1.05, 0.022 },
                        new double[] { 2.26, 0.12, 2.26, 0.36, 2.14, 0.62, 1.96, 0.78, 0.026 },
                        new double[] { 2.36, 0.22, 2.34, 0.44, 2.24, 0.66, 2.08, 0.82, 0.020 }
                    }
                }
            };
        }

        // ---------- Movimiento ----------

        private static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }

        private static double Smooth(double v) { v = Clamp01(v); return v * v * (3 - 2 * v); }

        private static double Lerp(double a, double b, double k) { return a + (b - a) * k; }

        private static double Mod(double t, double period) { return t - Math.Floor(t / period) * period; }

        /// <summary>Sube desde «start», se queda y baja: 0 → 1 → 0.</summary>
        private static double Pulse(double t, double start, double rise, double hold, double fall)
        {
            return Smooth((t - start) / rise) * (1 - Smooth((t - start - rise - hold) / fall));
        }

        private static double Blink(double t, double start) { return Pulse(t, start, 0.09, 0.03, 0.15); }

        private static double Wave(double t, double period) { return Math.Sin(t * 2 * Math.PI / period); }

        /// <summary>Ruido repetible entre 0 y 1.</summary>
        private static double Noise(int n)
        {
            double v = Math.Sin(n * 12.9898 + 4.137) * 4375.5453;
            return v - Math.Floor(v);
        }

        /// <summary>Movimiento propio de cada estilo; el sentido sigue las flechas del dibujo de referencia.</summary>
        public static EyePose Pose(EyeDesign design, double t)
        {
            EyePose p = new EyePose { Iris = 1, Pupil = 1 };
            double lid = 0;
            double c;
            switch (design)
            {
                case EyeDesign.Heroic:
                    // La mirada se enciende: las esquinas suben y la ceja baja con decisión.
                    c = Mod(t, 5.0);
                    p.Accent = Pulse(c, 1.0, 0.25, 1.9, 0.9);
                    p.Lift = 0.04 * Wave(t, 5.0) + 0.17 * p.Accent;
                    p.BrowIn = 0.10 * p.Accent;
                    p.BrowOut = -0.08 * p.Accent;
                    p.Squint = 0.14 * p.Accent;
                    p.Pupil = 1 - 0.14 * p.Accent;
                    p.LookX = 0.10 * Wave(t, 7.0) * (1 - p.Accent);
                    lid = Math.Max(Blink(c, 0.62), Blink(c, 4.3));
                    break;
                case EyeDesign.Villain:
                    // Entrecierra los ojos hacia dentro y repasa la sala de reojo.
                    c = Mod(t, 8.0);
                    p.Accent = Pulse(c, 1.6, 0.7, 1.7, 0.8);
                    p.LookX = 0.62 * Pulse(c, 0.4, 0.9, 1.6, 0.7) - 0.66 * Pulse(c, 4.0, 0.9, 1.7, 0.7);
                    p.LookY = 0.10;
                    p.Lift = -0.05 - 0.10 * p.Accent;
                    p.BrowIn = 0.05 + 0.09 * p.Accent + 0.03 * Pulse(c, 5.4, 0.08, 0.05, 0.10) + 0.03 * Pulse(c, 5.7, 0.08, 0.05, 0.10);
                    p.BrowOut = -0.10 * Pulse(c, 5.0, 0.4, 1.2, 0.5);
                    p.Squint = 0.12 + 0.16 * p.Accent;
                    p.Pupil = 1 - 0.35 * p.Accent;
                    lid = Math.Max(0.16 * p.Accent, 0.92 * Pulse(c, 7.2, 0.20, 0.06, 0.32));
                    break;
                case EyeDesign.Moe:
                    // Rebote suave, pupilas que crecen de ilusión y doble parpadeo.
                    c = Mod(t, 6.0);
                    p.Accent = Pulse(c, 0.8, 0.35, 2.4, 0.8);
                    p.ShakeY = -0.055 * Math.Abs(Wave(t, 1.6)) * p.Accent;
                    p.Lift = 0.05 + 0.05 * p.Accent;
                    p.BrowIn = -0.10 * p.Accent;
                    p.BrowOut = -0.05 * p.Accent;
                    p.Iris = 1 + 0.05 * p.Accent;
                    p.Pupil = 1 + 0.16 * p.Accent + 0.03 * Wave(t, 0.8) * p.Accent;
                    p.Blush = 0.45 + 0.55 * p.Accent;
                    p.LookX = 0.10 * Wave(t, 6.0);
                    p.LookY = -0.08 * p.Accent;
                    lid = Math.Max(Blink(c, 4.5), Blink(c, 4.84));
                    break;
                case EyeDesign.Sharp:
                    // Quieto y frío; corta de lado a lado con la mirada.
                    c = Mod(t, 6.0);
                    p.LookX = -0.70 * Pulse(c, 1.9, 0.22, 0.55, 0.16) + 0.78 * Pulse(c, 2.72, 0.14, 1.0, 0.45);
                    p.Accent = Pulse(c, 2.72, 0.12, 0.9, 0.5);
                    p.Lift = 0.05 * p.Accent + 0.02 * Wave(t, 6.0);
                    p.Squint = 0.18 * p.Accent;
                    p.BrowIn = 0.05 * p.Accent;
                    p.BrowOut = -0.04 * p.Accent;
                    lid = Math.Max(0.12 * p.Accent, Blink(c, 5.2));
                    break;
                case EyeDesign.Tsundere:
                    // Aparta la mirada ofendida, vuelve de reojo y se sonroja.
                    c = Mod(t, 8.0);
                    p.LookX = 0.72 * Pulse(c, 1.0, 0.22, 2.4, 0.5);
                    p.LookY = -0.30 * Pulse(c, 1.0, 0.22, 2.4, 0.5) + 0.12 * Pulse(c, 5.8, 0.3, 0.9, 0.4);
                    p.Accent = Pulse(c, 1.1, 0.18, 1.7, 0.3);
                    p.Blush = 0.30 + 0.70 * Pulse(c, 3.9, 0.7, 2.4, 0.9);
                    p.BrowIn = 0.09 * p.Accent - 0.12 * Pulse(c, 4.2, 0.5, 2.0, 0.6);
                    p.BrowOut = 0.05 * Pulse(c, 4.2, 0.5, 2.0, 0.6) - 0.05 * p.Accent;
                    p.Lift = 0.10 * p.Accent + 0.03 * Wave(t, 4.0);
                    p.Pupil = 1 + 0.15 * Pulse(c, 4.2, 0.5, 2.0, 0.6);
                    p.ShakeX = 0.012 * Wave(t, 0.09) * Pulse(c, 4.4, 0.2, 1.2, 0.4);
                    lid = Math.Max(Blink(c, 0.94), Math.Max(Blink(c, 3.6), Blink(c, 6.9)));
                    break;
                case EyeDesign.Lazy:
                    // Se le cierran los ojos, da un respingo y vuelve a empezar.
                    c = Mod(t, 9.0);
                    p.Accent = Pulse(c, 4.6, 0.9, 1.5, 0.12);
                    lid = 0.10 + 0.30 * Pulse(c, 1.6, 0.9, 0.2, 0.5) + 0.86 * p.Accent - 0.42 * Pulse(c, 7.05, 0.10, 0.35, 1.2);
                    p.LookX = 0.30 * Wave(t, 9.0);
                    p.LookY = 0.22 * Pulse(c, 3.6, 1.2, 1.5, 0.3);
                    p.BrowIn = -0.13 * Pulse(c, 7.05, 0.10, 0.5, 1.0) - 0.05 * p.Accent;
                    p.BrowOut = -0.13 * Pulse(c, 7.05, 0.10, 0.5, 1.0) + 0.05 * p.Accent;
                    p.Lift = -0.06 - 0.04 * p.Accent;
                    p.ShakeY = 0.07 * p.Accent;
                    p.Pupil = 1 - 0.25 * Pulse(c, 7.05, 0.10, 0.4, 1.0);
                    break;
                case EyeDesign.Ethereal:
                    // Flota despacio, con el iris encendiéndose como una respiración.
                    c = Mod(t, 10.0);
                    p.Accent = 0.5 + 0.5 * Wave(t, 5.0);
                    p.ShakeY = 0.05 * Wave(t, 6.5);
                    p.LookX = 0.16 * Wave(t, 10.0);
                    p.LookY = -0.12 * p.Accent;
                    p.Lift = 0.05 * Wave(t, 5.0);
                    p.BrowIn = -0.04 * p.Accent;
                    p.BrowOut = -0.04 * p.Accent;
                    p.Iris = 1 + 0.03 * p.Accent;
                    lid = 0.05 + 0.95 * Pulse(c, 5.6, 0.7, 0.35, 0.9);
                    break;
                case EyeDesign.Realistic:
                    // Saltos cortos de la mirada, pupila que respira y parpadeos normales.
                    c = Mod(t, 7.0);
                    p.LookX = Lerp(-0.05, 0.34, Smooth((c - 1.4) / 0.07)) - 0.62 * Smooth((c - 2.9) / 0.08) + 0.20 * Smooth((c - 4.0) / 0.05) + 0.08 * Smooth((c - 5.6) / 0.06);
                    p.LookY = 0.16 * Smooth((c - 1.4) / 0.07) - 0.28 * Smooth((c - 2.9) / 0.08) + 0.12 * Smooth((c - 5.6) / 0.06);
                    p.Pupil = 1 + 0.10 * Wave(t, 3.7);
                    p.Lift = 0.02 * Wave(t, 7.0);
                    p.BrowIn = -0.03 * Pulse(c, 2.9, 0.3, 0.8, 0.5);
                    p.BrowOut = -0.05 * Pulse(c, 2.9, 0.3, 0.8, 0.5);
                    lid = Math.Max(Blink(c, 2.84), Blink(c, 5.5)) + 0.10 * Math.Max(0, p.LookY) * 2;
                    break;
                case EyeDesign.Creepy:
                    // Mira fijo y tiembla; la pupila se encoge de golpe y cada ojo parpadea por su lado.
                    c = Mod(t, 7.0);
                    p.Accent = Pulse(c, 2.2, 0.06, 1.5, 0.7);
                    p.ShakeX = (0.006 + 0.014 * p.Accent) * Wave(t, 0.083);
                    p.ShakeY = (0.005 + 0.010 * p.Accent) * Wave(t, 0.061);
                    p.LookX = 0.55 * Pulse(c, 4.6, 0.05, 0.45, 0.05) - 0.55 * Pulse(c, 5.15, 0.05, 0.45, 0.05);
                    p.Iris = 1 - 0.48 * p.Accent + 0.05 * Wave(t, 1.3);
                    p.Lift = 0.05 * p.Accent;
                    p.Squint = -0.10 * p.Accent;
                    p.LidLeft = Pulse(c, 1.2, 0.16, 0.05, 0.22);
                    p.LidRight = Pulse(c, 1.42, 0.16, 0.05, 0.22);
                    return p;
            }
            p.LidLeft = lid;
            p.LidRight = lid;
            return p;
        }

        // ---------- Dibujo ----------

        /// <summary>Franja de papel a lo ancho de la pantalla, sobre el fondo oscuro, con los dos ojos. Se abre al empezar.</summary>
        public static void DrawScene(IEyeCanvas canvas, EyeDesign design, double w, double h, double t)
        {
            if (design == EyeDesign.Classic || w < 20 || h < 20) return;
            double unit = Math.Min(w * 0.18, h * 0.235);
            double cx = w / 2;
            double cy = h * 0.52;
            double open = Smooth(t / 0.45);
            double half = unit * 1.78 * open;
            if (half < 0.5) return;
            double slant = design == EyeDesign.Heroic || design == EyeDesign.Tsundere ? 0.030
                : design == EyeDesign.Sharp ? 0.045 : design == EyeDesign.Villain ? -0.030 : 0;
            double tip = w * slant;
            double[] band = { -4, cy - half + tip, w + 4, cy - half - tip, w + 4, cy + half - tip, -4, cy + half + tip };
            EyePose pose = Pose(design, t);
            double closed = 1 - Smooth((t - 0.38) / 0.45);
            if (closed > 0)
            {
                pose.LidLeft = Math.Max(pose.LidLeft, closed);
                pose.LidRight = Math.Max(pose.LidRight, closed);
            }

            canvas.PushClip(band);
            canvas.Fill(band, Paper);
            Backdrop(canvas, design, pose, w, cx, cy, unit, t);
            Eyes(canvas, design, pose, cx, cy + unit * 0.16, unit, t);
            Foreground(canvas, design, pose, cx, cy, unit, t);
            canvas.PopClip();
            canvas.Line(new double[] { -4, cy - half + tip, w + 4, cy - half - tip }, unit * 0.045, 0xFFFFFFFF);
            canvas.Line(new double[] { -4, cy + half + tip, w + 4, cy + half - tip }, unit * 0.045, 0xFFFFFFFF);
        }

        /// <summary>Miniatura para el selector: solo los ojos sobre papel.</summary>
        public static void DrawThumb(IEyeCanvas canvas, EyeDesign design, double w, double h, double t)
        {
            if (design == EyeDesign.Classic || w < 8 || h < 8) return;
            canvas.Fill(new double[] { 0, 0, w, 0, w, h, 0, h }, Paper);
            Eyes(canvas, design, Pose(design, t), w / 2, h * 0.58, Math.Min(w / 5.4, h / 3.1), t);
        }

        private static void Eyes(IEyeCanvas canvas, EyeDesign design, EyePose pose, double cx, double cy, double unit, double t)
        {
            DrawEye(canvas, design, pose, cx, cy, unit, -1, t);
            DrawEye(canvas, design, pose, cx, cy, unit, 1, t);
        }

        private sealed class Frame
        {
            public double Cx, Cy, Unit, Lift;
            public int Side;

            /// <summary>De unidades de cara a píxeles. Lift levanta la esquina exterior y deja quieto el lagrimal.</summary>
            public void Put(List<double> list, double x, double y)
            {
                double outer = Clamp01((x - 0.6) / 1.8);
                list.Add(Cx + Side * (x + Math.Abs(Lift) * 0.25 * outer) * Unit);
                list.Add(Cy + (y - Lift * outer) * Unit);
            }
        }

        private static double Cubic(double[] c, int axis, double t)
        {
            double u = 1 - t;
            return u * u * u * c[axis] + 3 * u * u * t * c[axis + 2] + 3 * u * t * t * c[axis + 4] + t * t * t * c[axis + 6];
        }

        /// <summary>Trazo de tinta con grosor variable a lo largo de una cúbica, entre t0 y t1.</summary>
        private static void Brush(IEyeCanvas canvas, Frame f, double[] c, double t0, double t1, double w0, double w1, double w2, uint color)
        {
            List<double> points = new List<double>();
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i <= Steps; i++)
                {
                    double k = pass == 0 ? (double)i / Steps : 1 - (double)i / Steps;
                    double t = Lerp(t0, t1, k);
                    double x = Cubic(c, 0, t), y = Cubic(c, 1, t);
                    double dx = Cubic(c, 0, t + 0.01) - Cubic(c, 0, t - 0.01);
                    double dy = Cubic(c, 1, t + 0.01) - Cubic(c, 1, t - 0.01);
                    double length = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
                    double width = k < 0.5 ? Lerp(w0, w1, Smooth(k * 2)) : Lerp(w1, w2, Smooth(k * 2 - 1));
                    double side = pass == 0 ? 0.5 : -0.5;
                    f.Put(points, x + dy / length * width * side, y - dx / length * width * side);
                }
            }
            canvas.Fill(points.ToArray(), color);
        }

        /// <summary>Remate redondo, para que los trazos gruesos no queden cortados en seco.</summary>
        private static void Cap(IEyeCanvas canvas, Frame f, double x, double y, double width)
        {
            List<double> center = new List<double>();
            f.Put(center, x, y);
            canvas.Ellipse(center[0], center[1], width / 2 * f.Unit, width / 2 * f.Unit, Ink);
        }

        private static void Spike(IEyeCanvas canvas, Frame f, double x, double y, double dx, double dy, double width)
        {
            double length = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
            double nx = -dy / length * width / 2, ny = dx / length * width / 2;
            List<double> points = new List<double>();
            for (int i = 0; i <= 8; i++) SpikePoint(f, points, x, y, dx, dy, nx, ny, i / 8.0, 1);
            for (int i = 8; i >= 0; i--) SpikePoint(f, points, x, y, dx, dy, nx, ny, i / 8.0, -1);
            canvas.Fill(points.ToArray(), Ink);
        }

        private static void SpikePoint(Frame f, List<double> points, double x, double y, double dx, double dy, double nx, double ny, double k, int side)
        {
            // Pestaña curva: nace gruesa y termina en punta.
            double bend = k * (1 - k) * 0.35;
            double thick = (1 - k) * side;
            f.Put(points, x + dx * k + dy * bend * 0.6 + nx * thick, y + dy * k + Math.Abs(dx) * bend + ny * thick);
        }

        private static double[] Oval(double cx, double cy, double rx, double ry)
        {
            double[] points = new double[96];
            for (int i = 0; i < 48; i++)
            {
                double a = i * Math.PI / 24;
                points[i * 2] = cx + Math.Cos(a) * rx;
                points[i * 2 + 1] = cy + Math.Sin(a) * ry;
            }
            return points;
        }

        private static uint Fade(uint color, double alpha)
        {
            uint a = (uint)Math.Floor((color >> 24) * Clamp01(alpha) + 0.5);
            return (color & 0x00FFFFFF) | (a << 24);
        }

        private static void DrawEye(IEyeCanvas canvas, EyeDesign design, EyePose pose, double cx, double cy, double unit, int side, double t)
        {
            EyeSpec spec = Spec(design);
            double lid = Clamp01(side < 0 ? pose.LidLeft : pose.LidRight);
            double wide = Math.Min(0, side < 0 ? pose.LidLeft : pose.LidRight);
            Frame f = new Frame { Cx = cx + pose.ShakeX * unit, Cy = cy + pose.ShakeY * unit, Unit = unit, Lift = pose.Lift, Side = side };

            // El párpado de arriba baja hasta casi tocar el de abajo; el de abajo sube un poco.
            double[] upper = new double[8];
            double[] lower = new double[8];
            for (int i = 0; i < 4; i++)
            {
                int back = 3 - i;
                bool inside = i == 1 || i == 2;
                lower[i * 2] = spec.Lower[i * 2];
                lower[i * 2 + 1] = spec.Lower[i * 2 + 1] - (inside ? pose.Squint * 0.75 + lid * 0.10 : 0);
                double shutX = spec.Lower[back * 2];
                double shutY = spec.Lower[back * 2 + 1] - (inside ? 0.10 : 0);
                upper[i * 2] = Lerp(spec.Upper[i * 2], shutX, lid);
                upper[i * 2 + 1] = Lerp(spec.Upper[i * 2 + 1] + (inside ? wide : 0), shutY, lid);
            }

            if (pose.Blush > 0) Blush(canvas, design, f, pose.Blush);

            List<double> opening = new List<double>();
            for (int i = 0; i <= Steps; i++) f.Put(opening, Cubic(upper, 0, (double)i / Steps), Cubic(upper, 1, (double)i / Steps));
            for (int i = 1; i < Steps; i++) f.Put(opening, Cubic(lower, 0, (double)i / Steps), Cubic(lower, 1, (double)i / Steps));
            double[] shape = opening.ToArray();

            if (lid < 0.985)
            {
                canvas.PushClip(shape);
                canvas.Fill(shape, White);
                if (design == EyeDesign.Creepy) Veins(canvas, f, pose, unit);
                double ix = f.Cx + side * spec.Iris[0] * unit + pose.LookX * unit * 0.42;
                double iy = f.Cy + (spec.Iris[1] - pose.Lift * 0.35 + pose.LookY * 0.30) * unit;
                DrawIris(canvas, design, pose, ix, iy, spec.Iris[2] * pose.Iris * unit, spec.Iris[3] * pose.Iris * unit, spec.Iris[4] * pose.Pupil, t);
                // Sombra del párpado sobre el ojo.
                double shade = design == EyeDesign.Creepy ? 0.10 : 0.22;
                Brush(canvas, f, upper, 0, 1, spec.UpperInk[0] + 0.10, spec.UpperInk[1] + 0.20, spec.UpperInk[2] + 0.12, Fade(Ink, shade));
                canvas.PopClip();
            }

            if (design == EyeDesign.Realistic || design == EyeDesign.Creepy)
            {
                // Lagrimal.
                double tx = spec.Upper[0], ty = spec.Upper[1];
                Brush(canvas, f, new double[] { tx + 0.10, ty - 0.08, tx - 0.02, ty - 0.02, tx - 0.10, ty + 0.03, tx - 0.09, ty + 0.06 }, 0, 1, 0.01, 0.025, 0.02, Ink);
                Brush(canvas, f, new double[] { tx - 0.09, ty + 0.06, tx - 0.04, ty + 0.08, tx + 0.04, ty + 0.06, tx + 0.12, ty + 0.07 }, 0, 1, 0.02, 0.022, 0.01, Ink);
            }

            // Línea de abajo y sus pestañas.
            Brush(canvas, f, lower, spec.LowerInk[0], spec.LowerInk[1], spec.LowerInk[2] * 0.6, spec.LowerInk[2], spec.LowerInk[2] * 0.2, Ink);
            for (int i = 0; i + 3 < spec.LowerLashes.Length; i += 4)
                Spike(canvas, f, Cubic(lower, 0, spec.LowerLashes[i]), Cubic(lower, 1, spec.LowerLashes[i]), spec.LowerLashes[i + 1], spec.LowerLashes[i + 2], spec.LowerLashes[i + 3]);

            // Línea de arriba, punta y pestañas; al cerrar, las pestañas caen.
            Brush(canvas, f, upper, 0, 1, spec.UpperInk[0], spec.UpperInk[1], spec.UpperInk[2], Ink);
            Cap(canvas, f, upper[6], upper[7], spec.UpperInk[2]);
            if (spec.Wing != null)
            {
                double ox = upper[6], oy = upper[7];
                double wingY = Lerp(spec.Wing[1] - oy, Math.Abs(spec.Wing[1] - oy) * 0.25, lid);
                Spike(canvas, f, ox - 0.02, oy, spec.Wing[0] - ox + 0.02, wingY, spec.UpperInk[2]);
            }
            for (int i = 0; i + 3 < spec.Lashes.Length; i += 4)
            {
                double dy = spec.Lashes[i + 2];
                if (dy < 0) dy = Lerp(dy, -dy * 0.8, lid);
                Spike(canvas, f, Cubic(upper, 0, spec.Lashes[i]), Cubic(upper, 1, spec.Lashes[i]), spec.Lashes[i + 1], dy, spec.Lashes[i + 3]);
            }

            // Pliegues: los de encima del ojo bajan un poco con el párpado.
            foreach (double[] fold in spec.Folds)
            {
                double[] moved = (double[])fold.Clone();
                bool above = fold[1] < 0 && fold[0] > 0.6;
                for (int i = 1; i < 8; i += 2) moved[i] += above ? lid * 0.10 : -pose.Squint * 0.25;
                Brush(canvas, f, moved, 0, 1, fold[8] * 0.15, fold[8], fold[8] * 0.15, Ink);
            }

            if (spec.Brow != null) Brow(canvas, design, spec, pose, f, lid);
        }

        private static void Brow(IEyeCanvas canvas, EyeDesign design, EyeSpec spec, EyePose pose, Frame f, double lid)
        {
            double[] brow = new double[8];
            for (int i = 0; i < 4; i++)
            {
                brow[i * 2] = spec.Brow[i * 2];
                brow[i * 2 + 1] = spec.Brow[i * 2 + 1] + Lerp(pose.BrowIn, pose.BrowOut, i / 3.0) + lid * 0.05;
            }
            Brush(canvas, f, brow, 0, 1, spec.Brow[8], spec.Brow[9], spec.Brow[10], Ink);
            Cap(canvas, f, brow[0], brow[1], spec.Brow[8]);
            if (design != EyeDesign.Realistic) return;
            // Pelos sueltos en los bordes de la ceja.
            for (int i = 0; i < 22; i++)
            {
                double k = 0.02 + i * 0.041;
                double x = Cubic(brow, 0, k), y = Cubic(brow, 1, k);
                double up = i % 2 == 0 ? -1 : 0.6;
                Spike(canvas, f, x, y + up * 0.05, 0.12 + 0.05 * Noise(i), (k < 0.6 ? -0.09 : 0.05) + up * 0.04, 0.035);
            }
        }

        private static void Blush(IEyeCanvas canvas, EyeDesign design, Frame f, double amount)
        {
            bool strong = design == EyeDesign.Tsundere;
            double bx = 1.42, by = strong ? 0.88 : 0.98;
            List<double> center = new List<double>();
            f.Put(center, bx, by);
            canvas.Glow(center[0], center[1], f.Unit * (strong ? 0.80 : 0.62), f.Unit * (strong ? 0.42 : 0.28), Fade(Rose, (strong ? 0.75 : 0.60) * amount));
            for (int i = 0; i < 5; i++)
            {
                double x = bx - 0.34 + i * 0.16;
                // Rayitas siempre inclinadas hacia el mismo lado, como en el manga.
                double px = f.Cx + f.Side * x * f.Unit, py = center[1];
                canvas.Line(new double[] { px - 0.05 * f.Unit, py + 0.08 * f.Unit, px + 0.06 * f.Unit, py - 0.08 * f.Unit }, f.Unit * 0.018, Fade(strong ? Ink : Rose, 0.35 + 0.55 * amount));
            }
        }

        private static void Veins(IEyeCanvas canvas, Frame f, EyePose pose, double unit)
        {
            double cx = f.Cx + f.Side * 1.40 * unit, cy = f.Cy;
            for (int i = 0; i < 11; i++)
            {
                double a = i * 2 * Math.PI / 11 + 0.25;
                double reach = 0.30 + 0.16 * Noise(i + 40) - 0.10 * pose.Accent;
                double[] vein = new double[10];
                for (int k = 0; k < 5; k++)
                {
                    double r = Lerp(0.80, reach, k / 4.0);
                    double bend = a + (Noise(i * 7 + k) - 0.5) * 0.34;
                    vein[k * 2] = cx + Math.Cos(bend) * r * unit;
                    vein[k * 2 + 1] = cy + Math.Sin(bend) * r * 0.90 * unit;
                }
                canvas.Line(vein, unit * (0.014 + 0.010 * pose.Accent), Fade(0xFFA01822, 0.45 + 0.45 * pose.Accent));
                double fork = a + 0.22;
                canvas.Line(new double[] { vein[4], vein[5], cx + Math.Cos(fork) * (reach + 0.10) * unit, cy + Math.Sin(fork) * (reach + 0.10) * 0.90 * unit }, unit * 0.011, Fade(0xFFA01822, 0.35 + 0.45 * pose.Accent));
            }
        }

        private static void DrawIris(IEyeCanvas canvas, EyeDesign design, EyePose pose, double x, double y, double rx, double ry, double pupil, double t)
        {
            if (design == EyeDesign.Creepy)
            {
                canvas.Ellipse(x, y, rx, ry, Ink);
                return;
            }
            double[] disc = Oval(x, y, rx, ry);
            canvas.Fill(disc, Ink);
            double[] inner = Oval(x, y, rx * 0.90, ry * 0.91);
            canvas.PushClip(inner);
            switch (design)
            {
                case EyeDesign.Villain:
                    canvas.FillVertical(inner, y - ry, 0xFFB9B9B9, y + ry, 0xFFF4F4F4);
                    canvas.Ellipse(x, y, rx * pupil * 0.55, ry * 0.62, Ink);
                    canvas.Ellipse(x - rx * 0.36, y - ry * 0.10, rx * 0.12, ry * 0.12, White);
                    break;
                case EyeDesign.Ethereal:
                    canvas.FillVertical(inner, y - ry, 0xFF6E6E74, y + ry, 0xFFF2F2F6);
                    canvas.Glow(x, y + ry * 0.35, rx * 0.95, ry * 0.75, Fade(White, 0.45 + 0.55 * pose.Accent));
                    canvas.Ellipse(x, y, rx * pupil, ry * pupil, 0x70808088);
                    canvas.Ellipse(x, y + ry * 0.06, rx * pupil * 0.62, ry * pupil * 0.62, Fade(White, 0.35 + 0.40 * pose.Accent));
                    canvas.Ellipse(x - rx * 0.38, y - ry * 0.34, rx * 0.24, ry * 0.17, 0xE6FFFFFF);
                    canvas.Ellipse(x + rx * 0.40, y + ry * 0.38, rx * 0.10, ry * 0.10, 0xE6FFFFFF);
                    break;
                case EyeDesign.Realistic:
                    canvas.FillVertical(inner, y - ry, 0xFF8A8A8A, y + ry, 0xFFC4C4C4);
                    for (int i = 0; i < 56; i++)
                    {
                        double a = i * 2 * Math.PI / 56 + 0.05 * Noise(i);
                        double r0 = pupil + 0.03, r1 = 0.62 + 0.30 * Noise(i + 90);
                        canvas.Line(new double[] { x + Math.Cos(a) * rx * r0, y + Math.Sin(a) * ry * r0, x + Math.Cos(a) * rx * r1, y + Math.Sin(a) * ry * r1 }, rx * 0.022, i % 3 == 0 ? 0xB0FFFFFF : 0xA0202020);
                    }
                    canvas.Ellipse(x, y, rx * pupil, ry * pupil, Ink);
                    canvas.Ellipse(x - rx * 0.30, y - ry * 0.32, rx * 0.17, ry * 0.15, White);
                    canvas.Ellipse(x + rx * 0.30, y + ry * 0.34, rx * 0.07, ry * 0.07, 0xB0FFFFFF);
                    break;
                default:
                    AnimeIris(canvas, design, pose, inner, x, y, rx, ry, pupil, t);
                    break;
            }
            canvas.PopClip();
        }

        private static void AnimeIris(IEyeCanvas canvas, EyeDesign design, EyePose pose, double[] inner, double x, double y, double rx, double ry, double pupil, double t)
        {
            bool moe = design == EyeDesign.Moe;
            canvas.FillVertical(inner, y - ry * 0.75, 0xFF1A1A1A, y + ry, moe ? 0xFFDADADA : 0xFFEDEDED);
            // Trama de rayas en la mitad de abajo.
            for (int i = 0; i < 15; i++)
            {
                double a = Math.PI * (0.06 + 0.88 * i / 14.0);
                double r1 = 0.78 + 0.10 * Noise(i + 12);
                canvas.Line(new double[] { x + Math.Cos(a) * rx * 0.52, y + Math.Sin(a) * ry * 0.52, x + Math.Cos(a) * rx * r1, y + Math.Sin(a) * ry * r1 }, rx * 0.022, 0x90202020);
            }
            canvas.Ellipse(x, y + ry * 0.02, rx * pupil, ry * pupil, 0xFF0A0A0A);
            double wobble = Wave(t, 1.1) * (moe ? 0.035 : 0.012);
            if (moe)
            {
                canvas.Ellipse(x - rx * (0.36 + wobble), y - ry * (0.40 - wobble), rx * 0.36, ry * 0.27, White);
                canvas.Ellipse(x + rx * (0.42 + wobble), y + ry * (0.46 + wobble), rx * 0.20, ry * 0.16, White);
                canvas.Ellipse(x + rx * 0.30, y - ry * (0.40 + wobble), rx * 0.08, ry * 0.06, White);
                canvas.Ellipse(x - rx * 0.06, y - ry * (0.06 - wobble), rx * 0.09, ry * 0.07, White);
                Star(canvas, x + rx * 0.02, y + ry * 0.62, rx * (0.16 + 0.12 * pose.Accent + wobble), White);
                return;
            }
            double lazy = design == EyeDesign.Lazy ? 0.6 : 1;
            canvas.Ellipse(x - rx * (0.42 + wobble), y - ry * 0.36, rx * 0.25 * lazy, ry * 0.21 * lazy, White);
            canvas.Ellipse(x + rx * 0.44, y + ry * (0.44 + wobble), rx * 0.12, ry * 0.11, White);
            if (design == EyeDesign.Heroic && pose.Accent > 0.01) Star(canvas, x - rx * 0.42, y - ry * 0.36, rx * 0.62 * pose.Accent, White);
        }

        /// <summary>Destello de cuatro puntas.</summary>
        private static void Star(IEyeCanvas canvas, double x, double y, double r, uint color)
        {
            double[] points = new double[16];
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4;
                double d = i % 2 == 0 ? r : r * 0.20;
                points[i * 2] = x + Math.Cos(a) * d;
                points[i * 2 + 1] = y + Math.Sin(a) * d;
            }
            canvas.Fill(points, color);
        }

        private static void Backdrop(IEyeCanvas canvas, EyeDesign design, EyePose pose, double w, double cx, double cy, double unit, double t)
        {
            double top = cy - unit * 1.9, bottom = cy + unit * 1.9;
            double[] all = { -4, top - w * 0.05, w + 4, top - w * 0.05, w + 4, bottom + w * 0.05, -4, bottom + w * 0.05 };
            switch (design)
            {
                case EyeDesign.Heroic:
                    // Líneas de velocidad desde los bordes.
                    int beat = (int)Math.Floor(t * 12);
                    for (int i = 0; i < 44; i++)
                    {
                        bool left = i % 2 == 0;
                        double y = Lerp(top, bottom, (i + 0.5) / 44);
                        double reach = Math.Max(0, w / 2 - unit * 2.55) * (0.25 + 0.75 * Noise(i * 3 + beat * 17)) * (0.45 + 0.55 * pose.Accent);
                        double thick = unit * (0.012 + 0.030 * Noise(i + 200));
                        double x0 = left ? -4 : w + 4, x1 = left ? reach : w - reach;
                        canvas.Fill(new double[] { x0, y - thick, x1, y, x0, y + thick }, Ink);
                    }
                    break;
                case EyeDesign.Villain:
                    canvas.FillVertical(all, top, 0x90000000, cy + unit * 0.2, 0x00000000);
                    canvas.FillVertical(all, cy, 0x00000000, bottom, 0x50000000);
                    break;
                case EyeDesign.Moe:
                    canvas.Glow(cx, cy, w * 0.55, unit * 2.2, 0x38F29CB0);
                    for (int i = 0; i < 18; i++)
                    {
                        double x = w * Noise(i + 300);
                        if (Math.Abs(x - cx) < unit * 2.5) continue;
                        double y = Lerp(bottom, top, Mod(Noise(i + 330) + t * (0.03 + 0.04 * Noise(i + 360)), 1));
                        double twinkle = 0.5 + 0.5 * Wave(t + i, 1.4 + Noise(i));
                        Star(canvas, x, y, unit * (0.06 + 0.16 * Noise(i + 390)) * (0.4 + 0.6 * twinkle), 0xFFEE8FA4);
                    }
                    break;
                case EyeDesign.Sharp:
                    // Destello que cruza la franja con el golpe de mirada.
                    double sweep = Mod(t, 6.0);
                    double pass = (sweep - 2.68) / 0.42;
                    if (pass > 0 && pass < 1)
                    {
                        double x = Lerp(-unit, w + unit, pass);
                        canvas.Fill(new double[] { x - unit * 0.9, bottom + unit, x + unit * 0.3, top - unit, x + unit * 0.9, top - unit, x - unit * 0.3, bottom + unit }, 0x38000000);
                        canvas.Fill(new double[] { x + unit * 0.05, bottom + unit, x + unit * 1.25, top - unit, x + unit * 1.33, top - unit, x + unit * 0.13, bottom + unit }, 0xA0000000);
                    }
                    break;
                case EyeDesign.Tsundere:
                    canvas.Glow(cx, cy + unit * 0.8, unit * 4.0, unit * 1.6, Fade(0xFFF29CA6, 0.34 * pose.Blush));
                    break;
                case EyeDesign.Lazy:
                    canvas.FillVertical(all, top, Fade(0xFF20242E, 0.10 + 0.40 * pose.Accent), bottom, Fade(0xFF20242E, 0.02 + 0.16 * pose.Accent));
                    break;
                case EyeDesign.Ethereal:
                    canvas.Glow(cx, cy, w * 0.60, unit * 2.4, Fade(0xFFA9B6D8, 0.30 + 0.25 * pose.Accent));
                    for (int i = 0; i < 26; i++)
                    {
                        double life = Mod(Noise(i + 500) + t * (0.025 + 0.035 * Noise(i + 530)), 1);
                        double x = w * Noise(i + 560) + unit * 0.12 * Wave(t + i * 1.7, 5.0);
                        double r = unit * (0.03 + 0.07 * Noise(i + 590));
                        canvas.Glow(x, Lerp(bottom, top, life), r * 2.6, r * 2.6, Fade(White, Math.Sin(life * Math.PI)));
                        canvas.Ellipse(x, Lerp(bottom, top, life), r * 0.45, r * 0.45, Fade(0xFF8C9AC0, 0.8 * Math.Sin(life * Math.PI)));
                    }
                    break;
                case EyeDesign.Creepy:
                    double dark = 0.55 + 0.35 * pose.Accent;
                    canvas.FillVertical(all, top, Fade(0xFF000000, dark), cy - unit * 0.7, 0x00000000);
                    canvas.FillVertical(all, cy + unit * 0.8, 0x00000000, bottom, Fade(0xFF000000, dark));
                    int jump = (int)Math.Floor(t * 8);
                    for (int i = 0; i < 60; i++)
                    {
                        bool left = i % 2 == 0;
                        double y = Lerp(top, bottom, (i + 0.5) / 60);
                        double reach = Math.Max(0, w / 2 - unit * 2.6) * (0.20 + 0.70 * Noise(i * 5 + jump * 13)) * (0.55 + 0.45 * pose.Accent);
                        double x0 = left ? -4 : w + 4, x1 = left ? reach : w - reach;
                        double mid = (x0 + x1) / 2, off = unit * 0.10 * (Noise(i + jump * 7) - 0.5);
                        canvas.Line(new double[] { x0, y, mid, y + off, x1, y - off }, unit * 0.014, 0xC0000000);
                    }
                    break;
            }
        }

        private static void Foreground(IEyeCanvas canvas, EyeDesign design, EyePose pose, double cx, double cy, double unit, double t)
        {
            if (design == EyeDesign.Tsundere && pose.Accent > 0.02)
            {
                // Vena de enfado.
                double s = unit * 0.30 * (0.85 + 0.15 * Wave(t, 0.45)) * pose.Accent;
                double x = cx + unit * 2.62, y = cy - unit * 1.02;
                for (int q = 0; q < 4; q++)
                {
                    double sx = q % 2 == 0 ? 1 : -1, sy = q < 2 ? 1 : -1;
                    double[] arc = new double[22];
                    for (int i = 0; i <= 10; i++)
                    {
                        double k = i / 10.0;
                        arc[i * 2] = x + sx * s * (0.22 + 0.78 * k * k);
                        arc[i * 2 + 1] = y + sy * s * (0.22 + 0.78 * (1 - k) * (1 - k));
                    }
                    canvas.Line(arc, unit * 0.055, 0xFFD23A48);
                }
            }
            if (design == EyeDesign.Lazy)
            {
                // Zzz mientras se le cierran los ojos.
                double c = Mod(t, 9.0);
                for (int i = 0; i < 3; i++)
                {
                    double life = (c - 5.0 - i * 0.45) / 1.7;
                    if (life <= 0 || life >= 1) continue;
                    double s = unit * (0.13 + 0.06 * i) * (0.6 + 0.4 * life);
                    double x = cx + unit * (2.45 + 0.22 * i + 0.25 * life) + unit * 0.05 * Wave(t + i, 1.2);
                    double y = cy - unit * (0.35 + 0.28 * i + 0.45 * life);
                    canvas.Line(new double[] { x - s, y - s, x + s, y - s, x - s, y + s, x + s, y + s }, unit * 0.045, Fade(Ink, Math.Sin(life * Math.PI)));
                }
            }
        }
    }
}
