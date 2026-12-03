using System.Net;
using System.Reflection;
using System.Runtime.Loader;
using BrimDeck.DesktopContracts;

internal static class SyncPackageChecks
{
    // Boot the real listener from the verified package in its collectible load context.
    // A missing framework assembly can otherwise go unnoticed until a peer offers a file.
    internal static async Task Listener(Assembly plugin, CancellationToken token)
    {
        var context = AssemblyLoadContext.GetLoadContext(plugin)!;
        var transport = context.LoadFromAssemblyName(new("BrimDeck.Sync.Transport"));
        Type TypeOf(string type) => transport.GetType("BrimDeck.Core.ClipboardSync." + type, throwOnError: true)!;
        using var certificate = (IDisposable)Activator.CreateInstance(TypeOf("WeTypeTransferCertificate"), [true])!;
        var state = Activator.CreateInstance(TypeOf("WeTypeIncomingCall"), [null, null]);
        var factory = TypeOf("WeTypeSyncClient").GetMethod("CreateFileListener", BindingFlags.Static | BindingFlags.NonPublic)!;
        var listener = factory.Invoke(null, [certificate, state, Task.FromResult(Array.Empty<byte>()), IPAddress.Loopback])!;
        await using var disposable = (IAsyncDisposable)listener;
        await (Task)listener.GetType().GetMethod("StartAsync")!.Invoke(listener, [token])!;
        await (Task)listener.GetType().GetMethod("StopAsync")!.Invoke(listener, [token])!;
        foreach (var name in new[] { "Microsoft.AspNetCore.Server.Kestrel.Core", "Grpc.AspNetCore.Server", "Blake3.Managed", "BouncyCastle.Cryptography", "ZstdSharp" })
            if (AssemblyLoadContext.GetLoadContext(context.LoadFromAssemblyName(new(name))) != context)
                throw new InvalidOperationException($"Sync resolved {name} outside its own package.");
    }
}
