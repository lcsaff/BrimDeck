using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using BrimDeck.PluginContracts;
namespace BrimDeck.Agent;

internal sealed class AgentIconResolver(IPluginContext context, Dispatcher dispatcher, string? directory) : IDesktopIconSource, IDisposable
{
 private readonly Dictionary<string,(BitmapSource? Image,Color? Accent)> _cache=new(StringComparer.Ordinal);
 private readonly HashSet<string> _loading=new(StringComparer.Ordinal);
 private bool _disposed;
 public event Action<string>? IconLoaded;
 public bool Handles(string reference)=>AgentIcons.Sources(reference) is not null;
 public BitmapSource? GetIcon(string reference,out Color? accent)
 {
  accent=null;if(_disposed||!Handles(reference))return null;
  if(_cache.TryGetValue(reference,out var known)){accent=known.Accent;return known.Image;}
  if(_loading.Add(reference))context.Track(LoadAsync(reference));return null;
 }
 private async Task LoadAsync(string reference)
 {
  BitmapSource? image=null;Color? accent=null;
  try
  {
   var bytes=await Task.Run(()=>ReadAsync(reference)).ConfigureAwait(false);
   if(bytes is not null)(image,accent)=await Task.Run(()=>DecodeWithAccent(bytes)).ConfigureAwait(false);
  }
  catch(Exception error)when(error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException or FormatException or System.Runtime.InteropServices.COMException or OverflowException){}
  if(_disposed||context.Lifetime.IsCancellationRequested||dispatcher.HasShutdownStarted)return;
  await dispatcher.InvokeAsync(()=>
  {
   if(_disposed||context.Lifetime.IsCancellationRequested)return;
   _loading.Remove(reference);_cache[reference]=(image,accent);IconLoaded?.Invoke(reference);
  });
 }
 private async Task<byte[]?> ReadAsync(string reference)
 {
  var sources=AgentIcons.Sources(reference)!;string? stored=directory is null?null:Path.Combine(directory,"agent-icons",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reference)))[..24]+".png");
  foreach(var source in sources)
  {
   if(context.Lifetime.IsCancellationRequested||_disposed)return null;
   if(source.StartsWith("brand:",StringComparison.Ordinal))return (sources.Length>1?ReadStored(stored):null)??Brand(source[6..]);
   byte[]? bytes=source.StartsWith("aumid:",StringComparison.Ordinal)?await ShellAppIcon.PngAsync(source[6..]).ConfigureAwait(false):source.StartsWith("exe:",StringComparison.Ordinal)?await Program(source[4..]).ConfigureAwait(false):null;
   if(bytes is null)continue;if(!_disposed&&!context.Lifetime.IsCancellationRequested)Store(stored,bytes);return bytes;
  }
  return ReadStored(stored);
 }
 private static byte[]? Brand(string name)
 {
  if(!AgentIcons.IsBrand(name))return null;
  using var stream=typeof(AgentPlugin).Assembly.GetManifestResourceStream("BrimDeck.Agents."+name[6..]+".png");
  if(stream is null)return null;using var bytes=new MemoryStream();stream.CopyTo(bytes);return bytes.ToArray();
 }
 private static byte[]? ReadStored(string? path)
 {
  if(path is null||ThroughLinks(path))return null;
  try{var file=new FileInfo(path);return file.Exists&&file.Length is >0 and <=8*1024*1024&&file.LinkTarget is null?File.ReadAllBytes(path):null;}
  catch(Exception error)when(error is IOException or UnauthorizedAccessException){return null;}
 }
 private static async Task<byte[]?> Program(string path)
 {
  if(path.Length<4||!char.IsAsciiLetter(path[0])||path[1]!=':'||path[2]!='\\'||!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||ThroughLinks(path))return null;
  try{if(new DriveInfo(path[..1]).DriveType is not(DriveType.Fixed or DriveType.Removable))return null;var file=new FileInfo(path);if(!file.Exists||file.LinkTarget is not null||(file.Attributes&FileAttributes.ReparsePoint)!=0)return null;return await ShellAppIcon.FilePngAsync(path).ConfigureAwait(false);}
  catch(Exception error)when(error is IOException or UnauthorizedAccessException or ArgumentException){return null;}
 }
 private static bool ThroughLinks(string path)
 {
  try{for(var folder=Path.GetDirectoryName(Path.GetFullPath(path));folder is not null&&folder.TrimEnd('\\').Length>3;folder=Path.GetDirectoryName(folder))if(Directory.Exists(folder)&&(File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)return true;return false;}
  catch(Exception error)when(error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){return true;}
 }
 private static void Store(string? path,byte[] bytes)
 {
  if(path is null||ThroughLinks(path))return;string? temp=null;
  try{string folder=Path.GetDirectoryName(path)!;Directory.CreateDirectory(folder);if(ThroughLinks(path))return;temp=Path.Combine(folder,".icon."+Guid.NewGuid().ToString("N")+".tmp");File.WriteAllBytes(temp,bytes);File.Move(temp,path,true);temp=null;}
  catch(Exception error)when(error is IOException or UnauthorizedAccessException){}
  finally{if(temp is not null)try{File.Delete(temp);}catch(Exception error)when(error is IOException or UnauthorizedAccessException){}}
 }
 private static (BitmapSource? Image,Color? Accent) DecodeWithAccent(byte[] bytes)
 {
  if(bytes.Length>8*1024*1024)return (null,null);
  using var stream=new MemoryStream(bytes);var decoder=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat|BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);var frame=decoder.Frames[0];if(frame.PixelWidth is <=0 or >1024||frame.PixelHeight is <=0 or >1024)return(null,null);
  BitmapSource image=new WriteableBitmap(new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0));image=Trim(image);image.Freeze();
  var scaled=new TransformedBitmap(image,new ScaleTransform(16d/image.PixelWidth,16d/image.PixelHeight));var sample=new FormatConvertedBitmap(scaled,PixelFormats.Bgra32,null,0);var pixels=new byte[16*16*4];sample.CopyPixels(pixels,16*4,0);
  var main=ColorMath.Dominant(pixels);return (image,main is{}color?Color.FromRgb(color.R,color.G,color.B):null);
 }
    internal static BitmapSource Trim(BitmapSource source)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        if (w < 8 || h < 8) return source;
        var pixels = new byte[w * h * 4];
        source.CopyPixels(pixels, w * 4, 0);
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (pixels[(y * w + x) * 4 + 3] > 12)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
        if (maxX < 0) return source;
        int drawnW = maxX - minX + 1, drawnH = maxY - minY + 1;
        if (drawnW >= w * .85 && drawnH >= h * .85) return source;
        int side = Math.Max(drawnW, drawnH);
        side = Math.Min(Math.Min(w, h), side + 2 * (int)Math.Ceiling(side * .06));
        int x0 = Math.Clamp((minX + maxX + 1) / 2 - side / 2, 0, w - side), y0 = Math.Clamp((minY + maxY + 1) / 2 - side / 2, 0, h - side);
        return new CroppedBitmap(source, new System.Windows.Int32Rect(x0, y0, side, side));
    }


 public void Dispose(){_disposed=true;_cache.Clear();_loading.Clear();IconLoaded=null;}
}
