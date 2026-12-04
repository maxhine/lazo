using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Lazo
{
    internal sealed partial class MainWindow
    {
        private sealed class TpsFile
        {
            public string Path, Name, Error;
            public TpsObservation Observation;
        }

        private readonly List<TpsFile> _tpsFiles = new List<TpsFile>();
        private readonly List<string> _tpsWritten = new List<string>();
        private string _tpsFolder, _tpsStatus;
        private bool _tpsSaving, _tpsUtc, _tpsClosed;
        private CancellationTokenSource _tpsAnalysis;
        private Task<TpsObservation> _tpsCurrent;
        private Task<List<string>> _tpsWrite;
        private bool TpsBusy { get { return _tpsAnalysis != null || _tpsSaving; } }

        private UIElement TpsTool()
        {
            StackPanel panel = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            panel.Children.Add(Theme.Text("Observaciones GNSS de Topcon", 16, Theme.Ink, FontWeights.SemiBold));
            panel.Children.Add(FileDrop("Arrastra aquí archivos .tps", TpsBusy || _preview, IsTps, PickTpsFiles, AddTpsFiles));

            TpsFile[] ready = _tpsFiles.Where(f => f.Observation != null).ToArray();
            if (ready.Length > 0)
            {
                if (ready.All(f => f.Observation.Summary.LeapSeconds > 0))
                    panel.Children.Add(TpsButton(_tpsUtc ? "Ver hora GPS" : "Ver hora UTC", () => { _tpsUtc = !_tpsUtc; RefreshToolsCard(); }, true));
                if (ready.Length > 1) panel.Children.Add(TpsTimeline(ready));
            }
            foreach (TpsFile file in _tpsFiles) panel.Children.Add(TpsFileCard(file));
            if (_tpsFiles.Count > 0)
            {
                panel.Children.Add(TpsText(_tpsFolder ?? "Los RINEX se guardarán junto a cada archivo .tps."));
                WrapPanel actions = new WrapPanel();
                actions.Children.Add(TpsButton("Elegir carpeta", PickTpsFolder, !TpsBusy));
                if (_tpsFolder != null)
                    actions.Children.Add(TpsButton("Usar carpeta de cada TPS", () => { _tpsFolder = null; RefreshToolsCard(); }, !TpsBusy));
                if (_tpsAnalysis != null)
                    actions.Children.Add(TpsButton("Cancelar análisis", () => _tpsAnalysis.Cancel(), !_tpsAnalysis.IsCancellationRequested));
                else
                    actions.Children.Add(TpsButton("Analizar", AnalyzeTps, !TpsBusy));
                actions.Children.Add(TpsButton("Guardar RINEX", SaveTps, !TpsBusy && ready.Length > 0, true));
                if (_tpsWritten.Count > 0)
                    actions.Children.Add(TpsButton("Mostrar en carpeta", () => RevealCloud(_tpsWritten[0]), !TpsBusy));
                panel.Children.Add(actions);
            }
            if (!string.IsNullOrEmpty(_tpsStatus)) panel.Children.Add(TpsText(_tpsStatus));
            return panel;
        }

        private TextBlock TpsText(string text)
        {
            TextBlock label = Theme.Text(text, 12, Theme.Muted);
            label.TextWrapping = TextWrapping.Wrap;
            label.Margin = new Thickness(0, 4, 0, 4);
            return label;
        }

        private Button TpsButton(string label, Action action, bool enabled, bool primary = false)
        {
            Button button = Theme.Button(label, primary);
            button.Margin = new Thickness(0, 4, 8, 4);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.IsEnabled = enabled;
            button.Click += (s, e) => action();
            return button;
        }

        private UIElement TpsFileCard(TpsFile file)
        {
            StackPanel body = new StackPanel();
            DockPanel heading = new DockPanel();
            Button remove = IconButton("close", () =>
            {
                if (file.Observation != null) file.Observation.Dispose();
                _tpsFiles.Remove(file);
                _tpsStatus = null;
                _tpsWritten.Clear();
                RefreshToolsCard();
            });
            remove.IsEnabled = !TpsBusy;
            remove.ToolTip = "Quitar archivo";
            DockPanel.SetDock(remove, Dock.Right);
            heading.Children.Add(remove);
            TextBlock name = Theme.Text(Path.GetFileName(file.Path), 13, Theme.Ink, FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.ToolTip = file.Path;
            heading.Children.Add(name);
            body.Children.Add(heading);
            if (file.Error != null) body.Children.Add(TpsText(file.Error));
            if (file.Observation == null && file.Error == null) body.Children.Add(TpsText("Pendiente de análisis"));
            if (file.Observation != null)
            {
                RinexSummary obs = file.Observation.Summary;
                body.Children.Add(TpsText(TpsTime(obs.First, obs) + " → " + TpsTime(obs.Last, obs)
                    + " " + (_tpsUtc && obs.LeapSeconds > 0 ? "UTC" : "GPS")
                    + "  ·  " + ConversionReport.Duration(obs.Last - obs.First)));
                body.Children.Add(TpsText(string.Format("{0:N0} épocas{1}  ·  Intervalo: {2}  ·  {3:N0} huecos ({4:0.###} s)",
                    obs.Epochs, obs.Expected > 0 ? " de " + obs.Expected.ToString("N0") : "",
                    obs.Interval > 0 ? obs.Interval.ToString("0.###") + " s" : "sin dato", obs.Gaps, obs.MissingSeconds)));
                string details = string.Join("  ·  ", new[] { obs.Marker, obs.Receiver, obs.Antenna }.Where(x => x.Length > 0));
                if (details.Length > 0) body.Children.Add(TpsText(details));
                body.Children.Add(TpsText("Nombre de salida (" + string.Join(", ", file.Observation.Outputs.Select(Path.GetExtension).Distinct(StringComparer.OrdinalIgnoreCase)) + ")"));
                TextBox output = new TextBox { Text = file.Name, IsEnabled = !TpsBusy, Padding = new Thickness(6), Background = Theme.SoftSurface, Foreground = Theme.Ink, CaretBrush = Theme.Ink, BorderBrush = Theme.Line };
                output.TextChanged += (s, e) => file.Name = output.Text;
                body.Children.Add(output);
            }
            return new Border { Background = Theme.SoftSurface, CornerRadius = new CornerRadius(10), Padding = new Thickness(10), Margin = new Thickness(0, 8, 0, 2), Child = body };
        }

        private string TpsTime(DateTime time, RinexSummary obs)
        {
            return (_tpsUtc && obs.LeapSeconds > 0 ? time.AddSeconds(-obs.LeapSeconds) : time).ToString("yyyy-MM-dd HH:mm:ss");
        }

        private UIElement TpsTimeline(TpsFile[] files)
        {
            StackPanel panel = new StackPanel { Margin = new Thickness(0, 12, 0, 2) };
            bool utc = _tpsUtc && files.All(f => f.Observation.Summary.LeapSeconds > 0);
            var spans = files.Select(f => new
            {
                Label = Path.GetFileName(f.Path),
                Start = f.Observation.Summary.First.AddSeconds(utc ? -f.Observation.Summary.LeapSeconds : 0),
                End = f.Observation.Summary.Last.AddSeconds(utc ? -f.Observation.Summary.LeapSeconds : 0)
            }).ToArray();
            DateTime start = spans.Min(x => x.Start), end = spans.Max(x => x.End);
            DateTime commonStart = spans.Max(x => x.Start), commonEnd = spans.Min(x => x.End);
            double seconds = Math.Max(1, (end - start).TotalSeconds);
            string zone = utc ? "UTC" : "GPS";
            panel.Children.Add(Theme.Text("Línea de tiempo (" + zone + ")", 13, Theme.Ink, FontWeights.SemiBold));
            panel.Children.Add(TpsText(start.ToString("yyyy-MM-dd HH:mm:ss") + " → " + end.ToString("yyyy-MM-dd HH:mm:ss")));
            panel.Children.Add(TpsText(commonEnd > commonStart
                ? "Intervalo común: " + commonStart.ToString("yyyy-MM-dd HH:mm:ss") + " → " + commonEnd.ToString("yyyy-MM-dd HH:mm:ss")
                : "Los intervalos de observación no se superponen."));
            foreach (var span in spans)
            {
                panel.Children.Add(TpsText(span.Label));
                Canvas track = new Canvas { Height = 9, Background = Theme.SoftSurface, ClipToBounds = true, ToolTip = span.Start.ToString("yyyy-MM-dd HH:mm:ss") + " → " + span.End.ToString("yyyy-MM-dd HH:mm:ss") + " " + zone };
                Border bar = new Border { Height = 9, Background = Theme.SelectionFill, CornerRadius = new CornerRadius(3) };
                track.Children.Add(bar);
                track.SizeChanged += (s, e) =>
                {
                    double scale = track.ActualWidth / seconds;
                    Canvas.SetLeft(bar, Math.Min(Math.Max(0, track.ActualWidth - 2), (span.Start - start).TotalSeconds * scale));
                    bar.Width = Math.Max(2, (span.End - span.Start).TotalSeconds * scale);
                };
                panel.Children.Add(track);
            }
            return panel;
        }

        private static bool IsTps(string path)
        {
            return string.Equals(Path.GetExtension(path), ".tps", StringComparison.OrdinalIgnoreCase) && File.Exists(path);
        }

        private void PickTpsFiles()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Elige observaciones GNSS", Filter = "Observaciones Topcon (*.tps)|*.tps", Multiselect = true };
            if (dialog.ShowDialog(this) == true) AddTpsFiles(dialog.FileNames);
        }

        private void AddTpsFiles(IEnumerable<string> files)
        {
            int count = _tpsFiles.Count;
            foreach (string path in files.Where(IsTps))
            {
                if (!_tpsFiles.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
                    _tpsFiles.Add(new TpsFile { Path = path, Name = Path.GetFileNameWithoutExtension(path) });
            }
            if (_tpsFiles.Count == count) { ShowToast("Elige archivos .tps que todavía no estén en la lista."); return; }
            AnalyzeTpsFiles(_tpsFiles.Skip(count).ToArray());
        }

        private void PickTpsFolder()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = "Elige dónde guardar los archivos RINEX", SelectedPath = _tpsFolder ?? Path.GetDirectoryName(_tpsFiles[0].Path) })
            {
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                _tpsFolder = dialog.SelectedPath;
                RefreshToolsCard();
            }
        }

        private void AnalyzeTps() { AnalyzeTpsFiles(_tpsFiles.ToArray()); }

        private async void AnalyzeTpsFiles(TpsFile[] files)
        {
            if (TpsBusy || files.Length == 0) { RefreshToolsCard(); return; }
            _tpsWritten.Clear();
            using (var analysis = new CancellationTokenSource())
            {
                _tpsAnalysis = analysis;
                try
                {
                    foreach (TpsFile file in files)
                    {
                        if (file.Observation != null) file.Observation.Dispose();
                        file.Observation = null;
                        file.Error = null;
                        _tpsStatus = "Analizando " + Path.GetFileName(file.Path) + "…";
                        RefreshTps();
                        try
                        {
                            _tpsCurrent = Task.Run(() => TpsObservation.Analyze(file.Path, analysis.Token));
                            file.Observation = await _tpsCurrent;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex) { file.Error = ex.Message; }
                        finally { _tpsCurrent = null; }
                    }
                    _tpsStatus = null;
                }
                catch (OperationCanceledException) { _tpsStatus = "Análisis cancelado."; }
                finally
                {
                    _tpsAnalysis = null;
                    if (_tpsFiles.Any(f => f.Observation != null && f.Observation.Summary.LeapSeconds <= 0)) _tpsUtc = false;
                    RefreshTps();
                }
            }
        }

        private async void SaveTps()
        {
            if (TpsBusy) return;
            _tpsSaving = true;
            _tpsWritten.Clear();
            int failures = 0;
            try
            {
                foreach (TpsFile file in _tpsFiles.Where(f => f.Observation != null))
                {
                    if (_tpsClosed) break;
                    string name = file.Name, folder = _tpsFolder;
                    _tpsStatus = "Guardando RINEX de " + Path.GetFileName(file.Path) + "…";
                    RefreshTps();
                    try
                    {
                        _tpsWrite = Task.Run(() => file.Observation.Save(name, folder));
                        _tpsWritten.AddRange(await _tpsWrite);
                        file.Error = null;
                    }
                    catch (Exception ex) { failures++; file.Error = ex.Message; }
                    finally { _tpsWrite = null; }
                }
                _tpsStatus = "Archivos RINEX guardados: " + _tpsWritten.Count + (failures > 0 ? "  ·  TPS con errores: " + failures : "");
            }
            finally
            {
                _tpsSaving = false;
                RefreshTps();
            }
        }

        private void RefreshTps()
        {
            if (!_tpsClosed && _toolsOpen && _toolId == "tps") RefreshToolsCard();
        }

        private void CloseTps()
        {
            _tpsClosed = true;
            if (_tpsAnalysis != null) _tpsAnalysis.Cancel();
            if (_tpsCurrent != null)
            {
                try { _tpsCurrent.GetAwaiter().GetResult().Dispose(); }
                catch { } // El análisis elimina sus temporales al fallar o cancelarse.
            }
            if (_tpsWrite != null)
            {
                try { _tpsWrite.GetAwaiter().GetResult(); }
                catch { } // El guardado revierte los archivos que alcanzó a crear.
            }
            foreach (TpsFile file in _tpsFiles)
                if (file.Observation != null) file.Observation.Dispose();
        }
    }
}
