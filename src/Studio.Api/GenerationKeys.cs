using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Studio;

public static class GenerationKeys
{
    static string Hash(object value) =>
        Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)))
        );

    public static string Image(
        Guid sceneId,
        string prompt,
        string model,
        string size,
        string quality,
        Guid[]? referenceIds = null
    ) =>
        referenceIds is { Length: > 0 }
            ? Hash(new { key = Image(sceneId, prompt, model, size, quality), referenceIds })
            : Hash(
                new
                {
                    sceneId,
                    prompt,
                    model,
                    size,
                    quality,
                }
            );

    public static string Video(
        Guid sceneId,
        string prompt,
        string model,
        string size,
        string quality,
        int seconds,
        Guid? referenceId,
        Guid[]? referenceIds = null
    ) =>
        referenceIds is { Length: > 0 }
        && !(
            referenceId.HasValue && referenceIds.Length == 1 && referenceIds[0] == referenceId.Value
        )
            ? Hash(
                new
                {
                    key = Video(sceneId, prompt, model, size, quality, seconds, referenceId),
                    referenceIds,
                }
            )
            : Hash(
                new
                {
                    sceneId,
                    prompt,
                    model,
                    size,
                    quality,
                    seconds,
                    referenceId,
                }
            );
}
