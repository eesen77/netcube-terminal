using System;
using System.IO;
using System.Linq;

namespace NetcubeTerm.Net
{
    /// <summary>Maps client paths into one shared folder. Everything that would leave it is refused.</summary>
    public sealed class FileRoot
    {
        private readonly string _root;
        public FileRoot(string root) => _root = Path.GetFullPath(root).TrimEnd('\\') + "\\";

        /// <summary>Full local path for a client path, or null if it is not allowed. "/" is the shared folder.</summary>
        public string? Resolve(string cwd, string path)
        {
            var virtualPath = Normalize(cwd, path);
            var parts = virtualPath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var bad = Path.GetInvalidFileNameChars();
            // Covers drive letters, alternate data streams, and names Windows would silently change or treat as devices.
            if (parts.Any(p => p.IndexOfAny(bad) >= 0 || p.EndsWith(".") || p.EndsWith(" ") || IsDevice(p))) return null;
            string full;
            try { full = Path.GetFullPath(_root + string.Join("\\", parts)); } catch (Exception e) when (e is ArgumentException || e is PathTooLongException || e is NotSupportedException) { return null; }
            if (!(full.TrimEnd('\\') + "\\").StartsWith(_root, StringComparison.OrdinalIgnoreCase)) return null;
            // A junction or symlink inside the folder could point anywhere.
            var step = _root;
            foreach (var p in parts)
            {
                step = Path.Combine(step, p);
                if ((File.Exists(step) || Directory.Exists(step)) && File.GetAttributes(step).HasFlag(FileAttributes.ReparsePoint) && !IsCloudFile(step)) return null;
            }
            return full;
        }

        // OneDrive placeholders are reparse points too, but not links.
        private static bool IsCloudFile(string path) { const int recallOnOpen = 0x40000, recallOnAccess = 0x400000, pinned = 0x80000, unpinned = 0x100000; return ((int)File.GetAttributes(path) & (recallOnOpen | recallOnAccess | pinned | unpinned)) != 0; }

        private static bool IsDevice(string name)
        {
            var n = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            return n is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" || n.Length == 4 && (n.StartsWith("COM") || n.StartsWith("LPT")) && !char.IsLetter(n[3]);
        }

        public static string Normalize(string cwd, string path)
        {
            path = path.Replace('\\', '/');
            var all = (path.StartsWith("/") ? path : cwd + "/" + path).Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var stack = new System.Collections.Generic.List<string>();
            foreach (var p in all) { if (p == ".") continue; if (p == "..") { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); } else stack.Add(p); }
            return "/" + string.Join("/", stack);
        }

        /// <summary>Receives into a temporary file and moves it into place only when complete.</summary>
        public static void Receive(string target, Action<Stream> write)
        {
            var part = target + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".part";
            try
            {
                using (var f = File.Create(part)) write(f);
                if (File.Exists(target)) File.Replace(part, target, null); else File.Move(part, target);
            }
            finally { try { File.Delete(part); } catch (IOException) { } }
        }
    }
}
