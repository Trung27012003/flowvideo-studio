using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Studio;
using Xunit;

public class CharacterVideoTests
{
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    static async Task<Guid> Project(HttpClient c) =>
        (
            await (
                await c.PostAsJsonAsync("/api/projects", new { name = "Characters" })
            ).Content.ReadFromJsonAsync<Project>()
        )!.Id;

    static async Task<Asset> Upload(HttpClient c, Guid p, byte[] bytes, string name = "photo.png")
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", name);
        var r = await c.PostAsync($"/api/projects/{p}/assets", form);
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<Asset>())!;
    }

    static async Task<byte[]> Png(AudioApp app)
    {
        var path = Path.Combine(app.Data, "character.png");
        await MediaProcess.Run(
            "ffmpeg",
            ["-y", "-v", "error", "-i", app.Video, "-frames:v", "1", "-threads", "1", path],
            app.Data,
            CancellationToken.None
        );
        return await File.ReadAllBytesAsync(path);
    }

    static async Task<ProfileSnapshot> Profile(HttpClient c, Guid p, string name, Guid[] images)
    {
        var response = await c.PostAsJsonAsync(
            $"/api/projects/{p}/profiles",
            new ProfileWrite(
                "character",
                new(name, "A distinct adult character", ReferenceIds: images)
            )
        );
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProfileSnapshot>())!;
    }

    static async Task<(Guid P, ProfileSnapshot[] Profiles, byte[] Photo)> Setup(
        AudioApp app,
        HttpClient c,
        int photos = 3
    )
    {
        var p = await Project(c);
        var png = await Png(app);
        var alternativePath = Path.Combine(app.Data, "other-character.png");
        await MediaProcess.Run(
            "ffmpeg",
            [
                "-y",
                "-v",
                "error",
                "-f",
                "lavfi",
                "-i",
                "color=c=orange:s=320x240",
                "-frames:v",
                "1",
                "-threads",
                "1",
                alternativePath,
            ],
            app.Data,
            CancellationToken.None
        );
        var alternative = await File.ReadAllBytesAsync(alternativePath);
        var profiles = new List<ProfileSnapshot>();
        foreach (var name in new[] { "An", "Bình" })
        {
            var ids = new List<Guid>();
            for (var i = 0; i < photos; i++)
                ids.Add((await Upload(c, p, name == "An" ? png : alternative)).Id);
            profiles.Add(await Profile(c, p, name, ids.ToArray()));
        }
        return (p, profiles.ToArray(), png);
    }

    static async Task<JsonElement> Wait(HttpClient c, Guid p, Guid id, string? until = null)
    {
        for (var i = 0; i < 400; i++)
        {
            var rows = (
                await c.GetFromJsonAsync<JsonElement[]>($"/api/projects/{p}/character-videos")
            )!;
            var row = rows.Single(r => r.GetProperty("id").GetGuid() == id);
            var status = row.GetProperty("status").GetString();
            if (status == until || status is "Succeeded" or "Failed" or "Unknown" or "Canceled")
                return row;
            await Task.Delay(100);
        }
        throw new Exception("Character workflow timeout");
    }

    static async Task Start(HttpClient c, Guid p, CharacterVideoRequest req)
    {
        var r = await c.PostAsJsonAsync($"/api/projects/{p}/character-videos", req);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task OnePromptSendsSixRealReferencesForEverySceneAndRendersWithoutOverwritingDraft()
    {
        using var app = new AudioApp { VideoKey = true };
        var story = new CharacterStory();
        var video = new CharacterVideoApi(app.Video);
        app.StoryHandler = story;
        app.VideoHandler = video;
        using var c = app.CreateClient();
        var (p, profiles, png) = await Setup(app, c);
        var original = new StoryDocument(Idea: "Do not overwrite", Scenes: []);
        (
            await c.PutAsJsonAsync($"/api/projects/{p}/document", new SaveDocument(0, original))
        ).EnsureSuccessStatusCode();
        var req = new CharacterVideoRequest(
            Guid.NewGuid(),
            "An and Bình visit Đà Lạt",
            profiles.Select(x => x.Id).ToArray(),
            2,
            3,
            Speech: true
        );
        await Start(c, p, req);
        var result = await Wait(c, p, req.RequestId);
        Assert.True(result.GetProperty("status").GetString() == "Succeeded", result.ToString());
        Assert.Equal(1, story.Calls);
        Assert.Equal(2, video.Bodies.Count);
        Assert.Equal(2, app.Calls);
        var expectedImages = new List<byte[]>();
        foreach (var photoId in profiles.SelectMany(p => p.Content.Images()))
            expectedImages.Add(await c.GetByteArrayAsync($"/api/assets/{photoId}/file"));
        foreach (var body in video.Bodies)
        {
            var input = body.GetProperty("input");
            Assert.Equal(7, input.GetArrayLength());
            var imageIndex = 0;
            foreach (var image in input.EnumerateArray().Take(6))
            {
                Assert.Equal("image/png", image.GetProperty("mime_type").GetString());
                Assert.Equal(
                    expectedImages[imageIndex++],
                    Convert.FromBase64String(image.GetProperty("data").GetString()!)
                );
            }
            var prompt = input[6].GetProperty("text").GetString()!;
            Assert.Contains("An = images 1,2,3", prompt);
            Assert.Contains("Bình = images 4,5,6", prompt);
        }
        var render = result.GetProperty("renderId").GetGuid();
        var info = await c.GetFromJsonAsync<JsonElement>($"/api/jobs/{render}/media-info");
        Assert.InRange(info.GetProperty("duration").GetDouble(), 5.9, 6.3);
        Assert.Equal("aac", info.GetProperty("audioCodec").GetString());
        var srt = Subtitles.Parse(await c.GetStringAsync($"/api/jobs/{render}/subtitles"));
        Assert.Equal(2, srt.Count);
        Assert.Equal(3, srt[1].Start, 1);
        var doc = await c.GetFromJsonAsync<JsonElement>($"/api/projects/{p}/document");
        Assert.Equal(
            "Do not overwrite",
            doc.GetProperty("document").GetProperty("idea").GetString()
        );
        Assert.Equal(1, doc.GetProperty("version").GetInt32());
        var qa = await c.GetFromJsonAsync<JsonElement>($"/api/jobs/{render}/qa");
        Assert.Equal("Passed", qa.GetProperty("result").GetString());
    }

    [Fact]
    public async Task ReviewDoesNotSendVideosUntilApprovalAndSnapshotsSurviveProfileChanges()
    {
        using var app = new AudioApp { VideoKey = true };
        app.StoryHandler = new CharacterStory();
        var video = new CharacterVideoApi(app.Video);
        app.VideoHandler = video;
        using var c = app.CreateClient();
        var (p, profiles, _) = await Setup(app, c, 1);
        var req = new CharacterVideoRequest(
            Guid.NewGuid(),
            "Two people travel",
            profiles.Select(p => p.Id).ToArray(),
            2,
            3,
            Speech: false,
            ReviewPlan: true
        );
        await Start(c, p, req);
        var waiting = await Wait(c, p, req.RequestId, "Review");
        Assert.Equal("Review", waiting.GetProperty("status").GetString());
        Assert.Empty(video.Bodies);
        var changed = profiles[0].Content with
        {
            Name = "Changed after intake",
            ReferenceIds = profiles[1].Content.Images(),
        };
        (
            await c.PutAsJsonAsync(
                $"/api/projects/{p}/profiles/{profiles[0].Id}",
                new ProfileWrite("character", changed, 1)
            )
        ).EnsureSuccessStatusCode();
        (
            await c.PostAsJsonAsync(
                $"/api/projects/{p}/character-videos/{req.RequestId}/approve",
                new { }
            )
        ).EnsureSuccessStatusCode();
        var finished = await Wait(c, p, req.RequestId);
        Assert.Equal("Succeeded", finished.GetProperty("status").GetString());
        Assert.Equal(
            "An",
            finished
                .GetProperty("profiles")[0]
                .GetProperty("content")
                .GetProperty("name")
                .GetString()
        );
        Assert.All(video.Bodies, b =>
            Assert.Contains(
                "An = images 1",
                b.GetProperty("input")[2].GetProperty("text").GetString()
            )
        );
        Assert.Equal(0, app.Calls);
    }

    [Fact]
    public async Task ConcurrentDuplicateIntakeReservesBudgetAndQuotasOnlyOnce()
    {
        using var app = new AudioApp
        {
            VideoKey = true,
            DisabledWorkers = [typeof(CharacterVideoWorker)],
        };
        using var c = app.CreateClient();
        var (p, profiles, _) = await Setup(app, c, 1);
        var req = new CharacterVideoRequest(
            Guid.NewGuid(),
            "A trip",
            profiles.Select(p => p.Id).ToArray(),
            2,
            3,
            Speech: false
        );
        var results = await Task.WhenAll(
            Enumerable
                .Range(0, 2)
                .Select(_ => c.PostAsJsonAsync($"/api/projects/{p}/character-videos", req))
        );
        Assert.All(results, r => Assert.True(r.IsSuccessStatusCode));
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudioDb>();
        Assert.Equal(1, await db.CharacterVideoRuns.CountAsync());
        Assert.Equal(1, await db.StoryPlans.CountAsync());
        Assert.Equal(2, await db.VideoGenerations.CountAsync());
        Assert.Equal(1, await db.ProductionRuns.CountAsync());
        Assert.Equal(2, await db.BudgetEntries.CountAsync());
        Assert.All(await db.VideoGenerations.ToListAsync(), v =>
            Assert.Equal("Reserved", v.Status)
        );
    }

    [Fact]
    public async Task BudgetRejectionLeavesNoPartialChildrenOrProviderRequests()
    {
        using var app = new AudioApp { VideoKey = true };
        var fake = new CharacterStory();
        app.StoryHandler = fake;
        using var c = app.CreateClient();
        var (p, profiles, _) = await Setup(app, c, 1);
        (
            await c.PutAsJsonAsync(
                $"/api/projects/{p}/budget",
                new BudgetWrite(
                    0,
                    new(
                        true,
                        .01m,
                        VideoUsdPerSecond: 1,
                        StoryUsdPerCall: 1,
                        SpeechUsdPer1000Chars: 1
                    )
                )
            )
        ).EnsureSuccessStatusCode();
        var req = new CharacterVideoRequest(Guid.NewGuid(), "A trip", [profiles[0].Id], 2, 3);
        var quote = await (
            await c.PostAsJsonAsync($"/api/projects/{p}/character-videos/quote", req)
        ).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(quote.GetProperty("budget").GetProperty("allowed").GetBoolean());
        Assert.Equal(11, quote.GetProperty("budget").GetProperty("estimatedUsd").GetDecimal());
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await c.PostAsJsonAsync($"/api/projects/{p}/character-videos", req)).StatusCode
        );
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudioDb>();
        Assert.Equal(0, await db.CharacterVideoRuns.CountAsync());
        Assert.Equal(0, await db.StoryPlans.CountAsync());
        Assert.Equal(0, await db.VideoGenerations.CountAsync());
        Assert.Equal(0, await db.ProductionRuns.CountAsync());
        Assert.Equal(0, await db.BudgetEntries.CountAsync());
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task CancelDuringPlanningNeverQueuesVideosEvenIfProviderCompletes()
    {
        using var app = new AudioApp { VideoKey = true };
        var fake = new CharacterStory { Block = true };
        app.StoryHandler = fake;
        using var c = app.CreateClient();
        var (p, profiles, _) = await Setup(app, c, 1);
        var req = new CharacterVideoRequest(Guid.NewGuid(), "A trip", [profiles[0].Id], 2, 3);
        await Start(c, p, req);
        await fake.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        (
            await c.PostAsJsonAsync(
                $"/api/projects/{p}/character-videos/{req.RequestId}/cancel",
                new { }
            )
        ).EnsureSuccessStatusCode();
        fake.Release.TrySetResult();
        await Task.Delay(300);
        Assert.Equal(
            "Canceled",
            (await Wait(c, p, req.RequestId)).GetProperty("status").GetString()
        );
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudioDb>();
        Assert.All(await db.VideoGenerations.ToListAsync(), v =>
            Assert.Equal("Canceled", v.Status)
        );
        Assert.True(await db.BudgetEntries.AnyAsync());
    }

    [Theory]
    [InlineData("network", "Unknown")]
    [InlineData("denied", "Failed")]
    [InlineData("malformed", "Failed")]
    public async Task PlanningFailuresDoNotReplayOrSendVideos(string mode, string expected)
    {
        using var app = new AudioApp { VideoKey = true };
        var fake = new CharacterStory { Mode = mode };
        app.StoryHandler = fake;
        using var c = app.CreateClient();
        var (p, profiles, _) = await Setup(app, c, 1);
        var req = new CharacterVideoRequest(Guid.NewGuid(), "A trip", [profiles[0].Id], 2, 3);
        await Start(c, p, req);
        var result = await Wait(c, p, req.RequestId);
        Assert.Equal(expected, result.GetProperty("status").GetString());
        await Start(c, p, req);
        Assert.Equal(1, fake.Calls);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudioDb>();
        Assert.All(await db.VideoGenerations.ToListAsync(), v =>
            Assert.Equal("Canceled", v.Status)
        );
    }

    [Fact]
    public async Task InvalidOrForeignPhotosAndMissingKeysNeverCreateReservations()
    {
        using var app = new AudioApp(false) { VideoKey = true };
        using var c = app.CreateClient();
        var (p, profiles, png) = await Setup(app, c, 1);
        var req = new CharacterVideoRequest(Guid.NewGuid(), "A trip", [profiles[0].Id]);
        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            (await c.PostAsJsonAsync($"/api/projects/{p}/character-videos", req)).StatusCode
        );
        var other = await Project(c);
        var foreign = await Upload(c, other, png);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await c.PostAsJsonAsync(
                    $"/api/projects/{p}/profiles",
                    new ProfileWrite("character", new("Foreign", "", ReferenceIds: [foreign.Id]))
                )
            ).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await c.PostAsJsonAsync(
                    $"/api/projects/{p}/character-videos/quote",
                    req with
                    {
                        CharacterIds = [Guid.NewGuid()],
                    }
                )
            ).StatusCode
        );
        using var scope = app.Services.CreateScope();
        Assert.False(
            await scope.ServiceProvider.GetRequiredService<StudioDb>().BudgetEntries.AnyAsync()
        );
    }

    [Fact]
    public async Task ProfilePhotoLimitAndPortableBackupRemapEveryPhoto()
    {
        using var app = new AudioApp(false);
        using var c = app.CreateClient();
        var (p, profiles, png) = await Setup(app, c);
        var extra = await Upload(c, p, png);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await c.PostAsJsonAsync(
                    $"/api/projects/{p}/profiles",
                    new ProfileWrite(
                        "character",
                        profiles[0].Content with
                        {
                            ReferenceId = extra.Id,
                        }
                    )
                )
            ).StatusCode
        );
        var package = (
            await c.GetFromJsonAsync<ProfilePackage>($"/api/projects/{p}/profiles/export")
        )!;
        Assert.All(package.Profiles, p => Assert.Empty(p.Content.Images()));
        var bytes = await c.GetByteArrayAsync($"/api/projects/{p}/backup");
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", "characters.zip");
        var restored = await c.PostAsync("/api/backups/restore", form);
        restored.EnsureSuccessStatusCode();
        var newId = (await restored.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("project")
            .GetProperty("id")
            .GetGuid();
        var copied = (
            await c.GetFromJsonAsync<ProfileSnapshot[]>($"/api/projects/{newId}/profiles")
        )!;
        Assert.All(copied, p => Assert.Equal(3, p.Content.Images().Length));
        Assert.DoesNotContain(copied.SelectMany(p => p.Content.Images()), id =>
            profiles.SelectMany(p => p.Content.Images()).Contains(id)
        );
    }

    [Fact]
    public async Task InterruptedPlanningBecomesUnknownAndReservedVideosAreCanceled()
    {
        using var app = new AudioApp
        {
            VideoKey = true,
            DisabledWorkers = [typeof(CharacterVideoWorker)],
        };
        using var c = app.CreateClient();
        var (p, profiles, _) = await Setup(app, c, 1);
        var req = new CharacterVideoRequest(Guid.NewGuid(), "A trip", [profiles[0].Id]);
        await Start(c, p, req);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudioDb>();
            var run = await db.CharacterVideoRuns.SingleAsync();
            run.Status = "Planning";
            await db.SaveChangesAsync();
            await CharacterVideos.Recover(db);
            Assert.Equal("Unknown", (await db.CharacterVideoRuns.SingleAsync()).Status);
            Assert.All(await db.VideoGenerations.ToListAsync(), v =>
                Assert.Equal("Canceled", v.Status)
            );
        }
        Assert.Equal(
            "Unknown",
            (await Wait(c, p, req.RequestId)).GetProperty("status").GetString()
        );
    }

    public class CharacterStory : HttpMessageHandler
    {
        public string Mode = "";
        public bool Block;
        public int Calls;
        public TaskCompletionSource Started =
                new(TaskCreationOptions.RunContinuationsAsynchronously),
            Release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage req,
            CancellationToken ct
        )
        {
            Interlocked.Increment(ref Calls);
            Started.TrySetResult();
            if (Block)
                await Release.Task.WaitAsync(ct);
            if (Mode == "network")
                throw new HttpRequestException();
            if (Mode == "denied")
                return new(HttpStatusCode.Forbidden);
            if (Mode == "malformed")
                return new(HttpStatusCode.OK) { Content = new StringContent("bad") };
            var body = await req.Content!.ReadFromJsonAsync<JsonElement>(ct);
            var options = JsonDocument
                .Parse(body.GetProperty("messages")[1].GetProperty("content").GetString()!)
                .RootElement;
            var count = options.GetProperty("SceneCount").GetInt32();
            var duration = options.GetProperty("targetSeconds").GetDouble() / count;
            var proposal = StoryPlanTests.Proposal() with
            {
                Scenes = Enumerable
                    .Range(0, count)
                    .Select(i =>
                        StoryPlanTests.Proposal().Scenes[i % 2] with
                        {
                            Duration = duration,
                            Direction = StoryPlanTests.Proposal().Scenes[i % 2].Direction with
                            {
                                Characters =
                                    Mode == "wrong-cast" ? "CHARACTER_99"
                                    : Mode == "split-cast" ? "CHARACTER_" + (i + 1)
                                    : options.GetProperty("characterCast").GetArrayLength() == 2
                                        ? "CHARACTER_1;CHARACTER_2"
                                    : "CHARACTER_1",
                            },
                        }
                    )
                    .ToArray(),
            };
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(
                    new
                    {
                        choices = new[]
                        {
                            new
                            {
                                finish_reason = "stop",
                                message = new { content = JsonSerializer.Serialize(proposal, Web) },
                            },
                        },
                        usage = new { prompt_tokens = 40, completion_tokens = 60 },
                    }
                ),
            };
        }
    }

    public class CharacterVideoApi(string file) : HttpMessageHandler
    {
        public List<JsonElement> Bodies = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage req,
            CancellationToken ct
        )
        {
            var body = await req.Content!.ReadFromJsonAsync<JsonElement>(ct);
            lock (Bodies)
                Bodies.Add(body.Clone());
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(
                    new
                    {
                        id = "character-video",
                        status = "completed",
                        steps = new[]
                        {
                            new
                            {
                                type = "model_output",
                                content = new[]
                                {
                                    new
                                    {
                                        type = "video",
                                        mime_type = "video/mp4",
                                        data = Convert.ToBase64String(
                                            await File.ReadAllBytesAsync(file, ct)
                                        ),
                                    },
                                },
                            },
                        },
                    }
                ),
            };
        }
    }

    [Fact]
    public async Task CharacterPhotosUseImageEditsMultipartAndReferenceOrderChangesCacheKey()
    {
        using var app = new AudioApp();
        var fake = new FakeImage(app.Data);
        var png = await File.ReadAllBytesAsync(Path.Combine(app.Data, "image-fixture.png"));
        var edits = new ImageEditsApi(png);
        app.ImageHandler = edits;
        using var c = app.CreateClient();
        var (p, profiles, source) = await Setup(app, c, 1);
        var profile = profiles[0];
        var second = await Upload(c, p, source);
        var snapshot = profile with
        {
            Content = profile.Content with
            {
                ReferenceIds = [profile.Content.Images()[0], second.Id],
            },
        };
        var scene = new StoryScene(
            Guid.NewGuid(),
            "One",
            "Hi",
            "A person in a room",
            null,
            1,
            Continuity: new([snapshot])
        );
        var doc = new StoryDocument(Scenes: [scene]);
        (
            await c.PutAsJsonAsync($"/api/projects/{p}/document", new SaveDocument(0, doc))
        ).EnsureSuccessStatusCode();
        var req = new ImageRequest(Guid.NewGuid(), scene.Id, 1);
        (
            await c.PostAsJsonAsync($"/api/projects/{p}/image-generations", req)
        ).EnsureSuccessStatusCode();
        for (var i = 0; i < 150; i++)
        {
            var result = await c.GetFromJsonAsync<JsonElement>(
                $"/api/projects/{p}/image-generations"
            );
            var row = result.GetProperty("items")[0].GetProperty("generation");
            if (row.GetProperty("status").GetString() == "Succeeded")
                break;
            Assert.NotEqual("Failed", row.GetProperty("status").GetString());
            await Task.Delay(100);
        }
        Assert.Equal(2, edits.Images.Count);
        Assert.All(edits.Images, image => Assert.Equal(source, image));
        Assert.Contains("An = images 1,2", edits.Prompt);
        Assert.Equal("gpt-image-1.5", edits.Model);
        var key1 = GenerationKeys.Image(
            scene.Id,
            "same",
            "model",
            "size",
            "low",
            [profile.Content.Images()[0], second.Id]
        );
        var key2 = GenerationKeys.Image(
            scene.Id,
            "same",
            "model",
            "size",
            "low",
            [second.Id, profile.Content.Images()[0]]
        );
        Assert.NotEqual(key1, key2);
        Assert.Equal(
            GenerationKeys.Video(scene.Id, "same", "model", "size", "low", 5, second.Id),
            GenerationKeys.Video(
                scene.Id,
                "same",
                "model",
                "size",
                "low",
                5,
                second.Id,
                [second.Id]
            )
        );
        var cacheReq = req with { RequestId = Guid.NewGuid() };
        var reused = await (
            await c.PostAsJsonAsync($"/api/projects/{p}/image-generations", cacheReq)
        ).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(reused.GetProperty("reused").GetBoolean());
        Assert.Equal(1, edits.Calls);
    }

    public class ImageEditsApi(byte[] output) : HttpMessageHandler
    {
        public int Calls;
        public List<byte[]> Images = [];
        public string Prompt = "",
            Model = "";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage req,
            CancellationToken ct
        )
        {
            Calls++;
            Assert.Equal("/v1/images/edits", req.RequestUri!.AbsolutePath);
            Assert.Equal("test-key-not-real", req.Headers.Authorization?.Parameter);
            var form = Assert.IsType<MultipartFormDataContent>(req.Content);
            foreach (var part in form)
            {
                var name = part.Headers.ContentDisposition!.Name!.Trim('"');
                if (name == "image[]")
                {
                    Assert.Equal("image/png", part.Headers.ContentType!.MediaType);
                    Images.Add(await part.ReadAsByteArrayAsync(ct));
                }
                if (name == "prompt")
                    Prompt = await part.ReadAsStringAsync(ct);
                if (name == "model")
                    Model = await part.ReadAsStringAsync(ct);
            }
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(
                    new { data = new[] { new { b64_json = Convert.ToBase64String(output) } } }
                ),
            };
        }
    }

    [Fact]
    public async Task PerSceneCastSelectsOnlyThatCharactersImages()
    {
        using var app = new AudioApp { VideoKey = true };
        app.StoryHandler = new CharacterStory { Mode = "split-cast" };
        var video = new CharacterVideoApi(app.Video);
        app.VideoHandler = video;
        using var c = app.CreateClient();
        var (p, profiles, _) = await Setup(app, c);
        var req = new CharacterVideoRequest(
            Guid.NewGuid(),
            "An appears first, Bình appears next",
            profiles.Select(p => p.Id).ToArray(),
            2,
            3,
            Speech: false
        );
        await Start(c, p, req);
        var result = await Wait(c, p, req.RequestId);
        Assert.Equal("Succeeded", result.GetProperty("status").GetString());
        Assert.Equal(2, video.Bodies.Count);
        Assert.All(video.Bodies, b => Assert.Equal(4, b.GetProperty("input").GetArrayLength()));
        Assert.Contains(
            "An = images 1,2,3",
            video.Bodies[0].GetProperty("input")[3].GetProperty("text").GetString()
        );
        Assert.DoesNotContain(
            "Bình = images",
            video.Bodies[0].GetProperty("input")[3].GetProperty("text").GetString()
        );
        Assert.Contains(
            "Bình = images 1,2,3",
            video.Bodies[1].GetProperty("input")[3].GetProperty("text").GetString()
        );
        Assert.NotEqual(
            video.Bodies[0].GetProperty("input")[0].GetProperty("data").GetString(),
            video.Bodies[1].GetProperty("input")[0].GetProperty("data").GetString()
        );
    }

    [Fact]
    public async Task InventedCastKeyStopsBeforeAnyVideoRequest()
    {
        using var app = new AudioApp { VideoKey = true };
        app.StoryHandler = new CharacterStory { Mode = "wrong-cast" };
        var video = new CharacterVideoApi(app.Video);
        app.VideoHandler = video;
        using var c = app.CreateClient();
        var (p, profiles, _) = await Setup(app, c, 1);
        var req = new CharacterVideoRequest(
            Guid.NewGuid(),
            "A trip",
            [profiles[0].Id],
            2,
            3,
            Speech: false
        );
        await Start(c, p, req);
        var result = await Wait(c, p, req.RequestId);
        Assert.Equal("Failed", result.GetProperty("status").GetString());
        Assert.Empty(video.Bodies);
    }

    [Fact]
    public async Task BackupV2PreservesPhotosAndStillAcceptsLegacyV1()
    {
        using var app = new AudioApp(false);
        using var c = app.CreateClient();
        var (p, profiles, _) = await Setup(app, c);
        var bytes = await c.GetByteArrayAsync($"/api/projects/{p}/backup");
        using var input = new MemoryStream(bytes);
        using var archive = new System.IO.Compression.ZipArchive(
            input,
            System.IO.Compression.ZipArchiveMode.Read
        );
        using var result = new MemoryStream();
        using (
            var output = new System.IO.Compression.ZipArchive(
                result,
                System.IO.Compression.ZipArchiveMode.Create,
                true
            )
        )
        {
            foreach (var entry in archive.Entries)
            {
                using var source = entry.Open();
                using var target = output.CreateEntry(entry.FullName).Open();
                if (entry.FullName == "manifest.json")
                {
                    var manifest = JsonSerializer.Deserialize<ProjectArchive>(source, Web)!;
                    Assert.Equal(2, manifest.SchemaVersion);
                    manifest = manifest with
                    {
                        SchemaVersion = 1,
                        Profiles = manifest
                            .Profiles.Select(p =>
                                p with
                                {
                                    Content = p.Content with
                                    {
                                        ReferenceId = p.Content.Images()[0],
                                        ReferenceIds = null,
                                    },
                                }
                            )
                            .ToArray(),
                    };
                    JsonSerializer.Serialize(target, manifest, Web);
                }
                else
                    source.CopyTo(target);
            }
        }
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(result.ToArray()), "file", "legacy.zip");
        var restored = await c.PostAsync("/api/backups/restore", form);
        restored.EnsureSuccessStatusCode();
        var newId = (await restored.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("project")
            .GetProperty("id")
            .GetGuid();
        var rows = (
            await c.GetFromJsonAsync<ProfileSnapshot[]>($"/api/projects/{newId}/profiles")
        )!;
        Assert.All(rows, p => Assert.Single(p.Content.Images()));
    }

    [Fact]
    public async Task LateCancelCannotReplaceCompletedProductionWithCanceledStatus()
    {
        using var app = new AudioApp
        {
            VideoKey = true,
            DisabledWorkers = [typeof(CharacterVideoWorker)],
        };
        using var c = app.CreateClient();
        var (p, profiles, _) = await Setup(app, c, 1);
        var req = new CharacterVideoRequest(Guid.NewGuid(), "A trip", [profiles[0].Id]);
        await Start(c, p, req);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudioDb>();
            var row = await db.CharacterVideoRuns.SingleAsync();
            row.Status = "Producing";
            var prod = await db.ProductionRuns.SingleAsync();
            prod.Status = "Succeeded";
            await db.SaveChangesAsync();
        }
        Assert.Equal(
            HttpStatusCode.Conflict,
            (
                await c.PostAsJsonAsync(
                    $"/api/projects/{p}/character-videos/{req.RequestId}/cancel",
                    new { }
                )
            ).StatusCode
        );
        Assert.Equal(
            "Succeeded",
            (await Wait(c, p, req.RequestId)).GetProperty("status").GetString()
        );
    }
}
