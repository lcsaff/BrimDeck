# 公开插件 SDK API 源码快照

SDK 1.2.0，wire protocol 1。固定 SDK 1.1.0 的原生 H1 说明见 [原生呈现](presentation-v2.md)；自定义视图见 [Web V1](custom-views-v1.md)。

## src/BrimDeck.PluginSdk/PackageArchive.cs

[源文件](../../src/BrimDeck.PluginSdk/PackageArchive.cs)

~~~csharp
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace BrimDeck.PluginSdk;

public sealed record VerifiedPackage(PluginManifest Manifest, string Digest, byte[] Bytes);

public static class PackageArchive
{
    public static PluginManifest Preview(byte[] bytes)
    {
        if (bytes.LongLength > PluginLimits.PackageBytes) throw new PluginException("package-too-large", "Package exceeds 128 MiB.");
        using var input = new MemoryStream(bytes, false);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        if (zip.Entries.Count > PluginLimits.FileCount) throw new PluginException("package-too-large", "Too many ZIP entries.");
        var manifests = zip.Entries.Where(e => e.FullName.Equals("plugin.json", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (manifests.Length != 1 || manifests[0].FullName != "plugin.json") throw new PluginException("invalid-manifest", "Expected one plugin.json at package root.");
        return PluginManifest.Parse(Read(manifests[0], PluginLimits.ManifestBytes));
    }

    public static VerifiedPackage Verify(byte[] bytes)
    {
        var manifest = Preview(bytes);
        if (!manifest.Files.ContainsKey(manifest.Entry)) throw new PluginException("missing-entry", "Entry is absent from the inventory.");
        using var input = new MemoryStream(bytes, false);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            PackagePath.Validate(entry.FullName);
            if (!seen.Add(entry.FullName)) throw new PluginException("duplicate-path", "Duplicate ZIP entry.");
            int type = (entry.ExternalAttributes >> 16) & 0xf000;
            if (type == 0xa000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new PluginException("invalid-path", "Links and reparse points are not allowed.");
            total = checked(total + entry.Length);
            if (total > PluginLimits.ExpandedBytes) throw new PluginException("package-too-large", "Expanded package exceeds 512 MiB.");
            if (entry.FullName == "plugin.json") continue;
            if (!manifest.Files.TryGetValue(entry.FullName, out var file) || entry.Length != file.Length)
                throw new PluginException("inventory-mismatch", "ZIP entry does not match the inventory.");
            var data = Read(entry, file.Length);
            if (Convert.ToHexStringLower(SHA256.HashData(data)) != file.Sha256)
                throw new PluginException("digest-mismatch", "Package file hash does not match the inventory.");
        }
        if (seen.Count != manifest.Files.Count + 1) throw new PluginException("inventory-mismatch", "Inventory contains missing files.");
        return new(manifest, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.ToArray());
    }

    public static void Pack(PluginManifest manifest, string payload, string output)
    {
        manifest.Validate();
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(payload));
        var destination = Path.GetFullPath(output);
        if (destination.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new PluginException("invalid-path", "Output must be outside the payload directory.");
        var inventory = new Dictionary<string, PackageFile>(StringComparer.Ordinal);
        var contents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        void Collect(string directory)
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new PluginException("invalid-path", "Payload contains a linked directory.");
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new PluginException("invalid-path", "Payload contains a link.");
                if ((attributes & FileAttributes.Directory) != 0) { Collect(path); continue; }
                string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                PackagePath.Validate(relative);
                string name = Path.GetFileName(path).ToLowerInvariant();
                if (name == "plugin.json" || name == "config.json" || name == "secrets.dat" || name.StartsWith(".env") ||
                    name.EndsWith(".user") || name.EndsWith(".pfx") || name.EndsWith(".pem") || name.EndsWith(".key") || name.StartsWith("appsettings"))
                    throw new PluginException("private-file", "Remove local configuration or credentials from the publish directory: " + relative);
                total = checked(total + new FileInfo(path).Length);
                if (total > PluginLimits.ExpandedBytes || contents.Count >= PluginLimits.FileCount - 1)
                    throw new PluginException("package-too-large", "Payload exceeds package limits.");
                var bytes = File.ReadAllBytes(path);
                if (!contents.TryAdd(relative, bytes)) throw new PluginException("duplicate-path", "Payload has Windows path aliases.");
                inventory.Add(relative, new(bytes.LongLength, Convert.ToHexStringLower(SHA256.HashData(bytes))));
            }
        }
        Collect(root);
        if (!inventory.ContainsKey(manifest.Entry)) throw new PluginException("missing-entry", "Entry executable is missing.");
        var packaged = manifest with { Files = inventory };
        packaged.Validate();
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            using (var target = zip.CreateEntry("plugin.json").Open()) JsonSerializer.Serialize(target, packaged, PluginJson.Options);
            foreach (var (path, bytes) in contents.OrderBy(p => p.Key, StringComparer.Ordinal))
            { using var target = zip.CreateEntry(path, CompressionLevel.Optimal).Open(); target.Write(bytes); }
        }
        var archive = buffer.ToArray();
        Verify(archive);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, archive);
    }

    private static byte[] Read(ZipArchiveEntry entry, long maximum)
    {
        if (entry.Length > maximum || entry.Length > int.MaxValue) throw new PluginException("package-too-large", "ZIP entry exceeds its limit.");
        using var source = entry.Open();
        var bytes = new byte[(int)entry.Length];
        source.ReadExactly(bytes);
        if (source.ReadByte() != -1) throw new PluginException("inventory-mismatch", "ZIP entry expands beyond its declared length.");
        return bytes;
    }
}
~~~

