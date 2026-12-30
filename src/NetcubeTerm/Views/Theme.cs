using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace NetcubeTerm.Views
{
    /// <summary>Colour themes. The choice is a plain file, because the unlock window needs it before the vault opens.</summary>
    public sealed class Theme
    {
        private static readonly string[] Keys = { "Bg", "Panel", "Raised", "Hover", "Line", "Fg", "Muted", "Accent", "AccentDark", "Ok", "Warn", "Danger" };

        public static readonly Theme[] All =
        {
            new("grafit", Tr("Grafit"), true, "grafit", "#1E1E1E", "#252526", "#2D2D2D", "#3A3A3A", "#3F3F3F", "#D4D4D4", "#9A9A9A", "#6C9BC7", "#3A6184", "#4CAF50", "#DDB13C", "#E05A55"),
            new("siyah", Tr("Siyah"), true, "siyah", "#000000", "#0C0C0C", "#1A1A1A", "#2A2A2A", "#333333", "#CCCCCC", "#8C8C8C", "#B0B0B0", "#444444", "#4CAF50", "#DDB13C", "#E05A55"),
            new("acik", Tr("Açık"), false, "acik", "#FFFFFF", "#F3F3F3", "#E8E8E8", "#D9D9D9", "#CFCFCF", "#1F1F1F", "#666666", "#2B6CB0", "#2B6CB0", "#2E8B37", "#C08A00", "#C93A34"),
            new("acik-koyu", Tr("Açık, siyah terminal"), false, "siyah", "#FFFFFF", "#F3F3F3", "#E8E8E8", "#D9D9D9", "#CFCFCF", "#1F1F1F", "#666666", "#2B6CB0", "#2B6CB0", "#2E8B37", "#C08A00", "#C93A34"),
            new("lacivert", Tr("Lacivert"), true, "lacivert", "#0F141B", "#151C25", "#1F2935", "#293645", "#2C3947", "#DBE4EE", "#8FA1B3", "#6FA3D8", "#35608C", "#4CC76B", "#E8B93A", "#F0616D"),
        };

        private readonly Color[] _colors;
        public string Id { get; }
        public string Name { get; }
        public bool Dark { get; }
        /// <summary>Palette name in terminal.js.</summary>
        public string Terminal { get; }

        private Theme(string id, string name, bool dark, string terminal, params string[] colors)
        { Id = id; Name = name; Dark = dark; Terminal = terminal; _colors = colors.Select(c => (Color)ColorConverter.ConvertFromString(c)).ToArray(); }

        public static Theme Current { get; private set; } = All[0];
        public static event Action? Changed;

        private static string FilePath => Path.Combine(App.DataDir, "theme.txt");

        public static void Load()
        {
            string id = "";
            try { if (File.Exists(FilePath)) id = File.ReadAllText(FilePath).Trim(); } catch (IOException) { }
            Apply(All.FirstOrDefault(t => t.Id == id) ?? All[0]);
        }

        public static void Select(Theme t)
        {
            Apply(t);
            try { File.WriteAllText(FilePath, t.Id); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Ui.Error(Tr("Tema kaydedilemedi: ") + e.Message); }
        }

        private static void Apply(Theme t)
        {
            Current = t;
            var res = Application.Current.Resources;
            for (int i = 0; i < Keys.Length; i++) res[Keys[i]] = new SolidColorBrush(t._colors[i]);
            res[SystemColors.HighlightBrushKey] = res["AccentDark"];
            res[SystemColors.ControlBrushKey] = res["Bg"];
            Changed?.Invoke();
        }
    }
}
