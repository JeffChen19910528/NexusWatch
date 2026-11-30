import axios, { AxiosError } from 'axios';
import { t } from '../lib/i18n';

export const http = axios.create({ baseURL: '/api/v1', withCredentials: true, timeout: 30000 });

// Cookie authentication needs a CSRF token on every state-changing request. The token is bound to the
// signed-in identity, so it is fetched fresh instead of cached across login and logout.
http.interceptors.request.use(async (config) => {
  const method = (config.method ?? 'get').toLowerCase();
  if (method !== 'get' && method !== 'head') {
    const { data } = await axios.get<{ token: string }>('/api/v1/auth/csrf', { withCredentials: true });
    config.headers.set('X-CSRF-TOKEN', data.token);
  }
  return config;
});

let onUnauthorized: () => void = () => {};
export function setUnauthorizedHandler(handler: () => void) {
  onUnauthorized = handler;
}

http.interceptors.response.use(undefined, (error: AxiosError) => {
  const url = error.config?.url ?? '';
  if (error.response?.status === 401 && !url.startsWith('/auth/')) onUnauthorized();
  return Promise.reject(error);
});

export async function get<T>(url: string, params?: object): Promise<T> {
  return (await http.get<T>(url, { params })).data;
}

export function errorMessage(error: unknown): string {
  if (axios.isAxiosError(error)) {
    const body = error.response?.data as { detail?: string; title?: string; errors?: Record<string, string[]> } | string | undefined;
    if (body && typeof body === 'object') {
      if (body.errors) return Object.values(body.errors).flat().join(' ');
      // Fixed server messages have translations; anything else is shown as the server wrote it.
      if (body.detail) return t(body.detail);
      if (body.title) return t(body.title);
    }
    if (error.response?.status === 403) return t('You do not have permission to do this.');
    if (error.response?.status === 429) return t('Too many requests. Wait a moment and try again.');
    if (!error.response) return t('The NexusWatch server cannot be reached.');
    return t('Request failed with HTTP {status}.', { status: error.response.status });
  }
  return error instanceof Error ? error.message : t('Unexpected error.');
}