## src/BrimDeck.PluginSdk/PluginManifest.cs

[源文件](../../src/BrimDeck.PluginSdk/PluginManifest.cs)

~~~csharp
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
~~~

## src/BrimDeck.PluginSdk/PluginProcess.cs

[源文件](../../src/BrimDeck.PluginSdk/PluginProcess.cs)

~~~csharp
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrimDeck.PluginSdk;

public sealed record PluginPageEvent(string ContributionId, string PageInstanceId, string Event,
    string? ControlId = null, string? Value = null, long Generation = 0);
public sealed record PluginControlUpdate(string Id, string? Value = null, bool Append = false, bool? Enabled = null)
{
    public string? Tone { get; init; }
    public bool? Visible { get; init; }
}

public abstract class PluginBase
{
    public virtual Task InitializeAsync(PluginContext context, CancellationToken cancellation) => Task.CompletedTask;
    public virtual Task<JsonNode?> ExecuteAsync(string command, JsonNode? arguments, CancellationToken cancellation) => Task.FromResult<JsonNode?>(null);
    public virtual Task PageAsync(PluginPageEvent page, CancellationToken cancellation) => Task.CompletedTask;
    public virtual Task ViewAsync(PluginViewEvent view, CancellationToken cancellation) => Task.CompletedTask;
    public virtual Task StopAsync() => Task.CompletedTask;
}

public sealed partial class PluginContext
{
    private readonly Func<string, JsonNode?, CancellationToken, Task<JsonNode?>> _request;
    private readonly Func<PluginMessage, CancellationToken, Task> _send;
    private sealed class PageState
    { public JsonObject Values = new(), Enabled = new(), Tones = new(), Visible = new(); public long Sequence, Generation; }
    private readonly Dictionary<string, PageState> _pages = [];
    private readonly SemaphoreSlim _updates = new(1);
    internal PluginContext(Func<string, JsonNode?, CancellationToken, Task<JsonNode?>> request, Func<PluginMessage, CancellationToken, Task> send)
    { _request = request; _send = send; }

    public async Task<JsonObject> ReadSettingsAsync(CancellationToken cancellation = default) =>
        await _request("settings-read", null, cancellation) as JsonObject ?? new();
    public Task WriteSettingsAsync(JsonObject value, CancellationToken cancellation = default) => _request("settings-write", value, cancellation);
    public async Task<string?> ReadCredentialAsync(string key, CancellationToken cancellation = default) =>
        (await _request("credential-read", new JsonObject { ["key"] = key }, cancellation))?.GetValue<string>();
    public Task WriteCredentialAsync(string key, string? value, CancellationToken cancellation = default) =>
        _request("credential-write", new JsonObject { ["key"] = key, ["value"] = value }, cancellation);
    public Task LogAsync(string category, string diagnosticId, CancellationToken cancellation = default) =>
        _request("log", new JsonObject { ["category"] = category, ["diagnosticId"] = diagnosticId }, cancellation);
    public Task ShowPageAsync(string contributionId, string? focusControl = null, CancellationToken cancellation = default) =>
        _request("show-page", new JsonObject { ["id"] = contributionId, ["focus"] = focusControl }, cancellation);
    public Task TogglePageAsync(string contributionId, CancellationToken cancellation = default) =>
        _request("show-page", new JsonObject { ["id"] = contributionId, ["toggle"] = true }, cancellation);
    public Task ShowSettingsAsync(string contributionId, CancellationToken cancellation = default) =>
        _request("show-settings", new JsonObject { ["id"] = contributionId }, cancellation);
    public Task CopyAsync(string text, CancellationToken cancellation = default) => _request("clipboard-write", JsonValue.Create(text), cancellation);

