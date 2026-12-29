using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Jularr.Frontend.Framework
{
    // Release assets are compiled by Vite; read the manifest once for the process lifetime.
    // Never hash or compile assets on a request, or guess published asset names.
    public sealed class FrontendAssets(IWebHostEnvironment environment)
    {
        // A process-wide release identity derived from the existing Vite manifest.
        // Content hashes already identify individual files; this identifies their coherent set.
        private readonly Lazy<string> _buildId = new(() =>
        {
            var file = Path.Combine(environment.ContentRootPath, "Assets", "Generated", "manifest.json");
            return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))[..16];
        }, LazyThreadSafetyMode.ExecutionAndPublication);

        public string BuildId => _buildId.Value;

        private sealed record Entry
        {
            public string? File { get; init; }
            public string[]? Css { get; init; }
            public string[]? Imports { get; init; }
        }

        private readonly Lazy<IReadOnlyDictionary<string, Entry>> _manifest = new(() =>
        {
            var file = Path.Combine(environment.ContentRootPath, "Assets", "Generated", "manifest.json");
            if (!File.Exists(file))
                throw new InvalidOperationException("Frontend asset manifest is missing. Run npm ci and npm run build in src/Jularr.Frontend.");

            var catalog = JsonSerializer.Deserialize<Dictionary<string, Entry>>(
                File.ReadAllText(file),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidOperationException("The frontend asset manifest is invalid.");

            return catalog;
        }, LazyThreadSafetyMode.ExecutionAndPublication);

        private sealed record IconManifest(string File, Dictionary<string, string> Symbols);

        private readonly Lazy<IconManifest> _icons = new(() =>
        {
            var path = Path.Combine(environment.ContentRootPath, "Assets", "Generated", "icons.json");
            if (!File.Exists(path)) throw new InvalidOperationException("The fingerprinted SVG sprite is missing. Run npm run build.");
            return JsonSerializer.Deserialize<IconManifest>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new InvalidOperationException("Invalid icon manifest.");
        }, LazyThreadSafetyMode.ExecutionAndPublication);

        public string IconHref(string name)
        {
            if (!_icons.Value.Symbols.TryGetValue(name, out var symbol))
                throw new InvalidOperationException($"Unknown compiled icon: {name}");
            if (symbol.Length == 0 || symbol.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
                throw new InvalidOperationException("Unsafe symbol in icon manifest.");
            return AssetUrl(_icons.Value.File) + "#" + symbol;
        }

        public string ImageUrl(string entry)
        {
            var file = Resolve(entry).File;
            if (file is null || Path.GetExtension(file) is not (".webp" or ".png" or ".jpg" or ".jpeg" or ".avif" or ".svg"))
            {
                throw new InvalidOperationException("The frontend asset is not an image.");
            }

            return AssetUrl(file);
        }

        // The address of a built program, for a page that loads it itself.
        public string ScriptUrl(string entry) => Resolve(entry).File is { } file && file.EndsWith(".js", StringComparison.Ordinal)
            ? AssetUrl(file) : throw new InvalidOperationException("The frontend asset is not a program.");

        // The addresses of the style sheets of built programs, what they import first.
        public IReadOnlyList<string> StyleUrls(params string[] entries)
        {
            var visitedEntries = new HashSet<string>(StringComparer.Ordinal);
            var styles = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries) AddStyles(entry, visitedEntries, styles);
            return [.. styles.Select(AssetUrl)];
        }

        public IHtmlContent Styles(params string[] entries)
        {
            var builder = new HtmlContentBuilder();
            foreach (var style in StyleUrls(entries))
            {
                var tag = new TagBuilder("link");
                tag.Attributes["rel"] = "stylesheet";
                tag.Attributes["href"] = style;
                builder.AppendHtml(tag);
            }

            return builder;
        }

        public IHtmlContent Scripts(params string[] entries)
        {
            var builder = new HtmlContentBuilder();
            var emitted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in entries)
            {
                var entry = Resolve(source);
                if (entry.File is not { } file || !file.EndsWith(".js", StringComparison.Ordinal))
                    continue;

                if (!emitted.Add(file)) continue;
                var tag = new TagBuilder("script");
                tag.Attributes["type"] = "module";
                tag.Attributes["src"] = AssetUrl(file);
                builder.AppendHtml(tag);
            }

            return builder;
        }

        private void AddStyles(string source, HashSet<string> visited, HashSet<string> styles)
        {
            if (!visited.Add(source)) return;
            var entry = Resolve(source);
            foreach (var import in entry.Imports ?? []) AddStyles(import, visited, styles);
            if (entry.File is { } file && file.EndsWith(".css", StringComparison.Ordinal))
                styles.Add(file);
            foreach (var css in entry.Css ?? []) styles.Add(css);
        }

        private Entry Resolve(string source) => _manifest.Value.TryGetValue(source, out var result)
            ? result
            : throw new InvalidOperationException($"Missing compiled frontend asset entry: {source}");

        private static string AssetUrl(string file)
        {
            if (string.IsNullOrEmpty(file) || file[0] == '/' || file.Contains("..", StringComparison.Ordinal)
                || file.Contains('\\') || file.Contains('?') || file.Contains('#')
                || file.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.')))
                throw new InvalidOperationException("Unsafe file name in the compiled asset manifest.");

            return "/build/" + file;
        }
    }
}
