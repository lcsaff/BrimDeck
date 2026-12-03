using System.Reflection;
using System.Text.Json.Nodes;
using BrimDeck.PluginContracts;
using System.Runtime.Loader;
using BrimDeck.PluginHost;

var root = Directory.CreateTempSubdirectory("brim-official-");
try
{
    var package = Path.Combine(root.FullName, "plugins", "test.plugin");
    var source = Path.Combine(AppContext.BaseDirectory, "plugins", "test.plugin");
    var host = Assembly.GetExecutingAssembly();
    void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
    var empty = OfficialPackages.Discover(root.FullName, host);
    Check(empty.Plugins.Count == 0 && empty.Errors.ContainsKey("test.plugin"), "missing package identifies its ID");
    Directory.CreateDirectory(package);
    foreach (string path in Directory.EnumerateFiles(source))
        File.Copy(path, Path.Combine(package, Path.GetFileName(path)));
    var independent = Directory.CreateDirectory(Path.Combine(root.FullName, "plugins", "test.independent"));
    foreach (string path in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "plugins", "test.independent")))
        File.Copy(path, Path.Combine(independent.FullName, Path.GetFileName(path)));
    var normal = OfficialPackages.Discover(root.FullName, host);
    var definition = normal.Plugins.Single(plugin => plugin.Manifest.Id == "test.plugin");
    var example = definition.Create();
    Check(normal.Errors.Count == 0 && example.ToString() == "verified private DLL", "verified entry and private DLL execute");
    using var runtime = new PluginRuntime(new Version(1, 0), new NoSettings());
    runtime.Load(normal.Plugins);
    var activated = runtime.GetProvider<IPluginCommands>("test.plugin.asset")!;
    File.WriteAllText(Path.Combine(package, "asset.txt"), "changed after activation");
    var reply = await runtime.ExecuteAsync("test.plugin.asset");
    Check(reply.Success && (string?)reply.Value == "fixture payload", "package reads its verified asset through the shared contract");
    var unlisted = await runtime.ExecuteAsync("test.plugin.asset", JsonValue.Create("not-listed.txt"));
    Check(!unlisted.Success, "package cannot read an undeclared resource");
    await runtime.SetEnabledAsync("test.plugin", false);
    try { await activated.ExecuteAsync("test.plugin.asset", null, default); throw new Exception("retired context still served resources"); }
    catch (ObjectDisposedException) { Console.WriteLine("PASS retired activation releases its resource reader"); }
    File.Copy(Path.Combine(source, "asset.txt"), Path.Combine(package, "asset.txt"), true);
    AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(source, "PrivateLibrary.dll"));
    var neighbor = normal.Plugins.Single(plugin => plugin.Manifest.Id == "test.independent").Create();
    try { neighbor.ToString(); throw new Exception("resolved undeclared dependency from host"); }
    catch (FileLoadException) { Console.WriteLine("PASS undeclared private DLL refused despite process-wide copy"); }
    foreach (var file in new[] { "manifest.json", "FixturePlugin.dll", "PrivateLibrary.dll", "asset.txt" })
    {
        File.AppendAllText(Path.Combine(package, file), "!");
        var modified = OfficialPackages.Discover(root.FullName, host);
        Check(modified.Plugins.Single().Manifest.Id == "test.independent" && modified.Plugins.Single().Create().GetType().FullName == "Fixture.Example", "independent package still starts");
        Check(modified.Errors["test.plugin"].Contains(file), "replacement rejected: " + file);
        try { definition.Create(); throw new Exception("activated modified package"); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { Console.WriteLine("PASS activation rechecks " + file); }
        File.Copy(Path.Combine(source, file), Path.Combine(package, file), true);
    }
    var unknown = Path.Combine(root.FullName, "plugins", "unknown");
    Directory.CreateDirectory(unknown);
    foreach (string path in Directory.EnumerateFiles(source))
        File.Copy(path, Path.Combine(unknown, Path.GetFileName(path)));
    File.Delete(Path.Combine(package, "FixturePlugin.dll"));
    var extra = OfficialPackages.Discover(root.FullName, host);
    Check(extra.Plugins.Single().Manifest.Id == "test.independent" && extra.Errors.Count == 1, "a sibling carrying the same entry cannot assume official identity");
    // Discovery verified the original bytes. A factory must load those bytes or reject the change.
    try { Check(definition.Create().ToString() == "verified private DLL", "factory uses the verified snapshot"); }
    catch (IOException) { Console.WriteLine("PASS factory rechecked removed payload"); }

    var catalog = OfficialPackages.ReadCatalog(host);
    var zipPath = Path.Combine(root.FullName, "test.plugin.zip");
    System.IO.Compression.ZipFile.CreateFromDirectory(source, zipPath);
    var standalone = new PluginPackageStore(Path.Combine(root.FullName, "standalone"), Path.Combine(root.FullName, "no-source"), catalog);
    Check(standalone.Initialize(_ => { }).Plugins.Count == 0, "core starts without an offline bundle");
    Check(standalone.Install("test.plugin", zipPath).Create().ToString() == "verified private DLL", "install flat single-plugin ZIP including private dependencies");
    Check(standalone.Status.Single(p => p.Id == "test.independent").State == PackageState.NotInstalled, "import leaves sibling absent");
    try { standalone.Install("test.independent", zipPath); throw new Exception("accepted another plugin's ZIP"); }
    catch (InvalidDataException) { Console.WriteLine("PASS wrong standalone package rejected"); }
    string state = Path.Combine(root.FullName, "active-store");
    string distribution = Path.Combine(AppContext.BaseDirectory, "plugins");
    var store = new PluginPackageStore(state, distribution, catalog);
    Check(store.Initialize(_ => throw new Exception("unexpected cleanup")).Plugins.Count == 2, "initial install seeds the separate active directory");
    string active = Path.Combine(state, "plugins", "test.plugin");
    Check(Directory.Exists(active) && Directory.Exists(source), "distribution and active folders are independent");
    File.AppendAllText(Path.Combine(active, "asset.txt"), "changed");
    var reopened = new PluginPackageStore(state, distribution, catalog);
    Check(reopened.Initialize(_ => { }).Plugins.Count == 1 && reopened.Status.Single(p => p.Id == "test.plugin").State == PackageState.Invalid,
        "changed active bytes show a verification failure");
    var restored = reopened.Install("test.plugin");
    Check(restored.Manifest.Id == "test.plugin", "reinstall repairs the active package from trusted media");
    var retiredContext = RetirePackage(restored);
    for (int i = 0; retiredContext.IsAlive && i < 10; i++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }
    Check(!retiredContext.IsAlive, "retired activation's collectible load context is reclaimed");

    reopened.BeginRemoval("test.plugin", clearData: true);
    try { reopened.FinishRemoval("test.plugin", _ => throw new IOException("data is busy")); }
    catch (IOException) { }
    Check(reopened.RemovalPending("test.plugin") && !Directory.Exists(active),
        "failed data deletion retains the removal journal and leaves the package inactive");
    int cleaned = 0;
    var resumed = new PluginPackageStore(state, distribution, catalog);
    Check(resumed.Initialize(_ => cleaned++).Plugins.Count == 1 && cleaned == 1, "restart resumes interrupted removal before discovery");
    Check(resumed.Status.Single(p => p.Id == "test.plugin").State == PackageState.Removed && Directory.Exists(source),
        "explicit removal survives restart and preserves the distribution source");
    Check(resumed.Install("test.plugin").Manifest.Id == "test.plugin", "removed package can be reinstalled");
    File.Delete(Path.Combine(active, "asset.txt"));
    var missing = new PluginPackageStore(state, distribution, catalog);
    missing.Initialize(_ => { });
    Check(missing.Status.Single(p => p.Id == "test.plugin").State == PackageState.Missing,
        "accidentally missing file differs from deliberate removal");
    var journalPath = Path.Combine(state, "packages.json");
    var journal = JsonNode.Parse(File.ReadAllText(journalPath))!;
    journal["test.plugin"]!["Pending"] = 1;
    File.WriteAllText(journalPath, journal.ToJsonString());
    var recovered = new PluginPackageStore(state, distribution, catalog);
    Check(recovered.Initialize(_ => { }).Plugins.Count == 2 && File.Exists(Path.Combine(active, "asset.txt")),
        "an interrupted install restages a missing payload from the trusted distribution");
}
finally { root.Delete(true); }

// Keep the plugin and its types off the stack that forces collection.
[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
static WeakReference RetirePackage(PluginDefinition definition)
{
    using var runtime = new PluginRuntime(new Version(1, 0), new NoSettings());
    runtime.Load([definition]);
    var instance = runtime.GetProvider<IPluginCommands>("test.plugin.asset")!;
    var context = new WeakReference(AssemblyLoadContext.GetLoadContext(instance.GetType().Assembly)!);
    runtime.SetEnabled(definition.Manifest.Id, false);
    return context;
}

sealed class NoSettings : IPluginSettingsStore
{
    public JsonNode? Read(string pluginId, string? profileId) => null;
    public void Write(string pluginId, string? profileId, JsonNode? value) { }
}
