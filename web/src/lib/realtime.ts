import * as signalR from '@microsoft/signalr';
import type { QueryClient } from '@tanstack/react-query';
import type { Connection } from './appContext';

interface Options {
  client: QueryClient;
  onConnection: (state: Connection) => void;
  onNotification: (subject: string, body: string) => void;
}

const watched = new Set<string>();
let active: signalR.HubConnection | null = null;

export function watchDevice(deviceId: string): () => void {
  watched.add(deviceId);
  if (active?.state === signalR.HubConnectionState.Connected) void active.invoke('WatchDevice', deviceId);
  return () => {
    watched.delete(deviceId);
    if (active?.state === signalR.HubConnectionState.Connected) void active.invoke('UnwatchDevice', deviceId);
  };
}

/** Coalesces bursts of push events into at most one refresh per interval. */
export function createThrottle(run: (keys: Set<string>) => void, intervalMs: number) {
  const keys = new Set<string>();
  let timer: ReturnType<typeof setTimeout> | null = null;
  return {
    add(...items: string[]) {
      items.forEach((i) => keys.add(i));
      timer ??= setTimeout(() => {
        timer = null;
        const batch = new Set(keys);
        keys.clear();
        run(batch);
      }, intervalMs);
    },
    cancel() {
      if (timer) clearTimeout(timer);
      timer = null;
    },
  };
}

export function connectRealtime({ client, onConnection, onNotification }: Options): () => void {
  const connection = new signalR.HubConnectionBuilder()
    .withUrl('/hubs/monitoring')
    // Keep retrying for as long as the page is open.
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (c) => Math.min(30000, 1000 * 2 ** Math.min(c.previousRetryCount, 5)) })
    .configureLogging(signalR.LogLevel.Warning)
    .build();

  const refresh = createThrottle((prefixes) => {
    void client.invalidateQueries({
      predicate: (q) => [...prefixes].some((p) => String(q.queryKey[0]).startsWith(p)),
    });
  }, 2000);

  connection.on('metricsUpdated', () => refresh.add('/overview', '/devices', '/metrics', '/network', '/vms', '/hypervisors', '/iis', '/services', '/databases'));
  connection.on('deviceChanged', () => refresh.add('/overview', '/devices', '/topology', '/agents', '/events', '/databases'));
  connection.on('alertChanged', () => refresh.add('/alerts', '/overview', '/devices'));
  connection.on('notification', (n: { subject: string; body: string }) => onNotification(n.subject, n.body));

  const rejoin = async () => {
    for (const id of watched) await connection.invoke('WatchDevice', id);
  };
  connection.onreconnecting(() => onConnection('reconnecting'));
  connection.onreconnected(() => {
    onConnection('connected');
    void rejoin();
    void client.invalidateQueries(); // events may have been missed while disconnected
  });
  connection.onclose(() => onConnection('disconnected'));

  let stopped = false;
  const start = async () => {
    try {
      await connection.start();
      active = connection;
      onConnection('connected');
      await rejoin();
    } catch {
      onConnection('disconnected');
      if (!stopped) setTimeout(() => void start(), 5000);
    }
  };
  const starting = start();

  return () => {
    stopped = true;
    refresh.cancel();
    active = null;
    void starting.finally(() => connection.stop());
  };
}