    public async Task UpdateAsync(string pageInstanceId, long generation, IEnumerable<PluginControlUpdate> controls, CancellationToken cancellation = default)
    {
        var changes = controls.ToArray();
        if (changes.Length > PluginLimits.Controls || changes.Any(change => string.IsNullOrWhiteSpace(change.Id) ||
            change.Tone is not (null or "neutral" or "positive" or "negative" or "muted")))
            throw new PluginException("invalid-message", "Invalid presentation update.");
        await _updates.WaitAsync(cancellation);
        try
        {
            long sequence;
            lock (_pages)
            {
                var page = GetPage(pageInstanceId);
                if (generation < page.Generation) return;
                page.Generation = generation;
                foreach (var change in changes)
                {
                    if (change.Value is { } value) page.Values[change.Id] = change.Append ? (page.Values[change.Id]?.GetValue<string>() ?? "") + value : value;
                    if (change.Enabled is { } enabled) page.Enabled[change.Id] = enabled;
                    if (change.Tone is { } tone) page.Tones[change.Id] = tone;
                    if (change.Visible is { } visible) page.Visible[change.Id] = visible;
                }
                sequence = ++page.Sequence;
            }
            await _send(new() { Type = "state", PageInstanceId = pageInstanceId, Generation = generation, Sequence = sequence,
                Payload = JsonSerializer.SerializeToNode(changes, PluginJson.Options) }, cancellation);
        }
        finally { _updates.Release(); }
    }
    private PageState GetPage(string id)
    { if (!_pages.TryGetValue(id, out var state)) _pages[id] = state = new(); return state; }
    internal void BeginPage(string id, long generation)
    { lock (_pages) { var page = GetPage(id); page.Generation = Math.Max(page.Generation, generation); } }
    internal (JsonObject Values, long Sequence) Snapshot(string id)
    {
        lock (_pages)
        {
            var page = GetPage(id); var values = (JsonObject)page.Values.DeepClone();
            values["$enabled"] = page.Enabled.DeepClone();
            values["$tones"] = page.Tones.DeepClone(); values["$visible"] = page.Visible.DeepClone();
            return (values, page.Sequence);
        }
    }
}

