using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Studio;

public record CharacterVideoRequest(
    Guid RequestId,
    string Prompt,
    Guid[] CharacterIds,
    int SceneCount = 3,
    int Seconds = 5,
    string Ratio = "9:16",
    bool Speech = true,
    string Voice = "alloy",
    bool ReviewPlan = false
);

public class CharacterVideoRun
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid StoryId { get; set; }
    public string RequestJson { get; set; } = "";
    public string ProfilesJson { get; set; } = "[]";
    public string VideoIdsJson { get; set; } = "[]";
    public string? PlanJson { get; set; }
    public string Status { get; set; } = "Queued";
    public string Message { get; set; } = "Đã giữ lượt và dự toán; chờ phân cảnh";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public static class CharacterVideos
{
    public static readonly string[] Active = ["Queued", "Planning", "Review", "Producing"];

    static string PlanRequest(CharacterVideoRequest req, ProfileSnapshot[] profiles)
    {
        var node = JsonSerializer
            .SerializeToNode(
                new StoryPlanRequest(
                    Guid.NewGuid(),
                    1,
                    SceneCount: req.SceneCount,
                    Duration: req.SceneCount * req.Seconds
                )
            )!
            .AsObject();
        node["CharacterCast"] = JsonSerializer.SerializeToNode(
            profiles.Select((p, i) => new { key = "CHARACTER_" + (i + 1), name = p.Content.Name })
        );
        return node.ToJsonString();
    }

    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json)!;

    public static BudgetLine[] Lines(CharacterVideoRequest req) =>
        [
            new("story", 1),
            new("video", req.SceneCount * req.Seconds),
            new("speech", req.Speech ? req.SceneCount * 2m : 0),
        ];

    public static bool Valid(CharacterVideoRequest r) =>
        r.RequestId != Guid.Empty
        && !string.IsNullOrWhiteSpace(r.Prompt)
        && r.Prompt.Length <= 2500
        && !r.Prompt.Contains('\0')
        && r.CharacterIds is { Length: >= 1 and <= 2 }
        && r.CharacterIds.Distinct().Count() == r.CharacterIds.Length
        && r.SceneCount is >= 1 and <= 5
        && r.Seconds is >= 3 and <= 15
        && r.Ratio is "9:16" or "16:9"
        && AudioProvider.Voices.Contains(r.Voice);

    public static async Task<ProfileSnapshot[]> Profiles(
        Guid project,
        Guid[] ids,
        StudioDb db,
        Storage store,
        CancellationToken ct
    )
    {
        var rows = await db
            .CreativeProfiles.AsNoTracking()
            .Where(p => p.ProjectId == project && ids.Contains(p.Id) && p.Kind == "character")
            .ToDictionaryAsync(p => p.Id, ct);
        if (rows.Count != ids.Length)
            throw new ProductionError("Chọn 1–2 hồ sơ nhân vật thuộc dự án.");
        var profiles = ids.Select(id => CreativeProfiles.Snapshot(rows[id])).ToArray();
        if (profiles.Any(p => !p.Content.Valid() || p.Content.Images().Length == 0))
            throw new ProductionError("Mỗi nhân vật cần 1–3 ảnh PNG/JPEG tham chiếu.");
        await CharacterReferences.Load(
            project,
            profiles.SelectMany(p => p.Content.Images()).Distinct().ToArray(),
            db,
            store,
            ct
        );
        return profiles;
    }

    public static Task Upgrade(StudioDb db) =>
        db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "CharacterVideoRuns" ("Id" TEXT NOT NULL PRIMARY KEY,"ProjectId" TEXT NOT NULL,"StoryId" TEXT NOT NULL,"RequestJson" TEXT NOT NULL,"ProfilesJson" TEXT NOT NULL,"VideoIdsJson" TEXT NOT NULL,"PlanJson" TEXT NULL,"Status" TEXT NOT NULL,"Message" TEXT NOT NULL,"CreatedAt" TEXT NOT NULL,"UpdatedAt" TEXT NOT NULL,FOREIGN KEY("ProjectId") REFERENCES "Projects"("Id") ON DELETE CASCADE);
            CREATE INDEX IF NOT EXISTS "IX_CharacterVideoRuns_ProjectId_CreatedAt" ON "CharacterVideoRuns"("ProjectId","CreatedAt");
            """
        );

    public static async Task Recover(StudioDb db)
    {
        foreach (
            var row in await db.CharacterVideoRuns.Where(x => x.Status == "Planning").ToListAsync()
        )
        {
            row.Status = "Unknown";
            row.Message = "Ứng dụng dừng khi phân cảnh; không tự gửi lại AI.";
            await CancelChildren(db, row, "Unknown", CancellationToken.None);
        }
        await db.SaveChangesAsync();
    }

    public static object View(CharacterVideoRun row, ProductionRun? production) =>
        new
        {
            row.Id,
            row.ProjectId,
            row.Status,
            row.Message,
            row.CreatedAt,
            row.UpdatedAt,
            request = Read<CharacterVideoRequest>(row.RequestJson),
            profiles = Read<ProfileSnapshot[]>(row.ProfilesJson),
            document = row.PlanJson is null ? null : Read<StoryDocument>(row.PlanJson),
            renderId = production is null
                ? null
                : Read<ProductionState>(production.StateJson).RenderId,
        };

    public static async Task CancelChildren(
        StudioDb db,
        CharacterVideoRun row,
        string status,
        CancellationToken ct
    )
    {
        var ids = Read<Guid[]>(row.VideoIdsJson);
        foreach (
            var video in await db
                .VideoGenerations.Where(v =>
                    ids.Contains(v.Id) && (v.Status == "Reserved" || v.Status == "Queued")
                )
                .ToListAsync(ct)
        )
        {
            video.Status = "Canceled";
            video.Message = "Quy trình nhân vật đã dừng trước khi gửi video AI.";
            video.UpdatedAt = DateTime.UtcNow;
        }
        var story = await db.StoryPlans.FirstOrDefaultAsync(s => s.Id == row.StoryId, ct);
        if (story is not null && story.Status == "Reserved")
            story.Status = "Canceled";
        var prod = await db.ProductionRuns.FirstOrDefaultAsync(p => p.Id == row.Id, ct);
        if (
            prod is not null
            && !new[] { "Succeeded", "Failed", "Unknown", "Canceled" }.Contains(prod.Status)
        )
        {
            prod.Status = status;
            prod.Message = "Quy trình nhân vật đã dừng.";
            var state = Read<ProductionState>(prod.StateJson);
            if (state.RenderId is Guid render)
                await db
                    .Jobs.Where(j =>
                        j.Id == render && (j.Status == "Queued" || j.Status == "Running")
                    )
                    .ExecuteUpdateAsync(
                        s =>
                            s.SetProperty(j => j.Status, "Cancelled")
                                .SetProperty(j => j.Message, "Quy trình nhân vật đã hủy."),
                        ct
                    );
        }
    }

    public static void MapCharacterVideos(this WebApplication app)
    {
        app.MapGet(
            "/api/projects/{id:guid}/character-videos",
            async (Guid id, StudioDb db, CancellationToken ct) =>
            {
                if (!await db.Projects.AnyAsync(p => p.Id == id, ct))
                    return Results.NotFound();
                var rows = await db
                    .CharacterVideoRuns.AsNoTracking()
                    .Where(r => r.ProjectId == id)
                    .OrderByDescending(r => r.CreatedAt)
                    .Take(50)
                    .ToListAsync(ct);
                var ids = rows.Select(r => r.Id).ToArray();
                var prods = await db
                    .ProductionRuns.AsNoTracking()
                    .Where(r => ids.Contains(r.Id))
                    .ToDictionaryAsync(r => r.Id, ct);
                return Results.Ok(rows.Select(r => View(r, prods.GetValueOrDefault(r.Id))));
            }
        );
        app.MapPost(
            "/api/projects/{id:guid}/character-videos/quote",
            async (
                Guid id,
                CharacterVideoRequest req,
                StudioDb db,
                Storage store,
                CancellationToken ct
            ) =>
            {
                if (!Valid(req))
                    return Results.BadRequest(
                        new
                        {
                            error = "Prompt tối đa 2.500 ký tự, 1–2 nhân vật, 1–5 cảnh, mỗi cảnh 3–15 giây.",
                        }
                    );
                try
                {
                    var profiles = await Profiles(id, req.CharacterIds, db, store, ct);
                    return Results.Ok(
                        new
                        {
                            budget = await AiBudget.Quote(db, id, Lines(req), ct),
                            storyCalls = 1,
                            videoCalls = req.SceneCount,
                            speechCalls = req.Speech ? req.SceneCount : 0,
                            maxSpeechCharacters = req.Speech ? req.SceneCount * 2000 : 0,
                            referenceImages = profiles
                                .SelectMany(p => p.Content.Images())
                                .Distinct()
                                .Count(),
                        }
                    );
                }
                catch (ProductionError e)
                {
                    return Results.BadRequest(new { error = e.Message });
                }
            }
        );
        app.MapPost(
            "/api/projects/{id:guid}/character-videos",
            async (
                Guid id,
                CharacterVideoRequest req,
                StudioDb db,
                Storage store,
                IConfiguration config,
                ProductionGate gate,
                StoryPlanGate storyGate,
                VideoIntake videoGate,
                CancellationToken ct
            ) =>
            {
                if (!Valid(req))
                    return Results.BadRequest(
                        new
                        {
                            error = "Prompt tối đa 2.500 ký tự, 1–2 nhân vật, 1–5 cảnh, mỗi cảnh 3–15 giây.",
                        }
                    );
                await gate.Gate.WaitAsync(ct);
                try
                {
                    await storyGate.Gate.WaitAsync(ct);
                    try
                    {
                        await videoGate.Gate.WaitAsync(ct);
                        try
                        {
                            var old = await db
                                .CharacterVideoRuns.AsNoTracking()
                                .FirstOrDefaultAsync(r => r.Id == req.RequestId, ct);
                            if (old is not null)
                                return
                                    old.ProjectId == id
                                    && old.RequestJson == JsonSerializer.Serialize(req)
                                    ? Results.Ok(
                                        new
                                        {
                                            run = View(
                                                old,
                                                await db
                                                    .ProductionRuns.AsNoTracking()
                                                    .FirstOrDefaultAsync(p => p.Id == old.Id, ct)
                                            ),
                                            reused = true,
                                        }
                                    )
                                    : Results.Conflict(
                                        new { error = "Mã yêu cầu đã dùng cho nội dung khác." }
                                    );
                            if (!await db.Projects.AnyAsync(p => p.Id == id, ct))
                                return Results.NotFound();
                            if (
                                string.IsNullOrWhiteSpace(config["OPENAI_API_KEY"])
                                || string.IsNullOrWhiteSpace(config["GEMINI_API_KEY"])
                            )
                                return Results.Json(
                                    new
                                    {
                                        error = "Cần kết nối OpenAI (kịch bản/giọng) và Gemini (video) ở máy chủ.",
                                    },
                                    statusCode: 503
                                );
                            var model = config["GEMINI_VIDEO_MODEL"] ?? "gemini-omni-1.2-flash";
                            if (model != "gemini-omni-1.2-flash")
                                throw new ProductionError(
                                    "Quy trình tham chiếu nhiều ảnh hiện dùng gemini-omni-1.2-flash."
                                );
                            var profiles = await Profiles(id, req.CharacterIds, db, store, ct);
                            if (
                                await db.CharacterVideoRuns.CountAsync(
                                    r => r.ProjectId == id && Active.Contains(r.Status),
                                    ct
                                ) >= 2
                            )
                                throw new ProductionError(
                                    "Tối đa 2 quy trình nhân vật đang hoạt động/dự án.",
                                    409
                                );
                            var since = DateTime.UtcNow.AddDays(-1);
                            if (
                                await db.StoryPlans.CountAsync(
                                    s => s.CreatedAt >= since && s.Origin == "ai",
                                    ct
                                ) >= StoryPlans.Limit(config)
                                || await db.VideoGenerations.CountAsync(
                                    v => v.CreatedAt >= since,
                                    ct
                                ) + req.SceneCount
                                    > VideoFeatures.DailyLimit(config)
                                || (
                                    req.Speech
                                    && await db
                                        .ProductionRuns.Where(p => p.CreatedAt >= since)
                                        .SumAsync(p => p.SpeechReservations, ct) + req.SceneCount
                                        > ProductionWorkflow.SpeechLimit(config)
                                )
                            )
                                return Results.Json(
                                    new
                                    {
                                        error = "Không đủ hạn mức cho toàn bộ quy trình; chưa giữ lượt hay gửi AI.",
                                    },
                                    statusCode: 429
                                );
                            var story = new StoryPlan
                            {
                                Id = Guid.NewGuid(),
                                ProjectId = id,
                                DocumentVersion = 0,
                                Status = "Reserved",
                                RequestJson = PlanRequest(req, profiles),
                                SourceText = req.Prompt,
                                Model = config["OPENAI_MODEL"] ?? "gpt-4o-mini",
                            };
                            var refs = profiles
                                .SelectMany(p => p.Content.Images())
                                .Distinct()
                                .ToArray();
                            var videos = Enumerable
                                .Range(0, req.SceneCount)
                                .Select(_ => new VideoGeneration
                                {
                                    Id = Guid.NewGuid(),
                                    ProjectId = id,
                                    SceneId = Guid.NewGuid(),
                                    DocumentVersion = 0,
                                    Model = model,
                                    Size = req.Ratio,
                                    Quality = "720p",
                                    Seconds = req.Seconds,
                                    Status = "Reserved",
                                    ReferenceIdsJson = CharacterReferences.Key(refs),
                                    Message = "Đã giữ lượt; chờ phân cảnh/duyệt.",
                                })
                                .ToArray();
                            var run = new CharacterVideoRun
                            {
                                Id = req.RequestId,
                                ProjectId = id,
                                StoryId = story.Id,
                                RequestJson = JsonSerializer.Serialize(req),
                                ProfilesJson = JsonSerializer.Serialize(profiles),
                                VideoIdsJson = JsonSerializer.Serialize(
                                    videos.Select(v => v.Id).ToArray()
                                ),
                            };
                            var prod = new ProductionRun
                            {
                                Id = run.Id,
                                ProjectId = id,
                                DocumentVersion = 0,
                                Status = "CharacterPlanning",
                                Message = "Chờ phân cảnh nhân vật",
                                SpeechReservations = req.Speech ? req.SceneCount : 0,
                                RequestJson = JsonSerializer.Serialize(
                                    new ProductionRequest(
                                        run.Id,
                                        1,
                                        Media: "videos",
                                        Speech: req.Speech,
                                        Voice: req.Voice,
                                        PreserveSceneDuration: true
                                    )
                                ),
                                SnapshotJson = "{}",
                                StateJson = JsonSerializer.Serialize(
                                    new ProductionState(
                                        videos
                                            .Select(v => new ProductionStep(
                                                v.SceneId,
                                                "videos",
                                                v.Id,
                                                true
                                            ))
                                            .ToArray()
                                    )
                                ),
                            };
                            db.StoryPlans.Add(story);
                            db.VideoGenerations.AddRange(videos);
                            db.ProductionRuns.Add(prod);
                            db.CharacterVideoRuns.Add(run);
                            await AiBudget.Reserve(db, id, run.Id, Lines(req), ct);
                            return Results.Accepted(
                                $"/api/projects/{id}/character-videos",
                                new { run = View(run, prod), reused = false }
                            );
                        }
                        catch (ProductionError e)
                        {
                            return Results.Json(new { error = e.Message }, statusCode: e.Status);
                        }
                        finally
                        {
                            videoGate.Gate.Release();
                        }
                    }
                    finally
                    {
                        storyGate.Gate.Release();
                    }
                }
                finally
                {
                    gate.Gate.Release();
                }
            }
        );
        app.MapPost(
            "/api/projects/{id:guid}/character-videos/{runId:guid}/{action}",
            async (
                Guid id,
                Guid runId,
                string action,
                StudioDb db,
                ProductionGate gate,
                JobControl control,
                CancellationToken ct
            ) =>
            {
                if (action is not ("approve" or "cancel"))
                    return Results.NotFound();
                await gate.Gate.WaitAsync(ct);
                try
                {
                    var row = await db.CharacterVideoRuns.FirstOrDefaultAsync(
                        r => r.Id == runId && r.ProjectId == id,
                        ct
                    );
                    if (row is null)
                        return Results.NotFound();
                    var prod = await db.ProductionRuns.FirstAsync(p => p.Id == runId, ct);
                    if (
                        row.Status == "Producing"
                        && new[] { "Succeeded", "Failed", "Unknown", "Canceled" }.Contains(
                            prod.Status
                        )
                    )
                    {
                        row.Status = prod.Status;
                        row.Message = prod.Message;
                        row.UpdatedAt = DateTime.UtcNow;
                        await db.SaveChangesAsync(ct);
                        return Results.Conflict(
                            new
                            {
                                error = "Quy trình đã kết thúc; tải lại trạng thái để xem kết quả.",
                            }
                        );
                    }
                    if (action == "approve")
                    {
                        if (row.Status != "Review")
                            return Results.Conflict(
                                new { error = "Quy trình không ở bước chờ duyệt." }
                            );
                        foreach (
                            var video in await db
                                .VideoGenerations.Where(v =>
                                    CharacterReferences.Parse(row.VideoIdsJson).Contains(v.Id)
                                    && v.Status == "Reserved"
                                )
                                .ToListAsync(ct)
                        )
                            video.Status = "Queued";
                        prod.Status = "WaitingAssets";
                        row.Status = "Producing";
                        row.Message = "Đã duyệt; đang tạo video tham chiếu.";
                    }
                    else
                    {
                        if (!Active.Contains(row.Status))
                            return Results.Conflict(new { error = "Quy trình đã kết thúc." });
                        row.Status = "Canceled";
                        row.Message =
                            "Đã hủy; lượt AI đã gửi có thể vẫn hoàn tất và được giữ trong thư viện.";
                        await CancelChildren(db, row, "Canceled", ct);
                        var render = Read<ProductionState>(prod.StateJson).RenderId;
                        if (render is Guid rid)
                            control.Cancel(rid);
                    }
                    row.UpdatedAt = DateTime.UtcNow;
                    await db.SaveChangesAsync(ct);
                    return Results.Ok(View(row, prod));
                }
                finally
                {
                    gate.Gate.Release();
                }
            }
        );
    }
}
