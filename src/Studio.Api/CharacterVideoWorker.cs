using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Studio;

public class CharacterVideoWorker(
    IServiceScopeFactory scopes,
    ProductionGate gate,
    ILogger<CharacterVideoWorker> log
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<StudioDb>();
                var ids = await db
                    .CharacterVideoRuns.AsNoTracking()
                    .Where(r => r.Status == "Queued" || r.Status == "Producing")
                    .OrderBy(r => r.CreatedAt)
                    .Select(r => r.Id)
                    .ToListAsync(ct);
                foreach (var id in ids)
                    await Tick(id, ct);
                await Task.Delay(1000, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Character workflow polling failed");
                await Task.Delay(1000, ct);
            }
        }
    }

    async Task Tick(Guid id, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudioDb>();
        StoryPlan? story = null;
        await gate.Gate.WaitAsync(ct);
        try
        {
            var row = await db.CharacterVideoRuns.FirstOrDefaultAsync(r => r.Id == id, ct);
            if (row is null)
                return;
            if (row.Status == "Producing")
            {
                var prod = await db.ProductionRuns.SingleAsync(p => p.Id == id, ct);
                row.Message = prod.Message;
                if (new[] { "Succeeded", "Failed", "Unknown", "Canceled" }.Contains(prod.Status))
                    row.Status = prod.Status;
                row.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                return;
            }
            if (row.Status != "Queued")
                return;
            row.Status = "Planning";
            row.Message = "Đang viết kịch bản từ prompt và danh sách nhân vật";
            row.UpdatedAt = DateTime.UtcNow;
            story = await db.StoryPlans.SingleAsync(s => s.Id == row.StoryId, ct);
            story.Status = "Running";
            story.Message = row.Message;
            await db.SaveChangesAsync(ct);
        }
        finally
        {
            gate.Gate.Release();
        }
        try
        {
            var result = await scope
                .ServiceProvider.GetRequiredService<StoryPlanProvider>()
                .Generate(story!, ct);
            db.ChangeTracker.Clear();
            await gate.Gate.WaitAsync(ct);
            try
            {
                var row = await db.CharacterVideoRuns.SingleAsync(r => r.Id == id, ct);
                var s = await db.StoryPlans.SingleAsync(s => s.Id == row.StoryId, ct);
                s.Status = "Succeeded";
                s.OriginalJson = JsonSerializer.Serialize(result.Proposal, CreativeProfiles.Web);
                s.DraftJson = s.OriginalJson;
                s.Revision = 1;
                s.InputTokens = result.InputTokens;
                s.OutputTokens = result.OutputTokens;
                s.ProviderRequestId = result.RequestId;
                s.UpdatedAt = DateTime.UtcNow;
                if (row.Status != "Planning")
                {
                    await db.SaveChangesAsync(ct);
                    return;
                }
                await db.SaveChangesAsync(ct);
                var req = CharacterVideos.Read<CharacterVideoRequest>(row.RequestJson);
                var profiles = CharacterVideos.Read<ProfileSnapshot[]>(row.ProfilesJson);
                var videoIds = CharacterVideos.Read<Guid[]>(row.VideoIdsJson);
                var videos = await db
                    .VideoGenerations.Where(v => videoIds.Contains(v.Id))
                    .ToDictionaryAsync(v => v.Id, ct);
                var proposal = result.Proposal;
                if (
                    StoryPlans.Validate(proposal) is string error
                    || proposal.Scenes.Length != req.SceneCount
                )
                    throw new ProductionError("Phân cảnh AI không đúng định dạng/số cảnh.");
                ProfileSnapshot[] Cast(string value)
                {
                    if (value == "NONE")
                        return [];
                    var keys = value.Split(
                        ';',
                        StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
                    );
                    var available = profiles
                        .Select((p, i) => (Key: "CHARACTER_" + (i + 1), Profile: p))
                        .ToDictionary(p => p.Key, p => p.Profile);
                    if (
                        keys.Length == 0
                        || keys.Distinct().Count() != keys.Length
                        || keys.Any(key => !available.ContainsKey(key))
                    )
                        throw new ProductionError(
                            "AI chưa phân vai đúng danh sách nhân vật; chưa gửi video. Hãy thử prompt rõ tên nhân vật và tạo lượt mới."
                        );
                    return keys.Select(key => available[key]).ToArray();
                }
                var scenes = proposal
                    .Scenes.Select(
                        (p, i) =>
                        {
                            var cast = Cast(p.Direction.Characters);
                            return new StoryScene(
                                videos[videoIds[i]].SceneId,
                                p.Title,
                                p.Narration,
                                p.Prompt,
                                null,
                                req.Seconds,
                                Direction: p.Direction with
                                {
                                    Characters = string.Join(
                                        ", ",
                                        cast.Select(c => c.Content.Name)
                                    ),
                                },
                                Continuity: new(cast)
                            );
                        }
                    )
                    .ToArray();
                if (req.Speech && scenes.All(s => string.IsNullOrWhiteSpace(s.Narration)))
                    throw new ProductionError("AI chưa tạo lời đọc cho các cảnh.");
                var doc = new StoryDocument(
                    Idea: req.Prompt,
                    Script: string.Join("\n\n", scenes.Select(s => s.Narration)),
                    Scenes: scenes,
                    Ratio: req.Ratio,
                    AutoCaptions: true,
                    Transitions: new("fade", .2)
                );
                var validation = await Storyboard.Validate(row.ProjectId, doc, db, false, ct);
                if (validation is not null)
                    throw new ProductionError(validation);
                await CharacterReferences.Load(
                    row.ProjectId,
                    profiles.SelectMany(p => p.Content.Images()).Distinct().ToArray(),
                    db,
                    scope.ServiceProvider.GetRequiredService<Storage>(),
                    ct
                );
                foreach (var scene in scenes)
                {
                    var v = videos.Values.Single(v => v.SceneId == scene.Id);
                    v.ReferenceIdsJson = CharacterReferences.Key(CharacterReferences.From(scene));
                    v.Prompt = SceneDirection.VisualPrompt(scene);
                    v.Fingerprint = GenerationKeys.Video(
                        scene.Id,
                        v.Prompt,
                        v.Model,
                        v.Size,
                        v.Quality,
                        v.Seconds,
                        null,
                        CharacterReferences.Parse(v.ReferenceIdsJson)
                    );
                    v.Status = req.ReviewPlan ? "Reserved" : "Queued";
                    v.Message = req.ReviewPlan
                        ? "Chờ bạn duyệt kịch bản"
                        : "Đang chờ tạo video theo ảnh nhân vật";
                }
                var production = await db.ProductionRuns.SingleAsync(p => p.Id == id, ct);
                production.SnapshotJson = JsonSerializer.Serialize(doc);
                production.StateJson = JsonSerializer.Serialize(
                    new ProductionState(
                        scenes
                            .Select(
                                (scene, i) =>
                                    new ProductionStep(
                                        scene.Id,
                                        "videos",
                                        videoIds[i],
                                        true,
                                        req.Speech && !string.IsNullOrWhiteSpace(scene.Narration)
                                            ? "Queued"
                                            : "Skipped"
                                    )
                            )
                            .ToArray()
                    ).Event("Đã chụp kịch bản và ảnh tham chiếu nhân vật")
                );
                production.Status = req.ReviewPlan ? "CharacterReview" : "WaitingAssets";
                production.Message = req.ReviewPlan
                    ? "Đang chờ duyệt kịch bản"
                    : "Đang tạo các cảnh với bộ ảnh tham chiếu cố định";
                row.PlanJson = production.SnapshotJson;
                row.Status = req.ReviewPlan ? "Review" : "Producing";
                row.Message = production.Message;
                row.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
            finally
            {
                gate.Gate.Release();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Character planning failed: {Id}", id);
            db.ChangeTracker.Clear();
            await gate.Gate.WaitAsync(ct);
            try
            {
                var row = await db.CharacterVideoRuns.SingleAsync(r => r.Id == id, ct);
                if (row.Status != "Planning")
                    return;
                row.Status = ex is StoryPlanFailure { Unknown: true } ? "Unknown" : "Failed";
                row.Message = ex is ProductionError or StoryPlanFailure
                    ? ex.Message
                    : "Phân cảnh lỗi/chưa rõ kết quả; không tự gọi lại AI.";
                var s = await db.StoryPlans.SingleAsync(s => s.Id == row.StoryId, ct);
                if (s.Status == "Running")
                    s.Status = row.Status;
                await CharacterVideos.CancelChildren(db, row, row.Status, ct);
                row.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
            finally
            {
                gate.Gate.Release();
            }
        }
    }
}
