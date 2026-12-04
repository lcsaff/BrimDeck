using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BrimDeck.PluginSdk;

public static class PluginJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        MaxDepth = 32,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
}

public sealed class PluginException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public static class PluginLimits
{
    public const int Protocol = 1;
    public const int ManifestBytes = 256 * 1024;
    public const int MessageBytes = 1024 * 1024;
    public const long PackageBytes = 128 * 1024 * 1024;
    public const long ExpandedBytes = 512 * 1024 * 1024;
    public const int FileCount = 4096;
    public const int Contributions = 128;
    public const int Controls = 256;
}

public sealed record ProtocolRange(int Min, int Max);
public sealed record PackageFile(long Length, string Sha256);
public sealed record PluginContribution
{
    public required string Kind { get; init; }
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string? NavigationIcon { get; init; }
    public string? Gesture { get; init; }
    public string? Page { get; init; }
    public string? Layout { get; init; }
    public PluginViewDescriptor? View { get; init; }
    public PluginControl[]? Controls { get; init; }
}

// Columns and groups contain children; leaf controls use value/items. IDs are page-local.
public sealed record PluginControl
{
    public required string Id { get; init; }
    public required string Kind { get; init; }
    public string? Label { get; init; }
    public string? Value { get; init; }
    public string[]? Items { get; init; }
    public PluginControl[]? Children { get; init; }
    public bool Multiline { get; init; }
    public bool Secret { get; init; }
    public string? Gesture { get; init; }
    public string? Variant { get; init; }
    public string? Icon { get; init; }
    public string? LabelMode { get; init; }
    public string? Description { get; init; }
    public string? Placeholder { get; init; }
    public string? Alignment { get; init; }
}

public sealed record PluginManifest
{
    public required string Id { get; init; }
    public required string Version { get; init; }
    public required string Name { get; init; }
    public required string Author { get; init; }
    public required ProtocolRange Protocol { get; init; }
    public required string Entry { get; init; }
    public required PluginContribution[] Contributions { get; init; }
    public string[]? RequiredFeatures { get; init; }
    public Dictionary<string, PackageFile> Files { get; init; } = new(StringComparer.Ordinal);

