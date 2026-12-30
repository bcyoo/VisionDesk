#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <cstdint>
#include <cstring>
#include <d3d11.h>
#include <d3d9.h>
#include <memory>
#include <mutex>
#include <windows.h>
#include <wrl/client.h>
using Microsoft::WRL::ComPtr;
#define API extern "C" __declspec(dllexport)

// All immediate-context operations run on the owning WPF thread.
namespace
{
struct Device
{
    ComPtr<IDirect3D9Ex> d9;
    ComPtr<IDirect3DDevice9Ex> bridge;
    ComPtr<ID3D11Device> d11;
    ComPtr<ID3D11DeviceContext> ctx;

    bool create()
    {
        if (FAILED(Direct3DCreate9Ex(D3D_SDK_VERSION, &d9)))
            return false;
        D3DPRESENT_PARAMETERS pp{};
        pp.BackBufferWidth = pp.BackBufferHeight = 1;
        pp.BackBufferFormat = D3DFMT_UNKNOWN;
        pp.SwapEffect = D3DSWAPEFFECT_DISCARD;
        pp.Windowed = TRUE;
        pp.hDeviceWindow = GetDesktopWindow();
        constexpr DWORD flags = D3DCREATE_HARDWARE_VERTEXPROCESSING | D3DCREATE_MULTITHREADED | D3DCREATE_FPU_PRESERVE;
        if (FAILED(d9->CreateDeviceEx(0, D3DDEVTYPE_HAL, pp.hDeviceWindow, flags, &pp, nullptr, &bridge)))
            return false;
        return SUCCEEDED(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                                           nullptr, 0, D3D11_SDK_VERSION, &d11, nullptr, &ctx));
    }
};
thread_local std::weak_ptr<Device> pool;

struct Surface
{
    std::shared_ptr<Device> device;
    ComPtr<ID3D11Texture2D> texture;
    ComPtr<IDirect3DTexture9> alias;
    ComPtr<IDirect3DSurface9> surface;
    int w = 0, h = 0;
    DWORD owner = GetCurrentThreadId();
    bool create(int width, int height)
    {
        w = width;
        h = height;
        device = pool.lock();
        if (!device || FAILED(device->d11->GetDeviceRemovedReason()))
        {
            device = std::make_shared<Device>();
            if (!device->create())
                return false;
            pool = device;
        }
        D3D11_TEXTURE2D_DESC desc{};
        desc.Width = w;
        desc.Height = h;
        desc.ArraySize = desc.MipLevels = 1;
        desc.SampleDesc.Count = 1;
        desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        desc.BindFlags = D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE;
        desc.MiscFlags = D3D11_RESOURCE_MISC_SHARED;
        if (FAILED(device->d11->CreateTexture2D(&desc, nullptr, &texture)))
            return false;
        ComPtr<IDXGIResource> resource;
        HANDLE shared = nullptr;
        if (FAILED(texture.As(&resource)) || FAILED(resource->GetSharedHandle(&shared)))
            return false;
        // Legacy DXGI shared handle, lifetime tied to the texture (not an NT handle).
        if (FAILED(device->bridge->CreateTexture(w, h, 1, D3DUSAGE_RENDERTARGET, D3DFMT_A8R8G8B8, D3DPOOL_DEFAULT,
                                                 &alias, &shared)))
            return false;
        return SUCCEEDED(alias->GetSurfaceLevel(0, &surface));
    }
};
} // namespace
API Surface *vd_surface(int w, int h) noexcept
{
    if (w < 1 || h < 1 || w > 4096 || h > 4096)
        return nullptr;
    try
    {
        auto s = std::make_unique<Surface>();
        return s->create(w, h) ? s.release() : nullptr;
    }
    catch (...)
    {
        return nullptr;
    }
}
API void vd_release(Surface *s) noexcept
{
    delete s;
}
API IDirect3DSurface9 *vd_present(Surface *s, const uint8_t *src, int length, int pitch) noexcept
{
    if (!s || !src || pitch < s->w * 4 || int64_t(pitch) * s->h > length || s->owner != GetCurrentThreadId())
        return nullptr;
    auto &d = *s->device;
    if (FAILED(d.d11->GetDeviceRemovedReason()))
        return nullptr;
    d.ctx->UpdateSubresource(s->texture.Get(), 0, nullptr, src, pitch, 0);
    d.ctx->Flush();
    return SUCCEEDED(d.d11->GetDeviceRemovedReason()) ? s->surface.Get() : nullptr;
}
// Synchronous readback for verification only. Check each row, including any extra GPU pitch.
API int vd_match(Surface *s, const uint8_t *src, int length) noexcept
{
    if (!s || !src || length < s->w * s->h * 4 || s->owner != GetCurrentThreadId())
        return 0;
    auto &d = *s->device;
    D3D11_TEXTURE2D_DESC desc{};
    s->texture->GetDesc(&desc);
    desc.BindFlags = 0;
    desc.MiscFlags = 0;
    desc.Usage = D3D11_USAGE_STAGING;
    desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    ComPtr<ID3D11Texture2D> temp;
    if (FAILED(d.d11->CreateTexture2D(&desc, nullptr, &temp)))
        return 0;
    d.ctx->CopyResource(temp.Get(), s->texture.Get());
    D3D11_MAPPED_SUBRESOURCE map{};
    if (FAILED(d.ctx->Map(temp.Get(), 0, D3D11_MAP_READ, 0, &map)))
        return 0;
    int ok = 1;
    for (int y = 0; y < s->h; ++y)
    {
        if (std::memcmp(static_cast<const uint8_t *>(map.pData) + size_t(y) * map.RowPitch, src + size_t(y) * s->w * 4,
                        s->w * 4) != 0)
        {
            ok = 0;
            break;
        }
    }
    d.ctx->Unmap(temp.Get(), 0);
    return ok;
}
