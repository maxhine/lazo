using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Lazo
{
    /// <summary>Error de DXGI, Direct3D o Media Foundation, con su HRESULT.</summary>
    internal sealed class VideoException : Exception
    {
        public readonly int Code;
        public VideoException(string what, int code) : base(what + " (0x" + code.ToString("X8") + ")") { Code = code; }
    }

    /// <summary>
    /// Llamadas a interfaces COM por su posición en la tabla virtual, sin envoltorios del runtime: así se controla
    /// exactamente cuándo se libera cada objeto (las texturas y muestras de vídeo no deben esperar al recolector).
    /// Las posiciones están comprobadas contra los encabezados de Windows (ver tests/video-abi.c).
    /// </summary>
    internal static class Com
    {
        private static class Cache<T> where T : class
        {
            public static readonly Dictionary<IntPtr, T> Map = new Dictionary<IntPtr, T>();
        }

        public static T Fn<T>(IntPtr obj, int slot) where T : class
        {
            if (obj == IntPtr.Zero) throw new VideoException("Objeto COM nulo", unchecked((int)0x80004003));
            IntPtr fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size);
            Dictionary<IntPtr, T> map = Cache<T>.Map;
            lock (map)
            {
                T d;
                if (!map.TryGetValue(fn, out d))
                {
                    d = (T)(object)Marshal.GetDelegateForFunctionPointer(fn, typeof(T));
                    map[fn] = d;
                }
                return d;
            }
        }

        public static IntPtr Query(IntPtr obj, Guid iid)
        {
            if (obj == IntPtr.Zero) return IntPtr.Zero;
            IntPtr result;
            return Marshal.QueryInterface(obj, ref iid, out result) >= 0 ? result : IntPtr.Zero;
        }

        public static void Release(ref IntPtr obj)
        {
            IntPtr value = obj;
            obj = IntPtr.Zero;
            if (value != IntPtr.Zero) Marshal.Release(value);
        }

        public static void Check(int hr, string what)
        {
            if (hr < 0) throw new VideoException(what, hr);
        }

        // Firmas que se usan (todas stdcall; el primer argumento es el propio objeto).
        public delegate int Void0(IntPtr self);
        public delegate void Void0NoResult(IntPtr self);
        public delegate int OutPtr(IntPtr self, out IntPtr value);
        public delegate int OutInt(IntPtr self, out int value);
        public delegate int InPtr(IntPtr self, IntPtr value);
        public delegate int InInt(IntPtr self, int value);
        public delegate int InLong(IntPtr self, long value);
        public delegate int IntOutPtr(IntPtr self, int index, out IntPtr value);
        public delegate int IntIntOutPtr(IntPtr self, int a, int b, out IntPtr value);
        public delegate int IntPtrInt(IntPtr self, int a, IntPtr b, int c);
        public delegate int IntPtrArg(IntPtr self, int a, IntPtr b);
        public delegate int PtrOutPtr(IntPtr self, IntPtr a, out IntPtr value);
        public delegate int GuidInt(IntPtr self, ref Guid key, int value);
        public delegate int GuidLong(IntPtr self, ref Guid key, long value);
        public delegate int GuidGuid(IntPtr self, ref Guid key, ref Guid value);
        public delegate int GuidOutInt(IntPtr self, ref Guid key, out int value);
        public delegate int GuidOutLong(IntPtr self, ref Guid key, out long value);
        public delegate int GuidOutGuid(IntPtr self, ref Guid key, out Guid value);
        public delegate int GuidOutPtr(IntPtr self, ref Guid key, out IntPtr value);
        public delegate int GuidOutPtrInt(IntPtr self, ref Guid key, out IntPtr value, out int length);
        public delegate int GuidPtrIntOutInt(IntPtr self, ref Guid key, IntPtr buffer, int size, out int written);
        public delegate int GuidVariant(IntPtr self, ref Guid key, ref Variant value);
        public delegate int Lock3(IntPtr self, out IntPtr buffer, out int max, out int current);
        public delegate int StreamInfo(IntPtr self, int stream, out MftOutputStreamInfo info);
        public delegate int ProcessOutputFn(IntPtr self, int flags, int count, ref MftOutputDataBuffer buffer, out int status);
        public delegate int OutputDesc(IntPtr self, out DxgiOutputDesc desc);
        public delegate void DuplDesc(IntPtr self, out DxgiOutduplDesc desc);
        public delegate int AcquireFrame(IntPtr self, int timeout, out DxgiOutduplFrameInfo info, out IntPtr resource);
        public delegate int CreateTexture(IntPtr self, ref D3D11Texture2DDesc desc, IntPtr initial, out IntPtr texture);
        public delegate int MapFn(IntPtr self, IntPtr resource, int subresource, int type, int flags, out D3D11MappedSubresource mapped);
        public delegate void UnmapFn(IntPtr self, IntPtr resource, int subresource);
        public delegate void CopyResourceFn(IntPtr self, IntPtr destination, IntPtr source);
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct Variant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public long Value;

        public static Variant UInt32(uint value) { return new Variant { Type = 19, Value = value }; }
        public static Variant Bool(bool value) { return new Variant { Type = 11, Value = value ? 0xFFFF : 0 }; }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MftOutputStreamInfo { public int Flags, Size, Alignment; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MftOutputDataBuffer
    {
        public int StreamId;
        public IntPtr Sample;
        public int Status;
        public IntPtr Events;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MftRegisterTypeInfo { public Guid Major, Sub; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct DxgiOutputDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public Native.RECT DesktopCoordinates;
        public int AttachedToDesktop;
        public int Rotation;
        public IntPtr Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DxgiOutduplDesc
    {
        public int Width, Height, RefreshNumerator, RefreshDenominator, Format, ScanlineOrdering, Scaling;
        public int Rotation;
        public int DesktopImageInSystemMemory;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DxgiOutduplFrameInfo
    {
        public long LastPresentTime, LastMouseUpdateTime;
        public int AccumulatedFrames, RectsCoalesced, ProtectedContentMaskedOut;
        public int PointerX, PointerY, PointerVisible;
        public int TotalMetadataBufferSize, PointerShapeBufferSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11Texture2DDesc
    {
        public int Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccessFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct D3D11MappedSubresource
    {
        public IntPtr Data;
        public int RowPitch, DepthPitch;
    }

    /// <summary>Constantes, identificadores y funciones de DXGI, Direct3D 11 y Media Foundation.</summary>
    internal static class Mf
    {
        // HRESULT
        public const int S_OK = 0;
        public const int E_NOTIMPL = unchecked((int)0x80004001);
        public const int DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002);
        public const int DXGI_ERROR_ACCESS_LOST = unchecked((int)0x887A0026);
        public const int DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027);
        public const int MF_E_NOTACCEPTING = unchecked((int)0xC00D36B5);
        public const int MF_E_NO_MORE_TYPES = unchecked((int)0xC00D36B9);
        public const int MF_E_NO_EVENTS_AVAILABLE = unchecked((int)0xC00D3E80);
        public const int MF_E_TRANSFORM_TYPE_NOT_SET = unchecked((int)0xC00D6D60);
        public const int MF_E_TRANSFORM_STREAM_CHANGE = unchecked((int)0xC00D6D61);
        public const int MF_E_TRANSFORM_NEED_MORE_INPUT = unchecked((int)0xC00D6D72);

        // MFT_MESSAGE_TYPE
        public const int MessageFlush = 0;
        public const int MessageBeginStreaming = 0x10000000;
        public const int MessageEndStreaming = 0x10000001;
        public const int MessageStartOfStream = 0x10000003;

        // MFT_ENUM_FLAG
        public const int EnumSync = 0x1, EnumAsync = 0x2, EnumHardware = 0x4, EnumSortAndFilter = 0x40;
        public const int OutputProvidesSamples = 0x100, OutputCanProvideSamples = 0x200;
        public const int EventNeedInput = 601, EventHaveOutput = 602;

        // Posiciones en las tablas virtuales (IUnknown ocupa 0–2).
        public const int AttrGetUINT32 = 7, AttrGetUINT64 = 8, AttrGetGUID = 10, AttrGetAllocatedString = 13, AttrGetBlobSize = 14, AttrGetBlob = 15;
        public const int AttrSetUINT32 = 21, AttrSetUINT64 = 22, AttrSetGUID = 24;
        public const int ActivateObject = 33, ActivateShutdownObject = 34;
        public const int EventGetType = 33, EventGetStatus = 35;
        public const int SampleSetSampleTime = 36, SampleSetSampleDuration = 38, SampleConvertToContiguousBuffer = 41, SampleAddBuffer = 42;
        public const int BufferLock = 3, BufferUnlock = 4, BufferSetCurrentLength = 6;
        public const int TransformGetOutputStreamInfo = 7, TransformGetAttributes = 8, TransformGetInputAvailableType = 13, TransformGetOutputAvailableType = 14;
        public const int TransformSetInputType = 15, TransformSetOutputType = 16, TransformGetOutputCurrentType = 18;
        public const int TransformProcessMessage = 23, TransformProcessInput = 24, TransformProcessOutput = 25;
        public const int GeneratorGetEvent = 3;
        public const int CodecSetValue = 9;
        public const int FactoryEnumAdapters1 = 12;
        public const int AdapterEnumOutputs = 7;
        public const int OutputGetDesc = 7, Output1DuplicateOutput = 22;
        public const int DuplicationGetDesc = 7, DuplicationAcquireNextFrame = 8, DuplicationReleaseFrame = 14;
        public const int DeviceCreateTexture2D = 5;
        public const int ContextMap = 14, ContextUnmap = 15, ContextCopyResource = 47;

        // Interfaces
        public static readonly Guid IID_IDXGIFactory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        public static readonly Guid IID_IDXGIOutput1 = new Guid("00cddea8-939b-4b83-a340-a685226666cc");
        public static readonly Guid IID_ID3D11Texture2D = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        public static readonly Guid IID_IMFTransform = new Guid("bf94c121-5b05-4e6f-8000-ba598961414d");
        public static readonly Guid IID_IMFMediaEventGenerator = new Guid("2cd0bd52-bcd5-4b89-b62c-eadc0c031e7d");
        public static readonly Guid IID_ICodecAPI = new Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da");
        public static readonly Guid CLSID_MSH264Decoder = new Guid("62ce7e72-4c71-4d20-b15d-452831a87d9d");

        // Categorías y formatos
        public static readonly Guid CategoryVideoEncoder = new Guid("f79eac7d-e545-4387-bdee-d647d7bde42a");
        public static readonly Guid MediaTypeVideo = new Guid("73646976-0000-0010-8000-00aa00389b71");
        public static readonly Guid FormatH264 = new Guid("34363248-0000-0010-8000-00aa00389b71");
        public static readonly Guid FormatNV12 = new Guid("3231564e-0000-0010-8000-00aa00389b71");

        // Atributos
        public static readonly Guid MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        public static readonly Guid MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        public static readonly Guid MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        public static readonly Guid MT_FRAME_RATE = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        public static readonly Guid MT_PIXEL_ASPECT_RATIO = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
        public static readonly Guid MT_INTERLACE_MODE = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
        public static readonly Guid MT_AVG_BITRATE = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
        public static readonly Guid MT_MPEG2_PROFILE = new Guid("ad76a80b-2d5c-4e0b-b375-64e520137036");
        public static readonly Guid MT_DEFAULT_STRIDE = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        public static readonly Guid MT_MPEG_SEQUENCE_HEADER = new Guid("3c036de7-3ad0-4c9e-9216-ee6d6ac21cb3");
        public static readonly Guid TRANSFORM_ASYNC = new Guid("f81a699a-649a-497d-8c73-29f8fed6ad7a");
        public static readonly Guid TRANSFORM_ASYNC_UNLOCK = new Guid("e5666d6b-3422-4eb6-a421-da7db1f8e207");
        public static readonly Guid LOW_LATENCY = new Guid("9c27891a-ed7a-40e1-88e8-b22727a024ee");
        public static readonly Guid FRIENDLY_NAME = new Guid("314ffbae-5b41-4c95-9c19-4e7d586face3");

        // ICodecAPI
        public static readonly Guid AVLowLatencyMode = new Guid("9c27891a-ed7a-40e1-88e8-b22727a024ee");
        public static readonly Guid AVEncCommonRateControlMode = new Guid("1c0608e9-370c-4710-8a58-cb6181c42423");
        public static readonly Guid AVEncCommonMeanBitRate = new Guid("f7222374-2144-4815-b550-a37f8e12ee52");
        public static readonly Guid AVEncCommonMaxBitRate = new Guid("9651eae4-39b9-4ebf-85ef-d7f444ec7465");
        public static readonly Guid AVEncMPVGOPSize = new Guid("95f31b26-95a4-41aa-9303-246a7fc6eef1");
        public static readonly Guid AVEncMPVDefaultBPictureCount = new Guid("8d390aac-dc5c-4200-b57f-814d04babab2");
        public static readonly Guid AVEncVideoForceKeyFrame = new Guid("398c1b98-8353-475a-9ef2-8f265d260345");

        private static int _started;

        /// <summary>Inicia Media Foundation una vez por proceso y COM en el hilo actual.</summary>
        public static void Start()
        {
            CoInitializeEx(IntPtr.Zero, 0);
            if (System.Threading.Interlocked.Exchange(ref _started, 1) == 1) return;
            int hr = MFStartup(0x20070, 0);
            if (hr < 0) { _started = 0; throw new VideoException("Media Foundation no está disponible", hr); }
        }

        public static void SetUInt32(IntPtr attributes, Guid key, int value)
        {
            Com.Check(Com.Fn<Com.GuidInt>(attributes, AttrSetUINT32)(attributes, ref key, value), "SetUINT32");
        }

        public static void SetUInt64(IntPtr attributes, Guid key, long value)
        {
            Com.Check(Com.Fn<Com.GuidLong>(attributes, AttrSetUINT64)(attributes, ref key, value), "SetUINT64");
        }

        public static void SetGuid(IntPtr attributes, Guid key, Guid value)
        {
            Com.Check(Com.Fn<Com.GuidGuid>(attributes, AttrSetGUID)(attributes, ref key, ref value), "SetGUID");
        }

        public static int GetUInt32(IntPtr attributes, Guid key, int fallback)
        {
            int value;
            return Com.Fn<Com.GuidOutInt>(attributes, AttrGetUINT32)(attributes, ref key, out value) >= 0 ? value : fallback;
        }

        public static long GetUInt64(IntPtr attributes, Guid key, long fallback)
        {
            long value;
            return Com.Fn<Com.GuidOutLong>(attributes, AttrGetUINT64)(attributes, ref key, out value) >= 0 ? value : fallback;
        }

        public static Guid GetGuid(IntPtr attributes, Guid key)
        {
            Guid value;
            return Com.Fn<Com.GuidOutGuid>(attributes, AttrGetGUID)(attributes, ref key, out value) >= 0 ? value : Guid.Empty;
        }

        public static string GetString(IntPtr attributes, Guid key)
        {
            IntPtr text;
            int length;
            if (Com.Fn<Com.GuidOutPtrInt>(attributes, AttrGetAllocatedString)(attributes, ref key, out text, out length) < 0 || text == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(text, length); }
            finally { Marshal.FreeCoTaskMem(text); }
        }

        public static byte[] GetBlob(IntPtr attributes, Guid key)
        {
            int size;
            if (Com.Fn<Com.GuidOutInt>(attributes, AttrGetBlobSize)(attributes, ref key, out size) < 0 || size <= 0 || size > 1 << 20) return null;
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                int written;
                if (Com.Fn<Com.GuidPtrIntOutInt>(attributes, AttrGetBlob)(attributes, ref key, buffer, size, out written) < 0) return null;
                byte[] result = new byte[Math.Min(size, written)];
                Marshal.Copy(buffer, result, 0, result.Length);
                return result;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        public static void SetCodec(IntPtr codec, Guid key, Variant value)
        {
            if (codec == IntPtr.Zero) return;
            Com.Fn<Com.GuidVariant>(codec, CodecSetValue)(codec, ref key, ref value);
        }

        public static bool TrySetCodec(IntPtr codec, Guid key, Variant value)
        {
            return codec != IntPtr.Zero && Com.Fn<Com.GuidVariant>(codec, CodecSetValue)(codec, ref key, ref value) >= 0;
        }

        public static long Pack(int high, int low) { return ((long)(uint)high << 32) | (uint)low; }

        /// <summary>Muestra con un búfer en memoria del tamaño pedido, lista para escribir.</summary>
        public static IntPtr CreateSample(int capacity, out IntPtr buffer)
        {
            IntPtr sample;
            Com.Check(MFCreateSample(out sample), "MFCreateSample");
            buffer = IntPtr.Zero;
            try
            {
                Com.Check(MFCreateMemoryBuffer(capacity, out buffer), "MFCreateMemoryBuffer");
                Com.Check(Com.Fn<Com.InPtr>(sample, SampleAddBuffer)(sample, buffer), "AddBuffer");
                return sample;
            }
            catch
            {
                Com.Release(ref buffer);
                Com.Release(ref sample);
                throw;
            }
        }

        /// <summary>Copia el contenido de una muestra a un arreglo.</summary>
        public static byte[] ReadSample(IntPtr sample)
        {
            IntPtr buffer;
            Com.Check(Com.Fn<Com.OutPtr>(sample, SampleConvertToContiguousBuffer)(sample, out buffer), "ConvertToContiguousBuffer");
            try
            {
                IntPtr data;
                int max, current;
                Com.Check(Com.Fn<Com.Lock3>(buffer, BufferLock)(buffer, out data, out max, out current), "Lock");
                try
                {
                    byte[] bytes = new byte[current];
                    Marshal.Copy(data, bytes, 0, current);
                    return bytes;
                }
                finally { Com.Fn<Com.Void0>(buffer, BufferUnlock)(buffer); }
            }
            finally { Com.Release(ref buffer); }
        }

        [DllImport("ole32.dll")] public static extern int CoInitializeEx(IntPtr reserved, int flags);
        [DllImport("ole32.dll")] public static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, int context, ref Guid iid, out IntPtr result);
        [DllImport("mfplat.dll")] public static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IntPtr type);
        [DllImport("mfplat.dll")] public static extern int MFCreateSample(out IntPtr sample);
        [DllImport("mfplat.dll")] public static extern int MFCreateMemoryBuffer(int length, out IntPtr buffer);
        [DllImport("mfplat.dll")] public static extern int MFTEnumEx(Guid category, int flags, ref MftRegisterTypeInfo input, ref MftRegisterTypeInfo output, out IntPtr activates, out int count);
        [DllImport("dxgi.dll")] public static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);
        [DllImport("d3d11.dll")] public static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, int flags, IntPtr levels, int levelCount, int sdkVersion, out IntPtr device, out int level, out IntPtr context);
        [DllImport("kernel32.dll")] public static extern int SetErrorMode(int mode);
    }
}