    public static PluginManifest Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > PluginLimits.ManifestBytes) throw new PluginException("manifest-too-large", "Manifest exceeds 256 KiB.");
        PluginManifest result;
        try { result = JsonSerializer.Deserialize<PluginManifest>(bytes, PluginJson.Options) ?? throw new JsonException(); }
        catch (JsonException) { throw new PluginException("invalid-manifest", "Manifest is missing required fields or contains invalid JSON."); }
        result.Validate();
        return result;
    }

    public void Validate()
    {
        ValidateId(Id);
        if (!System.Version.TryParse(Version, out var version) || version.Build < 0 || version.Revision >= 0 ||
            string.IsNullOrWhiteSpace(Name) || Name.Length > 128 || string.IsNullOrWhiteSpace(Author) || Author.Length > 128 ||
            Protocol is null || Contributions is null || Files is null)
            throw new PluginException("invalid-manifest", "Expected a three-component version, name, author, protocol and contributions.");
        if (Protocol.Min < 1 || Protocol.Min > PluginLimits.Protocol || Protocol.Max < PluginLimits.Protocol || Protocol.Max < Protocol.Min)
            throw new PluginException("incompatible-protocol", "This host supports protocol 1.");
        if (RequiredFeatures?.Any(feature => feature is not ("declarative-ui-v2" or "custom-webview-v1")) == true)
            throw new PluginException("unsupported-feature", "Unknown required protocol feature.");
        bool presentation = RequiredFeatures?.Contains("declarative-ui-v2", StringComparer.Ordinal) == true;
        PackagePath.Validate(Entry);
        if (!Entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new PluginException("missing-entry", "Entry must be a Windows executable.");
        if (Contributions.Length > PluginLimits.Contributions) throw new PluginException("invalid-manifest", "Too many contributions.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Contributions)
        {
            if (item is null) throw new PluginException("invalid-manifest", "Null contribution.");
            ValidateId(item.Id);
            if (!ids.Add(item.Id)) throw new PluginException("duplicate-id", "Duplicate contribution ID.");
            if (!item.Id.StartsWith(Id + ".", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(item.Title) || item.Title.Length > 128 ||
                item.Kind is not ("page" or "compact" or "settings" or "command" or "hotkey"))
                throw new PluginException("invalid-manifest", "Invalid contribution kind, title or ownership.");
            if (item.NavigationIcon is not null && (item.Kind != "page" || item.NavigationIcon != "languages"))
                throw new PluginException("invalid-manifest", "Unsupported page navigation icon.");
            var controls = new HashSet<string>(StringComparer.Ordinal);
            if (item.View is { } view)
            {
                if (view.Type is not ("web" or "declarative") || view.BridgeVersion != 1 || item.Kind is not ("page" or "settings"))
                    throw new PluginException("invalid-manifest", "Unsupported view descriptor.");
                if(view.PreferredWidth is{} width&&(!double.IsFinite(width)||width<320||width>1200)||
                    view.PreferredHeight is{} height&&(!double.IsFinite(height)||height<160||height>900))
                    throw new PluginException("invalid-manifest","Custom view preferred size is outside host bounds.");
                if (view.Type == "web")
                {
                    if (RequiredFeatures?.Contains("custom-webview-v1", StringComparer.Ordinal) != true ||
                        item.Controls is { Length: > 0 } || item.Layout is not null || view.Entry is null)
                        throw new PluginException("invalid-manifest", "Web views require their feature, entry and exclusive layout channel.");
                    PackagePath.Validate(view.Entry);
                    if (Files.Count > 0 && !Files.ContainsKey(view.Entry)) throw new PluginException("missing-view-entry", "Web entry is absent from the package inventory.");
                }
                else if (view.Entry is not null) throw new PluginException("invalid-manifest", "Declarative views have no web entry.");
            }
            if (item.Layout is not (null or "flow" or "split-editor" or "settings-form") ||
                item.Layout is not null && (!presentation || item.Kind is not ("page" or "settings")))
                throw new PluginException("invalid-manifest", "Invalid layout or missing declarative-ui-v2 feature.");
            void Visit(IEnumerable<PluginControl> list, int depth)
            {
                if (depth > 8) throw new PluginException("invalid-manifest", "Control nesting exceeds eight levels.");
                foreach (var control in list)
                {
                    if (control is null || string.IsNullOrWhiteSpace(control.Id) || control.Id.Length > 128 || !controls.Add(control.Id) || controls.Count > PluginLimits.Controls ||
                        control.Kind is not ("columns" or "group" or "row" or "input" or "output" or "select" or "button" or "status"))
                        throw new PluginException("invalid-manifest", "Invalid, duplicate or excessive controls.");
                    ValidatePresentation(control, presentation);
                    if (control.Children is { } children) Visit(children, depth + 1);
                }
            }
            Visit(item.Controls ?? [], 0);
        }
        foreach (var item in Contributions)
            if (item.Page is { } page && !Contributions.Any(c => c.Id == page && c.Kind == "page"))
                throw new PluginException("invalid-manifest", "Page target must be owned by this package.");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, file) in Files)
        {
            PackagePath.Validate(path);
            if (!paths.Add(path) || path.Equals("plugin.json", StringComparison.OrdinalIgnoreCase) || file is null ||
                file.Length < 0 || file.Length > PluginLimits.ExpandedBytes || !Regex.IsMatch(file.Sha256 ?? "", "^[a-f0-9]{64}$"))
                throw new PluginException("invalid-manifest", "Invalid package file inventory.");
        }
    }

    private static void ValidatePresentation(PluginControl control, bool feature)
    {
        bool extended = control.Kind == "row" || control.Variant is not null || control.Icon is not null ||
            control.LabelMode is not null || control.Description is not null || control.Placeholder is not null || control.Alignment is not null;
        if (extended && !feature) throw new PluginException("invalid-manifest", "Presentation fields require declarative-ui-v2.");
        bool validVariant = control.Variant switch
        {
            null or "default" => true,
            "toolbar" or "trailing" or "field-row" => control.Kind == "row",
            "icon" => control.Kind == "button" && control.Icon is not null,
            "icon-badge" => control.Kind == "group" && control.Icon is not null &&
                control.Children is { Length: 1 } children && children[0] is { Kind: "status", Variant: "dot" },
            "dot" => control.Kind == "status",
            "editor" => control.Kind is "input" or "output" && !control.Secret,
            "section" => control.Kind == "group",
            "hotkey" => control.Kind == "input" && !control.Secret && !control.Multiline,
            _ => false
        };
        if (!validVariant || control.LabelMode is not (null or "visible" or "accessible") ||
            control.Icon is not null && control.Kind != "button" && !(control.Kind == "group" && control.Variant == "icon-badge") ||
            control.Alignment is not (null or "start" or "end" or "stretch") ||
            control.Icon is not (null or "languages" or "arrow-right-left" or "copy" or "scan-text" or "settings-2" or "eye" or "eye-off" or "radar" or "plug-zap" or "shield-check") ||
            control.Kind == "row" && control.Children is null)
            throw new PluginException("invalid-manifest", "Invalid presentation field or control variant combination.");
    }

    public static void ValidateId(string id)
    {
        if (id is null || id.Length > 128 || !Regex.IsMatch(id, "^[a-z][a-z0-9]*(?:[.-][a-z0-9]+)+$"))
            throw new PluginException("invalid-id", "IDs must be lowercase dotted names.");
        PackagePath.Validate(id);
    }
}

public static class PackagePath
{
    public static void Validate(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 240 || path.Contains('\\') || path.StartsWith('/') ||
            path.Split('/').Any(segment => segment.Length == 0 || segment is "." or ".." || segment.EndsWith('.') || segment.EndsWith(' ') ||
                segment.Any(c => c < 32 || "<>:\"|?*".Contains(c)) ||
                Regex.IsMatch(segment.Split('.')[0], "^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])$", RegexOptions.IgnoreCase)))
            throw new PluginException("invalid-path", "Package path is not a canonical Windows relative path.");
    }
}
