global using static NetcubeTerm.Core.Lang;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace NetcubeTerm.Core
{
    /// <summary>
    /// Interface language. The source text is Turkish and doubles as the key; Assets\en.txt holds "source⇒English" lines.
    /// Read once at start, so a change applies after a restart. The choice is a plain file, because the unlock window needs it.
    /// </summary>
    public static class Lang
    {
        private static Dictionary<string, string>? _map;

        public static string Current => _map == null ? "tr" : "en";

        private static string FilePath(string dir) => Path.Combine(dir, "language.txt");

        /// <summary>The saved choice, else the language of Windows: Turkish or English.</summary>
        public static void Load(string dataDir)
        {
            string id = "";
            try { if (File.Exists(FilePath(dataDir))) id = File.ReadAllText(FilePath(dataDir)).Trim(); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            if (id != "tr" && id != "en") id = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
            _map = id == "en" ? English() : null;
        }

        public static void Save(string dataDir, string id) => File.WriteAllText(FilePath(dataDir), id);

        public static Dictionary<string, string> English()
        {
            using var r = new StreamReader(typeof(Lang).Assembly.GetManifestResourceStream("en.txt")!);
            static string Unescape(string s) => s.Replace("\\r", "\r").Replace("\\n", "\n").Replace("\\x1b", "\x1b");
            return r.ReadToEnd().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('⇒')).ToDictionary(p => Unescape(p[0]), p => Unescape(p[1]));
        }

        /// <summary>Text in the interface language.</summary>
        public static string Tr(string text) => _map != null && _map.TryGetValue(text, out var t) ? t : text;
        /// <summary>The same for interpolated text; the key is its format string.</summary>
        public static string TrF(FormattableString text) => string.Format(CultureInfo.CurrentCulture, Tr(text.Format), text.GetArguments());
        public static string Percent(int n) => _map == null ? "%" + n : n + "%";
    }
}

namespace NetcubeTerm.Views
{
    /// <summary>The Tr markup extension: Turkish source text in XAML.</summary>
    [System.Windows.Markup.MarkupExtensionReturnType(typeof(string))]
    public sealed class TrExtension : System.Windows.Markup.MarkupExtension
    {
        private readonly string _text;
        public TrExtension(string text) => _text = text;
        public override object ProvideValue(IServiceProvider services) => Tr(_text);
    }
}
