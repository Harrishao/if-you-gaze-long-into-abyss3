import { useEffect, useMemo, useRef, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, ApiError, discover, ports } from "./api";
import type {
  AbyssNavSettings,
  GeneralSlRule,
  GeneralSlRulesDocument,
  GeneralSlSettings,
  Id,
  Rules,
  Settings,
  Status,
} from "./model";

export const message = (error: Error) =>
  error instanceof ApiError && error.status !== 504
    ? error.message
    : "未收到插件确认，请检查连接和当前状态后再操作";

export type Plugin = ReturnType<typeof usePlugin>;
export function useDebounced<T>(value: T, delay: number) {
  const [settled, setSettled] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setSettled(value), delay);
    return () => clearTimeout(timer);
  }, [value, delay]);
  return settled;
}
type Connection = { port: number; status: Status };

type EventAction = "stop" | { skipStory: boolean; ids?: Id[] };

// Keep the confirmed run and its remaining targets alive when Alicia unmounts.
function useEventClearing(client: ReturnType<typeof api>, port: number, online: boolean, status?: Status) {
  const cache = useQueryClient();
  const current = status?.eventClearing;
  const running = current?.status.toLowerCase() === "running";
  const gslState = status?.generalSl?.state?.toLowerCase();
  const gslBusy = !!gslState && gslState !== "idle";
  const blocked = !!(status?.generalSl?.enabled || gslBusy || (!running && current?.blockedByGeneralSl));
  const [selection, setSelection] = useState<Id[]>([]);
  const [queue, setQueue] = useState<{ port: number; runSeq: Id; ids: Id[]; skipStory: boolean }>();
  const action = useMutation({
    mutationFn: (cmd: EventAction) => client.eventClearing(cmd === "stop" ? cmd :
      { eventId: cmd.ids?.[0], skipStory: cmd.skipStory }),
    onMutate: () => setQueue(undefined),
    onSuccess: async (eventClearing, cmd) => {
      await cache.cancelQueries({ queryKey: ["connection"] });
      const connection = cache.getQueryState<Connection>(["connection"]);
      if (connection?.status !== "success" || connection.data?.port !== port) return;
      cache.setQueryData<Connection>(["connection"], {
        port, status: { ...connection.data.status, eventClearing },
      });
      if (cmd !== "stop" && cmd.ids && cmd.ids.length > 1 && eventClearing.targetEventId === cmd.ids[0]) {
        setQueue({ port, runSeq: eventClearing.runSeq, ids: cmd.ids, skipStory: cmd.skipStory });
      }
    },
    onError: () => {
      void cache.invalidateQueries({ queryKey: ["connection"] });
      void cache.invalidateQueries({ queryKey: [port, "events"] });
    },
  });
  const { mutate, isPending } = action;
  useEffect(() => {
    setSelection([]);
  }, [port, online]);

  useEffect(() => {
    if (!queue || isPending) return;
    if (!online || blocked || queue.port !== port || current?.runSeq !== queue.runSeq ||
        current.targetEventId !== queue.ids[0]) {
      setQueue(undefined);
      return;
    }
    if (running) return;
    setQueue(undefined);
    if (current.status.toLowerCase() === "completed") {
      mutate({ ids: queue.ids.slice(1), skipStory: queue.skipStory });
    }
  }, [queue, port, online, current, running, blocked, isPending, mutate]);

  const busy = running || !!queue || (isPending && (action.variables === "stop" || !!action.variables?.ids));
  return { action, selection, setSelection, running, busy, blocked, queue };
}

