#include <windows.h>
#include <string>
#include <fstream>

using MonoDomain = void;
using MonoAssembly = void;
using MonoImage = void;
using MonoClass = void;
using MonoMethod = void;
using MonoObject = void;
using MonoThread = void;

using fn_thread_attach = MonoThread* (__cdecl*)(MonoDomain*);
using fn_get_root_domain = MonoDomain* (__cdecl*)();
using fn_domain_assembly_open = MonoAssembly* (__cdecl*)(MonoDomain*, const char*);
using fn_assembly_get_image = MonoImage* (__cdecl*)(MonoAssembly*);
using fn_class_from_name = MonoClass* (__cdecl*)(MonoImage*, const char*, const char*);
using fn_class_get_method = MonoMethod* (__cdecl*)(MonoClass*, const char*, int);
using fn_runtime_invoke = MonoObject* (__cdecl*)(MonoMethod*, void*, void**, MonoObject**);

static std::string ToUtf8(const std::wstring& value)
{
    if (value.empty()) return {};
    const int count = WideCharToMultiByte(CP_UTF8, 0, value.c_str(), -1, nullptr, 0, nullptr, nullptr);
    if (count <= 1) return {};
    std::string result(static_cast<size_t>(count), '\0');
    WideCharToMultiByte(CP_UTF8, 0, value.c_str(), -1, &result[0], count, nullptr, nullptr);
    result.pop_back();
    return result;
}

static std::wstring SiblingPath(const wchar_t* name)
{
    wchar_t path[MAX_PATH]{};
    HMODULE self = nullptr;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(&SiblingPath), &self);
    GetModuleFileNameW(self, path, MAX_PATH);
    const std::wstring file(path);
    const size_t slash = file.find_last_of(L"\\/");
    return (slash == std::wstring::npos ? L"" : file.substr(0, slash + 1)) + name;
}

static void Log(const std::wstring& message)
{
    std::ofstream out(SiblingPath(L"NativeBootstrap.log"), std::ios::app);
    if (out) out << ToUtf8(message) << "\n";
}

static DWORD WINAPI BootstrapThread(void*)
{
    Log(L"Bootstrap iniciado.");

    HMODULE mono = nullptr;
    const wchar_t* names[] = { L"mono-2.0-bdwgc.dll", L"mono.dll", L"mono-2.0.dll" };
    for (int i = 0; i < 300 && !mono; ++i)
    {
        for (auto name : names)
            if ((mono = GetModuleHandleW(name))) break;
        if (!mono) Sleep(100);
    }
    if (!mono) { Log(L"No se encontró el módulo Mono de Unity."); return 1; }
    Log(L"Módulo Mono localizado.");

    auto thread_attach = reinterpret_cast<fn_thread_attach>(GetProcAddress(mono, "mono_thread_attach"));
    auto get_root_domain = reinterpret_cast<fn_get_root_domain>(GetProcAddress(mono, "mono_get_root_domain"));
    auto assembly_open = reinterpret_cast<fn_domain_assembly_open>(GetProcAddress(mono, "mono_domain_assembly_open"));
    auto assembly_image = reinterpret_cast<fn_assembly_get_image>(GetProcAddress(mono, "mono_assembly_get_image"));
    auto class_from_name = reinterpret_cast<fn_class_from_name>(GetProcAddress(mono, "mono_class_from_name"));
    auto class_get_method = reinterpret_cast<fn_class_get_method>(GetProcAddress(mono, "mono_class_get_method_from_name"));
    auto runtime_invoke = reinterpret_cast<fn_runtime_invoke>(GetProcAddress(mono, "mono_runtime_invoke"));

    if (!thread_attach || !get_root_domain || !assembly_open || !assembly_image || !class_from_name || !class_get_method || !runtime_invoke)
    {
        Log(L"Faltan exports Mono requeridos. Se necesita mono_get_root_domain y la API embedding pública.");
        return 2;
    }

    MonoDomain* domain = nullptr;
    for (int i = 0; i < 300 && !domain; ++i)
    {
        domain = get_root_domain();
        if (!domain) Sleep(100);
    }
    if (!domain) { Log(L"mono_get_root_domain devolvió null tras 30 segundos."); return 3; }

    if (!thread_attach(domain)) { Log(L"mono_thread_attach no pudo asociar el hilo al dominio raíz."); return 4; }
    Log(L"Hilo asociado al dominio raíz de Mono.");

    const std::wstring modPath = SiblingPath(L"CellToSingularityMod.dll");
    const std::string modPathUtf8 = ToUtf8(modPath);
    if (modPathUtf8.empty()) { Log(L"No se pudo convertir la ruta de la DLL a UTF-8."); return 5; }

    MonoAssembly* assembly = assembly_open(domain, modPathUtf8.c_str());
    if (!assembly) { Log(L"Mono no pudo abrir CellToSingularityMod.dll."); return 6; }
    MonoImage* image = assembly_image(assembly);
    MonoClass* klass = image ? class_from_name(image, "CellToSingularityMod", "ModEntry") : nullptr;
    MonoMethod* method = klass ? class_get_method(klass, "Initialize", 0) : nullptr;
    if (!method) { Log(L"No se encontró CellToSingularityMod.ModEntry.Initialize()."); return 7; }

    MonoObject* exception = nullptr;
    runtime_invoke(method, nullptr, nullptr, &exception);
    if (exception) { Log(L"Mono informó una excepción al inicializar el mod."); return 8; }
    Log(L"ModEntry.Initialize ejecutado.");
    return 0;
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(module);
        HANDLE thread = CreateThread(nullptr, 0, BootstrapThread, nullptr, 0, nullptr);
        if (thread) CloseHandle(thread);
    }
    return TRUE;
}

