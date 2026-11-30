import { useQueryClient } from '@tanstack/react-query';
import { App as AntApp } from 'antd';
import { useEffect } from 'react';
import type { Connection } from '../lib/appContext';
import { connectRealtime } from '../lib/realtime';

/** Keeps the push connection open while signed in. It renders nothing. */
export function LiveUpdates({ onConnection }: { onConnection: (c: Connection) => void }) {
  const client = useQueryClient();
  const { notification } = AntApp.useApp();
  useEffect(() => connectRealtime({
    client, onConnection,
    onNotification: (subject, body) => notification.open({ title: subject, description: body.slice(0, 400), duration: 8 }),
  }), [client, notification, onConnection]);
  return null;
}