export function usePlugin(inAbyss: boolean, showCodePolicy: boolean, inGeneralSl = false) {
  const cache = useQueryClient();
  const verified = useRef<number>();
  const connection = useQuery({
    queryKey: ["connection"],
    queryFn: async ({ signal }): Promise<Connection> => {
      try {
        const port = verified.current ?? (await discover(await ports(), signal));
        const status = await api(port).status(signal);
        if (!status?.abyssSl || !status.loot) throw new Error("插件状态格式不匹配");
        verified.current = port;
        return { port, status };
      } catch (e) {
        if (!signal.aborted) verified.current = undefined;
        throw e;
      }
    },
    refetchInterval: (q) => (q.state.status === "error" ? 3500 : 1500),
    refetchIntervalInBackground:
      cache.getQueryData<Connection>(["connection"])?.status.eventClearing?.status.toLowerCase() === "running",
  });
  const { port = 0, status } = connection.data ?? {};
  const online = connection.isSuccess;
  const client = useMemo(() => api(port), [port]);
  const clearing = useEventClearing(client, port, online, status);

  const rules = useQuery({
    queryKey: [port, "rules"],
    enabled: online && inAbyss,
    queryFn: ({ signal }) => client.rules(signal),
    refetchInterval: (q) => (q.state.status === "error" ? 5000 : false),
  });
  const catalog = useQuery({
    queryKey: [port, "catalog"],
    enabled: online,
    queryFn: ({ signal }) => client.catalog(signal),
    refetchInterval: (q) => (q.state.status === "error" ? 5000 : false),
  });
  const stats = useQuery({
    queryKey: [port, "stats"],
    enabled: online && inAbyss,
    queryFn: ({ signal }) => client.stats(signal),
    refetchInterval: 15000,
  });
  const navMap = useQuery({
    queryKey: [port, "navMap"],
    enabled: online && inAbyss,
    retry: false,
    queryFn: ({ signal }) => client.navMap(undefined, signal),
    refetchInterval: 1500,
  });
  const codePolicy = useQuery({
    queryKey: [port, "codePolicy"],
    enabled: online && showCodePolicy,
    queryFn: ({ signal }) => client.codePolicy(signal),
    refetchInterval: (q) => (q.state.status === "error" ? 5000 : false),
  });
  const codeCatalog = useQuery({
    queryKey: [port, "codeCatalog"],
    enabled: online && showCodePolicy,
    queryFn: ({ signal }) => client.codeCatalog(signal),
    staleTime: (q) => (q.state.data?.available ? Infinity : 0),
    refetchInterval: (q) =>
      q.state.status === "error" || !q.state.data?.available ? 5000 : false,
  });
  const generalSlRules = useQuery({
    queryKey: [port, "generalSlRules"],
    enabled: online && inGeneralSl && !!status?.generalSl,
    queryFn: ({ signal }) => client.generalSlRules(signal),
    refetchInterval: (q) => (q.state.status === "error" ? 5000 : false),
  });
  const seen = useRef<string>();
  const count = status?.loot;
  useEffect(() => {
    if (!online) return;
    const marker = [port, count?.nether1Battles, count?.nether2Battles, count?.recentCount].join("/");
    if (seen.current && seen.current !== marker) {
      void cache.invalidateQueries({ queryKey: [port, "stats"] });
      void cache.invalidateQueries({ queryKey: [port, "recent"] });
    }
    seen.current = marker;
  }, [online, port, count?.nether1Battles, count?.nether2Battles, count?.recentCount, cache]);

  const controls = useMutation({
    mutationFn: (patch: Settings | "abort") =>
      patch === "abort" ? client.abort() : client.settings(patch),
    onSuccess: async (abyssSl) => {
      await cache.cancelQueries({ queryKey: ["connection"] });
      cache.setQueryData<Connection>(["connection"], (old) =>
        old?.port === port ? { ...old, status: { ...old.status, abyssSl } } : old,
      );
    },
    onError: () => void connection.refetch(),
  });

  const generalSlControls = useMutation({
    mutationFn: (patch: GeneralSlSettings | "abort") =>
      patch === "abort" ? client.generalSlAbort() : client.generalSlSettings(patch),
    onSuccess: async (generalSl) => {
      await cache.cancelQueries({ queryKey: ["connection"] });
      cache.setQueryData<Connection>(["connection"], (old) =>
        old?.port === port ? { ...old, status: { ...old.status, generalSl } } : old,
      );
    },
    onError: () => void connection.refetch(),
  });

  const automation = useMutation({
    mutationFn: client.automation,
    onSuccess: async (automation) => {
      await cache.cancelQueries({ queryKey: ["connection"] });
      cache.setQueryData<Connection>(["connection"], (old) =>
        old?.port === port ? { ...old, status: { ...old.status, automation } } : old,
      );
    },
    onError: () => void connection.refetch(),
  });

  const navControls = useMutation({
    mutationFn: (action: AbyssNavSettings | "pause") =>
      action === "pause" ? client.navPause() : client.navSettings(action),
    onSuccess: async (abyssNav) => {
      await cache.cancelQueries({ queryKey: ["connection"] });
      cache.setQueryData<Connection>(["connection"], (old) =>
        old?.port === port ? { ...old, status: { ...old.status, abyssNav } } : old,
      );
      void cache.invalidateQueries({ queryKey: [port, "navMap"] });
    },
    onError: () => void connection.refetch(),
  });

  const resumeCodePicker = useMutation({
    mutationFn: () => client.resumeCodePicker(),
    onSuccess: async (abyssNav) => {
      await cache.cancelQueries({ queryKey: ["connection"] });
      cache.setQueryData<Connection>(["connection"], (old) =>
        old?.port === port ? { ...old, status: { ...old.status, abyssNav } } : old,
      );
      void cache.invalidateQueries({ queryKey: [port, "navMap"] });
    },
    onError: () => void connection.refetch(),
  });

  return {
    port,
    client,
    online,
    status,
    connection,
    controls,
    generalSlControls,
    generalSlRules,
    automation,
    clearing,
    navControls,
    resumeCodePicker,
    navMap,
    codePolicy,
    codeCatalog,
    rules,
    catalog,
    stats,
  };
}

