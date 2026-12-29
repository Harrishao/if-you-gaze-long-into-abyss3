import { afterEach, expect, it, vi } from "vitest";
import { stringify } from "lossless-json";
import { api, discover, decode } from "../src/api";
import { makeRule, isNavPausedState, navStateLabel, type Id } from "../src/model";

afterEach(() => vi.unstubAllGlobals());
const respond = (data: unknown, status = 200) => new Response(stringify(data), { status });
it("reads events, persists only skipStory and sends one numeric event ID per start", async () => {
  const call = vi.fn().mockImplementation(async () => respond({}));
  vi.stubGlobal("fetch", call);
  const client = api(4396);
  await client.events();
  await client.eventClearing({ skipStory: true });
  await client.eventClearing({ eventId: 9223372036854775807n, skipStory: false });
  await client.eventClearing("stop");
  expect(call.mock.calls.map(([url, init]) => [url.split("/v1/")[1], init.method, init.body])).toEqual([
    ["event-clearing/events", "GET", undefined],
    ["event-clearing/settings", "PUT", '{"skipStory":true}'],
    ["event-clearing/start", "POST", '{"eventId":9223372036854775807,"skipStory":false}'],
    ["event-clearing/stop", "POST", undefined],
  ]);
});

it("sends only changed tasks, separates the two flows and preserves log cursors", async () => {
  const call = vi.fn().mockImplementation(async () => respond({}));
  vi.stubGlobal("fetch", call);
  const client = api(4396);
  await client.automation({ settings: { homeGifts: false, autoDismissPopups: true } });
  await client.automation({ flow: "dailyRoutine" });
  await client.automation({ flow: "rewardClaim" });
  await client.automation("stop");
  await client.automation("resume");
  await client.automation("discard");
  await client.logs("warn", "邮件 & +", 9223372036854775807n);
  await client.clearLogs();
  await client.captures(500);
  expect(call.mock.calls.map(([url, init]) => [url.split("/v1/")[1], init.method, init.body])).toEqual([
    ["automation/settings", "PUT", '{"homeGifts":false,"autoDismissPopups":true}'],
    ["automation/start", "POST", '{"flow":"dailyRoutine"}'],
    ["automation/start", "POST", '{"flow":"rewardClaim"}'],
    ["automation/stop", "POST", undefined],
    ["automation/resume", "POST", undefined],
    ["automation/discard", "POST", undefined],
    ["logs?limit=1000&level=warn&search=%E9%82%AE%E4%BB%B6+%26+%2B&afterId=9223372036854775807", "GET", undefined],
    ["logs/clear", "POST", undefined],
    ["loot/recent?limit=500", "GET", undefined],
  ]);
});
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

