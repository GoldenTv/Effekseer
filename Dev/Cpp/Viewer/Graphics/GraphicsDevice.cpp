#include "GraphicsDevice.h"
#include <EffekseerToolRuntime/RenderImage.h>
#include <png.h>

#include <spdlog/sinks/basic_file_sink.h>
#include <spdlog/spdlog.h>

#ifdef _WIN32
#include "Platform/DX11/efk.GraphicsDX11.h"
#endif
#include "Platform/GL/efk.GraphicsGL.h"

namespace Effekseer::Tool
{

bool GraphicsDevice::Initialize(void* handle, int width, int height, bool isSRGBMode, Effekseer::Tool::DeviceType deviceType)
{
	spdlog::trace("GraphicsWindow::Initialize : Begin");
	isSRGBMode_ = isSRGBMode;
	deviceType_ = deviceType;

	// because internal buffer is 16bit
	int32_t spriteCount = 65000 / 4;

	if (deviceType == Effekseer::Tool::DeviceType::OpenGL)
	{
		graphics_ = std::make_shared<efk::GraphicsGL>();
	}
#ifdef _WIN32
	else if (deviceType == Effekseer::Tool::DeviceType::DirectX11)
	{
		graphics_ = std::make_shared<efk::GraphicsDX11>();
	}
	else
	{
		assert(0);
	}
#endif

	spdlog::trace("OK new ::efk::Graphics");

	if (!graphics_->Initialize(handle, width, height))
	{
		spdlog::trace("Graphics::Initialize(false)");
		graphics_.reset();
		return false;
	}

	spdlog::trace("GraphicsWindow::Initialize : End");
	return true;
}

void GraphicsDevice::Resize(int32_t width, int32_t height)
{
	graphics_->Resize(width, height);
}

void GraphicsDevice::ResetRenderTargets()
{
	graphics_->SetRenderTarget({nullptr}, nullptr);
}

void GraphicsDevice::ClearColor(uint8_t r, uint8_t g, uint8_t b, uint8_t a)
{
	graphics_->Clear({r, g, b, a});
}

void GraphicsDevice::Present()
{
	graphics_->Present();
}

std::shared_ptr<GraphicsDevice> GraphicsDevice::Create(void* handle, int width, int height, bool isSRGBMode, Effekseer::Tool::DeviceType deviceType)
{
	auto ret = std::make_shared<GraphicsDevice>();
	if (ret->Initialize(handle, width, height, isSRGBMode, deviceType))
	{
		return ret;
	}

	return nullptr;
}

} // namespace Effekseer::Tool

// The two handles have the same shared_ptr representation as the viewer's SWIG bindings.
extern "C"
#ifdef _WIN32
__declspec(dllexport)
#else
__attribute__((visibility("default")))
#endif
int32_t CaptureViewportPng(const std::shared_ptr<Effekseer::Tool::GraphicsDevice>* device,
						  const std::shared_ptr<Effekseer::ToolRuntime::RenderImage>* view,
						  uint8_t* output,
						  int32_t capacity) noexcept
{
	if (!device || !*device || !view || !*view || !(*view)->GetTexture() || !output || capacity <= 0)
	{
		return 0;
	}

	try
	{
		png_image image{};
		image.version = PNG_IMAGE_VERSION;
		image.width = (*view)->GetWidth();
		image.height = (*view)->GetHeight();
		image.format = PNG_FORMAT_RGBA;
		image.flags = PNG_IMAGE_FLAG_FAST;

		std::vector<Effekseer::Color> pixels;
		(*device)->GetGraphics()->SaveTexture((*view)->GetTexture(), pixels);
		if (pixels.empty() || pixels.size() != static_cast<size_t>(image.width) * image.height)
		{
			return 0;
		}

		// The viewport is displayed over an opaque background, even for additive particles.
		for (auto& pixel : pixels)
		{
			pixel.A = 255;
		}

		png_alloc_size_t size = capacity;
		const bool success = png_image_write_to_memory(&image, output, &size, 0, pixels.data(), 0, nullptr) != 0;
		png_image_free(&image);
		return success ? static_cast<int32_t>(size) : 0;
	}
	catch (...)
	{
		return 0;
	}
}