using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Lazo
{
    /// <summary>Una unidad de acceso H.264 (un fotograma) en formato Annex B.</summary>
    internal struct VideoUnit
    {
        public byte[] Data;
        public bool Key;
    }

    /// <summary>
    /// Codificador H.264 de Media Foundation, de baja latencia y sin fotogramas B. Prefiere el de la GPU
    /// (NVIDIA, Intel, AMD, asíncrono) y si no hay o falla usa el de Microsoft por software.
    /// La imagen se codifica a un tamaño múltiplo de 16, repitiendo el último píxel; quien recibe recorta.
    /// </summary>
    internal sealed class H264Encoder : IDisposable
    {
        public readonly int Width, Height, CodedWidth, CodedHeight, Fps;
        public string Name { get; private set; }
        public bool Hardware { get; private set; }
        /// <summary>El codificador no admite pedir un fotograma clave: hay que crearlo de nuevo.</summary>
        public bool NeedsRestart { get; private set; }

        private IntPtr _activate, _transform, _codec, _events;
        private bool _async, _providesSamples;
        private int _outputSize, _credits, _stalls, _slowOutputs;
        private long _frames, _outputs;
        private byte[] _sequenceHeader;
        private readonly List<VideoUnit> _units = new List<VideoUnit>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public static int Bitrate(int width, int height, int fps)
        {
            long bits = (long)width * height * fps / 12;
            return (int)Math.Max(4000000, Math.Min(30000000, bits));
        }

        /// <summary>Crea el mejor codificador disponible para ese tamaño. Lanza <see cref="VideoException"/> si no hay ninguno.</summary>
        public static H264Encoder Create(int width, int height, int fps)
        {
            Mf.Start();
            string last = "no hay codificadores H.264";
            int[] passes = VideoSupport.SoftwareOnly ? new[] { Mf.EnumSync | Mf.EnumSortAndFilter } : new[] { Mf.EnumHardware | Mf.EnumSortAndFilter, Mf.EnumSync | Mf.EnumSortAndFilter };
            foreach (int flags in passes)
            {
                List<IntPtr> activates = Enumerate(flags);
                for (int i = 0; i < activates.Count; i++)
                {
                    try
                    {
                        H264Encoder encoder = new H264Encoder(activates[i], width, height, fps, (flags & Mf.EnumHardware) != 0);
                        for (int j = i + 1; j < activates.Count; j++) { IntPtr rest = activates[j]; Com.Release(ref rest); }
                        return encoder;
                    }
                    catch (Exception ex)
                    {
                        // El constructor ya liberó este activador.
                        last = ex.Message;
                        DiagLog.Write("vídeo: codificador " + ((flags & Mf.EnumHardware) != 0 ? "por hardware" : "por software") + " descartado: " + ex.Message);
                    }
                }
            }
            throw new VideoException("No se pudo crear un codificador H.264: " + last, Mf.E_NOTIMPL);
        }

        /// <summary>Activadores de los codificadores NV12 → H.264. Quien los recibe es dueño de cada referencia.</summary>
        private static List<IntPtr> Enumerate(int flags)
        {
            List<IntPtr> list = new List<IntPtr>();
            MftRegisterTypeInfo input = new MftRegisterTypeInfo { Major = Mf.MediaTypeVideo, Sub = Mf.FormatNV12 };
            MftRegisterTypeInfo output = new MftRegisterTypeInfo { Major = Mf.MediaTypeVideo, Sub = Mf.FormatH264 };
            IntPtr array;
            int count;
            if (Mf.MFTEnumEx(Mf.CategoryVideoEncoder, flags, ref input, ref output, out array, out count) < 0 || array == IntPtr.Zero) return list;
            for (int i = 0; i < count; i++) list.Add(Marshal.ReadIntPtr(array, i * IntPtr.Size));
            Marshal.FreeCoTaskMem(array);
            return list;
        }

        private H264Encoder(IntPtr activate, int width, int height, int fps, bool hardware)
        {
            _activate = activate;
            Width = width;
            Height = height;
            CodedWidth = (width + 15) & ~15;
            CodedHeight = (height + 15) & ~15;
            Fps = fps;
            Hardware = hardware;
            try
            {
                Name = Mf.GetString(activate, Mf.FRIENDLY_NAME) ?? (hardware ? "H.264 por hardware" : "H.264 por software");
                Guid iid = Mf.IID_IMFTransform;
                Com.Check(Com.Fn<Com.GuidOutPtr>(activate, Mf.ActivateObject)(activate, ref iid, out _transform), "ActivateObject");

                IntPtr attributes;
                if (Com.Fn<Com.OutPtr>(_transform, Mf.TransformGetAttributes)(_transform, out attributes) >= 0 && attributes != IntPtr.Zero)
                {
                    try
                    {
                        _async = Mf.GetUInt32(attributes, Mf.TRANSFORM_ASYNC, 0) != 0;
                        if (_async) Mf.SetUInt32(attributes, Mf.TRANSFORM_ASYNC_UNLOCK, 1);
                        try { Mf.SetUInt32(attributes, Mf.LOW_LATENCY, 1); } catch (VideoException) { }
                    }
                    finally { Com.Release(ref attributes); }
                }
                if (_async)
                {
                    _events = Com.Query(_transform, Mf.IID_IMFMediaEventGenerator);
                    if (_events == IntPtr.Zero) throw new VideoException("MFT asíncrono sin eventos", Mf.E_NOTIMPL);
                }

                // Baja latencia, sin fotogramas B, GOP largo (los clave se piden cuando hacen falta) y tasa con tope.
                int bitrate = Bitrate(width, height, fps);
                _codec = Com.Query(_transform, Mf.IID_ICodecAPI);
                Mf.TrySetCodec(_codec, Mf.AVLowLatencyMode, Variant.Bool(true));
                Mf.TrySetCodec(_codec, Mf.AVEncMPVDefaultBPictureCount, Variant.UInt32(0));
                Mf.TrySetCodec(_codec, Mf.AVEncMPVGOPSize, Variant.UInt32((uint)(fps * 60)));
                if (!Mf.TrySetCodec(_codec, Mf.AVEncCommonRateControlMode, Variant.UInt32(1))) // eAVEncCommonRateControlMode_PeakConstrainedVBR
                    Mf.TrySetCodec(_codec, Mf.AVEncCommonRateControlMode, Variant.UInt32(0)); // CBR
                Mf.TrySetCodec(_codec, Mf.AVEncCommonMeanBitRate, Variant.UInt32((uint)bitrate));
                Mf.TrySetCodec(_codec, Mf.AVEncCommonMaxBitRate, Variant.UInt32((uint)(bitrate * 2)));

                // En los codificadores se fija primero la salida y luego la entrada.
                int hr = -1;
                foreach (int profile in new[] { 100, 77, 66 })
                {
                    IntPtr type = VideoType(Mf.FormatH264);
                    try
                    {
                        Mf.SetUInt32(type, Mf.MT_AVG_BITRATE, bitrate);
                        Mf.SetUInt32(type, Mf.MT_MPEG2_PROFILE, profile);
                        hr = Com.Fn<Com.IntPtrInt>(_transform, Mf.TransformSetOutputType)(_transform, 0, type, 0);
                    }
                    finally { Com.Release(ref type); }
                    if (hr >= 0) break;
                }
                Com.Check(hr, "SetOutputType H.264 " + CodedWidth + "x" + CodedHeight);
                SetInput();

                Com.Check(Com.Fn<Com.IntPtrArg>(_transform, Mf.TransformProcessMessage)(_transform, Mf.MessageBeginStreaming, IntPtr.Zero), "BEGIN_STREAMING");
                Com.Check(Com.Fn<Com.IntPtrArg>(_transform, Mf.TransformProcessMessage)(_transform, Mf.MessageStartOfStream, IntPtr.Zero), "START_OF_STREAM");
                ReadStreamInfo();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private IntPtr VideoType(Guid subtype)
        {
            IntPtr type;
            Com.Check(Mf.MFCreateMediaType(out type), "MFCreateMediaType");
            try
            {
                Mf.SetGuid(type, Mf.MT_MAJOR_TYPE, Mf.MediaTypeVideo);
                Mf.SetGuid(type, Mf.MT_SUBTYPE, subtype);
                Mf.SetUInt64(type, Mf.MT_FRAME_SIZE, Mf.Pack(CodedWidth, CodedHeight));
                Mf.SetUInt64(type, Mf.MT_FRAME_RATE, Mf.Pack(Fps, 1));
                Mf.SetUInt64(type, Mf.MT_PIXEL_ASPECT_RATIO, Mf.Pack(1, 1));
                Mf.SetUInt32(type, Mf.MT_INTERLACE_MODE, 2); // progresivo
                return type;
            }
            catch
            {
                Com.Release(ref type);
                throw;
            }
        }

        private void SetInput()
        {
            IntPtr type = VideoType(Mf.FormatNV12);
            int hr;
            try
            {
                Mf.SetUInt32(type, Mf.MT_DEFAULT_STRIDE, CodedWidth);
                hr = Com.Fn<Com.IntPtrInt>(_transform, Mf.TransformSetInputType)(_transform, 0, type, 0);
            }
            finally { Com.Release(ref type); }
            if (hr >= 0) return;
            // Algunos codificadores solo aceptan uno de sus propios tipos: se busca el NV12 y se completa.
            for (int i = 0; i < 64; i++)
            {
                IntPtr available;
                int result = Com.Fn<Com.IntIntOutPtr>(_transform, Mf.TransformGetInputAvailableType)(_transform, 0, i, out available);
                if (result < 0) break;
                try
                {
                    if (Mf.GetGuid(available, Mf.MT_SUBTYPE) != Mf.FormatNV12) continue;
                    Mf.SetUInt64(available, Mf.MT_FRAME_SIZE, Mf.Pack(CodedWidth, CodedHeight));
                    Mf.SetUInt64(available, Mf.MT_FRAME_RATE, Mf.Pack(Fps, 1));
                    hr = Com.Fn<Com.IntPtrInt>(_transform, Mf.TransformSetInputType)(_transform, 0, available, 0);
                    if (hr >= 0) return;
                }
                finally { Com.Release(ref available); }
            }
            Com.Check(hr, "SetInputType NV12 " + CodedWidth + "x" + CodedHeight);
        }

        private void ReadStreamInfo()
        {
            MftOutputStreamInfo info;
            Com.Check(Com.Fn<Com.StreamInfo>(_transform, Mf.TransformGetOutputStreamInfo)(_transform, 0, out info), "GetOutputStreamInfo");
            _providesSamples = (info.Flags & (Mf.OutputProvidesSamples | Mf.OutputCanProvideSamples)) != 0;
            _outputSize = info.Size > 0 ? info.Size : CodedWidth * CodedHeight * 3 / 2;
        }

        /// <summary>
        /// Codifica un fotograma BGRA de <see cref="Width"/> × <see cref="Height"/>. Devuelve las unidades listas
        /// (normalmente la de este fotograma; con algunos codificadores, la del anterior).
        /// </summary>
        public List<VideoUnit> Encode(IntPtr bgra, int stride, bool key, long time100ns)
        {
            _units.Clear();
            if (key && _frames > 0 && !Mf.TrySetCodec(_codec, Mf.AVEncVideoForceKeyFrame, Variant.UInt32(1)))
            {
                NeedsRestart = true;
                return new List<VideoUnit>();
            }
            IntPtr buffer;
            int size = CodedWidth * CodedHeight * 3 / 2;
            IntPtr sample = Mf.CreateSample(size, out buffer);
            try
            {
                IntPtr data;
                int max, current;
                Com.Check(Com.Fn<Com.Lock3>(buffer, Mf.BufferLock)(buffer, out data, out max, out current), "Lock");
                try
                {
                    if (max < size) throw new VideoException("Búfer de entrada pequeño", Mf.E_NOTIMPL);
                    Nv12.FromBgra(bgra, stride, Width, Height, data, CodedWidth, CodedHeight);
                }
                finally { Com.Fn<Com.Void0>(buffer, Mf.BufferUnlock)(buffer); }
                Com.Check(Com.Fn<Com.InInt>(buffer, Mf.BufferSetCurrentLength)(buffer, size), "SetCurrentLength");
                Com.Check(Com.Fn<Com.InLong>(sample, Mf.SampleSetSampleTime)(sample, time100ns), "SetSampleTime");
                Com.Check(Com.Fn<Com.InLong>(sample, Mf.SampleSetSampleDuration)(sample, 10000000L / Fps), "SetSampleDuration");
                Com.Release(ref buffer);
                if (_async) EncodeAsync(sample);
                else EncodeSync(sample);
            }
            finally
            {
                Com.Release(ref buffer);
                Com.Release(ref sample);
            }
            _frames++;
            // Un codificador que no entrega nada tras muchos fotogramas no sirve: se descarta.
            if (_outputs == 0 && _frames > 15) throw new VideoException("El codificador no produce vídeo", Mf.E_NOTIMPL);
            return new List<VideoUnit>(_units);
        }

        private void EncodeSync(IntPtr sample)
        {
            int hr = Com.Fn<Com.IntPtrInt>(_transform, Mf.TransformProcessInput)(_transform, 0, sample, 0);
            if (hr == Mf.MF_E_NOTACCEPTING)
            {
                while (PullOutput()) { }
                hr = Com.Fn<Com.IntPtrInt>(_transform, Mf.TransformProcessInput)(_transform, 0, sample, 0);
            }
            Com.Check(hr, "ProcessInput");
            while (PullOutput()) { }
        }

        private void EncodeAsync(IntPtr sample)
        {
            Pump(0, null);
            if (_credits == 0 && !Pump(100, () => _credits > 0))
            {
                // El codificador no pidió más entrada: se pierde este fotograma, no la transmisión.
                if (++_stalls > 30) throw new VideoException("El codificador por hardware dejó de responder", Mf.E_NOTIMPL);
                return;
            }
            _stalls = 0;
            Com.Check(Com.Fn<Com.IntPtrInt>(_transform, Mf.TransformProcessInput)(_transform, 0, sample, 0), "ProcessInput");
            _credits--;
            // La salida suele llegar en 1–5 ms. Si este codificador acostumbra a entregarla con el siguiente
            // fotograma, no se espera: se recogerá entonces.
            long before = _outputs;
            int wait = _slowOutputs >= 3 ? 0 : 25;
            if (!Pump(wait, () => _outputs > before) && wait > 0) _slowOutputs++;
            else if (_outputs > before) _slowOutputs = 0;
        }

        /// <summary>Atiende los eventos del MFT asíncrono hasta que <paramref name="done"/> se cumpla o pasen <paramref name="waitMs"/>.</summary>
        private bool Pump(int waitMs, Func<bool> done)
        {
            long deadline = _clock.ElapsedMilliseconds + waitMs;
            int spins = 0;
            while (true)
            {
                if (done != null && done()) return true;
                IntPtr ev;
                int hr = Com.Fn<Com.IntOutPtr>(_events, Mf.GeneratorGetEvent)(_events, 1, out ev); // MF_EVENT_FLAG_NO_WAIT
                if (hr == Mf.MF_E_NO_EVENTS_AVAILABLE)
                {
                    if (_clock.ElapsedMilliseconds >= deadline) return done == null;
                    if (++spins < 20) Thread.Yield(); else Thread.Sleep(1);
                    continue;
                }
                Com.Check(hr, "GetEvent");
                int type, status;
                try
                {
                    Com.Fn<Com.OutInt>(ev, Mf.EventGetType)(ev, out type);
                    Com.Fn<Com.OutInt>(ev, Mf.EventGetStatus)(ev, out status);
                }
                finally { Com.Release(ref ev); }
                Com.Check(status, "Evento del codificador " + type);
                if (type == Mf.EventNeedInput) _credits++;
                else if (type == Mf.EventHaveOutput) PullOutput();
            }
        }

        /// <summary>Recoge una salida. Devuelve false cuando el MFT necesita más entrada.</summary>
        private bool PullOutput()
        {
            IntPtr own = IntPtr.Zero;
            if (!_providesSamples)
            {
                IntPtr buffer;
                own = Mf.CreateSample(_outputSize, out buffer);
                Com.Release(ref buffer);
            }
            MftOutputDataBuffer output = new MftOutputDataBuffer { StreamId = 0, Sample = own };
            int status;
            int hr = Com.Fn<Com.ProcessOutputFn>(_transform, Mf.TransformProcessOutput)(_transform, 0, 1, ref output, out status);
            IntPtr events = output.Events;
            Com.Release(ref events);
            IntPtr produced = output.Sample;
            try
            {
                if (hr == Mf.MF_E_TRANSFORM_NEED_MORE_INPUT) return false;
                if (hr == Mf.MF_E_TRANSFORM_STREAM_CHANGE)
                {
                    IntPtr type;
                    Com.Check(Com.Fn<Com.IntIntOutPtr>(_transform, Mf.TransformGetOutputAvailableType)(_transform, 0, 0, out type), "GetOutputAvailableType");
                    try { Com.Check(Com.Fn<Com.IntPtrInt>(_transform, Mf.TransformSetOutputType)(_transform, 0, type, 0), "SetOutputType"); }
                    finally { Com.Release(ref type); }
                    _sequenceHeader = null;
                    ReadStreamInfo();
                    return !_async;
                }
                Com.Check(hr, "ProcessOutput");
                if (produced == IntPtr.Zero) return !_async;
                Add(Mf.ReadSample(produced));
                return !_async;
            }
            finally
            {
                if (produced != IntPtr.Zero && produced != own) Com.Release(ref produced);
                Com.Release(ref own);
            }
        }

        private void Add(byte[] data)
        {
            data = AnnexB.Normalize(data);
            if (data == null || data.Length == 0) return;
            bool key, hasSps;
            AnnexB.Inspect(data, out key, out hasSps);
            if (key && !hasSps)
            {
                // Quien se une a mitad necesita los parámetros de secuencia junto al fotograma clave.
                if (_sequenceHeader == null)
                {
                    IntPtr type;
                    if (Com.Fn<Com.IntOutPtr>(_transform, Mf.TransformGetOutputCurrentType)(_transform, 0, out type) >= 0)
                    {
                        try { _sequenceHeader = AnnexB.Normalize(Mf.GetBlob(type, Mf.MT_MPEG_SEQUENCE_HEADER)); }
                        finally { Com.Release(ref type); }
                    }
                }
                if (_sequenceHeader != null && _sequenceHeader.Length > 0)
                {
                    byte[] joined = new byte[_sequenceHeader.Length + data.Length];
                    Buffer.BlockCopy(_sequenceHeader, 0, joined, 0, _sequenceHeader.Length);
                    Buffer.BlockCopy(data, 0, joined, _sequenceHeader.Length, data.Length);
                    data = joined;
                }
            }
            _outputs++;
            _units.Add(new VideoUnit { Data = data, Key = key });
        }

        public void Dispose()
        {
            if (_transform != IntPtr.Zero)
            {
                try { Com.Fn<Com.IntPtrArg>(_transform, Mf.TransformProcessMessage)(_transform, Mf.MessageEndStreaming, IntPtr.Zero); } catch { }
            }
            Com.Release(ref _codec);
            Com.Release(ref _events);
            Com.Release(ref _transform);
            if (_activate != IntPtr.Zero)
            {
                try { Com.Fn<Com.Void0>(_activate, Mf.ActivateShutdownObject)(_activate); } catch { }
                Com.Release(ref _activate);
            }
        }
    }

    /// <summary>Decodificador H.264 de Microsoft en modo de baja latencia: cada unidad que entra sale como fotograma.</summary>
    internal sealed class H264Decoder : IDisposable
    {
        private IntPtr _transform;
        private int _outputSize, _frameWidth, _frameHeight, _stride;
        private bool _typeSet;
        private long _time;

        public H264Decoder()
        {
            Mf.Start();
            Guid clsid = Mf.CLSID_MSH264Decoder, iid = Mf.IID_IMFTransform;
            Com.Check(Mf.CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref iid, out _transform), "Decodificador H.264");
            try
            {
                IntPtr attributes;
                if (Com.Fn<Com.OutPtr>(_transform, Mf.TransformGetAttributes)(_transform, out attributes) >= 0 && attributes != IntPtr.Zero)
                {
                    try { Mf.SetUInt32(attributes, Mf.LOW_LATENCY, 1); } catch (VideoException) { }
                    finally { Com.Release(ref attributes); }
                }
                IntPtr codec = Com.Query(_transform, Mf.IID_ICodecAPI);
                Mf.TrySetCodec(codec, Mf.AVLowLatencyMode, Variant.Bool(true));
                Com.Release(ref codec);

                IntPtr type;
                Com.Check(Mf.MFCreateMediaType(out type), "MFCreateMediaType");
                try
                {
                    Mf.SetGuid(type, Mf.MT_MAJOR_TYPE, Mf.MediaTypeVideo);
                    Mf.SetGuid(type, Mf.MT_SUBTYPE, Mf.FormatH264);
                    Mf.SetUInt32(type, Mf.MT_INTERLACE_MODE, 2);
                    Com.Check(Com.Fn<Com.IntPtrInt>(_transform, Mf.TransformSetInputType)(_transform, 0, type, 0), "SetInputType H.264");
                }
                finally { Com.Release(ref type); }
                SelectOutput();
                Com.Check(Com.Fn<Com.IntPtrArg>(_transform, Mf.TransformProcessMessage)(_transform, Mf.MessageBeginStreaming, IntPtr.Zero), "BEGIN_STREAMING");
                Com.Check(Com.Fn<Com.IntPtrArg>(_transform, Mf.TransformProcessMessage)(_transform, Mf.MessageStartOfStream, IntPtr.Zero), "START_OF_STREAM");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void SelectOutput()
        {
            _typeSet = false;
            for (int i = 0; i < 64; i++)
            {
                IntPtr type;
                int hr = Com.Fn<Com.IntIntOutPtr>(_transform, Mf.TransformGetOutputAvailableType)(_transform, 0, i, out type);
                if (hr < 0) return;
                try
                {
                    if (Mf.GetGuid(type, Mf.MT_SUBTYPE) != Mf.FormatNV12) continue;
                    if (Com.Fn<Com.IntPtrInt>(_transform, Mf.TransformSetOutputType)(_transform, 0, type, 0) < 0) return;
                    long size = Mf.GetUInt64(type, Mf.MT_FRAME_SIZE, 0);
                    _frameWidth = (int)(size >> 32);
                    _frameHeight = (int)(size & 0xFFFFFFFF);
                    int stride = Mf.GetUInt32(type, Mf.MT_DEFAULT_STRIDE, 0);
                    _stride = stride >= _frameWidth ? stride : _frameWidth;
                    MftOutputStreamInfo info;
                    Com.Check(Com.Fn<Com.StreamInfo>(_transform, Mf.TransformGetOutputStreamInfo)(_transform, 0, out info), "GetOutputStreamInfo");
                    _outputSize = Math.Max(info.Size, _stride * _frameHeight * 3 / 2);
                    _typeSet = _frameWidth > 0 && _frameHeight > 0;
                    return;
                }
                finally { Com.Release(ref type); }
            }
        }

        /// <summary>
        /// Decodifica una unidad y, si sale un fotograma, lo escribe en <paramref name="bgra"/> (<paramref name="width"/> × <paramref name="height"/>,
        /// recortado desde la esquina superior izquierda). Devuelve si salió un fotograma.
        /// </summary>
        public bool Decode(byte[] unit, byte[] bgra, int width, int height)
        {
            IntPtr buffer;
            IntPtr sample = Mf.CreateSample(Math.Max(1, unit.Length), out buffer);
            bool got = false;
            try
            {
                IntPtr data;
                int max, current;
                Com.Check(Com.Fn<Com.Lock3>(buffer, Mf.BufferLock)(buffer, out data, out max, out current), "Lock");
                try { Marshal.Copy(unit, 0, data, unit.Length); }
                finally { Com.Fn<Com.Void0>(buffer, Mf.BufferUnlock)(buffer); }
                Com.Check(Com.Fn<Com.InInt>(buffer, Mf.BufferSetCurrentLength)(buffer, unit.Length), "SetCurrentLength");
                Com.Check(Com.Fn<Com.InLong>(sample, Mf.SampleSetSampleTime)(sample, _time), "SetSampleTime");
                _time += 166666;
                int hr = Com.Fn<Com.IntPtrInt>(_transform, Mf.TransformProcessInput)(_transform, 0, sample, 0);
                if (hr == Mf.MF_E_NOTACCEPTING)
                {
                    got |= Drain(bgra, width, height);
                    hr = Com.Fn<Com.IntPtrInt>(_transform, Mf.TransformProcessInput)(_transform, 0, sample, 0);
                }
                Com.Check(hr, "ProcessInput");
            }
            finally
            {
                Com.Release(ref buffer);
                Com.Release(ref sample);
            }
            got |= Drain(bgra, width, height);
            return got;
        }

        private bool Drain(byte[] bgra, int width, int height)
        {
            bool got = false;
            for (int changes = 0; changes < 4; )
            {
                if (!_typeSet) SelectOutput();
                IntPtr buffer;
                IntPtr own = Mf.CreateSample(Math.Max(_outputSize, 1), out buffer);
                Com.Release(ref buffer);
                MftOutputDataBuffer output = new MftOutputDataBuffer { StreamId = 0, Sample = own };
                int status;
                int hr = Com.Fn<Com.ProcessOutputFn>(_transform, Mf.TransformProcessOutput)(_transform, 0, 1, ref output, out status);
                IntPtr events = output.Events;
                Com.Release(ref events);
                IntPtr produced = output.Sample;
                try
                {
                    if (hr == Mf.MF_E_TRANSFORM_NEED_MORE_INPUT) return got;
                    if (hr == Mf.MF_E_TRANSFORM_STREAM_CHANGE || hr == Mf.MF_E_TRANSFORM_TYPE_NOT_SET) { _typeSet = false; changes++; continue; }
                    Com.Check(hr, "ProcessOutput");
                    if (!_typeSet || produced == IntPtr.Zero) return got;
                    if (_frameWidth < width || _frameHeight < height)
                        throw new InvalidDataException("El vídeo (" + _frameWidth + "x" + _frameHeight + ") es más pequeño que la pantalla (" + width + "x" + height + ").");
                    IntPtr contiguous;
                    Com.Check(Com.Fn<Com.OutPtr>(produced, Mf.SampleConvertToContiguousBuffer)(produced, out contiguous), "ConvertToContiguousBuffer");
                    try
                    {
                        IntPtr data;
                        int max, length;
                        Com.Check(Com.Fn<Com.Lock3>(contiguous, Mf.BufferLock)(contiguous, out data, out max, out length), "Lock");
                        try
                        {
                            if (length < (long)_stride * _frameHeight * 3 / 2) throw new InvalidDataException("Fotograma de vídeo incompleto.");
                            Nv12.ToBgra(data, _stride, _frameHeight, bgra, width, height);
                        }
                        finally { Com.Fn<Com.Void0>(contiguous, Mf.BufferUnlock)(contiguous); }
                    }
                    finally { Com.Release(ref contiguous); }
                    got = true;
                }
                finally
                {
                    if (produced != IntPtr.Zero && produced != own) Com.Release(ref produced);
                    Com.Release(ref own);
                }
            }
            return got;
        }

        public void Dispose()
        {
            if (_transform != IntPtr.Zero)
            {
                try { Com.Fn<Com.IntPtrArg>(_transform, Mf.TransformProcessMessage)(_transform, Mf.MessageEndStreaming, IntPtr.Zero); } catch { }
            }
            Com.Release(ref _transform);
        }
    }

    /// <summary>
    /// Conversión BGRA ↔ NV12 con la matriz BT.709 en rango completo (0–255), en paralelo por pares de filas.
    /// Los dos extremos de Lazo usan la misma, así que el color llega igual que sale.
    /// </summary>
    internal static class Nv12
    {
        private sealed class Rows
        {
            public byte[] A, B, Y0, Y1, UV;
        }

        public static void FromBgra(IntPtr source, int stride, int width, int height, IntPtr destination, int codedWidth, int codedHeight)
        {
            IntPtr chroma = destination + codedWidth * codedHeight;
            Parallel.For(0, codedHeight / 2,
                () => new Rows { A = new byte[codedWidth * 4], B = new byte[codedWidth * 4], Y0 = new byte[codedWidth], Y1 = new byte[codedWidth], UV = new byte[codedWidth] },
                (pair, state, rows) =>
                {
                    int y0 = pair * 2, y1 = y0 + 1;
                    ReadRow(source, stride, width, Math.Min(y0, height - 1), rows.A, codedWidth);
                    ReadRow(source, stride, width, Math.Min(y1, height - 1), rows.B, codedWidth);
                    byte[] a = rows.A, b = rows.B, ya = rows.Y0, yb = rows.Y1, uv = rows.UV;
                    for (int x = 0; x < codedWidth; x += 2)
                    {
                        int i = x * 4;
                        int b00 = a[i], g00 = a[i + 1], r00 = a[i + 2];
                        int b01 = a[i + 4], g01 = a[i + 5], r01 = a[i + 6];
                        int b10 = b[i], g10 = b[i + 1], r10 = b[i + 2];
                        int b11 = b[i + 4], g11 = b[i + 5], r11 = b[i + 6];
                        ya[x] = (byte)((54 * r00 + 183 * g00 + 19 * b00 + 128) >> 8);
                        ya[x + 1] = (byte)((54 * r01 + 183 * g01 + 19 * b01 + 128) >> 8);
                        yb[x] = (byte)((54 * r10 + 183 * g10 + 19 * b10 + 128) >> 8);
                        yb[x + 1] = (byte)((54 * r11 + 183 * g11 + 19 * b11 + 128) >> 8);
                        int r = r00 + r01 + r10 + r11, g = g00 + g01 + g10 + g11, bl = b00 + b01 + b10 + b11;
                        uv[x] = Clamp(((-29 * r - 99 * g + 128 * bl + 512) >> 10) + 128);
                        uv[x + 1] = Clamp(((128 * r - 116 * g - 12 * bl + 512) >> 10) + 128);
                    }
                    Marshal.Copy(ya, 0, destination + y0 * codedWidth, codedWidth);
                    Marshal.Copy(yb, 0, destination + y1 * codedWidth, codedWidth);
                    Marshal.Copy(uv, 0, chroma + pair * codedWidth, codedWidth);
                    return rows;
                },
                rows => { });
        }

        /// <summary>Copia una fila BGRA y repite el último píxel hasta el ancho codificado.</summary>
        private static void ReadRow(IntPtr source, int stride, int width, int y, byte[] row, int codedWidth)
        {
            Marshal.Copy(source + y * stride, row, 0, width * 4);
            int last = (width - 1) * 4;
            for (int x = width; x < codedWidth; x++)
            {
                int i = x * 4;
                row[i] = row[last];
                row[i + 1] = row[last + 1];
                row[i + 2] = row[last + 2];
                row[i + 3] = row[last + 3];
            }
        }

        /// <summary>NV12 (<paramref name="frameHeight"/> filas de luma con paso <paramref name="stride"/>) a BGRA recortado a width × height.</summary>
        public static void ToBgra(IntPtr source, int stride, int frameHeight, byte[] bgra, int width, int height)
        {
            IntPtr chroma = source + stride * frameHeight;
            int chromaBytes = ((width + 1) / 2) * 2;
            Parallel.For(0, (height + 1) / 2,
                () => new Rows { Y0 = new byte[width], Y1 = new byte[width], UV = new byte[chromaBytes] },
                (pair, state, rows) =>
                {
                    int y0 = pair * 2, y1 = y0 + 1;
                    Marshal.Copy(source + y0 * stride, rows.Y0, 0, width);
                    if (y1 < height) Marshal.Copy(source + y1 * stride, rows.Y1, 0, width);
                    Marshal.Copy(chroma + pair * stride, rows.UV, 0, chromaBytes);
                    WriteRow(rows.Y0, rows.UV, bgra, y0 * width * 4, width);
                    if (y1 < height) WriteRow(rows.Y1, rows.UV, bgra, y1 * width * 4, width);
                    return rows;
                },
                rows => { });
        }

        private static void WriteRow(byte[] luma, byte[] uv, byte[] bgra, int offset, int width)
        {
            for (int x = 0; x < width; x++)
            {
                int y = luma[x] << 8;
                int c = x & ~1;
                int u = uv[c] - 128, v = uv[c + 1] - 128;
                int o = offset + x * 4;
                bgra[o] = Clamp((y + 475 * u + 128) >> 8);
                bgra[o + 1] = Clamp((y - 48 * u - 120 * v + 128) >> 8);
                bgra[o + 2] = Clamp((y + 403 * v + 128) >> 8);
                bgra[o + 3] = 255;
            }
        }

        private static byte Clamp(int value)
        {
            return value < 0 ? (byte)0 : value > 255 ? (byte)255 : (byte)value;
        }
    }

    /// <summary>Utilidades del formato de flujo H.264 (Annex B: unidades separadas por 00 00 01).</summary>
    internal static class AnnexB
    {
        /// <summary>Devuelve los datos en Annex B; convierte si vienen con longitudes de 4 bytes (AVCC).</summary>
        public static byte[] Normalize(byte[] data)
        {
            if (data == null || data.Length < 4) return data;
            if (data[0] == 0 && data[1] == 0 && (data[2] == 1 || data[2] == 0 && data[3] == 1)) return data;
            using (MemoryStream output = new MemoryStream(data.Length + 32))
            {
                int i = 0;
                while (i + 4 <= data.Length)
                {
                    int length = (data[i] << 24) | (data[i + 1] << 16) | (data[i + 2] << 8) | data[i + 3];
                    i += 4;
                    if (length <= 0 || length > data.Length - i) return data;
                    output.Write(new byte[] { 0, 0, 0, 1 }, 0, 4);
                    output.Write(data, i, length);
                    i += length;
                }
                return i == data.Length ? output.ToArray() : data;
            }
        }

        /// <summary>Si la unidad trae un IDR (tipo 5) y si trae parámetros de secuencia (tipo 7).</summary>
        public static void Inspect(byte[] data, out bool key, out bool hasSps)
        {
            key = hasSps = false;
            for (int i = 0; i + 3 < data.Length; i++)
            {
                if (data[i] != 0 || data[i + 1] != 0 || data[i + 2] != 1) continue;
                int type = data[i + 3] & 0x1F;
                if (type == 5) key = true;
                else if (type == 7) hasSps = true;
                i += 2;
            }
        }
    }
}
