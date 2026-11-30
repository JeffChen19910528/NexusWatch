import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { App } from 'antd';
import { errorMessage, get, http } from '../api/client';
import { useApp } from './appContext';

export function useData<T>(url: string, params?: Record<string, unknown>, enabled = true) {
  const { refreshMs } = useApp();
  return useQuery({
    queryKey: [url, params ?? {}],
    queryFn: () => get<T>(url, params),
    refetchInterval: refreshMs,
    placeholderData: keepPreviousData,
    enabled,
  });
}

interface Action { method: 'post' | 'put' | 'delete'; url: string; body?: unknown; success?: string }

/** A state-changing call: reports the outcome and refreshes all data. */
export function useAction() {
  const client = useQueryClient();
  const { message } = App.useApp();
  return useMutation({
    mutationFn: async ({ method, url, body }: Action) => (await http.request({ method, url, data: body })).data,
    onSuccess: async (_, action) => {
      if (action.success) void message.success(action.success);
      await client.invalidateQueries();
    },
    onError: (error) => void message.error(errorMessage(error)),
  });
}
