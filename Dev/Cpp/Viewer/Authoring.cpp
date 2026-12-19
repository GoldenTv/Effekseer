#include <EffekseerMaterial/efkMat.Library.h>
#include <EffekseerMaterial/ThirdParty/picojson.h>
#ifdef _WIN32
#include <EffekseerMaterialCompiler/DirectX11/EffekseerMaterialCompilerDX11.h>
#define AUTHORING_API extern "C" __declspec(dllexport)
#else
#include <EffekseerMaterialCompiler/OpenGL/EffekseerMaterialCompilerGL.h>
#define AUTHORING_API extern "C" __attribute__((visibility("default")))
#endif
#include <png.h>
#include <stdexcept>

namespace
{
using namespace EffekseerMaterial;
using Json = picojson::value;

// Returned buffers are copied by the managed caller before the next call on this thread.
thread_local std::vector<uint8_t> buffer;
thread_local std::string message;

std::string Catalog()
{
	Library library;
	picojson::object catalog;
	for (const auto& item : library.Contents)
	{
		auto type = item->Create();
		auto describe = [](const auto& members)
		{
			picojson::object values;
			for (const auto& m : members)
			{
				static const char* names[] = {"float", "float2", "float3", "float4", "floatN", "bool", "texture",
											  "string", "function", "enum", "int", "gradient", "unknown"};
				values[m->Name] = Json(std::string(names[static_cast<int>(m->Type)]));
			}
			return Json(values);
		};
		// DATA stores positional properties, while picojson objects sort keys.
		picojson::array order;
		for (const auto& property : type->Properties)
			order.emplace_back(property->Name);
		catalog[item->Name] = Json(picojson::object{{"inputs", describe(type->InputPins)},
												{"parameterOrder", Json(order)},
												{"outputs", describe(type->OutputPins)},
												{"parameters", describe(type->Properties)}});
	}
	return Json(catalog).serialize();
}

void SetParameter(Material& material, Node& node, const std::string& key, const Json& value)
{
	auto prop = node.GetProperty(key);
	if (!prop)
		throw std::runtime_error("Unknown shader property " + key);
	auto type = node.Parameter->Properties[node.Parameter->GetPropertyIndex(key)]->Type;
	if (type == ValueType::Texture || type == ValueType::String)
	{
		prop->Str = value.get<std::string>();
		if (type == ValueType::Texture && !prop->Str.empty())
			material.FindTexture(prop->Str.c_str());
	}
	else if (type == ValueType::Gradient)
	{
		auto& g = *prop->GradientData;
		g.ColorCount = g.AlphaCount = 0;
		const auto& colors = value.get("colorMarkers").get<picojson::array>();
		const auto& alphas = value.get("alphaMarkers").get<picojson::array>();
		if (colors.size() > Gradient::MarkerMax || alphas.size() > Gradient::MarkerMax)
			throw std::runtime_error("At most 8 gradient markers of each kind.");
		for (const auto& c : colors)
		{
			auto& marker = g.Colors[g.ColorCount++];
			marker.Position = static_cast<float>(c.get("position").get<double>());
			marker.Intensity = static_cast<float>(c.get("intensity").get<double>());
			marker.Color = {static_cast<float>(c.get("r").get<double>()), static_cast<float>(c.get("g").get<double>()),
							static_cast<float>(c.get("b").get<double>())};
		}
		for (const auto& a : alphas)
		{
			auto& marker = g.Alphas[g.AlphaCount++];
			marker.Position = static_cast<float>(a.get("position").get<double>());
			marker.Alpha = static_cast<float>(a.get("alpha").get<double>());
		}
	}
	else if (value.is<picojson::array>())
	{
		size_t i = 0;
		for (const auto& v : value.get<picojson::array>())
			prop->Floats.at(i++) = static_cast<float>(v.get<double>());
	}
	else
	{
		prop->Floats[0] = value.is<bool>() ? (value.get<bool>() ? 1.0f : 0.0f) : static_cast<float>(value.get<double>());
	}
}

void ReadDescription(const Json& spec, const std::shared_ptr<NodeDescription>& desc)
{
	if (!desc)
		return;
	if (spec.contains("summary"))
		desc->Summary = spec.get("summary").get<std::string>();
	if (spec.contains("detail"))
		desc->Detail = spec.get("detail").get<std::string>();
}

void Build(const Json& graph, const char* path)
{
	auto library = std::make_shared<Library>();
	auto material = std::make_shared<Material>();
	material->Initialize();
	if (graph.contains("customData"))
	{
		size_t index = 0;
		for (const auto& data : graph.get("customData").get<picojson::array>())
		{
			auto& target = material->CustomData.at(index++);
			ReadDescription(data, target.Description);
			size_t component = 0;
			for (const auto& v : data.get("values").get<picojson::array>())
				target.Values.at(component++) = static_cast<float>(v.get<double>());
		}
	}
	if (graph.contains("valueTextures"))
	{
		for (const auto& file : graph.get("valueTextures").get<picojson::array>())
			material->FindTexture(file.get<std::string>().c_str())->Type = TextureValueType::Value;
	}
	std::map<std::string, std::shared_ptr<Node>> nodes;
	for (const auto& spec : graph.get("nodes").get<picojson::array>())
	{
		auto type = library->FindContentWithTypeName(spec.get("type").get<std::string>().c_str());
		if (!type)
			throw std::runtime_error("Unknown node type.");
		auto node = type->Name == "Output" ? material->GetNodes().front() : material->CreateNode(type->Create(), true);
		node->Pos = Vector2DF(static_cast<float>(spec.get("x").get<double>()), static_cast<float>(spec.get("y").get<double>()));
		if (spec.contains("preview"))
			node->IsPreviewOpened = spec.get("preview").get<bool>();
		if (spec.contains("commentWidth") && spec.contains("commentHeight"))
			node->CommentSize = Vector2DF(static_cast<float>(spec.get("commentWidth").get<double>()),
										 static_cast<float>(spec.get("commentHeight").get<double>()));
		ReadDescription(spec, node->Description);
		nodes.emplace(spec.get("id").get<std::string>(), node);
		for (const auto& pair : spec.get("parameters").get<picojson::object>())
			SetParameter(*material, *node, pair.first, pair.second);
	}
	for (const auto& edge : graph.get("links").get<picojson::array>())
	{
		auto src = nodes.at(edge.get("from").get<std::string>());
		auto dst = nodes.at(edge.get("to").get<std::string>());
		auto output = src->OutputPins.at(src->GetOutputPinIndex(edge.get("output").get<std::string>()));
		auto input = dst->InputPins.at(dst->GetInputPinIndex(edge.get("input").get<std::string>()));
		auto result = material->ConnectPin(output, input);
		if (result != ConnectResultType::OK)
			throw std::runtime_error(result == ConnectResultType::Loop ? "Shader graph cycle." : "Incompatible shader pins.");
	}
	if (!path)
		return;
	material->UpdateWarnings();
	for (const auto& entry : nodes)
	{
		auto node = entry.second;
		if (node->CurrentWarning == WarningType::None)
			continue;
		static const char* reasons[] = {"None", "Wrong input type", "Invalid property", "Conflicting samplers",
										"Invalid parameter name", "Duplicate parameter name", "Pixel node connected to normal"};
		const auto code = static_cast<size_t>(node->CurrentWarning);
		const char* reason = code < sizeof(reasons) / sizeof(reasons[0]) ? reasons[code] : "Material warning";
		std::string error = std::string(reason) + " on " + node->Parameter->TypeName + " " + entry.first;
		if (node->CurrentWarning == WarningType::WrongInputType)
		{
			for (const auto& pin : node->InputPins)
			{
				std::unordered_set<std::shared_ptr<Pin>> visited;
				error += " " + pin->Parameter->Name + " components=" + std::to_string(GetElementCount(material->GetDesiredPinType(pin, visited)));
			}
		}
		throw std::runtime_error(error);
	}
	if (!material->Save(buffer, path))
		throw std::runtime_error("Material export failed.");

	// Check both readers. The runtime shader can be valid even if the editable graph is missing.
	auto editable = std::make_shared<Material>();
	editable->Initialize();
	if (editable->Load(buffer, library, path) != ErrorCode::OK ||
		editable->GetNodes().size() != material->GetNodes().size() ||
		editable->GetLinks().size() != material->GetLinks().size())
		throw std::runtime_error("Material graph did not round-trip through the editor.");
	Effekseer::MaterialFile file;
	if (!file.Load(buffer.data(), static_cast<int32_t>(buffer.size())))
		throw std::runtime_error("Material could not be reloaded.");
#ifdef _WIN32
	Effekseer::MaterialCompilerDX11 compiler;
#else
	Effekseer::MaterialCompilerGL compiler;
#endif
	auto binary = compiler.Compile(&file);
	if (!binary)
		throw std::runtime_error("Shader compilation failed. Check output types and parameter names.");
	binary->Release();
}
} // namespace

