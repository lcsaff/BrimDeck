using System.Text.Json;
using System.Text.Json.Serialization;

namespace BrimDeck.Core;

public static class ShelfStorage
{
    public static List<ShelfCategory> Categories(this ShelfData data, ShelfSide side) => side == ShelfSide.Clipboard ? data.ClipCategories : data.FileCategories;
    // The categories the user made, which can be renamed, colored, reordered and deleted.
    public static IEnumerable<ShelfCategory> OwnCategories(this ShelfData data, ShelfSide side) => data.Categories(side).Where(category => category.Id != ShelfData.Favorites);

    // A phrase, and an entry in "常用" or in a category set to keep, stays until the user deletes it; the rest is history, cleared
    // when BrimDeck exits (and when it starts, after an exit that did not clear it), or kept for a time (Shelf.Expired).
    public static bool Kept(this ShelfData data, ClipEntry clip) => clip.Manual || clip.Categories.Any(id => id == ShelfData.Favorites || data.ClipCategories.FirstOrDefault(c => c.Id == id)?.Keep == true);

    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };
    public static byte[] Serialize(this ShelfData data) => JsonSerializer.SerializeToUtf8Bytes(data, Options);
    public static ShelfData Deserialize(byte[] bytes)
    {
        var data = JsonSerializer.Deserialize<ShelfData>(bytes, Options) ?? new();
        data.Clips = [.. (data.Clips ?? []).Where(clip => clip is not null && (clip.Kind == ClipKind.Image || clip.Text.Length > 0))];
        data.Files = [.. (data.Files ?? []).Where(file => file is not null && file.Path.Length > 0)];
        data.ClipCategories = [.. (data.ClipCategories ?? []).Where(category => category is not null)];
        data.FileCategories = [.. (data.FileCategories ?? []).Where(category => category is not null && category.Id != ShelfData.Favorites)];
        foreach (var category in data.ClipCategories.Concat(data.FileCategories))
            if (category.Rule is { } rule) rule.Conditions = [.. (rule.Conditions ?? []).Where(condition => condition is not null)];
        // "常用" comes first, also in history saved before it existed, and the phrases written then are in it.
        data.ClipCategories.RemoveAll(category => category.Id == ShelfData.Favorites);
        data.ClipCategories.Insert(0, new ShelfCategory { Id = ShelfData.Favorites, Name = "常用" });
        // A category that is gone is dropped from the entries in it; an entry left in none goes back to the whole list.
        var clips = data.ClipCategories.Select(category => category.Id).ToHashSet();
        foreach (var clip in data.Clips) clip.Categories = [.. (clip.Categories ?? []).Where(clips.Contains).Distinct()];
        foreach (var clip in data.Clips) if (clip.Manual && clip.Categories.Count == 0) clip.Categories.Add(ShelfData.Favorites);
        var files = data.FileCategories.Select(category => category.Id).ToHashSet();
        foreach (var file in data.Files) file.Categories = [.. (file.Categories ?? []).Where(files.Contains).Distinct()];
        return data;
    }
}
