using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Method)] internal sealed class ModuleInitializerAttribute : Attribute { } // not in .NET Framework
}

namespace NetcubeTerm
{
    /// <summary>Everything the program needs is inside the exe; see the EmbedLibraries target in the project file.</summary>
    internal static class Embedded
    {
        private static readonly Dictionary<string, Assembly?> Loaded = new(StringComparer.OrdinalIgnoreCase);

        [ModuleInitializer]
        internal static void Register() => AppDomain.CurrentDomain.AssemblyResolve += (_, a) =>
        {
            // By simple name: the libraries ask for differing versions of each other, and there is no config file with redirects.
            var name = new AssemblyName(a.Name).Name;
            lock (Loaded)
            {
                if (!Loaded.TryGetValue(name, out var assembly))
                    Loaded[name] = assembly = Read($"lib/{name}.dll") is { } bytes ? Assembly.Load(bytes) : null;
                return assembly;
            }
        };

        public static byte[]? Read(string name)
        {
            using var s = typeof(Embedded).Assembly.GetManifestResourceStream(name);
            if (s == null) return null;
            var bytes = new byte[s.Length];
            for (int n = 0, r; n < bytes.Length && (r = s.Read(bytes, n, bytes.Length - n)) > 0; n += r) { }
            return bytes;
        }

        /// <summary>Windows can only load a native DLL from disk. Returns the folder with WebView2Loader.dll.</summary>
        public static string NativeFolder(string root)
        {
            const string file = "WebView2Loader.dll";
            var bytes = Read("native/" + file)!;
            using var sha = System.Security.Cryptography.SHA256.Create();
            // A folder per version, so an update does not collide with a file in use.
            var dir = Path.Combine(root, "native", BitConverter.ToString(sha.ComputeHash(bytes), 0, 8).Replace("-", ""));
            var path = Path.Combine(dir, file);
            if (File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(bytes)) return dir;
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(path, bytes);
            return dir;
        }
    }
}
