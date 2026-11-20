// Usability checks run against the same real app and media as the regression suite.
const assert = require("node:assert/strict");
const fs = require("node:fs/promises");
const path = require("node:path");
module.exports = async function usabilityChecks(page, root) {
  await page.getByRole("button", { name: "Tạo video", exact: true }).click();
  await page.locator("#video-sources").waitFor();
  assert.equal(
    await page.evaluate(
      () => getComputedStyle(document.documentElement).colorScheme,
    ),
    "light",
  );
  assert.equal(
    await page
      .locator(".panel.source")
      .evaluate((e) => getComputedStyle(e).backgroundColor),
    "rgb(255, 255, 255)",
  );
  assert.equal(
    await page.locator(".studio-grid").evaluate((e) => e.firstElementChild.id),
    "video-sources",
    "Source precedes settings in reading and tab order",
  );
  const primary = page.getByRole("button", {
    name: "Tạo video ngay",
    exact: true,
  });
  for (const width of [1440, 768, 390, 320]) {
    await page.setViewportSize({ width, height: 900 });
    await page.evaluate(() => {
      document.activeElement?.blur();
      window.scrollTo({ top: 0, behavior: "instant" });
    });
    await page.waitForFunction(() => window.scrollY === 0);
    await page
      .getByRole("button", { name: "Tạo video", exact: true })
      .waitFor();
    assert.equal(
      await page.evaluate(
        () => document.documentElement.scrollWidth > innerWidth,
      ),
      false,
      "Horizontal overflow at " + width,
    );
    const box = await primary.boundingBox();
    assert(
      box && box.height >= 44 && box.y >= 0 && box.y + box.height <= 900,
      "Primary action must be reachable at " + width,
    );
    assert(
      await page
        .getByRole("button", { name: "Ảnh và video", exact: true })
        .isVisible(),
    );
    assert(
      await page.locator(".sidebar button span").first().isVisible(),
      "Navigation text stays visible on mobile",
    );
    await page.getByRole("button", { name: /Chỉnh theo ý bạn/ }).click();
    await page.waitForFunction(
      () => document.activeElement?.id === "video-settings",
    );
    assert.equal(
      await page
        .locator(".settings")
        .evaluate((e) =>
          e.querySelector("label").textContent.includes("Chế độ dựng"),
        ),
      true,
    );
    await page.getByRole("button", { name: /Chọn nội dung/ }).click();
    await page.waitForFunction(
      () => document.activeElement?.id === "video-sources",
    );
    const upload = page.getByLabel("Thêm ảnh, video hoặc âm thanh", {
      exact: true,
    });
    await upload.focus();
    assert.equal(
      await upload.evaluate(
        (e) =>
          e === document.activeElement &&
          getComputedStyle(e).display !== "none",
      ),
      true,
      "Upload can receive keyboard focus",
    );
  }
  await page.setViewportSize({ width: 1440, height: 1050 });
  await page.evaluate(() => {
    document.activeElement?.blur();
    window.scrollTo({ top: 0, behavior: "instant" });
  });
  await page.waitForFunction(() => window.scrollY === 0);
  await fs.mkdir(path.join(root, "test-results"), { recursive: true });
  await page.screenshot({
    path: path.join(root, "test-results/white-workspace.png"),
  });
  await page.setViewportSize({ width: 390, height: 844 });
  await page.evaluate(() => {
    document.activeElement?.blur();
    window.scrollTo({ top: 0, behavior: "instant" });
  });
  await page.waitForFunction(() => window.scrollY === 0);
  await page.screenshot({
    path: path.join(root, "test-results/white-mobile.png"),
  });
  await page.setViewportSize({ width: 1440, height: 1050 });
  console.log(
    "PASS v0.16 usability: white surfaces, source-first DOM order, visible primary action at 320/390/768/1440 px, labelled mobile navigation, focusable upload, keyboard step navigation and defaults-first settings",
  );
};
