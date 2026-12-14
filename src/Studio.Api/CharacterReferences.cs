using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Studio;

public record ReferenceImage(Guid Id, byte[] Bytes, string Mime);

public static class CharacterReferences
{
    public const int MaxImages = 6;

    public static Guid[] From(StoryScene scene) =>
        (scene.Continuity?.Characters ?? [])
            .SelectMany(p => p.Content.Images())
            .Distinct()
            .ToArray();

    public static Guid[] Parse(string json) => JsonSerializer.Deserialize<Guid[]>(json) ?? [];

    public static string Key(Guid[] ids) => JsonSerializer.Serialize(ids);

    public static Guid[] Combine(Guid? first, Guid[]? ids) =>
        new[] { first }.OfType<Guid>().Concat(ids ?? []).Distinct().ToArray();

    public static string Binding(StoryScene scene)
    {
        var refs = From(scene);
        if (refs.Length == 0)
            return "";
        return "\nCharacter identity references (1-based image order): "
            + string.Join(
                "; ",
                (scene.Continuity?.Characters ?? []).Select(p =>
                    p.Content.Name
                    + " = images "
                    + string.Join(",", p.Content.Images().Select(id => Array.IndexOf(refs, id) + 1))
                )
            )
            + ". Preserve each person's identity and assigned outfit; do not swap or merge faces. Keep all named characters visible as specified by the scene.";
    }

    public static async Task<ReferenceImage[]> Load(
        Guid project,
        Guid[] ids,
        StudioDb db,
        Storage store,
        CancellationToken ct
    )
    {
        if (
            ids.Length > MaxImages
            || ids.Any(id => id == Guid.Empty)
            || ids.Distinct().Count() != ids.Length
        )
            throw new ProductionError("Tối đa 6 ảnh tham chiếu khác nhau.");
        var assets = await db
            .Assets.AsNoTracking()
            .Where(a => a.ProjectId == project && a.Kind == "image" && ids.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);
        var result = new List<ReferenceImage>();
        long total = 0;
        foreach (var id in ids)
        {
            if (!assets.TryGetValue(id, out var a) || !File.Exists(store.AssetPath(a)))
                throw new ProductionError("Ảnh tham chiếu không tồn tại hoặc không thuộc dự án.");
            var path = store.AssetPath(a);
            var length = new FileInfo(path).Length;
            total += length;
            if (length is < 4 or > 10485760 || total > 20971520)
                throw new ProductionError("Ảnh tham chiếu tối đa 10 MiB mỗi ảnh và 20 MiB tổng.");
            var bytes = await File.ReadAllBytesAsync(path, ct);
            var png =
                bytes.Length > 8
                && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var jpeg = bytes.Length > 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255;
            if (!png && !jpeg)
                throw new ProductionError("Ảnh tham chiếu phải là PNG hoặc JPEG.");
            result.Add(new(id, bytes, png ? "image/png" : "image/jpeg"));
        }
        return result.ToArray();
    }

    public static async Task Upgrade(StudioDb db)
    {
        foreach (var table in new[] { "ImageGenerations", "VideoGenerations" })
        {
            var connection = db.Database.GetDbConnection();
            await db.Database.OpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA table_info(\"{table}\")";
            var found = false;
            await using (var reader = await command.ExecuteReaderAsync())
                while (await reader.ReadAsync())
                    if (reader.GetString(1) == "ReferenceIdsJson")
                        found = true;
            if (!found)
            {
                command.CommandText =
                    $"ALTER TABLE \"{table}\" ADD COLUMN \"ReferenceIdsJson\" TEXT NOT NULL DEFAULT '[]'";
                await command.ExecuteNonQueryAsync();
            }
        }
    }
}
