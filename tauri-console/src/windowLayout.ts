import { isTauri } from "@tauri-apps/api/core";
import { currentMonitor, getCurrentWindow, PhysicalPosition, PhysicalSize } from "@tauri-apps/api/window";

export interface Rect {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface MonitorMetrics {
  screenWidth: number;
  workArea: Rect;
  scaleFactor: number;
}

export type ScreenCorner = "top-left" | "top-right" | "bottom-left" | "bottom-right";

export interface WidthPreset {
  key: "compact" | "wide";
  label: string;
  ratio: number;
  desc: string;
}

export const MIN_LOGICAL_WIDTH = 580;

export function navigationInset(clientBottom: number, workBottom: number, scale: number) {
  // Measure from the client edge, including one physical pixel of clearance.
  if (clientBottom < workBottom) return null;
  return Math.min(60, (clientBottom - workBottom + 1) / scale);
}

export function watchNavigationInset(update: (pixels: number | null) => void) {
  if (!isTauri()) return;
  const win = getCurrentWindow();
  let revision = 0;
  let timer: number;
  const refresh = () => {
    const request = ++revision;
    window.clearTimeout(timer);
    timer = window.setTimeout(async () => {
      let inset = navigationInset(window.innerHeight * devicePixelRatio, screen.availHeight * devicePixelRatio, devicePixelRatio);
      try {
        const [monitor, pos, size] = await Promise.all([currentMonitor(), win.innerPosition(), win.innerSize()]);
        if (monitor) {
          const area = monitor.workArea;
          inset = navigationInset(pos.y + size.height, area.position.y + area.size.height, monitor.scaleFactor);
        }
      } catch {
        // Keep the full-height fallback if native geometry is unavailable.
      }
      if (request === revision) update(inset);
    }, 50);
  };
  const moved = win.onMoved(refresh).catch(() => undefined);
  window.addEventListener("resize", refresh);
  window.addEventListener("focus", refresh);
  refresh();
  return () => {
    ++revision;
    window.clearTimeout(timer);
    window.removeEventListener("resize", refresh);
    window.removeEventListener("focus", refresh);
    void moved.then((stop) => stop?.());
  };
}

export const WIDTH_PRESETS: readonly WidthPreset[] = [
  {
    key: "compact",
    label: "紧凑 33%",
    ratio: 0.33,
    desc: "屏幕宽度的 33%（1920px 基准约 634px）",
  },
  {
    key: "wide",
    label: "宽屏 50%",
    ratio: 0.5,
    desc: "屏幕宽度的 50%（1920px 基准为 960px）",
  },
] as const;

export type WidthPresetKey = WidthPreset["key"];

export function detectActiveWidthPreset(widthRatio: number): WidthPresetKey {
  return widthRatio >= 0.415 ? "wide" : "compact";
}

export function formatWidthPercent(windowWidth: number, screenWidth: number): number {
  if (!Number.isFinite(windowWidth) || !Number.isFinite(screenWidth) || screenWidth <= 0) {
    return 0;
  }
  return Math.max(0, Math.round((windowWidth / screenWidth) * 100));
}

export function computeWidthRatioResize(
  monitor: MonitorMetrics,
  currentPos: { x: number; y: number },
  currentSize: { width: number; height: number },
  ratio: number,
): Rect {
  const { workArea, scaleFactor, screenWidth } = monitor;
  const minPhysicalWidth = Math.round(MIN_LOGICAL_WIDTH * Math.max(0.5, scaleFactor));
  const rawTarget = Math.round(screenWidth * ratio);
  const width = Math.min(workArea.width, Math.max(minPhysicalWidth, rawTarget));
  const height = Math.min(workArea.height, currentSize.height);
  const rightEdge = workArea.x + workArea.width;
  const distLeft = currentPos.x - workArea.x;
  const distRight = rightEdge - currentPos.x - currentSize.width;
  const rawX = distLeft > distRight ? currentPos.x + currentSize.width - width : currentPos.x;
  const x = Math.max(workArea.x, Math.min(rawX, rightEdge - width));
  const y = Math.max(workArea.y, Math.min(currentPos.y, workArea.y + workArea.height - height));
  return { x, y, width, height };
}

export function computeCornerSnapPosition(
  workArea: Rect,
  windowSize: { width: number; height: number },
  corner: ScreenCorner,
): { x: number; y: number } {
  const maxX = Math.max(workArea.x, workArea.x + workArea.width - windowSize.width);
  const maxY = Math.max(workArea.y, workArea.y + workArea.height - windowSize.height);
  switch (corner) {
    case "top-left":
      return { x: workArea.x, y: workArea.y };
    case "top-right":
      return { x: maxX, y: workArea.y };
    case "bottom-left":
      return { x: workArea.x, y: maxY };
    case "bottom-right":
      return { x: maxX, y: maxY };
  }
}

export async function sizeWindowByRatio(ratio: number): Promise<void> {
  if (!isTauri()) return;
  const win = getCurrentWindow();
  const monitor = await currentMonitor();
  if (!monitor) return;
  if (await win.isMaximized()) await win.unmaximize();
  const old = await win.outerPosition();
  const before = await win.outerSize();
  const next = computeWidthRatioResize(
    {
      screenWidth: monitor.size.width,
      workArea: {
        x: monitor.workArea.position.x,
        y: monitor.workArea.position.y,
        width: monitor.workArea.size.width,
        height: monitor.workArea.size.height,
      },
      scaleFactor: monitor.scaleFactor,
    },
    old,
    before,
    ratio,
  );
  await win.setSize(new PhysicalSize(next.width, next.height));
  await win.setPosition(new PhysicalPosition(next.x, next.y));
}

export async function snapWindowToCorner(corner: ScreenCorner): Promise<void> {
  if (!isTauri()) return;
  const win = getCurrentWindow();
  const monitor = await currentMonitor();
  if (!monitor) return;
  if (await win.isMaximized()) await win.unmaximize();
  const size = await win.outerSize();
  const pos = computeCornerSnapPosition(
    {
      x: monitor.workArea.position.x,
      y: monitor.workArea.position.y,
      width: monitor.workArea.size.width,
      height: monitor.workArea.size.height,
    },
    size,
    corner,
  );
  await win.setPosition(new PhysicalPosition(pos.x, pos.y));
}