AUTHORING_API const char* McpMaterialCatalog()
{
	static const auto catalog = Catalog();
	return catalog.c_str();
}

AUTHORING_API const char* McpMaterialBuild(const char* json, const char* path, const uint8_t** data, int* size)
{
	try
	{
		buffer.clear();
		Json graph;
		if (!picojson::parse(graph, std::string(json)).empty())
			throw std::runtime_error("Invalid graph.");
		Build(graph, path);
		*data = buffer.data();
		*size = static_cast<int>(buffer.size());
		return nullptr;
	}
	catch (const std::exception& e)
	{
		message = e.what();
		return message.c_str();
	}
	catch (...)
	{
		return "Native material export failed.";
	}
}

AUTHORING_API const uint8_t* McpPng(const uint8_t* input, int length, int* width, int* height, int* size, int encode)
{
	png_image image{};
	image.version = PNG_IMAGE_VERSION;
	try
	{
		if (encode)
		{
			image.width = *width;
			image.height = *height;
			image.format = PNG_FORMAT_RGBA;
			png_alloc_size_t bytes = 0;
			if (PNG_IMAGE_SIZE(image) != length || !png_image_write_to_memory(&image, nullptr, &bytes, 0, input, 0, nullptr))
				return nullptr;
			buffer.resize(bytes);
			if (!png_image_write_to_memory(&image, buffer.data(), &bytes, 0, input, 0, nullptr))
				return nullptr;
			*size = static_cast<int>(bytes);
		}
		else
		{
			if (!png_image_begin_read_from_memory(&image, input, length) || image.width > 4096 || image.height > 4096)
			{
				png_image_free(&image);
				return nullptr;
			}
			image.format = PNG_FORMAT_RGBA;
			buffer.resize(PNG_IMAGE_SIZE(image));
			*width = image.width;
			*height = image.height;
			*size = static_cast<int>(buffer.size());
			if (!png_image_finish_read(&image, nullptr, buffer.data(), 0, nullptr))
				return nullptr;
		}
		return buffer.data();
	}
	catch (...)
	{
		png_image_free(&image);
		return nullptr;
	}
}