it("wires all 13 abyss-nav code policy, catalog, preset, resume, and preview endpoints with BigInt safety", async () => {
  const sampleProfile = {
    enabled: true,
    allowedCategories: [1, 2, 3, 4],
    pinOverridesColorGate: true,
    pinIds: [30024, 9223372036854775807n],
    banIds: [40024],
    system: {
      passion: { mode: "manual" as const, value: 1 },
      impact: { mode: "adaptive" as const, value: 1 },
    },
    position: {
      front: { mode: "manual" as const, value: 1 },
      back: { mode: "manual" as const, value: 1 },
    },
    erosion: { linear: 1, threshold: 1 },
    effects: {
      maxHp: 10,
      takenDamageDown: 15,
      defence: 12,
      chargeMana: 30,
      skillChargeRate: 20,
      skillCharge: 20,
      damageUp: 35,
      skillDamageUp: 30,
      criticalDamage: 28,
      attack: 22,
      criticalRate: 18,
      comboRate: 18,
      grantCrest: 25,
    },
    meta: { researchPoint: 0 },
    advanced: {
      levelMultipliers: [1, 1.8, 2.6, 3.2],
      allowReplaceOnFull: true,
      replaceMinGainThreshold: 0,
      rerollThreshold: 0,
      declineThreshold: 0,
    },
  };
  const sampleDoc = {
    schemaVersion: 1,
    updatedAtUtc: "2026-12-26T00:00:00Z",
    profiles: { nether1: sampleProfile, nether2: sampleProfile },
    presets: [],
  };
  const samplePreset = {
    id: "my/preset 1",
    name: "Preset 1",
    description: "desc",
    sourceMode: "nether1" as const,
    profile: sampleProfile,
  };

  const call = vi
    .fn()
    .mockResolvedValueOnce(
      new Response('{"available":true,"codes":[{"id":9223372036854775807}]}', { status: 200 }),
    )
    .mockResolvedValueOnce(respond(sampleDoc))
    .mockResolvedValueOnce(respond({ document: sampleDoc, warnings: [] }))
    .mockResolvedValueOnce(respond(sampleProfile))
    .mockResolvedValueOnce(respond({ mode: "nether2", profile: sampleProfile, warnings: [] }))
    .mockResolvedValueOnce(
      respond({
        sourceMode: "nether1",
        targetMode: "nether2",
        profile: sampleProfile,
        document: sampleDoc,
        warnings: [],
      }),
    )
    .mockResolvedValueOnce(respond({ count: 0, items: [] }))
    .mockResolvedValueOnce(respond({ preset: samplePreset, warnings: [] }, 201))
    .mockResolvedValueOnce(respond({ preset: samplePreset, warnings: [] }))
    .mockResolvedValueOnce(respond({ ok: true, deletedId: "my/preset 1" }))
    .mockResolvedValueOnce(
      respond({ presetId: "my/preset 1", targetMode: "nether2", profile: sampleProfile, warnings: [] }),
    )
    .mockResolvedValueOnce(respond({ enabled: true, state: "running", codeTransactionState: "Idle" }))
    .mockResolvedValueOnce(
      new Response(
        '{"decision":{"decisionKind":"select","selectedCodeId":9223372036854775807},"candidates":[]}',
        { status: 200 },
      ),
    );
  vi.stubGlobal("fetch", call);
  const client = api(4396);

  const catalog = await client.codeCatalog();
  await client.codePolicy();
  const savedDoc = await client.saveCodePolicy(sampleDoc);
  await client.codePolicyProfile("nether1");
  await client.saveCodePolicyProfile("nether2", sampleProfile);
  await client.copyCodePolicy("nether1", "nether2", true);
  await client.codePresets();
  await client.createCodePreset(samplePreset);
  await client.updateCodePreset("my/preset 1", samplePreset);
  await client.deleteCodePreset("my/preset 1");
  await client.applyCodePreset("my/preset 1", "nether2", true);
  await client.resumeCodePicker();
  const preview = await client.codeEvaluatePreview({
    mode: "nether1",
    codeIds: [10001, 9223372036854775807n],
    canReroll: true,
    remainingReroll: 1,
    canDecline: false,
  });

  expect(catalog.codes[0].id).toBe(9223372036854775807n);
  expect(savedDoc.document.profiles.nether1.pinIds[1]).toBe(9223372036854775807n);
  expect(preview.decision.selectedCodeId).toBe(9223372036854775807n);

  const base = "http://127.0.0.1:4396/api/v1/abyss-nav/codes";
  expect(call.mock.calls.map((c) => [c[1]?.method ?? "GET", c[0]])).toEqual([
    ["GET", `${base}/catalog`],
    ["GET", `${base}/policy`],
    ["PUT", `${base}/policy`],
    ["GET", `${base}/policy/nether1`],
    ["PUT", `${base}/policy/nether2`],
    ["POST", `${base}/policy/nether1/copy`],
    ["GET", `${base}/presets`],
    ["POST", `${base}/presets`],
    ["PUT", `${base}/presets/my%2Fpreset%201`],
    ["DELETE", `${base}/presets/my%2Fpreset%201`],
    ["POST", `${base}/presets/my%2Fpreset%201/apply`],
    ["POST", `${base}/resume`],
    ["POST", `${base}/evaluate-preview`],
  ]);

  expect(call.mock.calls[2][1].body).toContain('"pinIds":[30024,9223372036854775807]');
  expect(call.mock.calls[5][1].body).toBe('{"targetMode":"nether2","clearLists":true}');
  expect(call.mock.calls[10][1].body).toBe('{"targetMode":"nether2","clearLists":true}');
  expect(call.mock.calls[12][1].body).toContain('"codeIds":[10001,9223372036854775807]');
  expect(call.mock.calls[12][1].body).toContain('"canReroll":true');
  expect(call.mock.calls[12][1].body).toContain('"remainingReroll":1');
  expect(call.mock.calls[12][1].body).toContain('"canDecline":false');
});

