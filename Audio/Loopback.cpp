#define NOMINMAX
#include <windows.h>
#include <audioclient.h>
#include <audioclientactivationparams.h>
#include <mmdeviceapi.h>
#include <functiondiscoverykeys_devpkey.h>
#include <wrl.h>
#include <algorithm>
#include <memory>
#include <new>

using namespace Microsoft::WRL;

#define API extern "C" __declspec(dllexport) HRESULT __cdecl
#define CHECK(call) do { HRESULT hr_ = (call); if (FAILED(hr_)) return hr_; } while (false)

// The managed caller owns an MTA thread for the entire lifetime of a capture.
struct Capture {
    ComPtr<IAudioClient> client;
    ComPtr<IAudioCaptureClient> reader;
    ~Capture() { if (reader) client->Stop(); }
};

class Activation final : public RuntimeClass<RuntimeClassFlags<ClassicCom>,
    IActivateAudioInterfaceCompletionHandler, FtmBase> {
public:
    HANDLE done = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    HRESULT status = E_PENDING;
    ComPtr<IAudioClient> client;

    ~Activation() { if (done) CloseHandle(done); }

    STDMETHODIMP ActivateCompleted(IActivateAudioInterfaceAsyncOperation* operation) override {
        ComPtr<IUnknown> result;
        HRESULT activation = E_FAIL;
        HRESULT hr = operation->GetActivateResult(&activation, &result);
        status = FAILED(hr) ? hr : activation;
        if (SUCCEEDED(status)) status = result ? result.As(&client) : E_POINTER;
        SetEvent(done);
        return S_OK;
    }
};

static HRESULT ActivateProcess(DWORD pid, IAudioClient** client) {
    AUDIOCLIENT_ACTIVATION_PARAMS params = {};
    params.ActivationType = AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK;
    params.ProcessLoopbackParams.TargetProcessId = pid;
    params.ProcessLoopbackParams.ProcessLoopbackMode = PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE;
    PROPVARIANT argument = {};
    argument.vt = VT_BLOB;
    argument.blob.cbSize = sizeof(params);
    argument.blob.pBlobData = reinterpret_cast<BYTE*>(&params);
    auto callback = Make<Activation>();
    if (!callback || !callback->done) return E_OUTOFMEMORY;
    ComPtr<IActivateAudioInterfaceAsyncOperation> operation;
    CHECK(ActivateAudioInterfaceAsync(VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK,
        __uuidof(IAudioClient), &argument, callback.Get(), &operation));
    if (WaitForSingleObject(callback->done, 5000) != WAIT_OBJECT_0)
        return HRESULT_FROM_WIN32(ERROR_TIMEOUT);
    CHECK(callback->status);
    return callback->client.CopyTo(client);
}

using DeviceCallback = void (__cdecl*)(const wchar_t*, const wchar_t*, int);

// Driver/Win2HomePod.inf writes the marker on the speaker endpoint. Some
// audio stacks expose only the underlying device interface's friendly name.
static bool IsHomePodDevice(IPropertyStore* properties) {
    static const PROPERTYKEY marker = {
        {0x21500f71, 0x0a03, 0x4b85, {0xa1,0x17,0x3e,0x17,0x75,0xd0,0xa3,0xd3}}, 2
    };
    PROPVARIANT value = {};
    bool found = SUCCEEDED(properties->GetValue(marker, &value)) &&
                 value.vt == VT_UI4 && value.ulVal == 1;
    PropVariantClear(&value);
    if (found) return true;
    found = SUCCEEDED(properties->GetValue(PKEY_DeviceInterface_FriendlyName, &value)) &&
            value.vt == VT_LPWSTR && value.pwszVal && _wcsicmp(value.pwszVal, L"Win2HomePod") == 0;
    PropVariantClear(&value);
    return found;
}

API DefaultOutput(int role, LPWSTR* result) {
    if (role != eConsole && role != eMultimedia) return E_INVALIDARG;
    ComPtr<IMMDeviceEnumerator> devices;
    ComPtr<IMMDevice> output;
    CHECK(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, IID_PPV_ARGS(&devices)));
    CHECK(devices->GetDefaultAudioEndpoint(eRender, static_cast<ERole>(role), &output));
    return output->GetId(result);
}