public static class PluginProcess
{
    // Launch credentials are inherited only by the host-created process, never command-line arguments.
    public static async Task RunAsync(PluginBase plugin, CancellationToken cancellation = default)
    {
        var pipeName = Environment.GetEnvironmentVariable("BRIMDECK_PIPE") ?? throw new InvalidOperationException("Launch this plugin from BrimDeck.");
        var token = Environment.GetEnvironmentVariable("BRIMDECK_TOKEN") ?? throw new InvalidOperationException("Missing launch token.");
        var activation = Environment.GetEnvironmentVariable("BRIMDECK_ACTIVATION") ?? throw new InvalidOperationException("Missing activation.");
        Environment.SetEnvironmentVariable("BRIMDECK_TOKEN", null);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(5000, lifetime.Token);
        using var writes = new SemaphoreSlim(1);
        var pending = new ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>>();
        var executing = new ConcurrentDictionary<string, CancellationTokenSource>();
        var viewOperations = new ConcurrentDictionary<string, SemaphoreSlim>();
        var tasks = new ConcurrentDictionary<long, Task>();
        long ordinal = 0;
        async Task Send(PluginMessage message, CancellationToken ct)
        {
            await writes.WaitAsync(ct);
            try { await PluginWire.WriteAsync(pipe, message with { ActivationId = activation }, ct); }
            finally { writes.Release(); }
        }
        async Task<JsonNode?> Request(string type, JsonNode? payload, CancellationToken ct)
        {
            var id = "p-" + Interlocked.Increment(ref ordinal);
            var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending[id] = completion;
            try
            {
                await Send(new() { Type = type, RequestId = id, Payload = payload }, ct);
                return await completion.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            }
            finally { pending.TryRemove(id, out _); }
        }
        var context = new PluginContext(Request, Send);
        await Send(new() { Type = "hello", Payload = new JsonObject { ["token"] = token, ["pid"] = Environment.ProcessId, ["protocol"] = 1 } }, lifetime.Token);
        var welcome = await PluginWire.ReadAsync(pipe, lifetime.Token);
        if (welcome?.Type != "welcome" || welcome.ActivationId != activation) throw new PluginException("handshake-failed", "Host rejected the plugin handshake.");

        async Task Handle(PluginMessage message)
        {
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            string id = message.RequestId ?? "";
            if (!executing.TryAdd(id, operation)) return;
            SemaphoreSlim? viewGate=null;bool ownsViewGate=false;
            try
            {
                if(message.Type is "view-event" or "view-snapshot" or "view-closed" && message.PageInstanceId is {} viewId)
                {viewGate=viewOperations.GetOrAdd(viewId,_=>new(1));await viewGate.WaitAsync(operation.Token);ownsViewGate=true;}
                JsonNode? result; long responseSequence = 0;
                switch (message.Type)
                {
                    case "initialize": await plugin.InitializeAsync(context, operation.Token); result = null; break;
                    case "command": result = await plugin.ExecuteAsync(message.Payload?["id"]?.GetValue<string>() ?? "", message.Payload?["arguments"], operation.Token); break;
                    case "view-closed":
                        var closing = message.Payload?.Deserialize<PluginViewEvent>(PluginJson.Options) ?? throw new PluginException("invalid-message", "Missing view closure.");
                        if (closing.ViewInstanceId != message.PageInstanceId || closing.Generation != message.Generation || closing.Event != "closed") throw new PluginException("invalid-message", "View closure routing mismatch.");
                        try { await plugin.ViewAsync(closing, operation.Token); }
                        finally { context.EndView(closing.ViewInstanceId); }
                        result = null; break;
                    case "view-event":
                    case "view-snapshot":
                        var view = message.Payload?.Deserialize<PluginViewEvent>(PluginJson.Options) ?? throw new PluginException("invalid-message", "Missing view event.");
                        if (view.ViewInstanceId != message.PageInstanceId || view.Generation != message.Generation) throw new PluginException("invalid-message", "View routing mismatch.");
                        context.BeginView(view.ViewInstanceId, view.Generation);
                        await plugin.ViewAsync(view, operation.Token);
                        var viewSnapshot = context.ViewSnapshot(view.ViewInstanceId);
                        result=viewSnapshot.State; responseSequence=viewSnapshot.Sequence; break;
                    case "page-event":
                    case "snapshot":
                        var page = message.Payload?.Deserialize<PluginPageEvent>(PluginJson.Options) ?? throw new PluginException("invalid-message", "Missing page event.");
                        if (page.PageInstanceId != message.PageInstanceId || page.Generation != message.Generation) throw new PluginException("invalid-message", "Page routing mismatch.");
                        context.BeginPage(page.PageInstanceId, page.Generation);
                        await plugin.PageAsync(page, operation.Token);
                        var snapshot = context.Snapshot(page.PageInstanceId);
                        result = snapshot.Values; responseSequence = snapshot.Sequence; break;
                    default: throw new PluginException("unsupported-message", "Unknown host request.");
                }
                await Send(message with { Type = "result", Payload = result, Error = null,
                    Sequence = responseSequence }, lifetime.Token);
            }
            catch (Exception error) when (!lifetime.IsCancellationRequested)
            {
                // Arbitrary exception text may contain API keys or user text; expose only stable categories.
                await Send(message with { Type = "result", Payload = null, Error = error is PluginException fault ? fault.Code : error is OperationCanceledException ? "cancelled" : "plugin-error" }, lifetime.Token);
            }
            finally
            {
                if(ownsViewGate)viewGate!.Release();
                if(message.Type=="view-closed"&&message.PageInstanceId is{} retired)viewOperations.TryRemove(retired,out _);
                executing.TryRemove(id, out _);
            }
        }

        try
        {
            while (!lifetime.IsCancellationRequested && await PluginWire.ReadAsync(pipe, lifetime.Token) is { } message)
            {
                if (message.ActivationId != activation) continue;
                if (message.Type == "result")
                {
                    if (message.RequestId is { } response && pending.TryGetValue(response, out var completion))
                    {
                        if (message.Error is { } error) completion.TrySetException(new PluginException(error, error));
                        else completion.TrySetResult(message.Payload);
                    }
                }
                else if (message.Type == "cancel")
                { if (message.RequestId is { } request && executing.TryGetValue(request, out var active)) await active.CancelAsync(); }
                else if (message.Type == "stop") break;
                else
                {
                    long key = Interlocked.Increment(ref ordinal);
                    var task = Handle(message); tasks[key] = task;
                    _ = task.ContinueWith(_ => tasks.TryRemove(key, out var ignored), TaskScheduler.Default);
                }
            }
        }
        finally
        {
            await lifetime.CancelAsync();
            foreach (var completion in pending.Values) completion.TrySetCanceled();
            try { await Task.WhenAll(tasks.Values).WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            await plugin.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
        }
    }
}
~~~

## src/BrimDeck.PluginSdk/PluginWire.cs

[源文件](../../src/BrimDeck.PluginSdk/PluginWire.cs)

~~~csharp
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrimDeck.PluginSdk;

public sealed record PluginMessage
{
    public int V { get; init; } = 1;
    public required string Type { get; init; }
    public string? RequestId { get; init; }
    public string? ActivationId { get; init; }
    public string? PageInstanceId { get; init; }
    public long Generation { get; init; }
    public long Sequence { get; init; }
    public JsonNode? Payload { get; init; }
    public string? Error { get; init; }
}

public static class PluginWire
{
    // A caller must serialize writes to each stream. Reads have one owner per direction.
    public static async Task WriteAsync(Stream stream, PluginMessage message, CancellationToken cancellation = default)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, PluginJson.Options);
        if (bytes.Length > PluginLimits.MessageBytes) throw new PluginException("message-too-large", "Message exceeds 1 MiB.");
        var header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, cancellation);
        await stream.WriteAsync(bytes, cancellation);
        await stream.FlushAsync(cancellation);
    }

    public static async Task<PluginMessage?> ReadAsync(Stream stream, CancellationToken cancellation = default)
    {
        var header = new byte[4];
        int count = await stream.ReadAsync(header.AsMemory(0, 1), cancellation);
        if (count == 0) return null;
        await stream.ReadExactlyAsync(header.AsMemory(1), cancellation);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 1 || length > PluginLimits.MessageBytes) throw new PluginException("message-too-large", "Invalid message length.");
        var bytes = new byte[length]; await stream.ReadExactlyAsync(bytes, cancellation);
        PluginMessage message;
        try { message = JsonSerializer.Deserialize<PluginMessage>(bytes, PluginJson.Options) ?? throw new JsonException(); }
        catch (JsonException) { throw new PluginException("invalid-message", "Malformed protocol message."); }
        if (message.V != 1 || string.IsNullOrWhiteSpace(message.Type)) throw new PluginException("incompatible-protocol", "Unsupported wire protocol.");
        return message;
    }
}
~~~