it("sends codePickerObserveOnly in navSettings patch", async () => {
  const call = vi.fn().mockResolvedValueOnce(respond({ enabled: false, codePickerObserveOnly: true }));
  vi.stubGlobal("fetch", call);
  await api(4396).navSettings({ codePickerObserveOnly: true });
  expect(call.mock.calls[0][1]).toMatchObject({
    method: "PUT",
    body: '{"codePickerObserveOnly":true}',
  });
});

it("wires general-sl endpoints with BigInt preservation and optional resolve contentType probing", async () => {
  const sampleCond = {
    type: "item" as const,
    contentIds: [9223372036854775807n],
    contentType: null,
    minCount: 1,
  };
  const call = vi
    .fn()
    .mockResolvedValueOnce(respond({ enabled: false, state: "Idle", hasCondition: false }))
    .mockResolvedValueOnce(respond({ enabled: true, state: "Idle", hasCondition: false }))
    .mockResolvedValueOnce(respond({ enabled: true, state: "Idle", hasCondition: false }))
    .mockResolvedValueOnce(
      new Response(
        '{"schemaVersion":1,"updatedAtUtc":"2026-12-27T00:00:00Z","condition":{"type":"item","contentIds":[9223372036854775807],"contentType":null,"minCount":1}}',
        { status: 200 },
      ),
    )
    .mockResolvedValueOnce(respond({ schemaVersion: 1, updatedAtUtc: "2026-12-27T00:00:01Z", condition: sampleCond }))
    .mockResolvedValueOnce(respond({ schemaVersion: 1, updatedAtUtc: "2026-12-27T00:00:02Z", condition: null }))
    .mockResolvedValueOnce(
      new Response(
        '{"decision":"keep","captureId":9223372036854775807,"source":"EncounterQuest","questType":5,"questId":99,"reason":"ok","matchedDropIndices":[0],"warnings":[]}',
        { status: 200 },
      ),
    )
    .mockResolvedValueOnce(respond({ name: "炎之弓", contentType: 70 }))
    .mockResolvedValueOnce(respond({ name: "鉴定透镜", contentType: 31 }));
  vi.stubGlobal("fetch", call);
  const client = api(4396);

  await client.generalSlStatus();
  await client.generalSlSettings({ enabled: true });
  await client.generalSlAbort("手动停");
  const loaded = await client.generalSlCondition();
  await client.saveGeneralSlCondition(sampleCond);
  await client.clearGeneralSlCondition();
  const evalRes = await client.generalSlEvaluatePreview({
    captureId: 9223372036854775807n,
    condition: sampleCond,
  });
  await client.resolve(14000500, null);
  await client.resolve(110001, 31);

  expect((loaded.condition as { contentIds: Id[] }).contentIds[0]).toBe(9223372036854775807n);
  expect(evalRes.captureId).toBe(9223372036854775807n);

  const calls = call.mock.calls.map(([url, init]) => [
    String(url).split("/v1/")[1],
    init?.method ?? "GET",
    init?.body,
  ]);
  expect(calls).toEqual([
    ["general-sl/status", "GET", undefined],
    ["general-sl/settings", "PUT", '{"enabled":true}'],
    ["general-sl/abort", "POST", '{"reason":"手动停"}'],
    ["general-sl/condition", "GET", undefined],
    [
      "general-sl/condition",
      "PUT",
      '{"condition":{"type":"item","contentIds":[9223372036854775807],"contentType":null,"minCount":1}}',
    ],
    ["general-sl/condition", "DELETE", undefined],
    [
      "general-sl/evaluate-preview",
      "POST",
      '{"captureId":9223372036854775807,"condition":{"type":"item","contentIds":[9223372036854775807],"contentType":null,"minCount":1}}',
    ],
    ["catalog/resolve-item?contentId=14000500", "GET", undefined],
    ["catalog/resolve-item?contentId=110001&contentType=31", "GET", undefined],
  ]);
});

