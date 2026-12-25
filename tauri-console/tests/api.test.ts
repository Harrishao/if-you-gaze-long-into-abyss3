import { afterEach, expect, it, vi } from "vitest";
import { api, discover, decode } from "../src/api";
import { makeRule, isNavPausedState, navStateLabel, type Id } from "../src/model";

afterEach(() => vi.unstubAllGlobals());
const respond = (data: unknown, status = 200) => new Response(JSON.stringify(data), { status });
it("uses only a verified v1 port, skipping stale files and IYGLIA2", async () => {
  const call = vi
    .fn()
    .mockRejectedValueOnce(new TypeError("offline"))
    .mockResolvedValueOnce(respond({ ok: true, pluginName: "IfYouGazeLongIntoAbyss2", apiVersion: 1 }))
    .mockResolvedValueOnce(respond({ ok: true, pluginName: "IfYouGazeLongIntoAbyss3", apiVersion: 1 }));
  vi.stubGlobal("fetch", call);
  expect(await discover([65536, 51234, 51234, 51235, 4396])).toBe(4396);
  expect(call.mock.calls.map((c) => c[0])).toEqual(
    [51234, 51235, 4396].map((p) => "http://127.0.0.1:" + p + "/api/v1/health"),
  );
});
it("sends the exact rule patch and copy destination", async () => {
  const call = vi.fn().mockImplementation(async () => respond({}));
  vi.stubGlobal("fetch", call);
  const client = api(4396);
  await client.toggleRule("nether1", "abc", false);
  await client.copy("nether1", "abc", "nether2");
  expect(call.mock.calls[0][0]).toMatch(/nether1\/abc\/enabled$/);
  expect(call.mock.calls[0][1]).toMatchObject({ method: "PATCH", body: '{"enabled":false}' });
  expect(call.mock.calls[1][1]).toMatchObject({ method: "POST", body: '{"targetMode":"nether2"}' });
});
it("round-trips large numeric IDs without changing the JSON type", async () => {
  const call = vi.fn().mockImplementation(async () => respond({}));
  vi.stubGlobal("fetch", call);
  const ids = decode<Id[]>("[110001,9223372036854775807]");
  expect(ids[0]).toBe(110001);
  await api(4396).save("nether1", {
    ...makeRule(),
    condition: { type: "item", minCount: 1, contentIds: ids },
  });
  expect(call.mock.calls[0][1].body).toContain('"contentIds":[110001,9223372036854775807]');
});
it("surfaces validation details and never automatically replays a mutation", async () => {
  const call = vi
    .fn()
    .mockResolvedValue(respond({ error: "Validation failed.", details: ["bad condition"] }, 400));
  vi.stubGlobal("fetch", call);
  await expect(api(4396).save("nether2", makeRule())).rejects.toThrow(/bad condition/);
  expect(call).toHaveBeenCalledOnce();
});
it("wires abyss-nav status, settings, pause, and map endpoints with BigInt preservation", async () => {
  const call = vi
    .fn()
    .mockResolvedValueOnce(respond({ enabled: false, state: "idle" }))
    .mockResolvedValueOnce(respond({ enabled: true, state: "running", tripleTicketStartFloor: 100 }))
    .mockResolvedValueOnce(respond({ enabled: false, state: "idle" }))
    .mockResolvedValueOnce(
      new Response(
        '{"available":true,"mode":"nether2","nodes":[{"nodeKey":"1.0","mapFloorId":9223372036854775807}]}',
        { status: 200 },
      ),
    );
  vi.stubGlobal("fetch", call);
  const client = api(4396);
  await client.navStatus();
  await client.navSettings({ enabled: true, tripleTicketStartFloor: 100, enableSmartTripleTicket: true });
  await client.navPause();
  const map = await client.navMap("nether2");
  expect(call.mock.calls[0][0]).toBe("http://127.0.0.1:4396/api/v1/abyss-nav/status");
  expect(call.mock.calls[1][1]).toMatchObject({
    method: "PUT",
    body: '{"enabled":true,"tripleTicketStartFloor":100,"enableSmartTripleTicket":true}',
  });
  expect(call.mock.calls[2][0]).toBe("http://127.0.0.1:4396/api/v1/abyss-nav/pause");
  expect(call.mock.calls[2][1]).toMatchObject({ method: "POST" });
  expect(call.mock.calls[3][0]).toBe("http://127.0.0.1:4396/api/v1/abyss-nav/map?mode=nether2");
  expect(map.nodes[0].mapFloorId).toBe(9223372036854775807n);
  expect(navStateLabel("PausedNeedCodePicker")).toBe("待选代码");
  expect(navStateLabel("yieldingToSl")).toBe("等待自动 SL");
  expect(isNavPausedState("pausedNoRoute")).toBe(true);
  expect(isNavPausedState("running")).toBe(false);
});
