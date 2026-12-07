using System;
using System.Diagnostics;

namespace Lazo
{
    /// <summary>
    /// Captura de un monitor con DXGI Desktop Duplication: Windows entrega el escritorio ya compuesto, en la GPU,
    /// solo cuando cambia y sincronizado con el refresco. Una copia a una textura de lectura y de ahí a memoria
    /// cuesta unos pocos milisegundos, frente a los 10–30 ms de BitBlt en GDI.
    /// No incluye el cursor: Lazo lo envía aparte, igual que con GDI.
    /// </summary>
    internal sealed class DesktopDuplicator : IDisposable
    {
        public const int Fresh = 1, Unchanged = 0, Lost = -1;

        private IntPtr _device, _context, _duplication, _staging;
        private bool _hasImage;
        public int Width { get; private set; }
        public int Height { get; private set; }
        public string Adapter { get; private set; }
        /// <summary>Lo que costó el último fotograma nuevo sin contar la espera: copia en la GPU, lectura y copia a memoria.</summary>
        public double CopyMs { get; private set; }
        private readonly Stopwatch _clock = new Stopwatch();

        private DesktopDuplicator() { }

        /// <summary>Duplica el monitor indicado. Lanza <see cref="VideoException"/> si no se puede (sesión remota, monitor girado, controlador básico…).</summary>
        public static DesktopDuplicator Create(IntPtr monitor)
        {
            DesktopDuplicator result = new DesktopDuplicator();
            IntPtr factory = IntPtr.Zero, adapter = IntPtr.Zero, output = IntPtr.Zero, output1 = IntPtr.Zero;
            try
            {
                Guid iid = Mf.IID_IDXGIFactory1;
                Com.Check(Mf.CreateDXGIFactory1(ref iid, out factory), "CreateDXGIFactory1");
                DxgiOutputDesc desc = new DxgiOutputDesc();
                bool found = false;
                for (int a = 0; !found; a++)
                {
                    int hr = Com.Fn<Com.IntOutPtr>(factory, Mf.FactoryEnumAdapters1)(factory, a, out adapter);
                    if (hr == Mf.DXGI_ERROR_NOT_FOUND) break;
                    Com.Check(hr, "EnumAdapters1");
                    for (int o = 0; ; o++)
                    {
                        hr = Com.Fn<Com.IntOutPtr>(adapter, Mf.AdapterEnumOutputs)(adapter, o, out output);
                        if (hr == Mf.DXGI_ERROR_NOT_FOUND) break;
                        Com.Check(hr, "EnumOutputs");
                        if (Com.Fn<Com.OutputDesc>(output, Mf.OutputGetDesc)(output, out desc) >= 0 && desc.Monitor == monitor) { found = true; break; }
                        Com.Release(ref output);
                    }
                    if (!found) Com.Release(ref adapter);
                }
                if (!found) throw new VideoException("El monitor no aparece en DXGI", Mf.DXGI_ERROR_NOT_FOUND);
                // 0 = sin especificar, 1 = sin girar. Un monitor girado entrega la imagen sin girar: se deja a GDI.
                if (desc.Rotation > 1) throw new VideoException("Monitor girado", Mf.E_NOTIMPL);
                result.Adapter = desc.DeviceName;

                int level;
                Com.Check(Mf.D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, out result._device, out level, out result._context), "D3D11CreateDevice");
                output1 = Com.Query(output, Mf.IID_IDXGIOutput1);
                if (output1 == IntPtr.Zero) throw new VideoException("IDXGIOutput1 no disponible", Mf.E_NOTIMPL);
                Com.Check(Com.Fn<Com.PtrOutPtr>(output1, Mf.Output1DuplicateOutput)(output1, result._device, out result._duplication), "DuplicateOutput");

                DxgiOutduplDesc dupl;
                Com.Fn<Com.DuplDesc>(result._duplication, Mf.DuplicationGetDesc)(result._duplication, out dupl);
                if (dupl.DesktopImageInSystemMemory != 0) throw new VideoException("Escritorio en memoria del sistema", Mf.E_NOTIMPL);
                if (dupl.Width < 8 || dupl.Height < 8) throw new VideoException("Tamaño de escritorio no válido", Mf.E_NOTIMPL);
                result.Width = dupl.Width;
                result.Height = dupl.Height;

                D3D11Texture2DDesc texture = new D3D11Texture2DDesc
                {
                    Width = dupl.Width,
                    Height = dupl.Height,
                    MipLevels = 1,
                    ArraySize = 1,
                    Format = 87, // DXGI_FORMAT_B8G8R8A8_UNORM, el que entrega siempre DuplicateOutput
                    SampleCount = 1,
                    Usage = 3, // D3D11_USAGE_STAGING
                    CpuAccessFlags = 0x20000 // D3D11_CPU_ACCESS_READ
                };
                Com.Check(Com.Fn<Com.CreateTexture>(result._device, Mf.DeviceCreateTexture2D)(result._device, ref texture, IntPtr.Zero, out result._staging), "CreateTexture2D");
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
            finally
            {
                Com.Release(ref output1);
                Com.Release(ref output);
                Com.Release(ref adapter);
                Com.Release(ref factory);
            }
        }