## src/BrimDeck.PluginSdk/PluginView.cs

[源文件](../../src/BrimDeck.PluginSdk/PluginView.cs)

~~~csharp
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrimDeck.PluginSdk;

public sealed record PluginViewDescriptor
{
    public required string Type { get; init; }
    public string? Entry { get; init; }
    public int BridgeVersion { get; init; } = 1;
    public double? PreferredWidth { get; init; }
    public double? PreferredHeight { get; init; }
}

public sealed record PluginViewEvent(string ContributionId, string ViewInstanceId, string Event,
    JsonNode? Payload = null, long Generation = 0);

public sealed partial class PluginContext
{
    private sealed class ViewState { public JsonNode State = new JsonObject(); public long Sequence, Generation; }
    private readonly Dictionary<string, ViewState> _views = [];
    private ViewState GetView(string id) { if (!_views.TryGetValue(id, out var value)) _views[id] = value = new(); return value; }
    internal void BeginView(string id, long generation) { lock (_views) { var view = GetView(id); view.Generation = Math.Max(generation, view.Generation); } }
    internal void EndView(string id) { lock (_views) _views.Remove(id); }
    internal (JsonNode State, long Sequence) ViewSnapshot(string id) { lock (_views) { if(!_views.TryGetValue(id,out var view))throw new PluginException("view-closed","View instance is retired.");return (view.State.DeepClone(),view.Sequence); } }

    public async Task UpdateViewAsync(string instance, long generation, JsonNode state, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var copy = state.DeepClone();
        await _updates.WaitAsync(cancellation);
        try
        {
            PluginMessage message;
            lock (_views)
            {
                if (!_views.TryGetValue(instance, out var view) || generation < view.Generation) return;
                message = new() { Type="view-state",PageInstanceId=instance,Generation=generation,Sequence=view.Sequence+1,Payload=copy };
                // Reserve envelope space for the activation and request metadata before committing state.
                if (JsonSerializer.SerializeToUtf8Bytes(message,PluginJson.Options).Length > PluginLimits.MessageBytes-1024)
                    throw new PluginException("message-too-large","View state exceeds the message limit.");
                view.State=copy.DeepClone(); view.Generation=generation; view.Sequence=message.Sequence;
            }
            await _send(message,cancellation);
        }
        finally { _updates.Release(); }
    }
}
~~~
