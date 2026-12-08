# Comprueba que cada GUID de src/VideoInterop.cs coincide con los encabezados de Windows (mingw-w64).
import re,glob,sys
src=open(sys.argv[1]).read()
include=sys.argv[2]
mine=dict(re.findall(r'Guid (\w+) = new Guid\("([0-9a-f-]+)"\)',src))
names={'IID_IDXGIFactory1':'IDXGIFactory1','IID_IDXGIOutput1':'IDXGIOutput1','IID_ID3D11Texture2D':'ID3D11Texture2D','IID_IMFTransform':'IMFTransform','IID_IMFMediaEventGenerator':'IMFMediaEventGenerator','IID_ICodecAPI':'ICodecAPI',
'CLSID_MSH264Decoder':'CLSID_CMSH264DecoderMFT','CategoryVideoEncoder':'MFT_CATEGORY_VIDEO_ENCODER','MediaTypeVideo':'MFMediaType_Video','FormatH264':'MFVideoFormat_H264','FormatNV12':'MFVideoFormat_NV12',
'MT_MAJOR_TYPE':'MF_MT_MAJOR_TYPE','MT_SUBTYPE':'MF_MT_SUBTYPE','MT_FRAME_SIZE':'MF_MT_FRAME_SIZE','MT_FRAME_RATE':'MF_MT_FRAME_RATE','MT_PIXEL_ASPECT_RATIO':'MF_MT_PIXEL_ASPECT_RATIO','MT_INTERLACE_MODE':'MF_MT_INTERLACE_MODE','MT_AVG_BITRATE':'MF_MT_AVG_BITRATE','MT_MPEG2_PROFILE':'MF_MT_MPEG2_PROFILE','MT_DEFAULT_STRIDE':'MF_MT_DEFAULT_STRIDE','MT_MPEG_SEQUENCE_HEADER':'MF_MT_MPEG_SEQUENCE_HEADER',
'TRANSFORM_ASYNC':'MF_TRANSFORM_ASYNC','TRANSFORM_ASYNC_UNLOCK':'MF_TRANSFORM_ASYNC_UNLOCK','LOW_LATENCY':'MF_LOW_LATENCY','FRIENDLY_NAME':'MFT_FRIENDLY_NAME_Attribute',
'AVLowLatencyMode':'CODECAPI_AVLowLatencyMode','AVEncCommonRateControlMode':'CODECAPI_AVEncCommonRateControlMode','AVEncCommonMeanBitRate':'CODECAPI_AVEncCommonMeanBitRate','AVEncCommonMaxBitRate':'CODECAPI_AVEncCommonMaxBitRate','AVEncMPVGOPSize':'CODECAPI_AVEncMPVGOPSize','AVEncMPVDefaultBPictureCount':'CODECAPI_AVEncMPVDefaultBPictureCount','AVEncVideoForceKeyFrame':'CODECAPI_AVEncVideoForceKeyFrame'}
text=''.join(open(f,errors='ignore').read() for f in glob.glob(include+'/*.h'))
def norm(parts):
    p=[int(x,16) for x in parts]
    return '%08x-%04x-%04x-%02x%02x-%02x%02x%02x%02x%02x%02x'%tuple(p)
bad=0
for k,v in mine.items():
    n=names[k]; found=None
    m=re.search(r'(?:DEFINE_GUID|EXTERN_GUID)\s*\(\s*'+n+r'\s*,\s*'+r'\s*,\s*'.join([r'(0x[0-9a-fA-F]+)']*11),text)
    if m: found=norm(m.groups())
    if not found:
        m=re.search(r'MIDL_INTERFACE\("([0-9a-fA-F-]+)"\)\s*'+n+r'\b',text) or re.search(r'DEFINE_GUID\(IID_'+n+r'\s*,\s*'+r'\s*,\s*'.join([r'(0x[0-9a-fA-F]+)']*11),text)
        if m: found=m.group(1).lower() if len(m.groups())==1 else norm(m.groups())
    if not found:
        m=re.search(r'__CRT_UUID_DECL\('+n+r',\s*'+r'\s*,\s*'.join([r'(0x[0-9a-fA-F]+)']*11),text)
        if m: found=norm(m.groups())
    if not found:
        m=re.search(r'define\s+STATIC_'+n+r'\s+'+r'\s*,\s*'.join([r'(0x[0-9a-fA-F]+)']*11),text)
        if m: found=norm(m.groups())
    if not found:
        m=re.search(r"DEFINE_MEDIATYPE_GUID\s*\(\s*"+n+r"\s*,\s*FCC\s*\('(....)'\)",text)
        if m:
            fcc=m.group(1).encode(); found='%08x-0000-0010-8000-00aa00389b71'%(fcc[0]|fcc[1]<<8|fcc[2]<<16|fcc[3]<<24)
    print(('OK ' if found==v else 'XX ')+k,v,found); bad+= found!=v
sys.exit(bad)