// Windows exposes no public setter. Only use this optional interface when the
// user chooses automatic routing, and never change the communications role.
struct __declspec(uuid("f8679f50-850a-41cf-9c72-430f290290c8")) Policy : IUnknown {
    virtual HRESULT STDMETHODCALLTYPE GetMixFormat() = 0;
    virtual HRESULT STDMETHODCALLTYPE GetDeviceFormat() = 0;
    virtual HRESULT STDMETHODCALLTYPE ResetDeviceFormat() = 0;
    virtual HRESULT STDMETHODCALLTYPE SetDeviceFormat() = 0;
    virtual HRESULT STDMETHODCALLTYPE GetProcessingPeriod() = 0;
    virtual HRESULT STDMETHODCALLTYPE SetProcessingPeriod() = 0;
    virtual HRESULT STDMETHODCALLTYPE GetShareMode() = 0;
    virtual HRESULT STDMETHODCALLTYPE SetShareMode() = 0;
    virtual HRESULT STDMETHODCALLTYPE GetPropertyValue() = 0;
    virtual HRESULT STDMETHODCALLTYPE SetPropertyValue() = 0;
    virtual HRESULT STDMETHODCALLTYPE SetDefaultEndpoint(LPCWSTR id, ERole role) = 0;
};
class __declspec(uuid("870af99c-171d-4f9e-af0d-e63df40c2bc9")) PolicyClient;

API SetOutput(int role, LPCWSTR id) {
    if (role != eConsole && role != eMultimedia) return E_INVALIDARG;
    ComPtr<Policy> policy;
    CHECK(CoCreateInstance(__uuidof(PolicyClient), nullptr, CLSCTX_ALL, IID_PPV_ARGS(&policy)));
    return policy->SetDefaultEndpoint(id, static_cast<ERole>(role));
}

API ListPlaybackDevices(DeviceCallback add) {
    ComPtr<IMMDeviceEnumerator> devices;
    CHECK(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, IID_PPV_ARGS(&devices)));
    ComPtr<IMMDeviceCollection> outputs;
    CHECK(devices->EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, &outputs));
    UINT count = 0;
    CHECK(outputs->GetCount(&count));
    for (UINT i = 0; i < count; ++i) {
        ComPtr<IMMDevice> output;
        ComPtr<IPropertyStore> properties;
        LPWSTR id = nullptr;
        if (FAILED(outputs->Item(i, &output)) ||
            FAILED(output->OpenPropertyStore(STGM_READ, &properties)) ||
            FAILED(output->GetId(&id))) continue;
        PROPVARIANT name = {};
        if (SUCCEEDED(properties->GetValue(PKEY_Device_FriendlyName, &name)) && name.vt == VT_LPWSTR)
            add(id, name.pwszVal, IsHomePodDevice(properties.Get()) ? 1 : 0);
        PropVariantClear(&name);
        CoTaskMemFree(id);
    }
    return S_OK;
}

API OpenCapture(DWORD pid, const wchar_t* id, Capture** handle) {
    *handle = nullptr;
    std::unique_ptr<Capture> capture(new(std::nothrow) Capture);
    if (!capture) return E_OUTOFMEMORY;
    if (pid) {
        CHECK(ActivateProcess(pid, &capture->client));
    } else {
        ComPtr<IMMDeviceEnumerator> devices;
        CHECK(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, IID_PPV_ARGS(&devices)));
        ComPtr<IMMDevice> output;
        if (id && *id) {
            CHECK(devices->GetDevice(id, &output));
        } else {
            CHECK(devices->GetDefaultAudioEndpoint(eRender, eMultimedia, &output));
        }
        CHECK(output->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, &capture->client));
    }

    // Let the Windows audio engine downmix and resample before crossing the pipe.
    WAVEFORMATEX pcm = {WAVE_FORMAT_PCM, 2, 44100, 44100 * 4, 4, 16, 0};
    DWORD flags = AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM |
                  AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
    CHECK(capture->client->Initialize(AUDCLNT_SHAREMODE_SHARED, flags, 1000000, 0, &pcm, nullptr));
    CHECK(capture->client->GetService(IID_PPV_ARGS(&capture->reader)));
    CHECK(capture->client->Start());
    *handle = capture.release();
    return S_OK;
}

API ReadCapture(Capture* capture, short* stereo, UINT capacityFrames, UINT* frames) {
    *frames = 0;
    UINT count = 0;
    CHECK(capture->reader->GetNextPacketSize(&count));
    if (!count) return S_OK;
    BYTE* data = nullptr;
    DWORD flags = 0;
    CHECK(capture->reader->GetBuffer(&data, &count, &flags, nullptr, nullptr));
    if (count > capacityFrames) {
        capture->reader->ReleaseBuffer(count);
        return HRESULT_FROM_WIN32(ERROR_INSUFFICIENT_BUFFER);
    }
    if (flags & AUDCLNT_BUFFERFLAGS_SILENT)
        std::fill_n(stereo, count * 2, short(0));
    else if (count)
        memcpy(stereo, data, count * 4);
    *frames = count;
    return capture->reader->ReleaseBuffer(count);
}

API CloseCapture(Capture* capture) {
    delete capture;
    return S_OK;
}
