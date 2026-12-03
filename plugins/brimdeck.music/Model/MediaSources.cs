namespace BrimDeck.Core;

public static class MediaSources
{
    extension(MediaTrack track)
    {
        public bool IsQqMusic => track.Source == "QQ 音乐" || track.SongId.StartsWith("qq:", StringComparison.Ordinal) || track.SongId.StartsWith("qqid:", StringComparison.Ordinal);
        public bool IsAppleMusic => track.Source == "Apple Music";
        public bool IsKugou => track.Source == "酷狗音乐" || track.SongId.StartsWith("kugou:", StringComparison.Ordinal);
        public bool IsQueMusic => track.Source == "QueMusic";
    }
}
