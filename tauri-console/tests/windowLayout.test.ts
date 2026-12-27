import { describe, expect, it } from "vitest";
import {
  navigationInset,
  computeCornerSnapPosition,
  computeWidthRatioResize,
  detectActiveWidthPreset,
  formatWidthPercent,
} from "../src/windowLayout";

describe("windowLayout", () => {
  it("leaves one physical pixel above the taskbar and keeps the default frame when detached", () => {
    expect(navigationInset(1035, 1050, 1)).toBeNull();
    expect(navigationInset(1050, 1050, 1)).toBe(1);
    expect(navigationInset(1057, 1050, 1)).toBe(8);
    expect(navigationInset(-30, -45, 1.5)).toBeCloseTo(16 / 1.5);
    expect(navigationInset(2000, 1050, 1)).toBe(60);
  });

  it("computes ratio-based widths across 1920@100%, 2560@125%, and clamps narrow 1366@100%", () => {
    const fhd = {
      screenWidth: 1920,
      workArea: { x: 0, y: 0, width: 1920, height: 1040 },
      scaleFactor: 1,
    };
    expect(computeWidthRatioResize(fhd, { x: 0, y: 0 }, { width: 634, height: 900 }, 0.33)).toEqual({
      x: 0,
      y: 0,
      width: 634,
      height: 900,
    });
    expect(computeWidthRatioResize(fhd, { x: 1286, y: 0 }, { width: 634, height: 1040 }, 0.5)).toEqual({
      x: 960,
      y: 0,
      width: 960,
      height: 1040,
    });

    const qhd = {
      screenWidth: 2560,
      workArea: { x: 0, y: 0, width: 2560, height: 1392 },
      scaleFactor: 1.25,
    };
    expect(computeWidthRatioResize(qhd, { x: 1715, y: 0 }, { width: 845, height: 1200 }, 0.5)).toEqual({
      x: 1280,
      y: 0,
      width: 1280,
      height: 1200,
    });

    const laptop = {
      screenWidth: 1366,
      workArea: { x: 0, y: 0, width: 1366, height: 728 },
      scaleFactor: 1,
    };
    // 1366 * 0.33 = 451 < MIN_LOGICAL_WIDTH (580)
    expect(computeWidthRatioResize(laptop, { x: 786, y: 0 }, { width: 580, height: 728 }, 0.33)).toEqual({
      x: 786,
      y: 0,
      width: 580,
      height: 728,
    });
  });

  it("keeps right edge anchored when closer to the right side of work area", () => {
    const monitor = {
      screenWidth: 1920,
      workArea: { x: 100, y: 40, width: 1920, height: 1000 },
      scaleFactor: 1,
    };
    // Right edge is 100 + 1920 = 2020; window right edge is 1386 + 634 = 2020.
    const expanded = computeWidthRatioResize(monitor, { x: 1386, y: 80 }, { width: 634, height: 900 }, 0.5);
    expect(expanded.x + expanded.width).toBe(2020);
    expect(expanded.width).toBe(960);

    const shrunk = computeWidthRatioResize(monitor, { x: expanded.x, y: 80 }, { width: 960, height: 900 }, 0.33);
    expect(shrunk.x + shrunk.width).toBe(2020);
    expect(shrunk.width).toBe(634);
  });

  it("snaps window to all four corners respecting secondary monitor offsets and top taskbar", () => {
    const workArea = { x: 1920, y: 48, width: 1600, height: 900 };
    const size = { width: 600, height: 700 };
    expect(computeCornerSnapPosition(workArea, size, "top-left")).toEqual({ x: 1920, y: 48 });
    expect(computeCornerSnapPosition(workArea, size, "top-right")).toEqual({ x: 2920, y: 48 });
    expect(computeCornerSnapPosition(workArea, size, "bottom-left")).toEqual({ x: 1920, y: 248 });
    expect(computeCornerSnapPosition(workArea, size, "bottom-right")).toEqual({ x: 2920, y: 248 });
  });

  it("detects active width preset and formats width percentage safely", () => {
    expect(detectActiveWidthPreset(0.33)).toBe("compact");
    expect(detectActiveWidthPreset(0.41)).toBe("compact");
    expect(detectActiveWidthPreset(0.42)).toBe("wide");
    expect(detectActiveWidthPreset(0.5)).toBe("wide");
    expect(formatWidthPercent(630, 1920)).toBe(33);
    expect(formatWidthPercent(960, 1920)).toBe(50);
    expect(formatWidthPercent(630, 0)).toBe(0);
  });
});