it("wires general-sl multi-rule CRUD endpoints with BigInt preservation", async () => {
  const sampleRule = {
    id: "",
    name: "炎之弓",
    enabled: true,
    condition: {
      type: "or" as const,
      children: [
        {
          type: "item" as const,
          contentIds: [9223372036854775807n],
          contentType: null,
          minCount: 1,
        },
      ],
    },
  };
  const call = vi
    .fn()
    .mockResolvedValueOnce(
      new Response(
        '{"schemaVersion":2,"updatedAtUtc":"2026-12-27T00:00:00Z","rules":[{"id":"r 1","name":"炎之弓","enabled":true,"condition":{"type":"or","children":[{"type":"item","contentIds":[9223372036854775807],"contentType":null,"minCount":1}]}}]}',
        { status: 200 },
      ),
    )
    .mockResolvedValueOnce(respond({ ...sampleRule, id: "r 1" }, 201))
    .mockResolvedValueOnce(respond({ ...sampleRule, id: "r 1" }))
    .mockResolvedValueOnce(respond({ ...sampleRule, id: "r 1", enabled: false }))
    .mockResolvedValueOnce(respond({ ...sampleRule, id: "r 2", name: "副本" }, 201))
    .mockResolvedValueOnce(respond({ ok: true, deletedId: "r 2" }))
    .mockResolvedValueOnce(
      respond({
        decision: "keep",
        captureId: 10,
        source: "EncounterQuest",
        questType: 5,
        questId: 1,
        reason: "ok",
        applicableRuleIds: ["r 1"],
        matchedRuleIds: ["r 1"],
        matchedRuleNames: ["炎之弓"],
        matchedDropIndices: [0],
        warnings: [],
      }),
    );
  vi.stubGlobal("fetch", call);
  const client = api(4396);

  const doc = await client.generalSlRules();
  await client.saveGeneralSlRule(sampleRule);
  await client.saveGeneralSlRule({ ...sampleRule, id: "r 1" });
  await client.toggleGeneralSlRule("r 1", false);
  await client.copyGeneralSlRule("r 1", "副本");
  await client.removeGeneralSlRule("r 2");
  await client.generalSlEvaluatePreview({ rules: [{ ...sampleRule, id: "r 1" }] });

  expect((doc.rules[0].condition as { children: Array<{ contentIds: Id[] }> }).children[0].contentIds[0]).toBe(
    9223372036854775807n,
  );
  const calls = call.mock.calls.map(([url, init]) => [
    String(url).split("/v1/")[1],
    init?.method ?? "GET",
    init?.body,
  ]);
  expect(calls).toEqual([
    ["general-sl/rules", "GET", undefined],
    [
      "general-sl/rules",
      "POST",
      '{"id":"","name":"炎之弓","enabled":true,"condition":{"type":"or","children":[{"type":"item","contentIds":[9223372036854775807],"contentType":null,"minCount":1}]}}',
    ],
    [
      "general-sl/rules/r%201",
      "PUT",
      '{"id":"r 1","name":"炎之弓","enabled":true,"condition":{"type":"or","children":[{"type":"item","contentIds":[9223372036854775807],"contentType":null,"minCount":1}]}}',
    ],
    ["general-sl/rules/r%201/enabled", "PATCH", '{"enabled":false}'],
    ["general-sl/rules/r%201/copy", "POST", '{"newName":"副本"}'],
    ["general-sl/rules/r%202", "DELETE", undefined],
    [
      "general-sl/evaluate-preview",
      "POST",
      '{"rules":[{"id":"r 1","name":"炎之弓","enabled":true,"condition":{"type":"or","children":[{"type":"item","contentIds":[9223372036854775807],"contentType":null,"minCount":1}]}}]}',
    ],
  ]);
});
