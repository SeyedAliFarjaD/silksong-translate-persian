using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace PackBuilder
{
    /// <summary>
    /// Builds the entry.json consumed by CustomTranslation.
    /// Outputs clean logical Persian text without hardcoded character-count wrapping so that
    /// SilksongPersian can perform exact box-width-aware RTL wrapping and shaping at runtime.
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            string baseDir = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "work", "fa"))
                ? AppContext.BaseDirectory
                : Directory.Exists(Path.Combine(Environment.CurrentDirectory, "silksong-fa", "work", "fa"))
                    ? Path.Combine(Environment.CurrentDirectory, "silksong-fa")
                    : Directory.Exists(Path.Combine(Environment.CurrentDirectory, "work", "fa"))
                        ? Environment.CurrentDirectory
                        : @"C:\Click - Copy\rea\silksong-fa";
            string faDir = Path.Combine(baseDir, "work", "fa");
            string outDir = args.Length > 0
                ? args[0]
                : @"C:\Games\Hollow Knight Silksong\BepInEx\plugins\CarrieForle-CustomTranslation\translation\fa";

            Directory.CreateDirectory(outDir);

            var sheets = new SortedDictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

            foreach (string file in Directory.GetFiles(faDir, "*.json"))
            {
                string sheet = Path.GetFileNameWithoutExtension(file);
                var source = JsonSerializer.Deserialize<Dictionary<string, string>>(
                    File.ReadAllText(file, Encoding.UTF8));

                var clean = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var pair in source)
                {
                    clean[pair.Key] = pair.Value;
                }
                sheets[sheet] = clean;
            }

            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            };

            File.WriteAllText(
                Path.Combine(outDir, "entry.json"),
                JsonSerializer.Serialize(sheets, options),
                new UTF8Encoding(false));

            var metadata = new Dictionary<string, object>
            {
                ["Language"] = "FA",
                ["FallbackLanguage"] = "EN",
                ["TextFontScale"] = 1.0,
                ["TitleFontScale"] = 1.0,
                ["UseFontAsFallBack"] = true,
            };
            File.WriteAllText(
                Path.Combine(outDir, "metadata.json"),
                JsonSerializer.Serialize(metadata, options),
                new UTF8Encoding(false));

            int keys = 0;
            foreach (var sheet in sheets.Values) keys += sheet.Count;

            Console.WriteLine($"sheets : {sheets.Count}");
            Console.WriteLine($"keys   : {keys}");
            Console.WriteLine($"mode   : logical (runtime box-aware RTL wrapping)");
            Console.WriteLine($"output : {outDir}");
            return 0;
        }
    }
}
