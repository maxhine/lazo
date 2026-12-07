/* Comprueba en tiempo de compilación que las posiciones de las tablas virtuales, tamaños de estructuras y constantes
   que usa src/VideoInterop.cs coinciden con los encabezados de Windows. Ver scripts/check-video-abi.sh. */
#define COBJMACROS
#define CINTERFACE
#include <windows.h>
#include <stddef.h>
#include <dxgi1_2.h>
#include <d3d11.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mftransform.h>
#include <mfobjects.h>
#include <mferror.h>
#include <strmif.h>
#define SLOT(V,M,N) _Static_assert(offsetof(V,M)/sizeof(void*)==N, #V "." #M)
SLOT(IMFAttributesVtbl,GetUINT32,7);SLOT(IMFAttributesVtbl,GetUINT64,8);SLOT(IMFAttributesVtbl,GetGUID,10);
SLOT(IMFAttributesVtbl,GetAllocatedString,13);SLOT(IMFAttributesVtbl,GetBlobSize,14);SLOT(IMFAttributesVtbl,GetBlob,15);
SLOT(IMFAttributesVtbl,SetUINT32,21);SLOT(IMFAttributesVtbl,SetUINT64,22);SLOT(IMFAttributesVtbl,SetGUID,24);
SLOT(IMFMediaTypeVtbl,SetUINT32,21);SLOT(IMFTransformVtbl,GetOutputStreamInfo,7);
SLOT(IMFActivateVtbl,ActivateObject,33);SLOT(IMFActivateVtbl,ShutdownObject,34);
SLOT(IMFMediaEventVtbl,GetType,33);SLOT(IMFMediaEventVtbl,GetStatus,35);
SLOT(IMFSampleVtbl,SetSampleTime,36);SLOT(IMFSampleVtbl,SetSampleDuration,38);SLOT(IMFSampleVtbl,ConvertToContiguousBuffer,41);SLOT(IMFSampleVtbl,AddBuffer,42);
SLOT(IMFMediaBufferVtbl,Lock,3);SLOT(IMFMediaBufferVtbl,Unlock,4);SLOT(IMFMediaBufferVtbl,SetCurrentLength,6);
SLOT(IMFTransformVtbl,GetAttributes,8);SLOT(IMFTransformVtbl,GetOutputAvailableType,14);SLOT(IMFTransformVtbl,SetInputType,15);
SLOT(IMFTransformVtbl,SetOutputType,16);SLOT(IMFTransformVtbl,GetOutputCurrentType,18);SLOT(IMFTransformVtbl,ProcessMessage,23);
SLOT(IMFTransformVtbl,ProcessInput,24);SLOT(IMFTransformVtbl,ProcessOutput,25);SLOT(IMFTransformVtbl,GetInputAvailableType,13);
SLOT(IMFMediaEventGeneratorVtbl,GetEvent,3);SLOT(ICodecAPIVtbl,SetValue,9);
SLOT(IDXGIFactory1Vtbl,EnumAdapters1,12);SLOT(IDXGIAdapter1Vtbl,EnumOutputs,7);SLOT(IDXGIOutputVtbl,GetDesc,7);
SLOT(IDXGIOutput1Vtbl,DuplicateOutput,22);SLOT(IDXGIOutputDuplicationVtbl,GetDesc,7);SLOT(IDXGIOutputDuplicationVtbl,AcquireNextFrame,8);
SLOT(IDXGIOutputDuplicationVtbl,ReleaseFrame,14);SLOT(ID3D11DeviceVtbl,CreateTexture2D,5);
SLOT(ID3D11DeviceContextVtbl,Map,14);SLOT(ID3D11DeviceContextVtbl,Unmap,15);SLOT(ID3D11DeviceContextVtbl,CopyResource,47);
_Static_assert(sizeof(DXGI_OUTPUT_DESC)==96,"outdesc");_Static_assert(offsetof(DXGI_OUTPUT_DESC,Monitor)==88,"mon");
_Static_assert(sizeof(DXGI_OUTDUPL_FRAME_INFO)==48,"fi");_Static_assert(sizeof(DXGI_OUTDUPL_DESC)==36,"dd");
_Static_assert(sizeof(D3D11_TEXTURE2D_DESC)==44,"td");_Static_assert(sizeof(D3D11_MAPPED_SUBRESOURCE)==16,"ms");
_Static_assert(sizeof(MFT_OUTPUT_DATA_BUFFER)==32,"odb");_Static_assert(sizeof(MFT_OUTPUT_STREAM_INFO)==12,"osi");
_Static_assert(sizeof(VARIANT)==24,"var");
_Static_assert(MFT_MESSAGE_NOTIFY_BEGIN_STREAMING==0x10000000,"m");_Static_assert(MFT_MESSAGE_NOTIFY_START_OF_STREAM==0x10000003,"m2");
_Static_assert(MFT_MESSAGE_NOTIFY_END_STREAMING==0x10000001,"m3");
_Static_assert(METransformNeedInput==601&&METransformHaveOutput==602,"ev");
_Static_assert(MFT_ENUM_FLAG_HARDWARE==4&&MFT_ENUM_FLAG_SORTANDFILTER==0x40&&MFT_ENUM_FLAG_SYNCMFT==1,"ef");
_Static_assert(MFT_OUTPUT_STREAM_PROVIDES_SAMPLES==0x100&&MFT_OUTPUT_STREAM_CAN_PROVIDE_SAMPLES==0x200,"ps");
_Static_assert(MF_VERSION==0x20070,"ver");
_Static_assert(MF_E_TRANSFORM_NEED_MORE_INPUT==(HRESULT)0xC00D6D72&&MF_E_TRANSFORM_STREAM_CHANGE==(HRESULT)0xC00D6D61&&MF_E_NOTACCEPTING==(HRESULT)0xC00D36B5&&MF_E_NO_EVENTS_AVAILABLE==(HRESULT)0xC00D3E80&&MF_E_NO_MORE_TYPES==(HRESULT)0xC00D36B9,"hr");
_Static_assert(DXGI_ERROR_WAIT_TIMEOUT==(HRESULT)0x887A0027&&DXGI_ERROR_ACCESS_LOST==(HRESULT)0x887A0026&&DXGI_ERROR_NOT_FOUND==(HRESULT)0x887A0002,"dx");
_Static_assert(MF_EVENT_FLAG_NO_WAIT==1,"nw");
int main(void){return 0;}
