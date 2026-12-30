using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NetcubeTerm.Core
{
    /// <summary>
    /// What the planning page keeps: finished plans and its settings, each an encrypted file of its own.
    /// Plans hold device configurations, so none of it may reach the browser profile.
    /// </summary>
    public sealed class PlanStore
    {
        private readonly Vault _vault; private readonly string _dir;
        private readonly Dictionary<string, (string Path, string Json)> _items = new();
        public PlanStore(Vault vault, string dir) { _vault = vault; _dir = dir; }

        public IReadOnlyList<KeyValuePair<string, string>> Items => _items.Select(i => new KeyValuePair<string, string>(i.Key, i.Value.Json)).ToList();

        /// <summary>The newest readable file of each item counts; restoring a backup can leave older ones beside it.</summary>
        public void Load()
        {
            _items.Clear();
            foreach (var f in SessionLogReader.List(_vault, _dir))
                if (!_items.ContainsKey(f.Endpoint) && Read(f.Path) is { } json) _items[f.Endpoint] = (f.Path, json);
        }

        private string? Read(string path)
        {
            using var ms = new MemoryStream();
            foreach (var r in SessionLogReader.Read(_vault, path))
                if (r.Type == LogRecordType.Output) ms.Write(r.Data, 0, r.Data.Length); else if (r.Type == LogRecordType.End) return Encoding.UTF8.GetString(ms.ToArray());
            return null;
        }

        /// <exception cref="IOException">Nothing changed.</exception>
        public void Put(string id, string json)
        {
            string? error = null; string path;
            using (var w = new SessionLogWriter(_vault, _dir, "", id)) { path = w.Path; w.Failed += m => error = m; w.Output(Encoding.UTF8.GetBytes(json)); }
            if (error != null) { File.Delete(path); throw new IOException(error); }
            if (_items.TryGetValue(id, out var old)) File.Delete(old.Path);
            _items[id] = (path, json);
        }

        public void Delete(string id)
        {
            if (!_items.TryGetValue(id, out var old)) return;
            File.Delete(old.Path); _items.Remove(id);
        }
    }
}
