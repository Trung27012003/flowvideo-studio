const assert = require("node:assert/strict");
const fs = require("node:fs/promises");
const path = require("node:path");
const { execFileSync } = require("node:child_process");
module.exports = async function characterBrowser(
  page,
  root,
  temp,
  waitForJobs,
) {
  const base = "http://127.0.0.1:5099/api";
  const created = await page.request.post(base + "/projects", {
    data: { name: "Character video workflow" },
  });
  assert.equal(created.status(), 201);
  const project = (await created.json()).id;
  await page.reload();
  await page.getByLabel("Chọn dự án", { exact: true }).selectOption(project);
  await page
    .getByRole("button", { name: "Viết kịch bản", exact: true })
    .click();
  const studio = page.locator("app-character-video");
  await studio
    .getByRole("heading", {
      name: "Một prompt → video với nhân vật của bạn",
      exact: true,
    })
    .waitFor();
  await studio
    .getByRole("button", { name: "Thêm / sửa ảnh nhân vật", exact: true })
    .click();
  const workspace = page.locator("app-creative-workspace");
  const files = [];
  for (let i = 0; i < 3; i++) {
    const file = path.join(temp, "character-angle-" + i + ".png");
    execFileSync("ffmpeg", [
      "-y",
      "-hide_banner",
      "-loglevel",
      "error",
      "-f",
      "lavfi",
      "-i",
      "color=c=teal:s=320x240",
      "-frames:v",
      "1",
      "-threads",
      "1",
      file,
    ]);
    files.push(file);
  }
  for (const name of ["An", "Bình"]) {
    await workspace.getByLabel("Tên hồ sơ", { exact: true }).fill(name);
    await workspace
      .getByLabel("Mô tả hồ sơ", { exact: true })
      .fill(name === "An" ? "Áo khoác vàng, tóc ngắn" : "Áo xanh, tóc đen");
    await workspace
      .getByLabel("Thêm ảnh nhân vật", { exact: true })
      .setInputFiles(files);
    await workspace
      .getByRole("status")
      .filter({ hasText: "Đã tải ảnh" })
      .waitFor();
    await page.waitForFunction(
      () =>
        document.querySelectorAll(
          "app-creative-workspace .photo-choice input:checked",
        ).length === 3,
    );
    await workspace
      .getByRole("button", { name: "Tạo hồ sơ", exact: true })
      .click();
    await workspace.getByText(name, { exact: true }).first().waitFor();
    await page.waitForFunction(
      () =>
        document.querySelector(
          'app-creative-workspace [aria-label="Tên hồ sơ"]',
        ).value === "",
    );
  }
  const profiles = await (
    await page.request.get(base + "/projects/" + project + "/profiles")
  ).json();
  assert.equal(profiles.length, 2);
  assert(profiles.every((p) => p.content.referenceIds.length === 3));
  await studio
    .getByRole("button", { name: "Tải lại danh sách nhân vật", exact: true })
    .click();
  await studio.getByLabel("Chọn nhân vật An", { exact: true }).check();
  await studio.getByLabel("Chọn nhân vật Bình", { exact: true }).check();
  await studio
    .getByLabel("Mô tả video nhân vật", { exact: true })
    .fill("An và Bình cùng khám phá Đà Lạt, giữ ngoại hình theo ảnh.");
  await studio.getByLabel("Số cảnh nhân vật", { exact: true }).fill("2");
  await studio.getByLabel("Giây mỗi cảnh nhân vật", { exact: true }).fill("3");
  await studio
    .getByLabel("Dừng để tôi duyệt kịch bản trước khi tạo video", {
      exact: true,
    })
    .check();
  await studio
    .getByRole("button", { name: "Kiểm tra lượt và dự toán", exact: true })
    .click();
  await studio.getByRole("status").filter({ hasText: "2 video" }).waitFor();
  const quote = await (
    await page.request.post(
      base + "/projects/" + project + "/character-videos/quote",
      {
        data: {
          requestId: require("node:crypto").randomUUID(),
          prompt: "A trip",
          characterIds: profiles.map((p) => p.id),
          sceneCount: 2,
          seconds: 3,
          speech: true,
        },
      },
    )
  ).json();
  assert.equal(quote.referenceImages, 6);
  assert.equal(quote.maxSpeechCharacters, 4000);
  // A real FFmpeg output makes the download/preview assertion meaningful; AI REST UI responses below are mocked.
  const renderResponse = await page.request.post(
    base + "/projects/" + project + "/renders",
    {
      data: {
        assetIds: profiles.map((p) => p.content.referenceIds[0]),
        duration: 2,
        ratio: "16:9",
      },
    },
  );
  assert.equal(renderResponse.status(), 202);
  const render = (await renderResponse.json()).id;
  await waitForJobs(page, project, (rows) =>
    rows.some((j) => j.id === render && j.status === "Succeeded"),
  );
  let rows = [],
    payload;
  const pattern = "**/api/projects/" + project + "/character-videos";
  await page.route(pattern, async (route) => {
    if (route.request().method() === "POST") {
      payload = route.request().postDataJSON();
      const doc = {
        scenes: profiles.map((p, i) => ({
          id: require("node:crypto").randomUUID(),
          title: "Cảnh " + (i + 1),
          narration: "Lời đọc đã duyệt",
          duration: 3,
          continuity: { characters: [p] },
        })),
      };
      rows = [
        {
          id: payload.requestId,
          projectId: project,
          status: "Review",
          message: "Đang chờ duyệt kịch bản",
          request: payload,
          profiles,
          document: doc,
          renderId: null,
        },
      ];
      await route.fulfill({
        status: 202,
        json: { run: rows[0], reused: false },
      });
    } else await route.fulfill({ json: rows });
  });
  await page.route(pattern + "/*/approve", async (route) => {
    rows[0] = {
      ...rows[0],
      status: "Succeeded",
      message: "Video đã hoàn tất",
      renderId: render,
    };
    await route.fulfill({ json: rows[0] });
  });
  await page.route(pattern + "/*/cancel", async (route) => {
    rows[0] = {
      ...rows[0],
      status: "Canceled",
      message: "Đã hủy video nhân vật",
    };
    await route.fulfill({ json: rows[0] });
  });
  await studio
    .getByRole("button", { name: "Tạo video với nhân vật", exact: true })
    .click();
  await studio
    .getByRole("button", { name: "Duyệt và tạo các cảnh", exact: true })
    .waitFor();
  assert.equal(payload.characterIds.length, 2);
  assert.equal(payload.sceneCount, 2);
  assert.equal(payload.seconds, 3);
  assert.equal(payload.reviewPlan, true);
  await studio
    .getByText("Xem kịch bản và bộ ảnh đã chụp", { exact: true })
    .click();
  await studio
    .getByText("Lời đọc đã duyệt", { exact: false })
    .first()
    .waitFor();
  await studio
    .getByRole("button", { name: "Duyệt và tạo các cảnh", exact: true })
    .click();
  await studio
    .getByRole("link", { name: "Tải video nhân vật MP4", exact: true })
    .waitFor();
  const download = page.waitForEvent("download");
  await studio
    .getByRole("link", { name: "Tải video nhân vật MP4", exact: true })
    .click();
  assert((await fs.stat(await (await download).path())).size > 1000);
  await page.evaluate(() => {
    document.activeElement?.blur();
    window.scrollTo({ top: 0, behavior: "instant" });
  });
  await page.screenshot({
    path: path.join(root, "test-results/character-video.png"),
    fullPage: true,
  });
  await page.setViewportSize({ width: 390, height: 844 });
  assert.equal(
    await page.evaluate(
      () => document.documentElement.scrollWidth > innerWidth,
    ),
    false,
    "Character video mobile overflow",
  );
  await page.setViewportSize({ width: 1440, height: 1050 });
  await studio
    .getByRole("button", { name: "Tạo video với nhân vật", exact: true })
    .click();
  await studio
    .getByRole("button", { name: "Hủy video nhân vật", exact: true })
    .waitFor();
  await studio
    .getByRole("button", { name: "Hủy video nhân vật", exact: true })
    .click();
  await studio.getByRole("heading", { name: "Đã hủy", exact: true }).waitFor();
  await page.getByRole("button", { name: "Tạo video", exact: true }).click();
  console.log(
    "PASS v0.17 browser: real six-photo upload/profile persistence, actor selection and budget quote; one-prompt/review/approve/cancel UI contract mocked; real MP4 download, mobile layout",
  );
};
