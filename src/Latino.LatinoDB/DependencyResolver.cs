using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Latino.LatinoDB;

/// <summary>
/// Resolución aislada de LiteDB.dll (SPEC §2.2).
/// CRÍTICO: esta clase NO debe referenciar ningún tipo del namespace LiteDB
/// (ni campos, ni métodos, ni "using LiteDB;"), para garantizar que el resolver
/// quede registrado antes de que el JIT cargue LiteDB.dll.
/// </summary>
internal static class DependencyResolver
{
    private static int _registered;

    [ModuleInitializer]
    internal static void Init()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0) return;

        string pluginDir = Path.GetDirectoryName(typeof(DependencyResolver).Assembly.Location)
                           ?? AppContext.BaseDirectory;

        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            if (!string.Equals(name.Name, "LiteDB", StringComparison.OrdinalIgnoreCase))
                return null;

            string candidate = Path.Combine(pluginDir, "LiteDB.dll");
            return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
        };
    }
}
