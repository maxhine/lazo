using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lazo;

/// <summary>Dibuja los ojos del Descanso Visual y su selector fuera de pantalla: no abre ventanas ni toca los ajustes guardados.</summary>
internal static class EyesSmoke
{
    private static int[] Render(FrameworkElement element, int w, int h, string file)
    {
        element.Measure(new Size(w, h));
        element.Arrange(new Rect(0, 0, w, h));
        element.UpdateLayout();
        RenderTargetBitmap bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        PngBitmapEncoder encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (FileStream stream = File.Create(file)) encoder.Save(stream);
        int[] pixels = new int[w * h];
        bitmap.CopyPixels(pixels, w * 4, 0);
        return pixels;
    }

    private static void Check(bool condition, string text)
    {
        if (!condition) throw new Exception(text);
        Console.WriteLine("OK    " + text);
    }

    private static void Set(string property, object value)
    {
        typeof(EyeCareService).GetField("<" + property + ">k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(EyeCareService.Instance, value);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string folder = args[0];
            Directory.CreateDirectory(folder);
            Theme.Override = ThemeKind.Dark;
            Theme.Load();
            foreach (EyeDesign design in Enum.GetValues(typeof(EyeDesign)))
            {
                Check(EyeArt.Parse(EyeArt.Key(design)) == design, EyeArt.Name(design) + ": se guarda y se recupera");
                if (design == EyeDesign.Classic) continue;
                EyeArtView view = new EyeArtView(design);
                view.Time = EyeArt.Spec(design).Thumb;
                int[] still = Render(view, 1280, 620, Path.Combine(folder, "ojos-" + EyeArt.Key(design) + ".png"));
                int light = 0, dark = 0;
                foreach (int p in still)
                {
                    if ((p & 0xFF) > 0xC0) light++;
                    else if (((uint)p >> 24) == 255 && (p & 0xFF) < 0x20) dark++;
                }
                Check(light > still.Length / 10 && dark > still.Length / 200, EyeArt.Name(design) + ": se ven los ojos");
                view.Time = EyeArt.Spec(design).Thumb + 1.9;
                int[] moved = Render(view, 1280, 620, Path.Combine(folder, "ojos-" + EyeArt.Key(design) + "-2.png"));
                int different = 0;
                for (int i = 0; i < still.Length; i++) if (still[i] != moved[i]) different++;
                Check(different > 200, EyeArt.Name(design) + ": se mueven");
            }

            Set("RestStyle", EyeCareRestStyle.Eyes);
            Set("Eyes", EyeDesign.Moe);
            Border back = new Border { Background = Theme.CardSurface, Padding = new Thickness(12), Child = new EyeCareCardView() };
            Render(back, 340, 720, Path.Combine(folder, "selector.png"));
            Check(CountThumbs(back) == Enum.GetValues(typeof(EyeDesign)).Length, "el selector ofrece todos los ojos");
            Set("RestStyle", EyeCareRestStyle.Notice);
            back.Child = new EyeCareCardView();
            Render(back, 340, 720, Path.Combine(folder, "selector-notificacion.png"));
            Check(CountThumbs(back) == 0, "con Notificación no aparece el selector");
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine("FALLO " + error);
            return 1;
        }
    }

    private static int CountThumbs(DependencyObject root)
    {
        int count = root is EyeThumb ? 1 : 0;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) count += CountThumbs(VisualTreeHelper.GetChild(root, i));
        return count;
    }
}