        /// <summary>
        /// Espera hasta <paramref name="timeout"/> ms un fotograma nuevo y lo copia a <paramref name="destination"/> (BGRA, del tamaño del monitor).
        /// Con <paramref name="force"/> copia el último aunque no haya cambiado (para un fotograma clave).
        /// </summary>
        public int Acquire(int timeout, bool force, IntPtr destination, int stride)
        {
            DxgiOutduplFrameInfo info;
            IntPtr resource;
            int hr = Com.Fn<Com.AcquireFrame>(_duplication, Mf.DuplicationAcquireNextFrame)(_duplication, timeout, out info, out resource);
            _clock.Restart();
            if (hr == Mf.DXGI_ERROR_WAIT_TIMEOUT)
            {
                if (!force || !_hasImage) return Unchanged;
                CopyOut(destination, stride);
                CopyMs = _clock.Elapsed.TotalMilliseconds;
                return Fresh;
            }
            if (hr < 0) return Lost;
            bool image = false;
            try
            {
                // LastPresentTime 0: solo se movió el puntero. El primer fotograma siempre trae la imagen completa.
                if (info.LastPresentTime != 0 || !_hasImage)
                {
                    IntPtr texture = Com.Query(resource, Mf.IID_ID3D11Texture2D);
                    if (texture == IntPtr.Zero) return Lost;
                    try { Com.Fn<Com.CopyResourceFn>(_context, Mf.ContextCopyResource)(_context, _staging, texture); }
                    finally { Com.Release(ref texture); }
                    _hasImage = image = true;
                }
            }
            finally
            {
                Com.Release(ref resource);
                // Se devuelve cuanto antes: mientras se retiene, Windows no puede entregar el siguiente.
                Com.Fn<Com.Void0>(_duplication, Mf.DuplicationReleaseFrame)(_duplication);
            }
            if (!image && !force) return Unchanged;
            CopyOut(destination, stride);
            CopyMs = _clock.Elapsed.TotalMilliseconds;
            return Fresh;
        }

        private void CopyOut(IntPtr destination, int stride)
        {
            D3D11MappedSubresource mapped;
            Com.Check(Com.Fn<Com.MapFn>(_context, Mf.ContextMap)(_context, _staging, 0, 1, 0, out mapped), "Map");
            try
            {
                int row = Width * 4;
                if (mapped.RowPitch == row && stride == row)
                    Native.CopyMemory(destination, mapped.Data, (UIntPtr)((long)row * Height));
                else
                    for (int y = 0; y < Height; y++)
                        Native.CopyMemory(destination + y * stride, mapped.Data + y * mapped.RowPitch, (UIntPtr)row);
            }
            finally { Com.Fn<Com.UnmapFn>(_context, Mf.ContextUnmap)(_context, _staging, 0); }
        }

        public void Dispose()
        {
            Com.Release(ref _staging);
            Com.Release(ref _duplication);
            Com.Release(ref _context);
            Com.Release(ref _device);
        }
    }

    /// <summary>
    /// Mantiene viva la duplicación de un monitor para los dos búferes de captura: la recrea si Windows la invalida
    /// (cambio de resolución, UAC, juego a pantalla completa) y, si no se puede, deja que se capture con GDI.
    /// Solo se usa desde el hilo de captura.
    /// </summary>
    internal sealed class DuplicationSource : IDisposable
    {
        private readonly ShareSource _source;
        private DesktopDuplicator _duplicator;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _retryAt;
        private int _failures;
        private bool _disabled;
        private bool _logged;

        public DuplicationSource(ShareSource source) { _source = source; }

        public bool Active { get { return _duplicator != null; } }
        public double CopyMs { get { return _duplicator != null ? _duplicator.CopyMs : 0; } }

        /// <summary>Fresh, Unchanged, o Lost si este fotograma hay que tomarlo con GDI.</summary>
        public int Acquire(int timeout, bool force, IntPtr destination, int stride, int width, int height)
        {
            if (_disabled || !VideoSupport.DuplicationAllowed) return DesktopDuplicator.Lost;
            if (_duplicator == null)
            {
                if (_clock.ElapsedMilliseconds < _retryAt) return DesktopDuplicator.Lost;
                try
                {
                    _duplicator = DesktopDuplicator.Create(_source.Handle);
                    if (!_logged) { _logged = true; DiagLog.Write("captura: Desktop Duplication activa (" + _duplicator.Adapter + ", " + _duplicator.Width + "x" + _duplicator.Height + ")"); }
                }
                catch (Exception ex)
                {
                    _failures++;
                    if (_failures == 1 || _failures % 10 == 0) DiagLog.Write("captura: Desktop Duplication no disponible, se usa GDI: " + ex.Message);
                    if (_failures >= 30) _disabled = true;
                    _retryAt = _clock.ElapsedMilliseconds + (_failures < 5 ? 300 : 2000);
                    return DesktopDuplicator.Lost;
                }
            }
            if (_duplicator.Width != width || _duplicator.Height != height)
            {
                // El monitor cambió de resolución y la fuente ya se actualizó: hay que duplicar de nuevo.
                Drop(100);
                return DesktopDuplicator.Lost;
            }
            int result;
            try { result = _duplicator.Acquire(timeout, force, destination, stride); }
            catch (Exception ex)
            {
                DiagLog.Write("captura: error en Desktop Duplication: " + ex.Message);
                result = DesktopDuplicator.Lost;
            }
            if (result == DesktopDuplicator.Lost) Drop(100);
            else _failures = 0;
            return result;
        }

        private void Drop(int retryMs)
        {
            if (_duplicator != null) _duplicator.Dispose();
            _duplicator = null;
            _retryAt = _clock.ElapsedMilliseconds + retryMs;
        }

        public void Dispose() { Drop(0); }
    }
}