export function syncGeneralSlConnectionStatus(
  cache: ReturnType<typeof useQueryClient>,
  port: number,
  rules: GeneralSlRule[],
) {
  const enabledRuleCount = rules.filter((r) => r.enabled).length;
  cache.setQueryData<Connection>(["connection"], (old) =>
    old?.port === port && old.status.generalSl
      ? {
          ...old,
          status: {
            ...old.status,
            generalSl: {
              ...old.status.generalSl,
              hasCondition: enabledRuleCount > 0,
              ruleCount: rules.length,
              enabledRuleCount,
            },
          },
        }
      : old,
  );
}

export function useGeneralRuleMutation(plugin: Plugin) {
  const cache = useQueryClient();
  return useMutation({
    mutationFn: async (operation: () => Promise<(current: GeneralSlRule[]) => GeneralSlRule[]>) => {
      const queryKey = [plugin.port, "generalSlRules"];
      const update = await operation();
      await cache.cancelQueries({ queryKey });
      let nextRules: GeneralSlRule[] = [];
      cache.setQueryData<GeneralSlRulesDocument>(queryKey, (old) => {
        const base: GeneralSlRulesDocument = old ?? {
          schemaVersion: 2,
          updatedAtUtc: new Date().toISOString(),
          rules: [],
        };
        nextRules = update(base.rules);
        return { ...base, rules: nextRules };
      });
      syncGeneralSlConnectionStatus(cache, plugin.port, nextRules);
    },
    onError: () => void plugin.generalSlRules.refetch(),
  });
}

export function useRuleMutation(plugin: Plugin) {
  const cache = useQueryClient();
  return useMutation({
    mutationFn: async (operation: () => Promise<(current: Rules) => Rules>) => {
      const queryKey = [plugin.port, "rules"];
      const update = await operation();
      await cache.cancelQueries({ queryKey });
      cache.setQueryData<Rules>(queryKey, (old) => (old ? update(old) : old));
    },
    onError: () => void plugin.rules.refetch(),
  });
}
